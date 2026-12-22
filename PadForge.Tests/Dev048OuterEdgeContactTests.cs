using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Xml.Linq;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public sealed class Dev048OuterEdgeContactTests(ITestOutputHelper output)
    {
        private static string N(double n) => n.ToString("R", CultureInfo.InvariantCulture);
        private static int End(int sign) => sign < 0 ? short.MinValue : short.MaxValue;
        private static (int X, int Y) L(Gamepad p) => (p.ThumbLX, p.ThumbLY);
        private static (int X, int Y) R(Gamepad p) => (p.ThumbRX, p.ThumbRY);
        private static Gamepad Frame(int x, int y) => new()
        {
            ThumbLX = (short)x, ThumbLY = (short)y, ThumbRX = (short)x, ThumbRY = (short)y
        };
        private static Gamepad Tune(PadSetting setting, Gamepad frame)
        {
            InputManager.ApplyPadSettingTuningForTest(ref frame, setting);
            return frame;
        }
        private static void Equal((int X, int Y) expected, (int X, int Y) actual, string context)
            => Assert.True(expected == actual, $"{context}: expected {expected}, got {actual} (signed 16-bit axes).");

        [Fact]
        public void NormalizedBoundaryContactIsExactForAllDirectionsAndWidths()
        {
            int checkedPoints = 0;
            // Construct directions and radii independently: the reference uses
            // a known radius and angular ratio, not the implementation's squared radius.
            foreach (double width in new[] { 0d, 5, 22.7, 38, 50, 100 })
            foreach (double radius in new[] { .05, .40, .65, .80, .95, .99999, 1d, 1.001 })
            foreach (double ratio in new[] { .01, .1, .2, .37, .5, .99, 1d, width / 100, Math.Min(1, width / 100 + .001) })
            foreach (int sign in new[] { -1, 1 })
            foreach (int minorSign in new[] { -1, 1 })
            foreach (bool horizontal in new[] { false, true })
            {
                double major = radius / Math.Sqrt(1 + ratio * ratio), minor = major * ratio;
                if (major > 1 || minor > 1) continue; // outside signed-axis domain
                double x = horizontal ? sign * major : minorSign * minor;
                double y = horizontal ? minorSign * minor : sign * major;
                var original = (x, y);
                bool expectLock = radius >= 1 && ratio > 0 && ratio < 1 && width > 0 && ratio <= width / 100;
                var expected = expectLock ? (horizontal ? (sign * 1d, 0d) : (0d, sign * 1d)) : original;
                StickEdgeTuning.ApplyOuterEdgesNormalized(ref x, ref y, horizontal ? width : 0, horizontal ? 0 : width);
                Assert.True(expected == (x, y), FormattableString.Invariant(
                    $"Wrong {(horizontal ? "horizontal" : "vertical")} outer edge at radius {radius:R}, minor/major {ratio:R}, width {width:R}%; input {original}, expected {expected}, got ({x:R}, {y:R})."));
                checkedPoints++;
            }
            output.WriteLine($"PASS: {checkedPoints} normalized points; no premature correction, exact cardinal at contact, no effect outside sectors.");
        }

        [Fact]
        public void QuantizedContactToleratesOnlyAReportCountAndPreservesPartialCardinals()
        {
            int checkedPoints = 0;
            foreach (int sign in new[] { -1, 1 })
            foreach (int minorSign in new[] { -1, 1 })
            foreach (double ratio in new[] { .05, .19, .30, .37 })
            foreach (bool horizontal in new[] { true, false })
            {
                // Truncated coordinates of the unit-circle point. Exact full
                // travel must survive the 16-bit precision of preceding stages.
                double major = 1 / Math.Sqrt(1 + ratio * ratio), minor = major * ratio;
                foreach (double radius in new[] { .65, .90, .999, 1d })
                {
                    short a = (short)(sign * major * radius * 32768);
                    short b = (short)(minorSign * minor * radius * 32768);
                    short x = horizontal ? a : b, y = horizontal ? b : a;
                    var original = ((int)x, (int)y);
                    var expected = radius == 1d ? (horizontal ? (End(sign), 0) : (0, End(sign))) : original;
                    StickEdgeTuning.ApplyOuterEdges(ref x, ref y, 38, 38);
                    Equal(expected, (x, y), $"Quantized radius {N(radius)}, ratio {N(ratio)}, input {original}");
                    checkedPoints++;
                }
            }
            foreach (short coordinate in new short[] { short.MinValue, -32767, -16384, -1, 0, 1, 16384, 32766, short.MaxValue })
            {
                short x = coordinate, y = 0;
                StickEdgeTuning.ApplyOuterEdges(ref x, ref y, 100, 100);
                Equal((coordinate, 0), (x, y), "Existing horizontal cardinal must remain untouched");
                x = 0; y = coordinate;
                StickEdgeTuning.ApplyOuterEdges(ref x, ref y, 100, 100);
                Equal((0, coordinate), (x, y), "Existing vertical cardinal must remain untouched");
            }
            output.WriteLine($"PASS: {checkedPoints} quantized circle / interior checks and unchanged partial cardinals.");
        }

        [Fact]
        public void DisabledOppositeAxisAndExactDiagonalsAreUnmodified()
        {
            foreach (var original in new (short X, short Y)[] { (short.MaxValue, 12000), (short.MinValue, -12000),
                (10000, short.MaxValue), (-10000, short.MinValue), (20000, 20000), (-30000, 30000),
                (short.MaxValue, short.MinValue), (short.MinValue, short.MinValue), (0, 0) })
            {
                short x = original.X, y = original.Y;
                StickEdgeTuning.ApplyOuterEdges(ref x, ref y, 0, 0);
                Equal((original.X, original.Y), (x, y), "Disabled widths");
                x = original.X; y = original.Y;
                double wx = Math.Abs((int)x) > Math.Abs((int)y) ? 0 : 100;
                double wy = Math.Abs((int)x) > Math.Abs((int)y) ? 100 : 0;
                // For signed opposite full endpoints the normalized magnitudes
                // are equal although their raw integer magnitudes differ by one.
                StickEdgeTuning.ApplyOuterEdges(ref x, ref y, wx, wy);
                Equal((original.X, original.Y), (x, y), "Only non-dominant width enabled / exact diagonal");
            }
            double dx = .99, dy = .2;
            StickEdgeTuning.ApplyOuterEdgesNormalized(ref dx, ref dy, double.NaN, 0);
            Assert.Equal((.99, .2), (dx, dy));
        }

        [Fact]
        public void CachedEngineWithAllOutputShapesAndDiagonalStabilityKeepsExactCardinalContact()
        {
            int checks = 0;
            foreach (StickOutputShape shape in Enum.GetValues<StickOutputShape>())
            foreach (int sign in new[] { -1, 1 })
            foreach (bool horizontal in new[] { true, false })
            foreach (int minorSign in new[] { -1, 1 })
            {
                var p = new PadSetting
                {
                    LeftThumbOutputShape = ((int)shape).ToString(CultureInfo.InvariantCulture),
                    RightThumbOutputShape = ((int)shape).ToString(CultureInfo.InvariantCulture),
                    LeftThumbDiagonalStability = new DiagonalStabilityOptions(true, 100, 20, 0).ToStorage(),
                    RightThumbDiagonalStability = new DiagonalStabilityOptions(true, 100, 20, 0).ToStorage()
                };
                p.LeftThumbPermanentEdgesEnabled = p.RightThumbPermanentEdgesEnabled = "1";
                p.LeftThumbOuterWidthX = p.RightThumbOuterWidthX =
                    p.LeftThumbOuterWidthY = p.RightThumbOuterWidthY = "38";
                // Ratio ~.32, outside the old fully-locked inner half of width.
                int endpoint = End(sign), minor = minorSign * 10400;
                var frame = horizontal ? Frame(endpoint, minor) : Frame(minor, endpoint);
                var expected = horizontal ? (endpoint, 0) : (0, endpoint);
                var locked = Tune(p, frame);
                Equal(expected, L(locked), $"{shape} outer contact left, input {L(frame)}");
                Equal(expected, R(locked), $"{shape} outer contact right, input {R(frame)}");
                // Max output is a later stage: honor its cap without allowing
                // a perpendicular axis to reappear or undoing the lock.
                p.LeftThumbMaxOutput = p.RightThumbMaxOutput = "80";
                int capped = (int)Math.Round(endpoint * .8, MidpointRounding.ToEven);
                var expectedCap = horizontal ? (capped, 0) : (0, capped);
                var limited = Tune(p, frame);
                Equal(expectedCap, L(limited), $"{shape} 80% cap left, input {L(frame)}");
                Equal(expectedCap, R(limited), $"{shape} 80% cap right, input {R(frame)}");
                p.LeftThumbMaxOutput = p.RightThumbMaxOutput = "100";

                // Inside the full-travel circle and outside configured sector
                // respectively. Compare with same settings, ONLY edges disabled.
                var inside = horizontal ? Frame(sign * 30000, minorSign * 6000) : Frame(minorSign * 6000, sign * 30000);
                var outside = horizontal ? Frame(endpoint, minorSign * 20000) : Frame(minorSign * 20000, endpoint);
                var insideOn = Tune(p, inside); var outsideOn = Tune(p, outside);
                p.LeftThumbPermanentEdgesEnabled = p.RightThumbPermanentEdgesEnabled = "0";
                var insideOff = Tune(p, inside); var outsideOff = Tune(p, outside);
                Equal(L(insideOff), L(insideOn), $"{shape} premature correction left");
                Equal(R(insideOff), R(insideOn), $"{shape} premature correction right");
                Equal(L(outsideOff), L(outsideOn), $"{shape} incorrect correction outside sector left");
                Equal(R(outsideOff), R(outsideOn), $"{shape} incorrect correction outside sector right");
                checks += 8;
            }
            output.WriteLine($"PASS: {checks} cached runtime comparisons across output shapes, both sticks and signs.");
        }

        [Fact]
        public void TemporaryOverrideCorrectsOnlyContactAndReleasesWithoutLatching()
        {
            var p = new PadSetting
            {
                LeftThumbPermanentEdgesEnabled = "0", RightThumbPermanentEdgesEnabled = "0",
                LeftThumbTemporaryEdgesEnabled = "1", RightThumbTemporaryEdgesEnabled = "1",
                LeftThumbTemporaryEdgeButton = "0", RightThumbTemporaryEdgeButton = "0",
                LeftThumbTemporaryWidthX = "38", LeftThumbTemporaryWidthY = "38",
                RightThumbTemporaryWidthX = "38", RightThumbTemporaryWidthY = "38",
                LeftThumbTemporaryDurationMs = "150", RightThumbTemporaryDurationMs = "150"
            };
            var session = new InputManager.StickTuningTestSession(p);
            var edge = Frame(short.MinValue, 10400);
            var inner = Frame(-30000, 6000);
            (int Time, bool Pressed, Gamepad Input, int Mask, (int X, int Y) Output)[] sequence =
            {
                (0, false, edge, 0, L(edge)),
                (10, true, inner, 3, L(inner)),
                (11, true, edge, 3, (short.MinValue, 0)),
                (12, true, inner, 3, L(inner)), // immediately release geometry while button remains active
                (159, false, edge, 3, (short.MinValue, 0)),
                (160, false, edge, 0, L(edge))
            };
            foreach (var step in sequence)
            {
                var gp = step.Input;
                gp.Buttons = step.Pressed ? Gamepad.A : (ushort)0;
                session.Apply(ref gp, step.Time, 1000);
                Equal(step.Output, L(gp), $"Temporary left at {step.Time}ms");
                Equal(step.Output, R(gp), $"Temporary right at {step.Time}ms");
                Assert.Equal(step.Mask, session.TemporaryEdgeMask);
                Assert.Equal(step.Pressed ? Gamepad.A : (ushort)0, gp.Buttons);
            }
            output.WriteLine("PASS: temporary width replacement, contact, immediate release, and expiry are independent.");
        }

        [Fact]
        public void MonitorShowsFullAngularWedgesWithSharedInwardFadeAndIndependentWidths()
        {
            var item = new StickConfigItem(0, "Left")
            {
                SupportsOutputShape = true, OuterWidthX = 38,
                TemporaryEdgesEnabled = true, TemporaryWidthY = 38
            };
            var permanent = item.OuterEdgeRegionGeometry;
            var temporary = item.TemporaryEdgeRegionGeometry;
            Assert.True(permanent.IsFrozen && temporary.IsFrozen);
            // The visual wedge continues toward the center (formerly cut out at 65%).
            Assert.True(permanent.FillContains(new Point(120, 101)));
            Assert.True(permanent.FillContains(new Point(80, 99)));
            Assert.False(permanent.FillContains(new Point(101, 80)));
            Assert.True(temporary.FillContains(new Point(101, 80)));
            Assert.True(temporary.FillContains(new Point(99, 120)));
            Assert.False(temporary.FillContains(new Point(120, 101)));
            item.PermanentEdgesEnabled = false;
            Assert.True(item.OuterEdgeRegionGeometry.IsEmpty());
            Assert.False(item.TemporaryEdgeRegionGeometry.IsEmpty());

            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            var plot = Assert.Single(page.Descendants(), e => (string)e.Attribute("AutomationProperties.AutomationId") == "StickMonitorPlot");
            var fade = Assert.Single(plot.Descendants(), e => (string)e.Attribute(xaml + "Key") == "OuterEdgeGuideFade");
            Assert.Equal("RadialGradientBrush", fade.Name.LocalName);
            Assert.Equal("Absolute", (string)fade.Attribute("MappingMode"));
            Assert.Equal("100,100", (string)fade.Attribute("Center"));
            Assert.Equal("100", (string)fade.Attribute("RadiusX"));
            Assert.Equal("100", (string)fade.Attribute("RadiusY"));
            var stops = fade.Elements().Where(e => e.Name.LocalName == "GradientStop").ToArray();
            Assert.Equal("#00000000", (string)stops.First().Attribute("Color"));
            Assert.Equal("#FF000000", (string)stops.Last().Attribute("Color"));
            foreach (string binding in new[] { "OuterEdgeRegionGeometry", "TemporaryEdgeRegionGeometry" })
            {
                var path = Assert.Single(plot.Descendants(), e => (string)e.Attribute("Data") == "{Binding " + binding + "}");
                Assert.Equal("{StaticResource OuterEdgeGuideFade}", (string)path.Attribute("OpacityMask"));
                Assert.Equal("200", (string)path.Attribute("Width"));
                Assert.Equal("200", (string)path.Attribute("Height"));
            }
            output.WriteLine("PASS: both mode overlays use the centered radial fade; independent wedges extend inward as guides only.");
        }
    }
}
