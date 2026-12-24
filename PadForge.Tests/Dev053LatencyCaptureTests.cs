using System;
using System.Diagnostics;
using PadForge.Common.Input;
using Xunit;

namespace PadForge.Tests
{
    public sealed class Dev053LatencyCaptureTests
    {
        private static long T(double milliseconds) => (long)Math.Round(milliseconds * Stopwatch.Frequency / 1000);

        private static void Pass(Dev053LatencyCapture capture, long start, int rate, long gap, long late = 0)
        {
            capture.BeginPass(start, late, rate, gap, 100);
            for (int step = 0; step < 9; step++) capture.Mark(step, start + T((step + 1) * 0.1));
            capture.EndPass(start + T(0.9), 112);
        }

        [Fact]
        public void StablePasses_ReportMappingAllocationCadenceAndJitter()
        {
            var c = new Dev053LatencyCapture(".", 0, T(100), 16);
            Pass(c, T(1), 1000, 0);
            Pass(c, T(2), 1000, T(1));
            Pass(c, T(3), 1000, T(1));
            c.Seal(T(101), true);
            string report = c.BuildReport();
            Assert.Contains("samples: 3", report);
            Assert.Contains("observed cadence: 1000.0 Hz", report);
            Assert.Contains("Poll jitter (absolute interval error): n=2, median=0.0000", report);
            Assert.Contains("Mapping + tuning + combination: n=3, median=0.1000", report);
            Assert.Contains("Input copy complete -> virtual update complete: n=3, median=0.5000", report);
            Assert.Contains("Polling thread allocations per measured pass: n=3, median=12.0000", report);
        }

        [Fact]
        public void WarmupRateChangeRestAndFailedPass_DoNotPolluteIntervals()
        {
            var c = new Dev053LatencyCapture(".", T(5), T(100), 16);
            Pass(c, T(1), 1000, 0); // warmup
            Pass(c, T(6), 1000, T(5)); // first measured
            Pass(c, T(7), 1000, T(1), T(1));
            Pass(c, T(8), 500, T(1)); // rate change
            c.Rest(T(10));
            Pass(c, T(12), 500, 0); // first after rest
            c.BeginPass(T(14), 0, 500, T(2), 0);
            c.Mark(0, T(14.1));
            c.FailedPass();
            Pass(c, T(16), 500, T(2)); // first after error
            c.Seal(T(20), false);
            string report = c.BuildReport();
            Assert.Contains("samples: 5; resting passes: 1; failed active passes: 1", report);
            Assert.Contains("valid consecutive intervals: 1", report);
            Assert.Contains("Passes at least one period late: 1/5", report);
            Assert.Contains("INCOMPLETE", report);
        }

        [Fact]
        public void CapacityLimitSealsCapture_AndRejectsLaterSamples()
        {
            var c = new Dev053LatencyCapture(".", 0, T(100), 2);
            Pass(c, T(1), 1000, 0);
            Pass(c, T(2), 1000, T(1));
            Assert.True(c.Finished, "The bounded buffer must seal before it can grow or overwrite samples.");
            Pass(c, T(3), 1000, T(1));
            Assert.Contains("samples: 2", c.BuildReport());
            Assert.Contains("INCOMPLETE", c.BuildReport());
        }

        [Fact]
        public void EmptyCapture_ExplainsMissingActiveSamples()
        {
            var c = new Dev053LatencyCapture(".", 0, T(100), 2);
            c.Seal(T(5), false);
            Assert.Contains("No completed active passes", c.BuildReport());
        }
    }
}
