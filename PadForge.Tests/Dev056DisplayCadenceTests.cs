using PadForge.Services;
using Xunit;

namespace PadForge.Tests
{
    public sealed class Dev056DisplayCadenceTests
    {
        [Fact]
        public void ForegroundUpdatesEveryTick_BackgroundRefreshesAtMostFiveTimesPerSecond()
        {
            var gate = new DisplayCadenceGate();
            Assert.True(gate.ShouldRefresh(0, true, true));
            Assert.True(gate.ShouldRefresh(33, true, true));
            Assert.True(gate.ShouldRefresh(66, true, false));
            Assert.False(gate.ShouldRefresh(100, true, false));
            Assert.False(gate.ShouldRefresh(265, true, false));
            Assert.True(gate.ShouldRefresh(266, true, false));
            Assert.True(gate.ShouldRefresh(267, true, true));
        }

        [Fact]
        public void HiddenWindowSkipsPreviewAndRestoringRefreshesImmediately()
        {
            var gate = new DisplayCadenceGate();
            Assert.True(gate.ShouldRefresh(100, true, false));
            Assert.False(gate.ShouldRefresh(110, false, false));
            Assert.False(gate.ShouldRefresh(120, false, true));
            Assert.True(gate.ShouldRefresh(130, true, false));
            gate.Reset();
            Assert.True(gate.ShouldRefresh(131, true, false));
            Assert.True(gate.ShouldRefresh(1, true, false));
        }
    }
}
