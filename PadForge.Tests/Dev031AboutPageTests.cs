using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Xml.Linq;
using PadForge.ViewModels;
using PadForge.Views;
using Xunit;

namespace PadForge.Tests
{
    [Collection("WpfApplicationSingleton")]
    public class Dev031AboutPageTests
    {
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        private static XDocument Markup() =>
            XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "AboutPage.xaml"));

        private static string Text(string locale, string key) =>
            Assert.Single(XDocument.Parse(ExtrasPageTests.RepoText(
                "PadForge.App", "Resources", "Strings", "Strings" + locale + ".resx"))
                .Root.Elements("data"), e => (string)e.Attribute("name") == key).Element("value").Value;

        [Fact]
        public void NewAboutCopyIsLocalizedAndAccuratelyDescribesTheProject()
        {
            var page = Markup();
            var keys = page.Descendants().SelectMany(e => e.Attributes())
                .Select(a => Regex.Match(a.Value, @"^\{Binding (About_VibeForge\w+),"))
                .Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().ToArray();
            Assert.Equal(12, keys.Length);
            var designer = ExtrasPageTests.RepoText("PadForge.App", "Resources", "Strings", "Strings.Designer.cs");
            foreach (string key in keys)
            {
                Assert.False(string.IsNullOrWhiteSpace(Text("", key)), key);
                Assert.False(string.IsNullOrWhiteSpace(Text(".nl", key)), key);
                Assert.Contains("string " + key + " ", designer);
            }
            Assert.Contains("temporary outer edges", Text("", "About_VibeForgeDescription"));
            Assert.Contains("Automatic HidHide", Text("", "About_VibeForgeLocalProfiles"));
            Assert.Contains("not affiliated", Text("", "About_VibeForgeAttribution"));
            Assert.Contains("not a list of enabled VibeForge features", Text("", "About_VibeForgeCreditScope"));
            Assert.Contains("https://creativecommons.org/licenses/by-nc-sa/4.0/", Text("", "About_VibeForgeLicenseHint"));
            Assert.Contains("LICENSE.txt", Text("", "About_VibeForgeLicenseHint"));
        }

        [Fact]
        public void AllUpstreamCreditsAndTheOriginalLicenseStayVisibleAndSearchable()
        {
            var page = Markup();
            var credits = Assert.Single(page.Descendants(), e => (string)e.Attribute(Xaml + "Name") == "CreditsList");
            Assert.Equal(177, credits.Elements().Count());
            Assert.Equal(176, credits.Descendants().Count(e => (string)e.Attribute("Style") == "{StaticResource CreditChip}"));
            var license = Assert.Single(page.Descendants(), e => (string)e.Attribute(Xaml + "Name") == "VibeForgeLicenseCard");
            Assert.Contains(license.Descendants().SelectMany(e => e.Attributes()),
                a => a.Value.StartsWith("{Binding About_LicenseText,", StringComparison.Ordinal));
            Assert.Contains("CC BY-NC-SA 4.0", Text("", "About_LicenseText"));
            Assert.Contains("PadForge", Text("", "About_VibeForgeAttribution"));
        }

        [Fact]
        public void HelpButtonsOpenTheCorrectLocalSettingsGroupsAndClearSearch()
        {
            PageRenderDumpPages.WithApp((app, dispatcher) =>
            {
                var vm = new SettingsViewModel();
                var about = new AboutPage { DataContext = vm };
                var settings = new SettingsPage { DataContext = vm };
                var requests = new List<SettingsGroup>();
                about.SettingsGroupRequested += (_, group) =>
                {
                    requests.Add(group);
                    settings.OpenGroup(group);
                };

                // Both pages are made under the real WPF theme resources.
                settings.Measure(new Size(1000, 800));
                settings.Arrange(new Rect(0, 0, 1000, 800));
                settings.UpdateLayout();
                var guide = (FrameworkElement)settings.FindName("GuideGroup");
                var data = (FrameworkElement)settings.FindName("DataGroup");
                var guideButton = (ButtonBase)about.FindName("OpenGuideButton");
                var dataButton = (ButtonBase)about.FindName("OpenDataButton");

                vm.SettingsSearchText = "zzqqzzqq";
                guideButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(SettingsGroup.Guide, vm.SelectedSettingsGroup);
                Assert.Empty(vm.SettingsSearchText);
                Assert.Equal(Visibility.Visible, guide.Visibility);
                Assert.Equal(Visibility.Collapsed, data.Visibility);

                vm.SettingsSearchText = "zzqqzzqq";
                dataButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Assert.Equal(SettingsGroup.Data, vm.SelectedSettingsGroup);
                Assert.Empty(vm.SettingsSearchText);
                Assert.Equal(Visibility.Visible, data.Visibility);
                Assert.Equal(Visibility.Collapsed, guide.Visibility);
                Assert.Equal(new[] { SettingsGroup.Guide, SettingsGroup.Data }, requests);
            }, TimeSpan.FromMinutes(2), "the About help navigation test timed out");
        }

        [Fact]
        public void ShellWiresHelpNavigationWithoutExternalActions()
        {
            var code = ExtrasPageTests.RepoText("PadForge.App", "MainWindow.xaml.cs");
            Assert.Contains("AboutPageView.SettingsGroupRequested +=", code);
            Assert.Contains("SettingsPageView.OpenGroup(group);", code);
            var about = ExtrasPageTests.RepoText("PadForge.App", "Views", "AboutPage.xaml.cs");
            Assert.Contains("SettingsGroupRequested?.Invoke(this, SettingsGroup.Guide)", about);
            Assert.Contains("SettingsGroupRequested?.Invoke(this, SettingsGroup.Data)", about);
        }
    }
}
