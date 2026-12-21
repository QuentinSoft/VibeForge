using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Xunit;

namespace PadForge.Tests
{
    public class Dev028BrandingAssetsTests
    {
        private static byte[] Asset(string name)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PadForge.sln")))
                dir = dir.Parent;
            Assert.NotNull(dir);
            return File.ReadAllBytes(Path.Combine(dir!.FullName, "PadForge.App", "Resources", name));
        }

        // Check the actual rasterized V silhouette, not only file names or
        // geometry resources. Every scale must retain the open center, two
        // blue flame arms and joined base against a transparent background.
        private static void AssertBlueFlame(byte[] png, int size)
        {
            using var stream = new MemoryStream(png);
            var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
            var frame = Assert.Single(decoder.Frames);
            Assert.Equal(size, frame.PixelWidth);
            Assert.Equal(size, frame.PixelHeight);
            var rgba = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            var pixels = new byte[size * size * 4];
            rgba.CopyPixels(pixels, size * 4, 0);
            (byte B, byte G, byte R, byte A) Pixel(double x, double y)
            {
                int px = (int)Math.Round(x / 24 * (size - 1));
                int py = (int)Math.Round(y / 24 * (size - 1));
                int i = (py * size + px) * 4;
                return (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
            }
            Assert.Equal(0, Pixel(0, 0).A);
            Assert.Equal(0, Pixel(12, 10).A);
            foreach (var color in new[] { Pixel(5, 8), Pixel(19, 7), Pixel(12, 20) })
            {
                Assert.True(color.A >= 220, "The V flame is missing at this scale.");
                Assert.True(color.B > color.G && color.G > color.R,
                    "The brand mark must use the blue palette.");
            }
        }

        [Fact]
        public void TitleBarAndAboutMarkUseTheBlueVFlame()
            => AssertBlueFlame(Asset("VibeForge-icon.png"), 256);

        [Fact]
        public void ExecutableIconContainsValidBlueFlameFramesForWindowsScaling()
        {
            byte[] ico = Asset("VibeForge.ico");
            using var stream = new MemoryStream(ico);
            using var reader = new BinaryReader(stream);
            Assert.Equal(0, reader.ReadUInt16()); // reserved
            Assert.Equal(1, reader.ReadUInt16()); // ICO, not cursor
            int count = reader.ReadUInt16();
            int[] expected = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
            Assert.Equal(expected.Length, count);
            var frames = new Dictionary<int, byte[]>();
            for (int i = 0; i < count; i++)
            {
                int w = reader.ReadByte(); if (w == 0) w = 256;
                int h = reader.ReadByte(); if (h == 0) h = 256;
                Assert.Equal(w, h);
                Assert.Equal(0, reader.ReadByte()); // color count
                Assert.Equal(0, reader.ReadByte()); // reserved
                Assert.Equal(1, reader.ReadUInt16()); // planes
                Assert.Equal(32, reader.ReadUInt16()); // bit depth
                int length = reader.ReadInt32();
                int offset = reader.ReadInt32();
                Assert.True(length > 0 && offset >= 6 + 16 * count
                    && (long)offset + length <= ico.Length);
                var png = ico.AsSpan(offset, length).ToArray();
                Assert.True(frames.TryAdd(w, png), "Duplicate icon frame.");
                AssertBlueFlame(png, w);
            }
            Assert.Equal(expected, frames.Keys.OrderBy(x => x).ToArray());
            Assert.Equal(Asset("VibeForge-icon.png"), frames[256]);
        }

        [Fact]
        public void AllDesktopBrandingSurfacesReferenceTheNewAssets()
        {
            var project = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "PadForge.App.csproj"));
            Assert.Contains(project.Descendants(), e => e.Name.LocalName == "ApplicationIcon"
                && e.Value == @"Resources\VibeForge.ico");
            string[] resourceIncludes = project.Descendants()
                .Where(e => e.Name.LocalName == "Resource")
                .Select(e => (string)e.Attribute("Include")).ToArray();
            Assert.Contains(@"Resources\VibeForge.ico", resourceIncludes);
            Assert.Contains(@"Resources\VibeForge-icon.png", resourceIncludes);
            Assert.DoesNotContain(@"Resources\PadForge.ico", resourceIncludes);
            Assert.DoesNotContain(@"Resources\PadForge-icon.png", resourceIncludes);
            Assert.DoesNotContain(@"Resources\PadForge-logo.png", resourceIncludes);

            string window = ExtrasPageTests.RepoText("PadForge.App", "MainWindow.xaml");
            string tray = ExtrasPageTests.RepoText("PadForge.App", "MainWindow.xaml.cs");
            string about = ExtrasPageTests.RepoText("PadForge.App", "Views", "AboutPage.xaml");
            Assert.Contains("Icon=\"/Resources/VibeForge.ico\"", window);
            Assert.Contains("Source=\"/Resources/VibeForge-icon.png\"", window);
            Assert.Contains("new Uri(\"Resources/VibeForge.ico\", UriKind.Relative)", tray);
            Assert.Contains("trayIcon?.Dispose();", tray);
            Assert.Contains("Source=\"/Resources/VibeForge-icon.png\"", about);
        }
    }
}
