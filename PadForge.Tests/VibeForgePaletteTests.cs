using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Xml.Linq;
using System.Xml.Serialization;
using PadForge.Common.Themes;
using PadForge.Services;
using PadForge.ViewModels;
using PadForge.Views;
using Xunit;

namespace PadForge.Tests;

[Collection("WpfApplicationSingleton")]
public class VibeForgePaletteTests
{
    [Fact]
    public void AppearanceOffersAllThreeColorsAndAReset()
    {
        var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "SettingsPage.xaml"));
        var buttons = page.Descendants().Where(e => e.Name.LocalName == "Button").ToArray();
        Assert.Equal(new[] { "Primary", "Secondary", "Tertiary" }, buttons
            .Where(e => (string)e.Attribute("Click") == "AppColor_Click")
            .Select(e => (string)e.Attribute("Tag")));
        Assert.Contains(buttons, e => (string)e.Attribute("Click") == "ResetAppColors_Click");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TertiaryColorsDeadzoneFillWithoutChangingItsOpacity(bool dark)
    {
        var engine = new ThemeEngine(new AppColorPalette(null, null, Colors.Magenta).Seeds(dark));
        var fill = Color.FromArgb(0x2E, 0x25, 0x30, 0x49);
        Color mapped = engine.Map("DeadZoneFillBrush", fill);
        Assert.Equal(fill.A, mapped.A);
        Assert.True(mapped.R > mapped.G && mapped.B > mapped.G, $"Expected a magenta guide, got {mapped}");
    }

    [Fact]
    public void NamedThemeAttentionDoesNotOverrideDeadzoneGroundShading()
    {
        var fill = Color.FromArgb(0x2E, 0x25, 0x30, 0x49);
        var original = new ThemeEngine(new ThemeSeeds { Dark = true });
        var named = new ThemeEngine(new ThemeSeeds { Dark = true, Attention = Colors.Magenta });
        Assert.Equal(original.Map("DeadZoneFillBrush", fill), named.Map("DeadZoneFillBrush", fill));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RawTrailAndMarkerShareAReadableRawInputColor(bool dark)
    {
        var engine = new ThemeEngine(new AppColorPalette(null, dark ? Colors.Black : Colors.White, null).Seeds(dark));
        var stock = PadForge.Common.EmberTheme.StockRawInput(dark);
        var color = engine.Map("ColdInputColor", stock);
        Assert.True(ThemeColor.Contrast(color, engine.Card) >= ThemeEngine.MarkContrast);
        Assert.Equal(color, engine.Map("ColdInputBrush", stock));
        Assert.Equal(Color.FromArgb(0x80, color.R, color.G, color.B),
            engine.Map("ColdInput80Color", Color.FromArgb(0x80, stock.R, stock.G, stock.B)));
    }

    [Fact]
    public void PaletteRoundTripsInSettingsAndIgnoresInvalidOrMissingChannels()
    {
        var original = new AppColorPalette(Colors.Red, null, Colors.Black);
        var data = new AppSettingsData
        {
            AppPrimaryColor = AppColorPalette.SaveColor(original.Primary),
            AppSecondaryColor = AppColorPalette.SaveColor(original.Secondary),
            AppTertiaryColor = AppColorPalette.SaveColor(original.Tertiary),
        };
        var serializer = new XmlSerializer(typeof(AppSettingsData));
        using var buffer = new StringWriter();
        serializer.Serialize(buffer, data);
        using var reader = new StringReader(buffer.ToString());
        var restored = (AppSettingsData)serializer.Deserialize(reader);
        Assert.Equal(original, AppColorPalette.Parse(restored.AppPrimaryColor, restored.AppSecondaryColor, restored.AppTertiaryColor));
        Assert.True(AppColorPalette.Parse("#not-rgb", null, "#12345678").IsDefault);
    }

    [Fact]
    public void StockPaletteAppliesAndResetsAllThreeResourceFamilies()
    {
        PageRenderDumpPages.WithApp((app, _) =>
        {
            Color Brush(string key) => ((SolidColorBrush)app.FindResource(key)).Color;
            var highContrast = ThemeManager.HighContrastOn;
            ThemeManager.HighContrastOn = () => false;
            try
            {
                ThemeManager.Apply(2, null);
                string[] keys = { "EmberHotBrush", "ColdInputBrush", "DeadZoneFillBrush", "WaitBrush" };
                var stock = keys.Select(Brush).ToArray();
                var vm = new SettingsViewModel();
                vm.ThemeChanged += (_, index) => ThemeManager.Apply(index, vm.SelectedThemeId, vm.AppColors);
                vm.SetTheme(2, null, new AppColorPalette(Colors.Orange, Colors.Lime, Colors.Magenta));
                var custom = keys.Select(Brush).ToArray();
                for (int i = 0; i < keys.Length; i++) Assert.NotEqual(stock[i], custom[i]);

                vm.AppColors = new AppColorPalette(null, Colors.Lime, null);
                Assert.Equal(stock[0], Brush(keys[0]));
                Assert.Equal(stock[2], Brush(keys[2]));
                Assert.Equal(custom[1], Brush(keys[1]));

                vm.AppColors = default;
                Assert.Equal(stock, keys.Select(Brush));
            }
            finally
            {
                ThemeManager.HighContrastOn = highContrast;
                ThemeManager.Apply(2, null);
            }
        }, System.TimeSpan.FromMinutes(2), "Applying the app palette timed out.");
    }

    [Fact]
    public void PickerSynchronizesHexAndRgbAndDisablesApplyForInvalidHex()
    {
        PageRenderDumpPages.WithApp((_, _) =>
        {
            var dialog = new RgbColorDialog("Color", Colors.Red);
            try
            {
                Assert.Equal("#FF0000", dialog.HexBox.Text);
                dialog.HexBox.Text = "#NOPE00";
                Assert.False(dialog.ApplyButton.IsEnabled);
                dialog.HexBox.Text = "#123456";
                Assert.True(dialog.ApplyButton.IsEnabled);
                Assert.Equal(((byte)0x12, (byte)0x34, (byte)0x56), (dialog.Picker.Red, dialog.Picker.Green, dialog.Picker.Blue));
                dialog.Picker.Green = 0xAB;
                Assert.Equal("#12AB56", dialog.HexBox.Text);
            }
            finally { dialog.Close(); }
        }, System.TimeSpan.FromMinutes(2), "Testing the shared color picker timed out.");
    }
}
