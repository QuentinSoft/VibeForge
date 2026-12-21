using System;
using PadForge.Engine;
using PadForge.Engine.Data;
using Xunit;

namespace PadForge.Tests
{
    public class StickOutputTransformTests
    {
        private const double Diagonal = 0.7071067811865475244;

        [Fact]
        public void DefaultPreservesSignedShortValuesExactly()
        {
            short x = short.MinValue, y = 12345;
            StickOutputTransform.Apply(ref x, ref y, StickOutputShape.Default);
            Assert.Equal(short.MinValue, x);
            Assert.Equal((short)12345, y);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 0)]
        [InlineData(0, 1)]
        [InlineData(-1, 0)]
        [InlineData(0, -1)]
        public void HybridPreservesCenterAndCardinalAxes(double x, double y)
        {
            double ox = x, oy = y;
            StickOutputTransform.ApplyNormalized(ref x, ref y, StickOutputShape.VerticalHybrid);
            Near(ox, x);
            Near(oy, y);
        }

        [Fact]
        public void CircleClampsOverrangeMagnitude()
        {
            double x = 1, y = 1;
            StickOutputTransform.ApplyNormalized(ref x, ref y, StickOutputShape.Circle);
            Near(Diagonal, x);
            Near(Diagonal, y);
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(-1, 1)]
        [InlineData(1, -1)]
        [InlineData(-1, -1)]
        public void SquareAndHybridReachAllFourCorners(int signX, int signY)
        {
            foreach (var shape in new[] { StickOutputShape.Square, StickOutputShape.VerticalHybrid })
            {
                double x = signX * Diagonal, y = signY * Diagonal;
                StickOutputTransform.ApplyNormalized(ref x, ref y, shape);
                Near(signX, x);
                Near(signY, y);
            }
        }

        [Theory]
        [InlineData(0.25, 1.0)]
        [InlineData(-0.25, 1.0)]
        [InlineData(0.25, -1.0)]
        [InlineData(-0.25, -1.0)]
        public void HybridHasFlatTopAndBottom(double expectedX, double expectedY)
        {
            double r = Math.Sqrt(expectedX * expectedX + expectedY * expectedY);
            double x = expectedX / r, y = expectedY / r;
            StickOutputTransform.ApplyNormalized(ref x, ref y, StickOutputShape.VerticalHybrid);
            Near(expectedX, x);
            Near(expectedY, y);
        }

        [Fact]
        public void HybridKeepsHorizontalSectorCircular()
        {
            double angle = 20 * Math.PI / 180;
            double x = Math.Cos(angle), y = Math.Sin(angle);
            double ox = x, oy = y;
            StickOutputTransform.ApplyNormalized(ref x, ref y, StickOutputShape.VerticalHybrid);
            Near(ox, x);
            Near(oy, y);
        }

        [Fact]
        public void HybridKeepsMicroAdjustmentsUnchanged()
        {
            double x = 0.3, y = 0.4;
            StickOutputTransform.ApplyNormalized(ref x, ref y, StickOutputShape.VerticalHybrid);
            Near(0.3, x);
            Near(0.4, y);
        }

        [Fact]
        public void ZeroHybridStrengthBehavesLikeCircle()
        {
            double x = Diagonal, y = Diagonal;
            StickOutputTransform.ApplyNormalized(ref x, ref y, StickOutputShape.VerticalHybrid, 0);
            Near(Diagonal, x);
            Near(Diagonal, y);
        }

        [Fact]
        public void HybridIsSymmetricDirectionalBoundedAndContinuous()
        {
            for (int degree = 0; degree < 360; degree++)
            {
                double a = degree * Math.PI / 180;
                double ux = Math.Cos(a), uy = Math.Sin(a);
                double previousRadius = 0.0;

                for (int step = 0; step <= 100; step++)
                {
                    double travel = step / 100.0;
                    double x = ux * travel, y = uy * travel;
                    double mx = -x, my = y, nx = x, ny = -y;
                    StickOutputTransform.ApplyNormalized(ref x, ref y, StickOutputShape.VerticalHybrid);
                    StickOutputTransform.ApplyNormalized(ref mx, ref my, StickOutputShape.VerticalHybrid);
                    StickOutputTransform.ApplyNormalized(ref nx, ref ny, StickOutputShape.VerticalHybrid);

                    Assert.InRange(x, -1.0, 1.0);
                    Assert.InRange(y, -1.0, 1.0);
                    Near(-x, mx);
                    Near(y, my);
                    Near(x, nx);
                    Near(-y, ny);
                    Near(0.0, x * uy - y * ux);

                    double radius = Math.Sqrt(x * x + y * y);
                    Assert.True(radius + 1e-10 >= previousRadius);
                    if (step > 0) Assert.InRange(radius - previousRadius, -1e-10, 0.06);
                    previousRadius = radius;
                }
            }
        }

        [Fact]
        public void SignedShortHybridReachesFullPositiveAndNegativeCorner()
        {
            short x = 23171, y = -23171;
            StickOutputTransform.Apply(ref x, ref y, StickOutputShape.VerticalHybrid);
            Assert.Equal(short.MaxValue, x);
            Assert.Equal(short.MinValue, y);
        }

        private static void Near(double expected, double actual) =>
            Assert.InRange(Math.Abs(expected - actual), 0.0, 1e-9);
    }
}
