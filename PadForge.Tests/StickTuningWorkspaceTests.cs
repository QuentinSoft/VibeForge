using System.Linq;
using System.Xml.Linq;
using PadForge.Engine;
using PadForge.ViewModels;
using Xunit;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public class StickTuningWorkspaceTests
    {
        [Fact]
        public void SelectionChangesTheEditorWithoutChangingTheStickSettings()
        {
            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var left = pad.StickConfigs[0];
            var right = pad.StickConfigs[1];
            Assert.Same(left, pad.SelectedStickConfig);
            left.DeadZoneX = 12.5;
            right.DeadZoneX = 24.5;
            pad.SettingsSyncDirty = false;

            pad.SelectedStickConfig = right;
            Assert.Same(right, pad.SelectedStickConfig);
            Assert.False(pad.SettingsSyncDirty);
            Assert.Equal(12.5, left.DeadZoneX);
            Assert.Equal(24.5, right.DeadZoneX);

            pad.SelectedStickConfig = null; // ItemsSource reset can emit null.
            Assert.Same(right, pad.SelectedStickConfig);
            pad.SelectedStickConfig = left;
            Assert.Same(left, pad.SelectedStickConfig);
            Assert.False(pad.SettingsSyncDirty);
        }

        [Fact]
        public void RebuildReselectsTheMatchingFreshStick()
        {
            var pad = new PadViewModel(0) { OutputType = VirtualControllerType.PlayStation };
            var oldRight = pad.StickConfigs[1];
            pad.SelectedStickConfig = oldRight;
            pad.RebuildStickConfigs();
            Assert.Equal(1, pad.SelectedStickConfig.Index);
            Assert.NotSame(oldRight, pad.SelectedStickConfig);
            Assert.Same(pad.StickConfigs[1], pad.SelectedStickConfig);
            // A stale selection from the old collection cannot be restored.
            pad.SelectedStickConfig = oldRight;
            Assert.Same(pad.StickConfigs[1], pad.SelectedStickConfig);
        }

        [Fact]
        public void ProfilePickerAndPortablePresetsAreAboveTheScrollableStickSettings()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            XElement Named(string name) => Assert.Single(page.Descendants(), e => (string)e.Attribute(x + "Name") == name);
            var picker = Named("TuningProfileCombo");
            var header = Named("TuningProfileBar");
            var hardwarePreset = Named("HMaestroProfileBar");
            var selector = Named("StickSelector");
            var scroll = Named("SticksSectionScroll");
            Assert.Same(hardwarePreset.Parent, header.Parent);
            Assert.Equal("{Binding ActiveTuningProfile, Mode=OneWay}", (string)picker.Attribute("SelectedItem"));
            Assert.Equal("{Binding TuningProfileChoices}", (string)picker.Attribute("ItemsSource"));
            Assert.Null(picker.Attribute("SelectionChanged"));
            foreach (var handler in new[] { "SaveStickTuningPreset_Click", "LoadStickTuningPreset_Click" })
            {
                var button = Assert.Single(page.Descendants(), e => (string)e.Attribute("Click") == handler);
                Assert.Contains(selector.Parent, button.Ancestors());
                Assert.DoesNotContain(scroll, button.Ancestors());
                Assert.Equal("{Binding SelectedStickConfig}", (string)button.Parent.Attribute("DataContext"));
            }
        }

        [Fact]
        public void TuningProfilePickerCanShrinkAndKeepsLongNamesReadable()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            XElement Named(string name) => Assert.Single(page.Descendants(), e => (string)e.Attribute(x + "Name") == name);

            var header = Named("TuningProfileBar");
            var picker = Named("TuningProfileCombo");
            var create = Assert.Single(header.Descendants(),
                e => (string)e.Attribute("AutomationProperties.AutomationId") == "CreateTuningProfile");

            Assert.Equal("WrapPanel", header.Parent.Name.LocalName);
            Assert.Equal("460", (string)header.Attribute("MaxWidth"));
            Assert.Null(header.Attribute("Width"));
            Assert.Null(picker.Attribute("Width"));
            Assert.Null(picker.Attribute("MinWidth"));
            Assert.Equal("320", (string)picker.Attribute("MaxWidth"));
            Assert.Equal("Stretch", (string)picker.Attribute("HorizontalAlignment"));
            Assert.Equal("1", (string)picker.Attribute("Grid.Column"));
            Assert.Equal("2", (string)create.Attribute("Grid.Column"));
            Assert.Same(picker.Parent, create.Parent);

            var columns = Assert.Single(picker.Parent.Elements(), e => e.Name.LocalName == "Grid.ColumnDefinitions");
            Assert.Equal(new[] { "Auto", "*", "Auto" },
                columns.Elements().Select(e => (string)e.Attribute("Width")).ToArray());

            // The chosen name can elide instead of clipping the drop-down
            // affordance; the full selected and list-item names stay available.
            Assert.Null(picker.Attribute("DisplayMemberPath"));
            var itemText = Assert.Single(picker.Descendants(), e => (string)e.Attribute("Text") == "{Binding Name}");
            Assert.Equal("CharacterEllipsis", (string)itemText.Attribute("TextTrimming"));
            Assert.Equal("{Binding Name}", (string)itemText.Attribute("ToolTip"));
            Assert.Contains(picker.Descendants(), e =>
                ((string)e.Attribute("Text"))?.Contains("PlacementTarget.SelectedItem.Name") == true);
            Assert.Contains(picker.Descendants(), e =>
                ((string)e.Attribute("Text"))?.Contains("VibeForge_RocketLeagueProfileHint") == true);
        }

        [Fact]
        public void LivePaneIsOutsideTheScrollerAndBothPanesUseTheSelectedStick()
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            XElement Named(string name) => Assert.Single(page.Descendants(), e => (string)e.Attribute(x + "Name") == name);
            var workspace = Named("StickTuningWorkspace");
            var selector = Named("StickSelector");
            var live = Named("StickLivePane");
            var scroll = Named("SticksSectionScroll");
            var settings = Named("StickSettingsPane");

            Assert.Equal("{Binding StickConfigs}", (string)selector.Attribute("ItemsSource"));
            Assert.Equal("{Binding SelectedStickConfig, Mode=TwoWay}", (string)selector.Attribute("SelectedItem"));
            Assert.Equal("{Binding SelectedStickConfig}", (string)live.Attribute("Content"));
            Assert.Equal("{Binding SelectedStickConfig}", (string)settings.Attribute("DataContext"));
            Assert.Same(workspace, live.Parent);
            Assert.Same(workspace, scroll.Parent);
            Assert.Equal("0", (string)live.Attribute("Grid.Column"));
            Assert.Equal("1", (string)scroll.Attribute("Grid.Column"));
            Assert.Contains(scroll, settings.Ancestors());
            Assert.DoesNotContain(scroll, live.Ancestors());
            Assert.Contains(live.Descendants(), e => (string)e.Attribute("Points") == "{Binding OutputBoundaryPoints}");
            Assert.Contains(live.Descendants(), e => (string)e.Attribute("Text") == "{Binding MonitorOutputX}");
            Assert.Contains(live.Descendants(), e => (string)e.Attribute("ToolTip") == "{Binding OutDisplayX, Mode=OneWay}");
            Assert.Contains(settings.Descendants(), e => (string)e.Attribute("AutomationProperties.AutomationId") == "StickOutputShapeCombo");
            Assert.Contains(settings.Descendants(), e => (string)e.Attribute("AutomationProperties.AutomationId") == "VibeForge_StickCleanup");
        }
    }
}
