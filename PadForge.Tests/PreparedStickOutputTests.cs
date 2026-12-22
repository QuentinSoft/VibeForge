using System;
using System.Diagnostics;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using Xunit;
using Xunit.Abstractions;

namespace PadForge.Tests
{
    [Collection("AllocationMeasurements")]
    public class PreparedStickOutputTests
    {
        private readonly ITestOutputHelper _output;

        public PreparedStickOutputTests(ITestOutputHelper output) => _output = output;

        [Fact]
        public void PreparedGeometryMatchesDev009ForSignedShortGrid()
        {
            var shapes = new[]
            {
                StickOutputShape.Default, StickOutputShape.Circle,
                StickOutputShape.Square, StickOutputShape.VerticalHybrid, (StickOutputShape)99
            };
            var settings = new (double Strength, double Angle, double Start)[]
            {
                (1, 30, .65), (.72, 17, .18), (.48, 44, .95), (0, 0, 0),
                (2, 60, -1), (-1, -3, 5), (double.NaN, double.PositiveInfinity, double.NaN)
            };
            short[] values = { -32768, -32767, -31111, -23171, -16000, -1111, -1,
                0, 1, 1000, 16428, 23171, 30000, 32767 };
            foreach (var shape in shapes)
            foreach (var setting in settings)
            {
                var prepared = StickOutputTransform.Prepare(shape, setting.Strength, setting.Angle, setting.Start);
                foreach (short x in values)
                foreach (short y in values)
                {
                    short ex = x, ey = y, ax = x, ay = y, wx = x, wy = y;
                    Dev009Apply(ref ex, ref ey, shape, setting.Strength, setting.Angle, setting.Start);
                    StickOutputTransform.Apply(ref ax, ref ay, in prepared);
                    StickOutputTransform.Apply(ref wx, ref wy, shape, setting.Strength, setting.Angle, setting.Start);
                    Assert.Equal((ex, ey), (ax, ay));
                    Assert.Equal((ex, ey), (wx, wy));
                }
            }
        }

        [Theory]
        [InlineData(double.NaN, 0.3)]
        [InlineData(0.7, double.PositiveInfinity)]
        [InlineData(-1.5, 1.8)]
        [InlineData(.3, .4)]
        [InlineData(-.92, .4)]
        public void NormalizedPreparedGeometryMatchesPreviousMath(double x, double y)
        {
            foreach (var shape in Enum.GetValues<StickOutputShape>())
            {
                double ex = x, ey = y, ax = x, ay = y;
                Dev009Normalized(ref ex, ref ey, shape, .7, 17, .3);
                var prepared = StickOutputTransform.Prepare(shape, .7, 17, .3);
                StickOutputTransform.ApplyNormalized(ref ax, ref ay, in prepared);
                Assert.Equal(ex, ax);
                Assert.Equal(ey, ay);
            }
        }

        [Fact]
        public void DefaultPreparedValueIsExactPassthrough()
        {
            var geometry = default(StickOutputTransform.PreparedShape);
            short x = short.MinValue, y = short.MaxValue;
            StickOutputTransform.Apply(ref x, ref y, in geometry);
            Assert.Equal(short.MinValue, x);
            Assert.Equal(short.MaxValue, y);
        }

        [Theory]
        [InlineData(DeadZoneShape.Radial)]
        [InlineData(DeadZoneShape.ScaledRadial)]
        [InlineData(DeadZoneShape.SlopedAxial)]
        [InlineData(DeadZoneShape.SlopedScaledAxial)]
        [InlineData(DeadZoneShape.Hybrid)]
        public void ZeroAntiDeadzoneFastPathMatchesFullFloorPath(DeadZoneShape shape)
        {
            // A negative anti-DZ reaches the old floor branch but clamps to
            // zero in ApplyPostDeadZone. It is an exact disabled-floor oracle
            // for the pair-shaped modes (not the separate axial algorithm).
            double[] curve = Common.CurveLut.GetOrBuild("0,0;0.4,0.2;1,1");
            var random = new Random(710);
            for (int i = 0; i < 2000; i++)
            {
                short x = (short)random.Next(short.MinValue, short.MaxValue + 1);
                short y = (short)random.Next(short.MinValue, short.MaxValue + 1);
                short ex = x, ey = y;
                double dzX = i % 2 == 0 ? 8 : 0;
                double dzY = i % 3 == 0 ? 0 : 14;
                double linear = i % 3 == 0 ? 0 : 35;
                double[] lut = i % 2 == 0 ? curve : null;
                InputManager.ApplyDeadZoneForTest(ref x, ref y, dzX, dzY, 0, 0, linear,
                    95, 90, 85, 100, lut, null, shape);
                InputManager.ApplyDeadZoneForTest(ref ex, ref ey, dzX, dzY, -1, -1, linear,
                    95, 90, 85, 100, lut, null, shape);
                Assert.Equal((ex, ey), (x, y));
            }
        }

