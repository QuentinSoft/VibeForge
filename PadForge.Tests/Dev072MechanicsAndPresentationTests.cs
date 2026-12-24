using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Search;
using PadForge.Services;
using PadForge.ViewModels;
using PadForge.Views;
using Xunit;

namespace PadForge.Tests
{
    [Collection("WpfApplicationSingleton")]
    public sealed class Dev072MechanicsAndPresentationTests
    {
        private static StickTraceFrame Frame(long ms, short x, short y, ushort buttons = 0, short? rawY = null)
        {
            var mapped = new Gamepad { ThumbLX=x, ThumbLY=rawY ?? y, ThumbRX=x, ThumbRY=rawY ?? y, Buttons=buttons };
            var processed = mapped; processed.ThumbLY=processed.ThumbRY=y;
            return new(ms, new(x, rawY ?? y), new(x, rawY ?? y), TracePad.From(mapped), TracePad.From(processed));
        }

        private static StickTraceDocument Trace(params StickTraceFrame[] frames) =>
            new(1, 1000, "Synthetic DEV072", "Completed", frames, "Practice");

        [Fact]
        public void MechanicsReportsAsymmetricCardinalErrorAndExactDiagonalsSeparately()
        {
            var trace = Trace(Frame(0, -32768, 0, rawY:1800), Frame(10, -32768, 0, rawY:1800),
                Frame(20, 32767, 0), Frame(30, 0, 32767), Frame(40, 0, -32768));
            var report = RocketLeagueMechanicsAnalysis.Describe(trace, false, 0, 1, 0, 0);
            Assert.Contains("Left: 0.0% within tolerance, 0 exact", report);
            Assert.Contains("Left: 100.0% within tolerance, 2 exact", report);
            Assert.Contains("Right: 100.0% within tolerance, 1 exact", report);
            Assert.Contains("Up: 100.0% within tolerance, 1 exact", report);
            Assert.Contains("Down: 100.0% within tolerance, 1 exact", report);
            var diagonal = Trace(Frame(0, 32767, 32767), Frame(10, -32768, 32767),
                Frame(20, -32768, -32768), Frame(30, 32767, -32768));
            report = RocketLeagueMechanicsAnalysis.Describe(diagonal, true, 1, 1, 0, 0);
            foreach (var direction in new[] { "Up-right", "Up-left", "Down-left", "Down-right" })
                Assert.Contains(direction + ": 100.0% within tolerance, 1 exact", report);
        }

        [Fact]
        public void StallAnalyzesOnlyObservedJumpRisingEdgesAndSelectedAirRoll()
        {
            ushort both = Gamepad.A | Gamepad.LEFT_SHOULDER;
            var trace = Trace(Frame(0, 0, 0), Frame(10, -32768, 0, both), Frame(20, -32768, 0, both),
                Frame(30, 0, 0), Frame(40, 32767, 0, Gamepad.A), Frame(50, 0, 0),
                Frame(60, 20000, 20000, both), Frame(70, 0, 0), Frame(400, 32767, 0, both));
            var report = RocketLeagueMechanicsAnalysis.Describe(trace, false, 2, 1, Gamepad.A, Gamepad.LEFT_SHOULDER);
            Assert.Contains("Observed 3 jump edges; 1 with horizontal input within tolerance and selected air roll held", report);
            Assert.Contains("no game-side success or hardware latency is inferred", report);
        }

        [Fact]
        public void SpeedflipReportsMeasuredPairAndReversalButDoesNotJoinAcrossGaps()
        {
            var trace = Trace(Frame(0, 0, 0), Frame(10, 0, 32767, Gamepad.A), Frame(20, 0, 32767),
                Frame(70, 10000, 31000, Gamepad.A), Frame(80, 0, -32768),
                Frame(900, 0, 0), Frame(910, 0, 32767, Gamepad.A), Frame(920, 0, 0),
                Frame(1300, 0, 32767, Gamepad.A));
            var report = RocketLeagueMechanicsAnalysis.Describe(trace, false, 3, 5, Gamepad.A, 0);
            Assert.Contains("Jump pair #1: 60.0 ms", report);
            Assert.Contains("Direction change: 10.0 ms after second edge", report);
            Assert.Contains("Observed 3 jump edges, 1 non-overlapping pairs", report);
            Assert.Contains("1 direction changes", report);
        }

