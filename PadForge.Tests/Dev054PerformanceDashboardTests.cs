using System;
using System.Diagnostics;
using System.Linq;
using PadForge.Common.Input;
using Xunit;

namespace PadForge.Tests
{
    public sealed class Dev054PerformanceDashboardTests
    {
        private static long T(double milliseconds) => (long)Math.Round(milliseconds * Stopwatch.Frequency / 1000);

        private static void Pass(LivePerformanceSession session, long start, int rate, long gap)
        {
            session.BeginPass(start, 0, rate, gap, 100);
            for (int step = 0; step < 9; step++) session.Mark(step, start + T((step + 1) * 0.1));
            session.EndPass(start + T(0.9), 112);
        }

        [Fact]
        public void CompletedWindow_ReportsCorrectStagePercentilesAndCadence()
        {
            var s = new LivePerformanceSession(32);
            Assert.True(s.TryClaim(1));
            Pass(s, T(0), 1000, 0);
            Pass(s, T(1), 1000, T(1));
            Pass(s, T(2), 1000, T(1));
            s.Rest(T(1001));
            var snapshot = s.TakeSnapshot();
            Assert.NotNull(snapshot);
            Assert.Contains("3 samples", snapshot.Status);
            Assert.Contains("cadence 1000.0 Hz", snapshot.Status);
            Assert.Equal("0.1000", snapshot.Metrics.Single(m => m.Name.StartsWith("Mapping")).P99);
            Assert.Equal("0.5000", snapshot.Metrics.Single(m => m.Name.StartsWith("Read →")).Median);
            Assert.Equal("12.0000", snapshot.Metrics.Single(m => m.Name.StartsWith("Allocations")).Maximum);
            Assert.Null(s.TakeSnapshot());
        }

        [Fact]
        public void SlowObserver_DropsInsteadOfBlockingOrGrowingBuffer()
        {
            var s = new LivePerformanceSession(2);
            Pass(s, T(0), 1000, 0);
            Pass(s, T(1), 1000, T(1));
            Pass(s, T(2), 1000, T(1));
            s.Rest(T(1001));
            // First window is still pending. Fill the second, then return
            // the first buffer; the producer may now publish the second.
            Pass(s, T(1002), 1000, 0);
            Pass(s, T(1003), 1000, T(1));
            Pass(s, T(1004), 1000, T(1));
            s.Rest(T(2003));
            Assert.Contains("Omitted: 1", s.TakeSnapshot().Status);
            s.Rest(T(2004));
            Assert.Contains("Omitted: 1", s.TakeSnapshot().Status);
        }

        [Fact]
        public void RateChangeRestAndRetiredProducer_DoNotMixIntervals()
        {
            var s = new LivePerformanceSession(32);
            Assert.True(s.TryClaim(1));
            Assert.False(s.TryClaim(2));
            Pass(s, T(0), 1000, 0);
            Pass(s, T(1), 500, T(1));
            s.Rest(T(500));
            Pass(s, T(501), 500, 0);
            s.Rest(T(1001));
            Assert.Contains("cadence unavailable", s.TakeSnapshot().Status);
            s.Release(1);
            Assert.True(s.TryClaim(2));
            s.Release(1); // stale owner cannot release the new owner's buffer.
            Assert.False(s.TryClaim(3));
        }

        [Fact]
        public void ProducerDoesNotAllocateInSteadyState()
        {
            var s = new LivePerformanceSession(1024);
            for (int i = 0; i < 32; i++) Pass(s, T(i), 1000, T(1));
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 32; i < 512; i++) Pass(s, T(i), 1000, T(1));
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(before, after);
        }
    }
}
