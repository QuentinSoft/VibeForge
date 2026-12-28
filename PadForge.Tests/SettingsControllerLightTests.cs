using System.Windows.Media;
using System.Xml.Linq;
using PadForge.Common.Input;
using PadForge.ViewModels;
using PadForge.Views;
using Xunit;

namespace PadForge.Tests
{
    public class SettingsControllerLightTests
    {
        [Fact]
        public void HardwareActionRechecksAudioCaptureAfterChangingTheLightMode()
        {
            string code = ExtrasPageTests.RepoText("PadForge.App", "Views", "SettingsPage.ControllerLight.cs");
            Assert.Contains("InputService?.SyncAudioBassDetector()", code);
        }

        [Fact]
        public void HardwareOffersAnExplicitStaticColorActionForASelectedController()
        {
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "SettingsPage.xaml"));
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var hardware = Assert.Single(page.Descendants(), e => (string)e.Attribute(x + "Name") == "HardwareGroup");
            var selector = Assert.Single(hardware.Descendants(), e => (string)e.Attribute(x + "Name") == "ControllerLightTargetPicker");
            Assert.Equal("ComboBox", selector.Name.LocalName);
            var action = Assert.Single(hardware.Descendants(), e => (string)e.Attribute(x + "Name") == "ControllerLightColorButton");
            Assert.Contains("Static", (string)action.Attribute("Content"));
            Assert.Equal("False", (string)action.Attribute("IsEnabled"));
        }

        [Fact]
        public void SelectorOmitsUnsupportedAndUnassignedDevicesAndDistinguishesIdenticalPads() => SettingsPageTests.RunSta(() =>
        {
            var model = new MainViewModel();
            var ds4 = Add(model, 0x09CC);
            var ds5 = Add(model, 0x0CE6);
            var offline = Add(model, 0x0DF2, online: false);
            var xbox = Add(model, 0x028E, vendorId: 0x045E);
            var unassigned = Add(model, 0x05C4, assigned: false);

            var targets = SettingsPage.GetControllerLightTargets(model);
            Assert.Equal(new[] { ds4, ds5, offline }, targets.Select(t => t.DeviceId));
            Assert.Equal(targets.Length, targets.Select(t => t.Label).Distinct().Count());
            Assert.DoesNotContain(targets, t => t.DeviceId == xbox || t.DeviceId == unassigned);
        });

        [Fact]
        public void ReconnectedControllerKeepsTheSameAssignmentAndConfig() => SettingsPageTests.RunSta(() =>
        {
            var model = new MainViewModel();
            var id = Add(model, 0x0DF2, online: false);
            var before = Assert.Single(SettingsPage.GetControllerLightTargets(model));
            Assert.True(SettingsPage.EditControllerLight(model, before, _ => Colors.Purple));

            model.Pads[0].MappedDevices[0].IsOnline = true;
            var after = Assert.Single(SettingsPage.GetControllerLightTargets(model));
            Assert.Equal(before.DeviceId, after.DeviceId);
            Assert.Same(before.Pad, after.Pad);
            Assert.NotEqual(before.Label, after.Label);
            Assert.Equal(Colors.Purple.R, after.Pad.PeekDeviceConfig(id).LightbarRed);
        });

        [Fact]
        public void ApplySendsRgbToTheSelectedAssignmentsExistingLightbarConfig() => SettingsPageTests.RunSta(() =>
        {
            var model = new MainViewModel();
            var first = Add(model, 0x09CC);
            var second = Add(model, 0x0CE6);
            var pad = model.Pads[0];
            var target = SettingsPage.GetControllerLightTargets(model).Single(t => t.DeviceId == second);
            var config = pad.PeekDeviceConfig(second);
            pad.SelectedMappedDevice = pad.MappedDevices[0];
            config.LightbarMode = LightbarMode.Rainbow;
            config.InputReactiveMode = InputReactiveMode.Fixed;
            config.MacroOverrideR = 99;
            var original = Color.FromRgb(10, 20, 30);
            (config.LightbarRed, config.LightbarGreen, config.LightbarBlue) = (original.R, original.G, original.B);
            int dirty = 0;
            pad.ConfigItemDirtyCallback = () => dirty++;

            Assert.True(SettingsPage.EditControllerLight(model, target, initial =>
            {
                Assert.Equal(original, initial);
                Assert.Equal(LightbarMode.Rainbow, config.LightbarMode);
                return Color.FromRgb(247, 0, 62);
            }));

            Assert.Equal(LightbarMode.Static, config.LightbarMode);
            Assert.Equal(((byte)247, (byte)0, (byte)62), Ds5EffectSynthesizer.ComputeLightbarColorPublic(config, 0, 1000, 0, 0, 0));
            Ds4EffectSynthesizer.ResolveLightbarRgb(config, 0, 1000, 0, 0, 0, 100, 1, out byte r, out byte g, out byte b);
            Assert.Equal(((byte)247, (byte)0, (byte)62), (r, g, b));
            Assert.Equal(LightbarMode.PlayerNumber, pad.PeekDeviceConfig(first).LightbarMode);
            Assert.Equal(first, pad.SelectedMappedDevice.InstanceGuid);
            Assert.Equal(InputReactiveMode.Fixed, config.InputReactiveMode);
            Assert.Equal((byte)99, config.MacroOverrideR);
            Assert.Equal(1, dirty);
        });

        [Fact]
        public void CancelLeavesCurrentColorAndEffectUnchanged() => SettingsPageTests.RunSta(() =>
        {
            var model = new MainViewModel();
            var id = Add(model, 0x05C4);
            var pad = model.Pads[0];
            var config = pad.PeekDeviceConfig(id);
            config.LightbarMode = LightbarMode.Strobe;
            config.LightbarRed = 125;
            pad.ConfigItemDirtyCallback = () => throw new InvalidOperationException("Cancel must not mark settings dirty");
            Assert.False(SettingsPage.EditControllerLight(model, Assert.Single(SettingsPage.GetControllerLightTargets(model)), _ => null));
            Assert.Equal(LightbarMode.Strobe, config.LightbarMode);
            Assert.Equal((byte)125, config.LightbarRed);
        });

        [Fact]
        public void RemovingAssignmentDuringPickerDoesNotWriteToItsOldConfig() => SettingsPageTests.RunSta(() =>
        {
            var model = new MainViewModel();
            var id = Add(model, 0x0BA0);
            var pad = model.Pads[0];
            var config = pad.PeekDeviceConfig(id);
            Assert.False(SettingsPage.EditControllerLight(model, Assert.Single(SettingsPage.GetControllerLightTargets(model)), _ =>
            {
                pad.MappedDevices.Clear();
                return Colors.Red;
            }));
            Assert.Equal(LightbarMode.PlayerNumber, config.LightbarMode);
            Assert.Equal((byte)0, config.LightbarRed);
        });

        private static Guid Add(MainViewModel model, ushort productId, ushort vendorId = 0x054C, bool online = true, bool assigned = true)
        {
            var id = Guid.NewGuid();
            model.Devices.Devices.Add(new DeviceRowViewModel
            {
                InstanceGuid = id, VendorId = vendorId, ProductId = productId, IsOnline = online,
            });
            if (assigned)
            {
                var pad = model.Pads[0];
                pad.SlotLabel = "Virtual Controller 1";
                pad.MappedDevices.Add(new PadViewModel.MappedDeviceInfo { InstanceGuid = id, Name = "Controller", IsOnline = online });
                pad.EnsureDeviceSlotConfigsForMappedDevices();
            }
            return id;
        }
    }
}
