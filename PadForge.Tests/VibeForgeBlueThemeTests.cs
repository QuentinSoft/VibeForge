using System;
using System.Linq;
using System.Windows.Media;
using System.Xml.Linq;
using PadForge.Common;
using PadForge.Common.Themes;
using Xunit;

namespace PadForge.Tests
{
    public class VibeForgeBlueThemeTests
    {
        private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        [Fact]
        public void DesktopDefaultsThemeSeedAndWebSheetAgree()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var app = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "App.xaml"));
            Color Brush(string key) => Hex((string)app.Descendants()
                .Single(e => (string)e.Attribute(x + "Key") == key).Attribute("Color"));

            Assert.Equal(Hex("#589CFF"), EmberTheme.Accent);
            Assert.Equal(EmberTheme.Accent, ThemeEngine.StockAccent);
            Assert.Equal(EmberTheme.Accent, Brush("EmberBrush"));
            Assert.Equal(EmberTheme.StockRawInput(true), Brush("ColdInputBrush"));
            Color wait = Hex(app.Descendants()
                .Single(e => (string)e.Attribute(x + "Key") == "Wait00Color").Value);
            Assert.Equal(Hex("#F2B84B"), Color.FromRgb(wait.R, wait.G, wait.B));
            Assert.Equal(Hex("#FFB08A"), Brush("DangerInkBrush"));

            string css = ExtrasPageTests.RepoText("PadForge.App", "WebAssets", "css", "padforge.css");
            Assert.Contains("--ember: #589cff;", css);
            Assert.Contains("--ember-dot: rgba(88, 156, 255, 0.60);", css);
            Assert.Contains("--cold-input: #43d6c6;", css);
            Assert.Contains("--wait: #f2b84b;", css);
        }

        [Fact]
        public void RawSignalKeepsItsOwnHueAndIsReadableOnBothGrounds()
        {
            Color rawDark = EmberTheme.StockRawInput(true);
            Color rawLight = EmberTheme.StockRawInput(false);
            Assert.NotEqual(rawDark, EmberTheme.Accent);
            Assert.True(rawDark.G > rawDark.B);
            Assert.True(rawLight.G > rawLight.B);
            Assert.True(ThemeContrastTests.Contrast(rawDark, Hex("#121925")) >= 4.5);
            Assert.True(ThemeContrastTests.Contrast(rawLight, Colors.White) >= 4.5);
        }

        [Fact]
        public void CustomAccentsDoNotRecolorDangerIntoTheAccentFamily()
        {
            var engine = new ThemeEngine(new ThemeSeeds { Dark = true, Accent = Hex("#00CC99") });
            Color danger = Hex("#33FFB08A");
            Assert.Equal(danger, engine.Map("Danger33Brush", danger));
            Assert.NotEqual(EmberTheme.Accent, engine.Map("EmberBrush", EmberTheme.Accent));
        }
    }
}