        [Fact]
        public void WarmedPreparedGeometryDoesNotAllocate()
        {
            var geometry = StickOutputTransform.Prepare(StickOutputShape.VerticalHybrid, .85, 23, .4);
            int hash = 0;
            long[] bytes = AllocationWindow.Clean(() =>
            {
                short x = 22500, y = 26000;
                StickOutputTransform.Apply(ref x, ref y, in geometry);
                hash = unchecked(hash * 31 + x + y);
            }, 2000);
            foreach (long count in bytes)
                Assert.Equal(0L, count);
            GC.KeepAlive(hash);
        }

        private static PadSetting BenchmarkProfile(bool cleanup)
        {
            var profile = new PadSetting
            {
                LeftThumbOutputShape = "3", RightThumbOutputShape = "3",
                LeftThumbHybridStrength = "85", RightThumbHybridStrength = "85",
                LeftThumbHybridSideAngle = "23", RightThumbHybridSideAngle = "23",
                LeftThumbHybridExpansionStart = "40", RightThumbHybridExpansionStart = "40",
                LeftThumbDeadZoneX = "8", LeftThumbDeadZoneY = "8",
                RightThumbDeadZoneX = "8", RightThumbDeadZoneY = "8",
                LeftThumbCurveMode = "1", RightThumbCurveMode = "1",
                LeftThumbRadialCurve = "0,0;0.5,0.3;1,1",
                RightThumbRadialCurve = "0,0;0.5,0.3;1,1"
            };
            if (cleanup)
            {
                profile.LeftThumbSmoothingMs = profile.RightThumbSmoothingMs = "5";
                profile.LeftThumbAntiSnapbackStrength = profile.RightThumbAntiSnapbackStrength = "70";
                profile.LeftThumbAntiSnapbackWindowMs = profile.RightThumbAntiSnapbackWindowMs = "25";
                profile.LeftThumbJitterAmount = profile.RightThumbJitterAmount = "0.5";
                profile.LeftThumbJitterAxis = profile.RightThumbJitterAxis = "2";
            }
            return profile;
        }

        private static PadSetting WithTemporaryEdges(PadSetting profile)
        {
            profile.LeftThumbTemporaryEdgesEnabled = profile.RightThumbTemporaryEdgesEnabled = "1";
            profile.LeftThumbTemporaryEdgeButton = "0"; // A
            profile.RightThumbTemporaryEdgeButton = "1"; // B
            profile.LeftThumbTemporaryWidthX = "40";
            profile.RightThumbTemporaryWidthY = "35";
            profile.LeftThumbTemporaryDurationMs = "150";
            profile.RightThumbTemporaryDurationMs = "120";
            return profile;
        }

        private static PadSetting WithAdvancedInnerTuning(PadSetting profile)
        {
            profile.LeftThumbDeadZoneShape = profile.RightThumbDeadZoneShape =
                ((int)DeadZoneShape.Hybrid).ToString();
            profile.LeftThumbInnerArmCurve = profile.RightThumbInnerArmCurve =
                InnerArmCurve.Default.WithEnabled(true).WithPoint(1, 50, 65).ToStorage();
            profile.LeftThumbDiagonalStability = profile.RightThumbDiagonalStability =
                new DiagonalStabilityOptions(true, 57, 38, 9).ToStorage();
            profile.LeftThumbCenterDeadzoneSmoothing = profile.RightThumbCenterDeadzoneSmoothing = "100";
            return profile;
        }

        // Two independent, periodically pressed buttons; long enough between
        // presses for both windows to expire, so both execution paths run.
        private static ushort TemporaryBenchmarkButtons(long tick)
            => (ushort)(tick % 256 == 1 ? Gamepad.A : tick % 256 == 65 ? Gamepad.B : 0);

