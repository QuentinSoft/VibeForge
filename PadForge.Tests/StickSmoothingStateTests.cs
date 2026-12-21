using PadForge.Engine;
using Xunit;

namespace PadForge.Tests
{
    public class StickSmoothingStateTests
    {
        [Fact]
        public void OffIsExactPassThrough()
        {
            var filter = new StickSmoothingState();
            short x = -12345, y = 23456;
            filter.Apply(ref x, ref y, 0, 0, 1000);
            Assert.Equal((short)-12345, x);
            Assert.Equal((short)23456, y);
        }

        [Fact]
        public void TimeConstantIsIndependentOfPollingRate()
        {
            var a = new StickSmoothingState();
            var b = new StickSmoothingState();
            short x = 0, y = 0;
            a.Apply(ref x, ref y, 10, 0, 1000);
            b.Apply(ref x, ref y, 10, 0, 1000);
            x = 10000;
            a.Apply(ref x, ref y, 10, 10, 1000);
            short expected = x;
            x = 10000;
            b.Apply(ref x, ref y, 10, 5, 1000);
            x = 10000;
            b.Apply(ref x, ref y, 10, 10, 1000);
            Assert.Equal(expected, x);
            Assert.InRange((int)x, 6320, 6322);
        }

        [Fact]
        public void GapAndSettingChangeSeedFromNewInput()
        {
            var filter = new StickSmoothingState();
            short x = 0, y = 0;
            filter.Apply(ref x, ref y, 10, 0, 1000);
            x = 20000;
            filter.Apply(ref x, ref y, 10, 200, 1000);
            Assert.Equal((short)20000, x);
            x = -15000;
            filter.Apply(ref x, ref y, 20, 201, 1000);
            Assert.Equal((short)-15000, x);
        }
    }
}
