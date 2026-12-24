using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Xml.Linq;
using PadForge.Engine;
using PadForge.ViewModels;
using PadForge.Views;
using Xunit;

namespace PadForge.Tests
{
    [Collection("WpfApplicationSingleton")]
    public sealed class Dev043TuningTabHelpTests
    {
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        private static readonly string[] HelpNames =
        {
            "OuterEdges", "ShapeTuning", "ResponseCurves", "DiagonalStability",
            "Smoothing", "StickCleanup", "AdvancedTuning"
        };

        private static string TextBinding(string key) =>
            "{Binding " + key + ", Source={x:Static strings:Strings.Instance}}";

        [Fact]
        public void AllSpecialtyTabsStartWithOneLocalizedHelpExpander()
        {
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            var tabs = Assert.Single(page.Descendants(), e =>
                (string)e.Attribute(Xaml + "Name") == "StickTuningTabs");
            var items = tabs.Elements().Where(e => e.Name.LocalName == "TabItem").ToArray();
            Assert.Equal(HelpNames.Length, items.Length);

            for (int i = 0; i < items.Length; i++)
            {
                var panel = Assert.Single(items[i].Elements(), e => e.Name.LocalName == "StackPanel");
                var help = Assert.Single(panel.Elements(), e => e.Name.LocalName == "Expander");
                Assert.Same(panel.Elements().First(), help);
                Assert.Equal("{StaticResource StickTuningHelpExpander}", (string)help.Attribute("Style"));
                Assert.Equal("StickTuningHelp_" + HelpNames[i], (string)help.Attribute("AutomationProperties.AutomationId"));
                string key = "VibeForge_Help" + HelpNames[i];
                Assert.Equal(TextBinding(key + "Summary"), (string)help.Attribute("Header"));
                Assert.Equal(TextBinding(key + "Summary"), (string)help.Attribute("AutomationProperties.Name"));
                var detail = Assert.Single(help.Elements(), e => e.Name.LocalName == "TextBlock");
                Assert.Equal(TextBinding(key + "Details"), (string)detail.Attribute("Text"));
                Assert.Equal("Wrap", (string)detail.Attribute("TextWrapping"));
            }

            var style = Assert.Single(tabs.Descendants(), e =>
                (string)e.Attribute(Xaml + "Key") == "StickTuningHelpExpander");
            Assert.Contains(style.Elements(), e =>
                (string)e.Attribute("Property") == "IsExpanded" && (string)e.Attribute("Value") == "False");
        }

        [Theory]
        [InlineData("Strings.resx")]
        [InlineData("Strings.nl.resx")]
        public void EveryHelpSummaryAndDetailHasAResource(string file)
        {
            var resx = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Resources", "Strings", file));
            foreach (string name in HelpNames)
            {
                var summary = Assert.Single(resx.Root.Elements("data"), e =>
                    (string)e.Attribute("name") == "VibeForge_Help" + name + "Summary");
                var detail = Assert.Single(resx.Root.Elements("data"), e =>
                    (string)e.Attribute("name") == "VibeForge_Help" + name + "Details");
                Assert.False(string.IsNullOrWhiteSpace((string)summary.Element("value")));
                Assert.False(string.IsNullOrWhiteSpace((string)detail.Element("value")));
            }
        }

        [Fact]
        public void HelpHeadersExpandAndCollapseWithoutChangingStickSettings()
        {
            PageRenderDumpPages.WithApp((app, dispatcher) =>
            {
                var vm = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
                var left = vm.StickConfigs[0];
                left.DeadZoneX = 12.5;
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
                vm.SettingsSyncDirty = false;

                for (int i = 0; i < HelpNames.Length; i++)
                {
                    tabs.SelectedIndex = i;
                    page.UpdateLayout();
                    var tab = Assert.IsType<TabItem>(tabs.SelectedItem);
                    var panel = Assert.IsType<StackPanel>(tab.Content);
                    var help = Assert.IsType<Expander>(panel.Children[0]);
                    help.ApplyTemplate();
                    var header = Assert.IsType<ToggleButton>(help.Template.FindName("HeaderSite", help));
                    var details = Assert.IsType<ContentPresenter>(help.Template.FindName("HelpDetails", help));
                    Assert.False(help.IsExpanded);
                    Assert.Equal(Visibility.Collapsed, details.Visibility);
                    header.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                    page.UpdateLayout();
                    Assert.True(help.IsExpanded);
                    Assert.Equal(Visibility.Visible, details.Visibility);
                    header.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
                    page.UpdateLayout();
                    Assert.False(help.IsExpanded);
                    Assert.Equal(Visibility.Collapsed, details.Visibility);
                }

                Assert.Same(left, vm.SelectedStickConfig);
                Assert.Equal(12.5, left.DeadZoneX);
                Assert.False(vm.SettingsSyncDirty);
            }, TimeSpan.FromMinutes(2), "DEV043 tuning tab help timed out");
        }
    }
}
