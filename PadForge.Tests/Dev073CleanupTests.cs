using System.Xml.Linq;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.Services;
using PadForge.ViewModels;
using Xunit;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public sealed class Dev073CleanupTests
    {
        [Fact]
        public void GameSwitchingDefaultsOnOnceButKeepsLaterOptOut()
        {
            var settings = new AppSettingsData { EnableAutoProfileSwitching = false };
            Assert.True(settings.GameSwitchingEnabledForLoad);
            settings.GameLaunchDefaultsApplied = true;
            Assert.False(settings.GameSwitchingEnabledForLoad);
            settings.EnableAutoProfileSwitching = true;
            Assert.True(settings.GameSwitchingEnabledForLoad);
            Assert.True(new SettingsViewModel().EnableAutoProfileSwitching);
        }

        [Fact]
        public void ExecutableMatchingNormalizesWindowsPathsButNotUnrelatedInstallations()
        {
            var rules = new[] { ("RL", "\"C:/Games/RocketLeague.exe\"") };
            Assert.Equal(new[] { "RL" }, GameLaunchSession.Match(rules, new[] { @"\\?\C:\Games\ROCKETLEAGUE.EXE" }));
            Assert.Empty(GameLaunchSession.Match(rules, new[] { @"D:\Games\RocketLeague.exe", "RocketLeague.exe" }));
        }

        [Fact]
        public void MonitorOnlyUsesCombinedCommandAndLeavesHiddenStickAndTriggersAlone()
        {
            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var left = pad.StickConfigs[0];
            var right = pad.StickConfigs[1];
            pad.UpdateDeviceState(new Gamepad { ThumbRX = 100, ThumbRY = 200, LeftTrigger = 300 });
            pad.SelectedStickConfig = left;
            left.TemporaryEdgesEnabled = true;
            var raw = new Gamepad { ThumbLX = -30000, ThumbLY = 1200, ThumbRX = 900, ThumbRY = 800, LeftTrigger = 65535 };
            var device = new Gamepad { ThumbLX = -32765, ThumbLY = 0, ThumbRX = 123, ThumbRY = 456 };
            var combined = new Gamepad { ThumbLX = short.MinValue, ThumbLY = 0, ThumbRX = short.MaxValue, ThumbRY = 0 };
            pad.UpdateDeviceState(raw, device, temporaryEdgeMask: 1, combinedStickOutput: combined, monitorOnly: true);
            Assert.Equal(raw.ThumbLX, left.HardwareRawX);
            Assert.Equal(short.MinValue, left.RawX);
            Assert.Equal((short)0, left.RawY);
            Assert.True(left.TemporaryEdgesActive);
            Assert.Equal((short)100, right.HardwareRawX);
            Assert.Equal(300, (int)pad.DeviceRawLeftTrigger);
            pad.SelectedStickConfig = right;
            pad.UpdateDeviceState(raw, device, combinedStickOutput: combined, monitorOnly: true);
            Assert.Equal(raw.ThumbRX, right.HardwareRawX);
            Assert.Equal(short.MaxValue, right.RawX);
            Assert.Equal((short)0, right.RawY);
        }

        [Fact]
        public void StickMonitorGuidesDoNotReuseRasterCacheAcrossStickSelection()
        {
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            var live = Assert.Single(page.Descendants(), e => (string)e.Attribute(xaml + "Name") == "StickLivePane");
            Assert.Equal("{Binding SelectedStickConfig}", (string)live.Attribute("Content"));
            var plot = Assert.Single(live.Descendants(), e => (string)e.Attribute("AutomationProperties.AutomationId") == "StickMonitorPlot");
            Assert.Contains(plot.Descendants(), e => (string)e.Attribute("Data") == "{Binding DiagonalCoverageGeometry}");
            Assert.Contains(plot.Descendants(), e => (string)e.Attribute("Data") == "{Binding OuterEdgeRegionGeometry}");
            Assert.Contains(plot.Descendants(), e => (string)e.Attribute("Data") == "{Binding TemporaryEdgeRegionGeometry}");
            // The plot and its ancestors must not rasterize the changing guide bindings.
            Assert.DoesNotContain(plot.DescendantsAndSelf(), e =>
                e.Attribute("CacheMode") != null || e.Name.LocalName.EndsWith(".CacheMode") ||
                e.Name.LocalName == "BitmapCache");
            Assert.DoesNotContain(plot.Ancestors(), e =>
                e.Attribute("CacheMode") != null ||
                System.Linq.Enumerable.Any(e.Elements(), child => child.Name.LocalName.EndsWith(".CacheMode")));
        }

        [Fact]
        public void UiKeepsOneVibingToggleAndOneProfileSwitchSettingWithoutHistory()
        {
            string shell = ExtrasPageTests.RepoText("PadForge.App", "MainWindow.xaml");
            string profiles = ExtrasPageTests.RepoText("PadForge.App", "Views", "ProfilesPage.xaml");
            string settings = ExtrasPageTests.RepoText("PadForge.App", "Views", "SettingsPage.xaml");
            string pad = ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml");
            Assert.Contains("EngineVibingToggle", shell);
            Assert.DoesNotContain("StatusVibing", shell);
            Assert.DoesNotContain("StarterTiles", profiles);
            Assert.DoesNotContain("EnableAutoProfileSwitching", profiles);
            Assert.Contains("IsChecked=\"{Binding EnableAutoProfileSwitching, Mode=TwoWay}\"", settings);
            Assert.DoesNotContain("StickProfileTools", pad);
        }
    }
}
