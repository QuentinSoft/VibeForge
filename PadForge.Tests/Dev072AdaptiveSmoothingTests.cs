using System;
using System.Diagnostics;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.Services;
using Xunit;
using Xunit.Abstractions;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public sealed class Dev072AdaptiveSmoothingTests(ITestOutputHelper output)
    {
        private static AdaptiveSmoothingOptions Adaptive(double beta = 2) => new(true, 4, beta, 1);
        private static Gamepad Apply(InputManager.StickTuningTestSession session, short x, short y, long time, ushort buttons = 0)
        {
            var p = new Gamepad { ThumbLX = x, ThumbLY = y, ThumbRX = y, ThumbRY = x, Buttons = buttons };
            session.Apply(ref p, time, 1000);
            return p;
        }

        [Fact]
        public void AdaptiveFilterReducesSmallMotionNoiseAndIncreasesSpeedForFastFlicks()
        {
            var state = new AdaptiveSmoothingState();
            double rawEnergy = 0, filteredEnergy = 0;
            for (int i = 0; i < 250; i++)
            {
                short x = (short)(8000 + (i % 2 == 0 ? 180 : -180)), y = 4000;
                rawEnergy += Math.Pow(x - 8000, 2);
                state.Apply(ref x, ref y, Adaptive(0), i, 1000);
                filteredEnergy += Math.Pow(x - 8000, 2);
            }
            Assert.True(filteredEnergy < rawEnergy * .25, $"Adaptive filter should suppress alternating small motion noise: raw RMS {Math.Sqrt(rawEnergy/250):F1}, filtered RMS {Math.Sqrt(filteredEnergy/250):F1} counts.");
            var slow = new AdaptiveSmoothingState(); var fast = new AdaptiveSmoothingState();
            short a=1000,b=2000,c=a,d=b;
            slow.Apply(ref a,ref b,Adaptive(0),0,1000); fast.Apply(ref c,ref d,Adaptive(6),0,1000);
            a=c=24000; b=d=12000;
            slow.Apply(ref a,ref b,Adaptive(0),5,1000); fast.Apply(ref c,ref d,Adaptive(6),5,1000);
            Assert.True(c > a, $"Fast-flick adaptive response should be faster with beta: beta 0 -> {a}, beta 6 -> {c}; target 24000.");
            output.WriteLine($"Synthetic noise RMS {Math.Sqrt(rawEnergy/250):F1} → {Math.Sqrt(filteredEnergy/250):F1} counts; first flick response {a} versus {c}.");
        }

        [Fact]
        public void AdaptiveSmoothingPreservesCardinalAndEndpointAndReseedsAfterGaps()
        {
            var p = new PadSetting { LeftThumbAdaptiveSmoothing = Adaptive().ToStorage(), RightThumbAdaptiveSmoothing = Adaptive().ToStorage() };
            var session = new InputManager.StickTuningTestSession(p);
            Apply(session, 18000, 16000, 10);
            var cardinal = Apply(session, short.MinValue, 0, 11);
            Assert.Equal(short.MinValue, cardinal.ThumbLX);
            Assert.Equal((short)0, cardinal.ThumbLY);
            var diagonal = Apply(session, short.MaxValue, short.MaxValue, 12);
            Assert.Equal(short.MaxValue, diagonal.ThumbLX); Assert.Equal(short.MaxValue, diagonal.ThumbLY);
            var center = Apply(session, 0, 0, 13);
            Assert.Equal((short)0, center.ThumbLX); Assert.Equal((short)0, center.ThumbLY);
            var gap = Apply(session, 12000, -7000, 180);
            Assert.Equal((short)12000, gap.ThumbLX); Assert.Equal((short)-7000, gap.ThumbLY);
            var rollback = Apply(session, -9000, 8500, 100);
            Assert.Equal((short)-9000, rollback.ThumbLX); Assert.Equal((short)8500, rollback.ThumbLY);
            p.LeftThumbAdaptiveSmoothing = "";
            var disabled = Apply(session, 6100, -2350, 101);
            Assert.Equal((short)6100, disabled.ThumbLX); Assert.Equal((short)-2350, disabled.ThumbLY);
        }

        [Fact]
        public void AdaptiveModeReplacesLegacyTemporalSmoothingRatherThanFilteringTwice()
        {
            var p = new PadSetting { LeftThumbAdaptiveSmoothing = Adaptive(3).ToStorage() };
            var q = p.CloneDeep(); q.LeftThumbSmoothingMs = "50";
            var a = new InputManager.StickTuningTestSession(p);
            var b = new InputManager.StickTuningTestSession(q);
            for (int i=0;i<500;i++)
            {
                short x = (short)(10000 + Math.Sin(i*.13)*9000), y = (short)(12000 + Math.Cos(i*.07)*8000);
                var first = Apply(a,x,y,i+1); var second = Apply(b,x,y,i+1);
                Assert.True(first.ThumbLX == second.ThumbLX && first.ThumbLY == second.ThumbLY,
                    $"Adaptive smoothing was applied differently when legacy smoothing was configured: sample {i} ({x},{y}), expected ({first.ThumbLX},{first.ThumbLY}), got ({second.ThumbLX},{second.ThumbLY}).");
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DirectionalAndAdaptiveTuningNeverDefeatPermanentOrTemporaryRimLocks(bool temporary)
        {
            var profile = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)DeadZoneShape.Axial).ToString(),
                RightThumbDeadZoneShape = ((int)DeadZoneShape.Axial).ToString(),
                LeftThumbDirectionalDeadzone = new DirectionalDeadzoneOptions(true, 23, 12, 4, 17).ToStorage(),
                RightThumbDirectionalDeadzone = new DirectionalDeadzoneOptions(true, 11, 23, 17, 4).ToStorage(),
                LeftThumbAdaptiveSmoothing = Adaptive().ToStorage(), RightThumbAdaptiveSmoothing = Adaptive().ToStorage()
            };
            var baseline = profile.CloneDeep();
            profile.LeftThumbPermanentEdgesEnabled = profile.RightThumbPermanentEdgesEnabled = temporary ? "0" : "1";
            profile.LeftThumbOuterWidthX = profile.RightThumbOuterWidthX = "38";
            profile.LeftThumbOuterWidthY = profile.RightThumbOuterWidthY = "38";
            profile.LeftThumbTemporaryEdgesEnabled = profile.RightThumbTemporaryEdgesEnabled = temporary ? "1" : "0";
            profile.LeftThumbTemporaryWidthX = profile.RightThumbTemporaryWidthX = "38";
            profile.LeftThumbTemporaryWidthY = profile.RightThumbTemporaryWidthY = "38";
            profile.LeftThumbTemporaryDurationMs = profile.RightThumbTemporaryDurationMs = "150";
            var a = new InputManager.StickTuningTestSession(profile);
            var b = new InputManager.StickTuningTestSession(baseline);
            foreach (var step in new[]
            {
                (Time:1, X:(short)-16000,Y:(short)4000,Press:false,Lock:false),
                (Time:10,X:short.MinValue,Y:(short)1800,Press:true,Lock:true),
                (Time:11,X:(short)-16000,Y:(short)4000,Press:false,Lock:false),
                (Time:12,X:short.MinValue,Y:(short)1800,Press:false,Lock:true),
                (Time:160,X:short.MinValue,Y:(short)1800,Press:false,Lock:!temporary)
            })
            {
                var g = new Gamepad { ThumbLX=step.X,ThumbLY=step.Y,ThumbRX=step.Y,ThumbRY=step.X,
                    Buttons=step.Press ? Gamepad.A : (ushort)0 };
                var expected = g;
                a.Apply(ref g,step.Time,1000); b.Apply(ref expected,step.Time,1000);
                if (step.Lock)
                {
                    expected.ThumbLX=short.MinValue; expected.ThumbLY=0;
                    expected.ThumbRX=0; expected.ThumbRY=short.MinValue;
                }
                Assert.True(g.ThumbLX==expected.ThumbLX && g.ThumbLY==expected.ThumbLY &&
                    g.ThumbRX==expected.ThumbRX && g.ThumbRY==expected.ThumbRY,
                    $"Outer-edge mode {(temporary ? "temporary" : "permanent")}, time {step.Time} ms: expected L({expected.ThumbLX},{expected.ThumbLY}) R({expected.ThumbRX},{expected.ThumbRY}), got L({g.ThumbLX},{g.ThumbLY}) R({g.ThumbRX},{g.ThumbRY}). Edge lock expected: {step.Lock}.");
            }
        }

        [Fact]
        public void OptionalV12ManagedBenchmark()
        {
            if (Environment.GetEnvironmentVariable("VIBEFORGE_BENCH") != "1") return;
            var p = new PadSetting
            {
                LeftThumbDeadZoneShape = ((int)DeadZoneShape.Axial).ToString(),
                RightThumbDeadZoneShape = ((int)DeadZoneShape.ScaledRadial).ToString(),
                LeftThumbDirectionalDeadzone = new DirectionalDeadzoneOptions(true,4,10,7,15).ToStorage(),
                RightThumbDirectionalDeadzone = new DirectionalDeadzoneOptions(true,9,3,6,12).ToStorage(),
                LeftThumbAdaptiveSmoothing = Adaptive(3).ToStorage(), RightThumbAdaptiveSmoothing = Adaptive(3).ToStorage()
            };
            const int count=4096, repeats=32;
            var samples = new Gamepad[count];
            var random = new Random(72);
            for (int i=0;i<count;i++)
                samples[i] = new Gamepad { ThumbLX = (short)random.Next(-32768,32768), ThumbLY = (short)random.Next(-32768,32768),
                    ThumbRX = (short)random.Next(-32768,32768), ThumbRY = (short)random.Next(-32768,32768),
                    LeftTrigger = (ushort)random.Next(65536), RightTrigger = (ushort)random.Next(65536) };
            var session = new InputManager.StickTuningTestSession(p);
            long timestamp=0; int checksum=0;
            void Run()
            {
                for (int rep=0;rep<repeats;rep++)
                for (int i=0;i<count;i++)
                {
                    var g=samples[i]; session.Apply(ref g,++timestamp,1000); checksum ^= g.ThumbLX ^ g.ThumbRY;
                }
            }
            Run(); Run();
            var times=new double[5]; long minBytes=long.MaxValue;
            for (int i=0;i<times.Length;i++)
            {
                long before=GC.GetAllocatedBytesForCurrentThread();
                long start=Stopwatch.GetTimestamp();
                Run();
                long elapsed=Stopwatch.GetTimestamp()-start;
                minBytes=Math.Min(minBytes,GC.GetAllocatedBytesForCurrentThread()-before);
                times[i]=elapsed*1e9/Stopwatch.Frequency/(count*repeats);
            }
            Array.Sort(times);
            output.WriteLine(FormattableString.Invariant($"V1.2 directional + adaptive smoothing (two sticks + triggers): median {times[2]:F1} ns/sample; min window bytes={minBytes} ({count*repeats} samples)"));
            Assert.True(minBytes == 0, $"Steady-state directional/adaptive tuning allocated {minBytes} bytes in its best warmed-up window. Expected no poll-path allocations.");
            GC.KeepAlive(checksum);
        }
    }
}
