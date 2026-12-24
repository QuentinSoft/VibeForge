using System;
using System.Globalization;
using System.Linq;
using PadForge.Common;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.Resources.Strings;
using PadForge.Services;
using Xunit;

namespace PadForge.Tests
{
    public sealed class Dev040OptimizationTests
    {
        [Fact]
        public void InactiveStickRemainsExactWhileOtherStickHasCleanup()
        {
            var ps = new PadSetting { RightThumbSmoothingMs = "20" };
            var session = new InputManager.StickTuningTestSession(ps);
            var initial = new Gamepad();
            session.Apply(ref initial, 0, 1000);

            short[] values = { short.MinValue, -32765, -1, 0, 1, 12345, short.MaxValue };
            for (int i = 0; i < values.Length; i++)
            {
                var sample = new Gamepad
                {
                    ThumbLX = values[i], ThumbLY = values[values.Length - 1 - i],
                    ThumbRX = 16000, Buttons = Gamepad.A
                };
                var original = sample;
                session.Apply(ref sample, i + 1, 1000);
                Assert.Equal(original.ThumbLX, sample.ThumbLX);
                Assert.Equal(original.ThumbLY, sample.ThumbLY);
                Assert.Equal(original.Buttons, sample.Buttons);
                Assert.True(sample.ThumbRX < original.ThumbRX);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DisableAndReenableCleanupDiscardsHistory(bool stillTuned)
        {
            var ps = new PadSetting
            {
                LeftThumbSmoothingMs = "50",
                RightThumbSmoothingMs = "20",
                LeftThumbDeadZoneX = stillTuned ? "10" : "0",
                LeftThumbDeadZoneY = stillTuned ? "10" : "0"
            };
            var session = new InputManager.StickTuningTestSession(ps);
            var sample = new Gamepad { ThumbLX = 28000 };
            session.Apply(ref sample, 0, 1000);
            sample = default;
            session.Apply(ref sample, 1, 1000);
            Assert.True(sample.ThumbLX > 0);

            ps.LeftThumbSmoothingMs = "0";
            sample = new Gamepad { ThumbLX = -16000, ThumbLY = 0 };
            var expected = sample;
            InputManager.ApplyPadSettingTuningForTest(ref expected, ps);
            session.Apply(ref sample, 2, 1000);
            Assert.Equal(expected.ThumbLX, sample.ThumbLX);
            Assert.Equal(expected.ThumbLY, sample.ThumbLY);

            ps.LeftThumbSmoothingMs = "50";
            sample = new Gamepad { ThumbLX = 14000, ThumbLY = 0 };
            expected = sample;
            InputManager.ApplyPadSettingTuningForTest(ref expected, ps);
            session.Apply(ref sample, 3, 1000);
            // The first sample after re-enable seeds the smoothing filter.
            Assert.Equal(expected.ThumbLX, sample.ThumbLX);
            Assert.Equal(expected.ThumbLY, sample.ThumbLY);
        }

        [Theory]
        [InlineData("0.001", "-0.001")]
        [InlineData("2.34", "-3.21")]
        [InlineData("-100", "100")]
        [InlineData("100", "-100")]
        public void CompiledCenterOffsetPreservesOriginalTruncationAndClamp(string dx, string dy)
        {
            var ps = new PadSetting { LeftThumbCenterOffsetX = dx, LeftThumbCenterOffsetY = dy };
            var xOffset = double.Parse(dx, CultureInfo.InvariantCulture);
            var yOffset = double.Parse(dy, CultureInfo.InvariantCulture);
            short[] values = { short.MinValue, -32767, -1, 0, 1, 32766, short.MaxValue };
            foreach (short x in values)
            foreach (short y in values)
            {
                short expectedX = x, expectedY = y;
                InputManager.CalibrateStickInput(ref expectedX, ref expectedY, xOffset, yOffset, null);
                var sample = new Gamepad { ThumbLX = x, ThumbLY = y };
                InputManager.ApplyPadSettingTuningForTest(ref sample, ps);
                Assert.Equal(expectedX, sample.ThumbLX);
                Assert.Equal(expectedY, sample.ThumbLY);
            }
        }

        [Fact]
        public void LocalizationBuildModeMatchesRequestedModeAndPicker()
        {
            string expected = Environment.GetEnvironmentVariable("VIBEFORGE_EXPECT_FOCUSED_LOCALES");
            if (!string.IsNullOrEmpty(expected))
                Assert.Equal(bool.Parse(expected), LanguageCatalog.FocusedLocales);

            Assert.NotNull(LanguageCatalog.English);
            Assert.NotNull(LanguageCatalog.Find("en-GB"));
            Assert.NotNull(LanguageCatalog.Find("nl"));
            Assert.Equal("nl", LanguageCatalog.InterfaceCulture(CultureInfo.GetCultureInfo("nl-NL")).Name);

            if (LanguageCatalog.FocusedLocales)
            {
                Assert.Equal(new[] { "en-GB", "en-US", "nl" },
                    LanguageCatalog.All.Select(l => l.Tag).OrderBy(t => t, StringComparer.Ordinal).ToArray());
                Assert.Null(LanguageCatalog.Find("fr"));
                Assert.Equal("en-US", LanguageCatalog.InterfaceCulture(CultureInfo.GetCultureInfo("fr-FR")).Name);
            }
            else
            {
                Assert.NotNull(LanguageCatalog.Find("fr"));
                Assert.NotNull(LanguageCatalog.Find("ja"));
                Assert.Equal("fr", LanguageCatalog.InterfaceCulture(CultureInfo.GetCultureInfo("fr-FR")).Name);
            }

            // Ensure the two explicitly retained translations really exist.
            foreach (string tag in new[] { "en-GB", "nl" })
                Assert.NotNull(typeof(Strings).Assembly.GetSatelliteAssembly(CultureInfo.GetCultureInfo(tag)));
        }

        [Fact]
        public void VibeForgePublicVersionIsSeparateFromInheritedIdentity()
        {
            Assert.Equal("1.2.0", BuildIdentity.VibeForgeReleaseVersion);
            Assert.StartsWith("1.2.0", BuildIdentity.VibeForgeDisplay);
            var window = ExtrasPageTests.RepoText("PadForge.App", "MainWindow.xaml.cs");
            Assert.Contains("Services.BuildIdentity.VibeForgeReleaseVersion", window);
            Assert.Contains("Services.BuildIdentity.VibeForgeDisplay", window);
        }

        [Fact]
        public void ReleaseUsesSameLocalizationForTestsAndPackageAndKeepsValidation()
        {
            var release = ExtrasPageTests.RepoText("tools", "release-vibeforge.ps1");
            Assert.Contains("& $validate -FocusedLocalization:$FocusedLocalization", release);
            Assert.Contains("& $package -Runtime $Runtime -FocusedLocalization:$FocusedLocalization", release);
            Assert.True(release.IndexOf("& $validate", StringComparison.Ordinal) <
                        release.IndexOf("& $package", StringComparison.Ordinal));
            var package = ExtrasPageTests.RepoText("tools", "package-vibeforge.ps1");
            Assert.Contains("CompressionLevel]::Fastest", package);
            Assert.Contains("CompressionLevel]::Optimal", package);
            Assert.Contains("Get-ZipEntryHash", package);
            Assert.Contains("Assert-LauncherArchitecture", package);
        }
    }
}
