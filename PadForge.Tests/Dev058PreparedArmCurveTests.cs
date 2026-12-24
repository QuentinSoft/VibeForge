using System;
using PadForge.Engine;
using Xunit;

namespace PadForge.Tests
{
    public sealed class Dev058PreparedArmCurveTests
    {
        // Independent legacy evaluator: this intentionally retains the
        // original operations as the precision oracle for the prepared path.
        private static double Segment(double x, double x0, double y0, double x1, double y1, double ease)
        {
            double t = (x - x0) / (x1 - x0);
            if (Math.Abs(ease) <= 100)
                t -= ease * 0.01 * t * (1 - t);
            else
            {
                double u = ease > 0 ? t : 1 - t;
                double quadratic = u * u;
                double extension = (Math.Abs(ease) - 100) / 50;
                double curved = quadratic + extension * (quadratic * u - quadratic);
                t = ease > 0 ? curved : 1 - curved;
            }
            return y0 + (y1 - y0) * t;
        }

        private static double Legacy(InnerArmCurve c, double distance)
        {
            double x = Math.Clamp(distance, 0, 1) * 100;
            if (x < c.StartX) return c.StartY * x / c.StartX / 100;
            if (x <= c.MidX) return Segment(x, c.StartX, c.StartY, c.MidX, c.MidY, c.CenterEase) / 100;
            if (x <= c.EndX) return Segment(x, c.MidX, c.MidY, c.EndX, c.EndY, c.EdgeEase) / 100;
            return c.EndY * (100 - x) / (100 - c.EndX) / 100;
        }

        [Theory]
        [InlineData("1;1;0;100;50;100;100;100;0;0;1")]
        [InlineData("1;1;7;145;27;30;87;115;-150;150;0")]
        [InlineData("1;1;0;0;0.1;200;100;0;150;-150;0")]
        [InlineData("1;1;80;0;80.1;100;80.2;150;100;-100;0")]
        [InlineData("1;1;0;200;50;0;100;200;39;-72;0")]
        [InlineData("1;1;7;60;50;60;98;60;-150;150;0")]
        [InlineData("1;1;0;0;50;0;100;0;150;-150;0")]
        public void PreparedSegmentsExactlyMatchLegacyAtEverySample(string storage)
        {
            Assert.True(InnerArmCurve.TryParse(storage, out var c), "Invalid fixture: " + storage);
            for (int i = -10; i <= 10010; i++) Compare(c, i / 10000.0);
            foreach (double x in new[] { c.StartX, c.MidX, c.EndX })
            {
                double d = x / 100;
                Compare(c, Math.BitDecrement(d));
                Compare(c, d);
                Compare(c, Math.BitIncrement(d));
            }
            Compare(c, double.NaN);
            Compare(c, double.NegativeInfinity);
            Compare(c, double.PositiveInfinity);
        }

        private static void Compare(InnerArmCurve c, double d)
        {
            double expected = Legacy(c, d), actual = c.Evaluate(d);
            Assert.True(double.IsNaN(expected) ? double.IsNaN(actual) :
                BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual),
                $"Arm curve {c.ToStorage()} changed at distance {d:R}. Expected {expected:R}, received {actual:R}.");
        }
    }
}
