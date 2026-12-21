using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;
using Xunit;

namespace PadForge.Tests
{
    public class VibeFlameGeometryTests
    {
        private static Geometry ShippedGlyph()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var app = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "App.xaml"));
            var glyph = app.Descendants().Single(element =>
                (string)element.Attribute(x + "Key") == "FlameOuterGeometry");
            return Geometry.Parse(glyph.Value);
        }

        [Fact]
        public void VFlameHasTwoArmsAnOpenCenterAndJoinedBase()
        {
            var glyph = ShippedGlyph();
            var bounds = glyph.Bounds;

            Assert.InRange(bounds.Left, 0, 4);
            Assert.InRange(bounds.Top, 0, 3);
            Assert.InRange(bounds.Right, 20, 24);
            Assert.InRange(bounds.Bottom, 22, 24);

            // The two flame arms must remain separate above the V's join.
            Assert.True(glyph.FillContains(new Point(5, 8)));
            Assert.True(glyph.FillContains(new Point(19, 7)));
            Assert.False(glyph.FillContains(new Point(12, 10)));
            Assert.True(glyph.FillContains(new Point(12, 20)));
        }

        [Fact]
        public void SharedGlyphKeepsExistingThemeAndStatusBindings()
        {
            string app = ExtrasPageTests.RepoText("PadForge.App", "App.xaml");
            string home = ExtrasPageTests.RepoText("PadForge.App", "Views", "HomePage.xaml");
            string icons = ExtrasPageTests.RepoText("PadForge.App", "Resources", "ControllerIcons.xaml");
            string nav = ExtrasPageTests.RepoText("PadForge.App", "MainWindow.xaml.cs");

            Assert.Contains("x:Key=\"FlameOuterGeometry\"", app);
            Assert.Contains("{StaticResource FlameOuterGeometry}", home);
            Assert.Contains("{DynamicResource FlameOuterGeometry}", icons);
            Assert.Contains("Resources[\"FlameOuterGeometry\"]", nav);

            // Keep the fill in theme resources, never baked into the shape:
            // custom looks and high contrast must still work.
            Assert.Contains("Value=\"{DynamicResource EmberBrush}\"", icons);
            Assert.Contains("Value=\"{DynamicResource WaitBrush}\"", icons);
            Assert.Contains("Stroke=\"{DynamicResource TextFillColorTertiaryBrush}\"", icons);
            Assert.DoesNotContain("M17.66 11.2", app);
        }
    }
}