        private static PadSetting OneSidedCleanupProfile() => new()
        {
            RightThumbCenterOffsetX = "2.34",
            RightThumbCenterOffsetY = "-1.23",
            RightThumbSmoothingMs = "20"
        };

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        public void WarmedTwoStickTuningDoesNotAllocate(int mode)
        {
            // 0: default; 1: hybrid/curve; 2: hybrid with cleanup;
            // 3: temporary edges; 4: both stateful features; 5: advanced spatial;
            // 6: advanced spatial plus both stateful features;
            // 7: one-sided cleanup and cached calibration, opposite stick untouched.
            bool temporary = mode is 3 or 4 or 6;
            var profile = mode == 0 ? new PadSetting()
                : mode == 7 ? OneSidedCleanupProfile()
                : BenchmarkProfile(mode is 2 or 4 or 6);
            if (temporary) WithTemporaryEdges(profile);
            if (mode is 5 or 6) WithAdvancedInnerTuning(profile);
            var cleanup = mode is 2 or 3 or 4 or 6 or 7 ? new InputManager.StickTuningTestSession(profile) : null;
            long timestamp = 0;
            int hash = 0;
            long[] bytes = AllocationWindow.Clean(() =>
            {
                // Exercise deflection, release and opposite-direction input.
                short position = (short)((timestamp % 4) switch
                {
                    0 => 28000,
                    1 => 0,
                    2 => -4000,
                    _ => -18000
                });
                var gp = new Gamepad
                {
                    ThumbLX = position, ThumbLY = 1200,
                    ThumbRX = (short)-position, ThumbRY = -1200,
                    LeftTrigger = 30000, RightTrigger = 45000,
                    Buttons = temporary ? TemporaryBenchmarkButtons(timestamp) : (ushort)0
                };
                ++timestamp;
                if (cleanup != null)
                    cleanup.Apply(ref gp, timestamp, 1000);
                else
                    InputManager.ApplyPadSettingTuningForTest(ref gp, profile);
                hash = unchecked(hash * 31 + gp.ThumbLX + gp.ThumbRY + gp.LeftTrigger);
            }, 2000);
            foreach (long count in bytes)
                Assert.Equal(0L, count);
            GC.KeepAlive(hash);
        }