        [Theory]
        [InlineData(1,0,0)]
        [InlineData(-1,0,180)]
        [InlineData(0,1,90)]
        [InlineData(0,-1,-90)]
        [InlineData(1,1,45)]
        [InlineData(-1,-1,-135)]
        public void ReadoutUsesCorrectSignedAngleAndQuadrant(double x, double y, double expected)
        {
            string label = StickConfigItem.FormatMonitorAngle(x,y);
            double actual = double.Parse(label.TrimEnd('°'), CultureInfo.CurrentCulture);
            Assert.True(Math.Abs(actual - expected) < .001, $"Monitor input ({x},{y}) should display {expected}°, not {label}.");
            Assert.Equal("—", StickConfigItem.FormatMonitorAngle(.001, -.001));
        }

        [Fact]
        public void BasicHidesAdvancedControlsWithoutResetAndSearchRevealsExpertSetting()
        {
            PageRenderDumpPages.WithApp((app, dispatcher) =>
            {
                var vm = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
                var left = vm.StickConfigs[0];
                left.DeadZoneX = 12.5;
                var page = new PadPage { DataContext = vm };
                page.BindSteamVrState(new SettingsViewModel());
                vm.SelectedConfigTab = 3;
                page.Measure(new Size(1456,1000)); page.Arrange(new Rect(0,0,1456,1000));
                page.UpdateLayout(); PageRenderDump.Settle(dispatcher);
                var basic = Assert.IsType<RadioButton>(page.FindName("StickBasicMode"));
                var expert = Assert.IsType<RadioButton>(page.FindName("StickExpertMode"));
                var tabs = Assert.IsType<TabControl>(page.FindName("StickTuningTabs"));
                Assert.True(basic.IsChecked == true, "Basic stick tuning must be selected by default.");
                Assert.False(expert.IsChecked == true, "Expert mode must be opt-in.");
                Assert.Equal(Visibility.Collapsed, tabs.Visibility);
                vm.SettingsSyncDirty = false;
                expert.IsChecked = true;
                PageRenderDump.Settle(dispatcher);
                Assert.Equal(Visibility.Visible, tabs.Visibility);
                basic.IsChecked = true;
                PageRenderDump.Settle(dispatcher);
                Assert.Equal(Visibility.Collapsed, tabs.Visibility);

                var markup = SearchSources.FileNames.ToDictionary(p => p.Key, p => ExtrasPageTests.RepoText("PadForge.App", "Views", p.Value));
                var index = SearchIndexBuilder.Read(markup, PadPage.TabOfGroupName).Entries;
                var entry = Assert.Single(index, e => e.Page == SearchPage.Pad && e.Kind == SearchKind.Setting &&
                    e.ScopeName == "StickTuningTabs" && e.Label.Key == "VibeForge_SmoothingMs");
                var locator = new SearchLocator(p => p == SearchPage.Pad ? page : null);
                var label = locator.Find(entry,index);
                Assert.NotNull(label);
                SearchNavigator.OpenFolds(SearchLocator.TargetOf(label,entry), page);
                page.UpdateLayout(); PageRenderDump.Settle(dispatcher);
                Assert.True(expert.IsChecked == true);
                Assert.Equal(Visibility.Visible, tabs.Visibility);
                Assert.Equal("VibeForge_Smoothing", AutomationProperties.GetAutomationId((TabItem)tabs.SelectedItem));
                Assert.Equal(12.5, left.DeadZoneX);
                Assert.False(vm.SettingsSyncDirty);
            }, TimeSpan.FromMinutes(2), "DEV072 Basic/Expert search timed out");
        }
    }
}
