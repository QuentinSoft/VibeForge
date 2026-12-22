using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Windows;
using PadForge.Resources.Strings;
using PadForge.ViewModels;
using PadForge.Views;
using PadForge.Services;
using Xunit;

namespace PadForge.Tests
{
    [Collection("WpfApplicationSingleton")]
    public class Dev030RocketLeagueGuideTests
    {
        private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

        private static XDocument Page() =>
            XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "SettingsPage.xaml"));

        private static XElement Named(XDocument page, string name) =>
            Assert.Single(page.Descendants(), e => (string)e.Attribute(X + "Name") == name);

        private static string Resource(string filename, string key) =>
            Assert.Single(XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Resources", "Strings", filename))
                .Root.Elements("data"), e => (string)e.Attribute("name") == key).Element("value").Value;

        [Fact]
        public void GuideUsesExistingSettingsNavigationAndSearch()
        {
            var page = Page();
            var nav = Named(page, "GroupGuide");
            Assert.Equal("{x:Static vm:SettingsGroup.Guide}", (string)nav.Attribute("Tag"));
            Assert.Equal("Group_Checked", (string)nav.Attribute("Checked"));
            Assert.Equal("Settings_Group_Guide", (string)nav.Attribute("AutomationProperties.AutomationId"));

            var group = Named(page, "GuideGroup");
            Assert.Equal("Collapsed", (string)group.Attribute("Visibility"));
            Assert.Contains(group.Attributes(), a => a.Name.LocalName == "SettingSearch.Group");
            Assert.NotNull(Named(page, "GuideHeading"));
            var cards = group.Elements().Where(e => e.Name.LocalName == "Border").ToArray();
            Assert.Equal(5, cards.Length);
            Assert.All(cards, card => Assert.Contains(card.Attributes(), a => a.Name.LocalName == "SettingSearch.Card"));
            Assert.Equal(new[] { 3, 6, 4, 6, 4 },
                cards.Select(c => c.Descendants().Count(e => e.Name.LocalName == "SettingItem")).ToArray());

            var rows = group.Descendants().Where(e => e.Name.LocalName == "SettingItem");
            Assert.All(rows, row =>
            {
                Assert.Single(row.Descendants(), e => (string)e.Attribute("Style") == "{StaticResource GuideBody}");
                Assert.Single(row.Descendants(), e => (string)e.Attribute("Style") == "{StaticResource GuideRowTitle}");
            });
            Assert.All(group.Descendants(), e => Assert.Contains(e.Name.LocalName,
                new[] { "StackPanel", "TextBlock", "Border", "SettingItem" }));
            Assert.All(group.DescendantsAndSelf().SelectMany(e => e.Attributes()),
                attr => Assert.DoesNotContain(attr.Name.LocalName, new[] { "Command", "Click", "NavigateUri" }));

            string code = ExtrasPageTests.RepoText("PadForge.App", "Views", "SettingsPage.xaml.cs");
            Assert.Contains("(SettingsGroup.Guide, GuideGroup, GuideHeading, GroupGuide)", code);
        }

        [Fact]
        public void EveryGuideBindingHasEnglishAndDutchResources()
        {
            var page = Page();
            var group = Named(page, "GuideGroup");
            string designer = ExtrasPageTests.RepoText("PadForge.App", "Resources", "Strings", "Strings.Designer.cs");
            var bindings = group.DescendantsAndSelf().SelectMany(e => e.Attributes())
                .Concat(Named(page, "GroupGuide").Attributes())
                .Select(a => Regex.Match(a.Value, @"^\{Binding (\w+), Source=\{x:Static strings:Strings.Instance\}\}$"))
                .Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().ToArray();
            Assert.Equal(52, bindings.Length);
            foreach (string key in bindings)
            {
                Assert.False(string.IsNullOrWhiteSpace(Resource("Strings.resx", key)), key);
                Assert.False(string.IsNullOrWhiteSpace(Resource("Strings.nl.resx", key)), key);
                Assert.Contains("string " + key + " ", designer);
            }
        }

        [Theory]
        [InlineData(0, "Balanced")]
        [InlineData(1, "Hybrid")]
        [InlineData(2, "Drift")]
        public void ProfileAdviceMatchesBuiltInGeometry(int profile, string section)
        {
            var definition = RocketLeagueProfileCatalog.All[profile];
            var left = definition.CreateStickPreset(left: true);
            var right = definition.CreateStickPreset(left: false);
            var english = Resource("Strings.resx", "VibeForge_Guide" + section + "Body");
            var dutch = Resource("Strings.nl.resx", "VibeForge_Guide" + section + "Body");
            foreach (string percent in new[] { left.DeadZoneX, right.DeadZoneX }
                .Select(p => p.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%").Distinct())
            {
                Assert.Contains(percent, english);
                Assert.Contains(percent, dutch);
            }
        }

        [Fact]
        public void SettingsSearchFindsGuideTextAndNormalNavigationRestores()
        {
            PageRenderDumpPages.WithApp((app, dispatcher) =>
            {
                var vm = new SettingsViewModel();
                var page = new SettingsPage { DataContext = vm };
                page.Measure(new Size(1000, 800));
                page.Arrange(new Rect(0, 0, 1000, 800));
                page.UpdateLayout();
                var guide = (FrameworkElement)page.FindName("GuideGroup");
                Assert.Equal(Visibility.Collapsed, guide.Visibility);
                vm.SettingsSearchText = Strings.Instance.VibeForge_GuideDodgeDeadzone;
                Assert.Equal(Visibility.Visible, guide.Visibility);
                vm.SettingsSearchText = "";
                Assert.Equal(Visibility.Collapsed, guide.Visibility);
                vm.SelectedSettingsGroup = SettingsGroup.Guide;
                Assert.Equal(Visibility.Visible, guide.Visibility);
                Assert.Equal(Visibility.Collapsed, ((FrameworkElement)page.FindName("GeneralGroup")).Visibility);
            }, TimeSpan.FromMinutes(2), "the Rocket League guide search test timed out");
        }

        [Fact]
        public void AdvicePreservesUserSettingsAndSupportedControllerUse()
        {
            Assert.Contains("double jump", Resource("Strings.resx", "VibeForge_GuideDodgeDeadzoneBody"));
            Assert.Contains("0.05 to 0.04", Resource("Strings.resx", "VibeForge_GuideDeadzoneExampleBody"));
            Assert.Contains("not verified pro-player configurations", Resource("Strings.resx", "VibeForge_GuideSaveBody"));
            Assert.Contains("manual or persistent cloaks", Resource("Strings.resx", "VibeForge_GuideRestoreBody"));
            Assert.Contains("stop using the remapper", Resource("Strings.resx", "VibeForge_GuideCompatibilityBody"));
        }

        [Fact]
        public void GuideDistinguishesControllerReportsFromUnverifiedGameCalculations()
        {
            string limits = Resource("Strings.resx", "VibeForge_GuidePreviewLimitsBody");
            Assert.Contains("not measured game input", limits);
            Assert.Contains("intentionally omitted", limits);
            Assert.Contains("free-look camera mode", Resource("Strings.resx", "VibeForge_GuideFreeLookBody"));
            string diagnostic = Resource("Strings.resx", "VibeForge_GuideOutputVerificationBody");
            Assert.Contains("perpendicular raw axis must be 0", diagnostic);
            Assert.Contains("not Rocket League thresholds", diagnostic);
            Assert.Contains("native PlayStation", diagnostic);
            Assert.Contains("game version", Resource("Strings.resx", "VibeForge_GuideManualComparisonBody"));
            var package = ExtrasPageTests.RepoText("tools", "package-vibeforge.ps1");
            var validate = ExtrasPageTests.RepoText("tools", "validate-vibeforge.ps1");
            Assert.Contains("inspect-vibeforge-xinput.ps1", package);
            Assert.Contains("inspect-vibeforge-xinput.ps1", validate);
            Assert.Contains("-SelfTest", validate);
        }
    }
}