        [Fact]
        public void OptionalTuningBenchmark()
        {
            if (Environment.GetEnvironmentVariable("VIBEFORGE_BENCH") != "1") return;

            const int sampleCount = 4096;
            const int repeats = 64;
            var samples = new Gamepad[sampleCount];
            var random = new Random(100);
            for (int i = 0; i < samples.Length; i++)
                samples[i] = new Gamepad
                {
                    ThumbLX = (short)random.Next(-32768, 32768),
                    ThumbLY = (short)random.Next(-32768, 32768),
                    ThumbRX = (short)random.Next(-32768, 32768),
                    ThumbRY = (short)random.Next(-32768, 32768),
                    LeftTrigger = (ushort)random.Next(65536),
                    RightTrigger = (ushort)random.Next(65536)
                };
            var prepared = StickOutputTransform.Prepare(StickOutputShape.VerticalHybrid, .85, 23, .4);
            var baseline = new PadSetting();
            var explicitLinear = new PadSetting
            {
                LeftThumbSensitivityCurveX = "0,0;1,1",
                LeftThumbSensitivityCurveY = "0.000,0.000;1.000,1.000",
                RightThumbCurveMode = "1",
                RightThumbRadialCurve = "0,0;0.5,0.5;1,1",
                LeftTriggerSensitivityCurve = "0,0;1,1",
                RightTriggerSensitivityCurve = "0,0;1,1"
            };
            var tuned = BenchmarkProfile(cleanup: false);
            var cleaned = BenchmarkProfile(cleanup: true);
            var cleanupSession = new InputManager.StickTuningTestSession(cleaned);
            long cleanupTimestamp = 0;
            var temporarySession = new InputManager.StickTuningTestSession(WithTemporaryEdges(BenchmarkProfile(cleanup: false)));
            var allSession = new InputManager.StickTuningTestSession(WithTemporaryEdges(BenchmarkProfile(cleanup: true)));
            var advanced = WithAdvancedInnerTuning(BenchmarkProfile(cleanup: false));
            var advancedSession = new InputManager.StickTuningTestSession(
                WithAdvancedInnerTuning(WithTemporaryEdges(BenchmarkProfile(cleanup: true))));
            var oneSidedSession = new InputManager.StickTuningTestSession(OneSidedCleanupProfile());
            long oneSidedTimestamp = 0;
            long temporaryTimestamp = 0, allTimestamp = 0, advancedTimestamp = 0;
            int hash = 0;
            Action[] modes =
            {
                () => RunGeometry(false),
                () => RunGeometry(true),
                () => RunDeadzone(-1),
                () => RunDeadzone(0),
                () => RunPipeline(baseline),
                () => RunPipeline(explicitLinear),
                () => RunPipeline(tuned),
                RunCleanupPipeline,
                () => RunTemporaryPipeline(temporarySession, ref temporaryTimestamp),
                () => RunTemporaryPipeline(allSession, ref allTimestamp),
                () => RunPipeline(advanced),
                () => RunTemporaryPipeline(advancedSession, ref advancedTimestamp),
                RunOneSidedPipeline
            };
            string[] names = { "DEV009 geometry (one stick)", "DEV010 prepared geometry (one stick)",
                "Full floor path, clamped to zero (one stick)", "DEV010 zero-floor fast path (one stick)",
                "Default cached pipeline (two sticks + triggers)", "Explicit linear cached pipeline (two sticks + triggers)",
                "Hybrid cached pipeline (two sticks + triggers)",
                "Hybrid cached pipeline + cleanup (two sticks + triggers)",
                "Hybrid cached pipeline + temporary edges (two sticks + triggers)",
                "Hybrid cached pipeline + cleanup + temporary edges (two sticks + triggers)",
                "Hybrid + advanced inner tuning + diagonal + center smoothing (two sticks + triggers)",
                "Hybrid + advanced spatial tuning + cleanup + temporary edges (two sticks + triggers)",
                "One-sided cleanup + cached calibration (two sticks + triggers)" };
            // Warm all paths, then alternate measurement order across windows.
            foreach (var mode in modes) mode();
            var timings = new double[modes.Length, 5];
            var allocated = new long[modes.Length, 5];
            for (int round = 0; round < 5; round++)
            {
                for (int k = 0; k < modes.Length; k++)
                {
                    int m = (round + k) % modes.Length;
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    long start = Stopwatch.GetTimestamp();
                    modes[m]();
                    long elapsed = Stopwatch.GetTimestamp() - start;
                    allocated[m, round] = GC.GetAllocatedBytesForCurrentThread() - before;
                    timings[m, round] = elapsed * 1_000_000_000.0 / Stopwatch.Frequency / (sampleCount * repeats);
                }
            }
            for (int m = 0; m < modes.Length; m++)
            {
                var window = new double[5];
                var bytes = new long[5];
                for (int round = 0; round < 5; round++)
                {
                    window[round] = timings[m, round];
                    bytes[round] = allocated[m, round];
                }
                Array.Sort(window);
                Array.Sort(bytes);
                _output.WriteLine(FormattableString.Invariant(
                    $"{names[m]}: median {window[2]:F1} ns/sample; min window bytes={bytes[0]} ({sampleCount * repeats} samples)"));
            }
            // This measures managed calculation throughput, not controller-to-game
            // latency, USB polling, driver overhead, or end-to-end delay.
            GC.KeepAlive(hash);

            void RunGeometry(bool usePrepared)
            {
                for (int r = 0; r < repeats; r++)
                foreach (var sample in samples)
                {
                    short x = sample.ThumbLX, y = sample.ThumbLY;
                    if (usePrepared)
                        StickOutputTransform.Apply(ref x, ref y, in prepared);
                    else
                        Dev009Apply(ref x, ref y, StickOutputShape.VerticalHybrid, .85, 23, .4);
                    hash = unchecked(hash * 31 + x + y);
                }
            }

            void RunDeadzone(double antiDeadzone)
            {
                for (int r = 0; r < repeats; r++)
                foreach (var sample in samples)
                {
                    short x = sample.ThumbLX, y = sample.ThumbLY;
                    InputManager.ApplyDeadZoneForTest(ref x, ref y, 8, 8,
                        antiDeadzone, antiDeadzone, 0, 100, 100, 100, 100,
                        null, null, DeadZoneShape.ScaledRadial);
                    hash = unchecked(hash * 31 + x + y);
                }
            }

            void RunCleanupPipeline()
            {
                for (int r = 0; r < repeats; r++)
                foreach (var sample in samples)
                {
                    var gp = sample;
                    // Simulate one millisecond between controller samples,
                    // independent of benchmark execution speed.
                    cleanupSession.Apply(ref gp, ++cleanupTimestamp, 1000);
                    hash = unchecked(hash * 31 + gp.ThumbLX + gp.ThumbRY + gp.LeftTrigger);
                }
            }

            void RunOneSidedPipeline()
            {
                for (int r = 0; r < repeats; r++)
                foreach (var sample in samples)
                {
                    var gp = sample;
                    oneSidedSession.Apply(ref gp, ++oneSidedTimestamp, 1000);
                    hash = unchecked(hash * 31 + gp.ThumbLX + gp.ThumbRY + gp.LeftTrigger);
                }
            }

            void RunTemporaryPipeline(InputManager.StickTuningTestSession session, ref long timestamp)
            {
                for (int r = 0; r < repeats; r++)
                foreach (var sample in samples)
                {
                    var gp = sample;
                    gp.Buttons = TemporaryBenchmarkButtons(timestamp);
                    session.Apply(ref gp, ++timestamp, 1000);
                    hash = unchecked(hash * 31 + gp.ThumbLX + gp.ThumbRY + gp.LeftTrigger);
                }
            }

            void RunPipeline(PadSetting ps)
            {
                for (int r = 0; r < repeats; r++)
                foreach (var sample in samples)
                {
                    var gp = sample;
                    InputManager.ApplyPadSettingTuningForTest(ref gp, ps);
                    hash = unchecked(hash * 31 + gp.ThumbLX + gp.ThumbRY + gp.LeftTrigger);
                }
            }
        }

