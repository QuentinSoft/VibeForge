using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Xml.Linq;
using PadForge.Engine;
using PadForge.Search;
using PadForge.ViewModels;
using PadForge.Views;
using Xunit;

namespace PadForge.Tests
{
    [Collection("WpfApplicationSingleton")]
    public sealed class Dev041TuningTabsTests
    {
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        private static XDocument Page() => XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
        private static XElement Named(XDocument page, string name) =>
            Assert.Single(page.Descendants(), e => (string)e.Attribute(Xaml + "Name") == name);

        [Fact]
        public void CommonDeadzoneControlsAreVisibleBeforeAllSpecializedTabs()
        {
            var page = Page();
            var pane = Named(page, "StickSettingsPane");
            var tabs = Named(page, "StickTuningTabs");
            Assert.Equal("{Binding SelectedStickConfig}", (string)pane.Attribute("DataContext"));
            Assert.Contains(pane, tabs.Ancestors());
            Assert.Equal("TabControl", tabs.Name.LocalName);

            string[] properties = { "OutputShapeIndex", "DeadZoneShapeIndex", "DeadZoneBoth", "DeadZoneX", "DeadZoneY", "MaxOutput" };
            var ordered = pane.Descendants().ToList();
            int previous = 0;
            foreach (string property in properties)
            {
                var control = Assert.Single(ordered, e =>
                    (string)e.Attribute("SelectedIndex") == "{Binding " + property + ", Mode=TwoWay}" ||
                    (string)e.Attribute("Value") == "{Binding " + property + ", Mode=TwoWay}");
                Assert.True(ordered.IndexOf(control) > previous, property);
                Assert.True(ordered.IndexOf(control) < ordered.IndexOf(tabs), property);
                Assert.DoesNotContain(tabs, control.Ancestors());
                previous = ordered.IndexOf(control);
            }
            Assert.Empty(pane.Descendants().Where(e => e.Name.LocalName == "MoreRow"));
            Assert.DoesNotContain(Named(page, "SticksSectionScroll"), Named(page, "StickLivePane").Ancestors());
        }

        [Theory]
        [InlineData("VibeForge_OuterEdges", "PermanentEdgesEnabled", "TemporaryEdgesEnabled", "TemporaryDurationMs")]
        [InlineData("VibeForge_InnerArmTuning", "InnerArmCurve", "HybridStrength", "HybridExpansionStart")]
        [InlineData("VibeForge_ResponseCurves", "CurveMode", "EditableSensitivityCurveX", "EditableSensitivityCurveY")]
        [InlineData("VibeForge_DiagonalStability", "DiagonalStabilityEnabled", "DiagonalCoverage", "DiagonalAngle")]
        [InlineData("VibeForge_Smoothing", "SmoothingMs", "CenterDeadzoneSmoothing", "ResetCenterDeadzoneSmoothingCommand")]
        [InlineData("VibeForge_StickCleanup", "AntiSnapbackStrength", "JitterAmount", "JitterAxis")]
        [InlineData("Pad_More_Stick", "CenterOffsetX", "AntiDeadZoneX", "GainX")]
        public void SpecialtySettingsHaveOneDedicatedTab(string tabId, string first, string second, string third)
        {
            var tabs = Named(Page(), "StickTuningTabs");
            var items = tabs.Elements().Where(e => e.Name.LocalName == "TabItem").ToList();
            Assert.Equal(new[]
            {
                "VibeForge_OuterEdges", "VibeForge_InnerArmTuning", "VibeForge_ResponseCurves",
                "VibeForge_DiagonalStability", "VibeForge_Smoothing", "VibeForge_StickCleanup", "Pad_More_Stick"
            }, items.Select(e => (string)e.Attribute("AutomationProperties.AutomationId")));
            var tab = Assert.Single(items, e => (string)e.Attribute("AutomationProperties.AutomationId") == tabId);
            foreach (string property in new[] { first, second, third })
            {
                Assert.Contains(tab.Descendants(), e => e.Attributes().Any(a =>
                    a.Value.StartsWith("{Binding " + property + ",", StringComparison.Ordinal) ||
                    a.Value == "{Binding " + property + "}"));
                Assert.DoesNotContain(items.Where(e => e != tab).SelectMany(e => e.Descendants()), e =>
                    e.Attributes().Any(a => a.Value.StartsWith("{Binding " + property + ",", StringComparison.Ordinal) ||
                                            a.Value == "{Binding " + property + "}"));
            }
        }

        [Fact]
        public void SearchCanRevealAnotherTabWithoutChangingTheSelectedStickOrItsSettings()
        {
            PageRenderDumpPages.WithApp((app, dispatcher) =>
            {
                var vm = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
                var left = vm.StickConfigs[0];
                var right = vm.StickConfigs[1];
                left.DeadZoneX = 12.5;
                right.DeadZoneX = 24.5;
                var page = new PadPage { DataContext = vm };
                page.BindSteamVrState(new SettingsViewModel());
                vm.SelectedConfigTab = 3;
                page.Measure(new Size(1456, 1000));
                page.Arrange(new Rect(0, 0, 1456, 1000));
                page.UpdateLayout();
                PageRenderDump.Settle(dispatcher);

                page.ShowExpertTuningForSearch();
                page.UpdateLayout();
                PageRenderDump.Settle(dispatcher);
                var tabs = Assert.IsType<TabControl>(page.FindName("StickTuningTabs"));
                var pane = Assert.IsType<Border>(page.FindName("StickSettingsPane"));
                tabs.SelectedIndex = 0;
                Assert.Same(left, pane.DataContext);
                Assert.Equal(0, tabs.SelectedIndex);
                vm.SettingsSyncDirty = false;

                var markup = SearchSources.FileNames.ToDictionary(p => p.Key,
                    p => ExtrasPageTests.RepoText("PadForge.App", "Views", p.Value));
                var index = SearchIndexBuilder.Read(markup, PadPage.TabOfGroupName).Entries;
                var entry = Assert.Single(index, e => e.Page == SearchPage.Pad && e.Kind == SearchKind.Setting &&
                    e.ScopeName == "StickTuningTabs" && e.Label.Key == "VibeForge_SmoothingMs");
                var locator = new SearchLocator(p => p == SearchPage.Pad ? page : null);
                var label = locator.Find(entry, index);
                Assert.NotNull(label);
                Assert.True(SearchLocator.Shows(label, page));
                var target = SearchLocator.TargetOf(label, entry);
                Assert.NotNull(target);
                SearchNavigator.OpenFolds(target, page);
                Assert.Equal("VibeForge_Smoothing", AutomationProperties.GetAutomationId((TabItem)tabs.SelectedItem));
                Assert.Same(left, vm.SelectedStickConfig);
                Assert.Equal(12.5, left.DeadZoneX);
                Assert.Equal(24.5, right.DeadZoneX);
                Assert.False(vm.SettingsSyncDirty);

                vm.SelectedStickConfig = right;
                page.UpdateLayout();
                PageRenderDump.Settle(dispatcher);
                Assert.Same(right, pane.DataContext);
                Assert.Equal(12.5, left.DeadZoneX);
                Assert.Equal(24.5, right.DeadZoneX);
            }, TimeSpan.FromMinutes(2), "DEV041 tuning tab search timed out");
        }
    }
}
