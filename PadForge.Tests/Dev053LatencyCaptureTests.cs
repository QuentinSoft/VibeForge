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
        public void DetailedCapture_SeparatesNativeAndManagedWaitsFromWrapperAndFeedback()
        {
            var c = new Dev053LatencyCapture(".", 0, T(100), 16);
            long start = T(1);
            c.BeginPass(start, 0, 1000, 0, 100);
            c.AddDetail(Dev053LatencyCapture.Detail.Reopen, T(0.1));
            c.AddDetail(Dev053LatencyCapture.Detail.NativeUpdate, T(60));
            c.Mark(0, start + T(60.1));
            c.Mark(1, start + T(60.2));
            c.AddDetail(Dev053LatencyCapture.Detail.MenuWait, T(2));
            c.AddDetail(Dev053LatencyCapture.Detail.ReadGate, T(0.1));
            c.AddDetail(Dev053LatencyCapture.Detail.DeviceListWait, T(3));
            c.AddDetail(Dev053LatencyCapture.Detail.DeviceListWork, T(0.1));
            c.AddDetail(Dev053LatencyCapture.Detail.DeviceRead, T(4));
            c.AddDetail(Dev053LatencyCapture.Detail.DeviceRead, T(5));
            c.AddDetail(Dev053LatencyCapture.Detail.DeviceFeedback, T(1));
            c.Mark(2, start + T(75.5));
            for (int step = 3; step < 9; step++) c.Mark(step, start + T(75.5 + (step - 2) * 0.1));
            c.EndPass(start + T(76.1), 100);
            c.Seal(start + T(77), false);
            string report = c.BuildReport();
            Assert.Contains("Native SDL_UpdateJoysticks call: n=1, median=60.0000", report);
            Assert.Contains("Menu publication gate acquisition: n=1, median=2.0000", report);
            Assert.Contains("Device-list lock acquisition: n=1, median=3.0000", report);
            Assert.Contains("Device wrapper reads (sum per pass): n=1, median=9.0000", report);
            Assert.Contains("Longest individual wrapper read per pass: n=1, median=5.0000", report);
            Assert.Contains("Other input-phase work: n=1, median=0.1000", report);
            Assert.Contains("Passes with work >=5 ms: 1", report);
            Assert.Contains("native=60.000 reopen=0.100", report);
        }

        [Fact]
        public void DetailedCapture_DoesNotRetainFailedOrWarmupSamples()
        {
            var c = new Dev053LatencyCapture(".", T(5), T(100), 16);
            c.BeginPass(T(1), 0, 1000, 0, 0);
            Assert.False(c.Collecting);
            c.AddDetail(Dev053LatencyCapture.Detail.NativeUpdate, T(90));
            c.EndPass(T(2), 0);

            c.BeginPass(T(6), 0, 1000, 0, 0);
            Assert.True(c.Collecting);
            c.AddDetail(Dev053LatencyCapture.Detail.NativeUpdate, T(90));
            c.FailedPass();
            Assert.False(c.Collecting);

            c.BeginPass(T(7), 0, 1000, 0, 0);
            c.AddDetail(Dev053LatencyCapture.Detail.NativeUpdate, T(0.1));
            for (int step = 0; step < 9; step++) c.Mark(step, T(7 + (step + 1) * 0.1));
            c.EndPass(T(7.9), 0);
            c.Seal(T(8), false);
            string report = c.BuildReport();
            Assert.Contains("samples: 1; resting passes: 0; failed active passes: 1", report);
            Assert.Contains("Native SDL_UpdateJoysticks call: n=1, median=0.1000", report);
            Assert.Contains("Passes with work >=5 ms: 0", report);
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