        // Frozen DEV009 implementation, used only as a regression and benchmark
        // reference. Keep independent of the prepared runtime implementation.
        private static void Dev009Apply(ref short x, ref short y, StickOutputShape shape,
            double strength, double sideAngle, double expansionStart)
        {
            if (!Active(shape) || (x == 0 && y == 0)) return;
            double nx = x / 32768.0, ny = y / 32768.0;
            Dev009Normalized(ref nx, ref ny, shape, strength, sideAngle, expansionStart);
            x = Quantize(nx);
            y = Quantize(ny);
        }

        private static short Quantize(double value)
            => (short)Math.Clamp(Math.Round(value * 32768.0, MidpointRounding.AwayFromZero),
                short.MinValue, short.MaxValue);

        private static bool Active(StickOutputShape shape)
            => shape == StickOutputShape.Circle || shape == StickOutputShape.Square || shape == StickOutputShape.VerticalHybrid;

        private static double SmoothStep(double value)
        {
            double t = Math.Clamp(value, 0.0, 1.0);
            return t * t * (3.0 - 2.0 * t);
        }

        private static void Dev009Normalized(ref double x, ref double y,
            StickOutputShape shape, double strength, double sideAngle, double expansionStart)
        {
            if (!Active(shape)) return;
            if (!double.IsFinite(x) || !double.IsFinite(y)) { x = 0; y = 0; return; }
            x = Math.Clamp(x, -1.0, 1.0);
            y = Math.Clamp(y, -1.0, 1.0);
            double radiusSquared = x * x + y * y;
            if (radiusSquared == 0) return;
            if (shape == StickOutputShape.Circle && radiusSquared <= 1.0) return;
            double radialStart = .65;
            if (shape == StickOutputShape.VerticalHybrid)
            {
                radialStart = double.IsFinite(expansionStart) ? Math.Clamp(expansionStart, 0, .95) : .65;
                if (radiusSquared <= radialStart * radialStart) return;
            }
            double radius = Math.Sqrt(radiusSquared);
            double ux = x / radius, uy = y / radius;
            double travel = Math.Min(radius, 1.0);
            double outputRadius = travel;
            if (shape == StickOutputShape.Square || shape == StickOutputShape.VerticalHybrid)
            {
                double squareRim = 1.0 / Math.Max(Math.Abs(ux), Math.Abs(uy));
                if (shape == StickOutputShape.Square)
                    outputRadius = travel * squareRim;
                else
                {
                    strength = double.IsFinite(strength) ? Math.Clamp(strength, 0.0, 1.0) : 0.0;
                    double angle = double.IsFinite(sideAngle) ? Math.Clamp(sideAngle, 0, 44) : 30.0;
                    double angularStart = angle == 30.0 ? .5 : Math.Sin(angle * (Math.PI / 180.0));
                    double angular = SmoothStep((Math.Abs(uy) - angularStart) /
                        (0.7071067811865475244 - angularStart));
                    double radial = SmoothStep((travel - radialStart) / (1.0 - radialStart));
                    outputRadius = travel * (1.0 + strength * angular * radial * (squareRim - 1.0));
                }
            }
            x = Math.Clamp(ux * outputRadius, -1.0, 1.0);
            y = Math.Clamp(uy * outputRadius, -1.0, 1.0);
        }
    }
}
