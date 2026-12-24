using PadForge.Common.Input;
using Xunit;

namespace PadForge.Tests
{
    public sealed class Dev059SchedulingTests
    {
        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("default", false)]
        [InlineData("realtime", false)]
        [InlineData("games", true)]
        [InlineData("Games", true)]
        public void OnlyTheExplicitGamesExperimentIsEnabled(string value, bool expected)
            => Assert.Equal(expected, PollMmcssScope.Requested(value));

        [Fact]
        public void CaptureReportLabelsActualScheduling()
        {
            var c = new Dev053LatencyCapture(".", 0, 100, 8);
            c.SetScheduling("MMCSS Games refused by Windows");
            Assert.Contains("MMCSS Games refused by Windows", c.BuildReport());
            Assert.Contains("GC latency mode:", c.BuildReport());
        }
    }
}
