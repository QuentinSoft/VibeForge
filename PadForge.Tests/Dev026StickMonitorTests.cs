using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Xml.Linq;
using PadForge.Common;
using PadForge.Engine.Data;
using PadForge.ViewModels;
using Xunit;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public class Dev026StickMonitorTests
    {
        [Fact]
        public void NormalizedReadoutHasTrueSignedEndpointsAndStablePrecision()
        {
            double Read(short value) => double.Parse(StickConfigItem.FormatMonitorAxis(value), CultureInfo.CurrentCulture);
            Assert.Equal(-1, Read(short.MinValue));
            Assert.Equal(0, Read(0));
            Assert.Equal(1, Read(short.MaxValue));
            Assert.Equal(-0.5, Read(-16384));
            Assert.Equal(Math.Round(16384 / 32767.0, 5), Read(16384));
            string text = StickConfigItem.FormatMonitorAxis(13);
            Assert.EndsWith(CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator +
                "00040", text);
        }

        [Fact]
        public void SquareAndRadialCenterGuidesHaveDistinctGeometry()
        {
            var square = StickMonitorRegions.Create(DeadZoneShape.Square, 20, 10);
            var radial = StickMonitorRegions.Create(DeadZoneShape.ScaledRadial, 20, 10);
            var sample = new Point(117, 108);
            Assert.True(square.CenterGate.FillContains(sample));
            Assert.False(radial.CenterGate.FillContains(sample));
            Assert.True(radial.CenterGate.FillContains(new Point(100, 100)));
            Assert.True(square.DirectionalGate.IsEmpty());
            Assert.True(radial.DirectionalGate.IsEmpty());
        }

        [Fact]
        public void AxialArmsAndDeadCenterAreNotDoublePainted()
        {
            var regions = StickMonitorRegions.Create(DeadZoneShape.Axial, 20, 10);
            var center = new Point(110, 105);
            Assert.True(regions.CenterGate.FillContains(center));
            Assert.False(regions.DirectionalGate.FillContains(center));
            Assert.True(regions.DirectionalGate.FillContains(new Point(110, 20)));
            Assert.True(regions.DirectionalGate.FillContains(new Point(180, 105)));
            Assert.False(regions.DirectionalGate.FillContains(new Point(180, 160)));
        }

        [Fact]
        public void DiagonalArmsAreClippedToThePlotAndCenterIsSeparate()
        {
            var regions = StickMonitorRegions.Create(DeadZoneShape.DiagonalCross, 10, 20);
            Assert.True(regions.CenterGate.FillContains(new Point(100, 100)));
            Assert.False(regions.DirectionalGate.FillContains(new Point(100, 100)));
            Assert.True(regions.DirectionalGate.FillContains(new Point(160, 40)));
            Assert.True(regions.DirectionalGate.FillContains(new Point(160, 160)));
            Assert.False(regions.DirectionalGate.FillContains(new Point(160, 100)));
            Assert.False(regions.DirectionalGate.FillContains(new Point(205, 205)));
        }

        [Fact]
        public void HybridCombinesRadialCenterAndTaperedArms()
        {
            var hybrid = StickMonitorRegions.Create(DeadZoneShape.Hybrid, 20, 10);
            var sloped = StickMonitorRegions.Create(DeadZoneShape.SlopedScaledAxial, 20, 10);
            Assert.True(hybrid.CenterGate.FillContains(new Point(100, 100)));
            Assert.True(sloped.CenterGate.IsEmpty());
            Assert.True(hybrid.DirectionalGate.FillContains(new Point(105, 25)));
            Assert.True(sloped.DirectionalGate.FillContains(new Point(105, 25)));
            Assert.False(hybrid.DirectionalGate.FillContains(new Point(130, 25)));
        }

        [Theory]
        [InlineData(DeadZoneShape.Axial)]
        [InlineData(DeadZoneShape.Radial)]
        [InlineData(DeadZoneShape.ScaledRadial)]
        [InlineData(DeadZoneShape.Square)]
        [InlineData(DeadZoneShape.DiagonalCross)]
        [InlineData(DeadZoneShape.Hybrid)]
        [InlineData(DeadZoneShape.SlopedAxial)]
        [InlineData(DeadZoneShape.SlopedScaledAxial)]
        public void NeutralGuidesAreEmptyAndFrozen(DeadZoneShape shape)
        {
            var r = StickMonitorRegions.Create(shape, 0, 0);
            Assert.True(r.CenterGate.IsEmpty());
            Assert.True(r.DirectionalGate.IsEmpty());
            Assert.True(r.CenterGate.IsFrozen);
            Assert.True(r.DirectionalGate.IsFrozen);
        }

        [Fact]
        public void GuideCacheIsReusedDuringLiveSamplesAndInvalidatedBySettings()
        {
            var item = new StickConfigItem(0, "Left")
            {
                SupportsOutputShape = true, DeadZoneShape = DeadZoneShape.Axial,
                DeadZoneX = 12.5, DeadZoneY = 15
            };
            var center = item.MonitorCenterGate;
            var arms = item.MonitorDirectionalGate;
            Assert.True(center.IsFrozen);
            Assert.True(arms.IsFrozen);
            for (int i = 0; i < 500; ++i)
            {
                item.RawPosX = i / 500.0;
                item.LiveX = item.RawPosX;
                Assert.Same(center, item.MonitorCenterGate);
                Assert.Same(arms, item.MonitorDirectionalGate);
            }
            item.DeadZoneX = 25;
            Assert.NotSame(center, item.MonitorCenterGate);
            Assert.NotSame(arms, item.MonitorDirectionalGate);
            var updated = item.MonitorCenterGate;
            item.DeadZoneShape = DeadZoneShape.Radial;
            Assert.NotSame(updated, item.MonitorCenterGate);
        }

        [Fact]
        public void MonitorHasSeparateStaticGuidesAndExactUnclampedMarkerCenters()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            var live = Assert.Single(page.Descendants(), e => (string)e.Attribute(x + "Name") == "StickLivePane");
            var plot = Assert.Single(live.Descendants(), e => (string)e.Attribute("AutomationProperties.AutomationId") == "StickMonitorPlot");
            Assert.Contains(plot.Descendants(), e => (string)e.Attribute("Data") == "{Binding MonitorCenterGate}");
            Assert.Contains(plot.Descendants(), e => (string)e.Attribute("Data") == "{Binding MonitorDirectionalGate}");
            Assert.Contains(plot.Descendants(), e => (string)e.Attribute("Data") == "{Binding OuterEdgeRegionGeometry}");
            Assert.Contains(plot.Descendants(), e => (string)e.Attribute("Data") == "{Binding TemporaryEdgeRegionGeometry}");
            Assert.Contains(plot.Descendants(), e => (string)e.Attribute("Points") == "{Binding OutputBoundaryPoints}");
            Assert.Contains(plot.Descendants(), e => (string)e.Attribute("Points") == "{Binding BoundaryPolygonPoints}");
            foreach (var name in new[] { "StickMonitorRawMarker", "StickMonitorOutputMarker" })
            {
                var marker = Assert.Single(plot.Descendants(), e => (string)e.Attribute("AutomationProperties.AutomationId") == name);
                double half = double.Parse((string)marker.Attribute("Width"), System.Globalization.CultureInfo.InvariantCulture) / 2;
                Assert.Equal(-half, double.Parse((string)marker.Attribute("Canvas.Left"), System.Globalization.CultureInfo.InvariantCulture));
                Assert.Equal(-half, double.Parse((string)marker.Attribute("Canvas.Top"), System.Globalization.CultureInfo.InvariantCulture));
                var transform = Assert.Single(marker.Descendants(), e => e.Name.LocalName == "TranslateTransform");
                Assert.Contains("200,0", (string)transform.Attribute("X"));
                Assert.Contains("200,0", (string)transform.Attribute("Y"));
            }
            var trail = Assert.Single(live.Descendants(), e => (string)e.Attribute(x + "Name") == "StickMonitorTrailToggle");
            Assert.Equal("False", (string)trail.Attribute("IsChecked"));
            Assert.Contains(plot.Descendants(), e => (string)e.Attribute(XName.Get("StickTrailBehavior.IsEnabled", "clr-namespace:PadForge.Common")) == "{Binding IsChecked, ElementName=StickMonitorTrailToggle}");
            foreach (string value in new[] { "MonitorInputX", "MonitorInputY", "MonitorOutputX", "MonitorOutputY" })
            {
                var readout = Assert.Single(live.Descendants(), e => (string)e.Attribute("Text") == "{Binding " + value + "}");
                Assert.DoesNotContain(readout.Ancestors(), e => e.Name.LocalName == "Viewbox");
            }
        }
    }
}
