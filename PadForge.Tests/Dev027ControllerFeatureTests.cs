using System;
using System.Collections.Generic;
using System.Linq;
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
    public class Dev027ControllerFeatureTests
    {
        private static readonly VirtualControllerType[] Conventional =
        {
            VirtualControllerType.Xbox, VirtualControllerType.PlayStation,
            VirtualControllerType.Nintendo, VirtualControllerType.Extended
        };

        [Fact]
        public void NewControllerChoicesAreConsistentAcrossSetupAndAddDialog()
        {
            var dialog = AddControllerViewModel.Build(null, _ => 0, 0,
                midiAvailable: true, steamVrAvailable: true);
            Assert.Equal(Conventional, dialog.Common.Select(t => t.Type).ToArray());
            Assert.Equal(Conventional, ControllerTypeChoice.FirstRunSet().Select(t => t.Type).ToArray());
            Assert.Empty(dialog.More);
            Assert.All(dialog.Common, tile => Assert.True(tile.IsAvailable));
            foreach (VirtualControllerType type in Enum.GetValues<VirtualControllerType>())
                Assert.Equal(Conventional.Contains(type), ControllerOnlyPolicy.AllowsNewController(type));
            Assert.False(ControllerOnlyPolicy.AllowsNewController((VirtualControllerType)999));
            Assert.False(ControllerOnlyPolicy.AllowsOutput((VirtualControllerType)999));
        }

        [Theory]
        [InlineData(VirtualControllerType.Nintendo)]
        [InlineData(VirtualControllerType.Extended)]
        public void RestoredOutputsStillRespectTheGlobalSlotLimit(VirtualControllerType type)
        {
            var dialog = AddControllerViewModel.Build(null, _ => 0, InputManager.MaxPads,
                midiAvailable: false, steamVrAvailable: false);
            Assert.True(dialog.IsFull);
            Assert.False(Assert.Single(dialog.Common, t => t.Type == type).IsAvailable);
        }

        [Fact]
        public void PriorControllerProfilesRemainIntactAndDesktopSlotsStayBlocked()
        {
            var types = Conventional.Concat(new[] { VirtualControllerType.Midi,
                VirtualControllerType.Vr, VirtualControllerType.KeyboardMouse }).ToArray();
            var profile = new ProfileData
            {
                SlotControllerTypes = types.Select(t => (int)t).ToArray(),
                SlotCreated = types.Select(_ => true).ToArray(),
                SlotEnabled = types.Select(_ => true).ToArray()
            };
            ControllerOnlyPolicy.CleanProfile(profile, new HashSet<Guid>());
            for (int i = 0; i < types.Length - 1; i++)
            {
                Assert.True(profile.SlotCreated[i]);
                Assert.True(profile.SlotEnabled[i]);
                Assert.Equal((int)types[i], profile.SlotControllerTypes[i]);
                Assert.True(ControllerOnlyPolicy.AllowsOutput(types[i]));
            }
            Assert.False(profile.SlotCreated[^1]);
            Assert.False(profile.SlotEnabled[^1]);
            Assert.False(ControllerOnlyPolicy.AllowsOutput(VirtualControllerType.KeyboardMouse));
            Assert.False(ControllerOnlyPolicy.DesktopMappingEnabled);
        }

        [Theory]
        [InlineData(InputDeviceType.Gamepad, true)]
        [InlineData(InputDeviceType.Joystick, true)]
        [InlineData(InputDeviceType.Driving, true)]
        [InlineData(InputDeviceType.Flight, true)]
        [InlineData(InputDeviceType.Keyboard, false)]
        [InlineData(InputDeviceType.Mouse, false)]
        [InlineData(InputDeviceType.AnalogKeyboard, false)]
        public void ControllerDevicesAreNotMistakenForDesktopDevices(int type, bool allowed)
            => Assert.Equal(allowed, ControllerOnlyPolicy.AllowsDevice(new UserDevice { CapType = type }));

        [Fact]
        public void InnerDeadzoneCapabilityIsSeparateFromFullOutputGeometry()
        {
            var gamepad = new StickConfigItem(0, "Gamepad") { SupportsOutputShape = true };
            var raw = new StickConfigItem(0, "Raw") { SupportsRawStickTuning = true };
            var unsupported = new StickConfigItem(0, "Unsupported");
            Assert.True(gamepad.SupportsInnerDeadzone);
            Assert.True(raw.SupportsInnerDeadzone);
            Assert.False(raw.SupportsOutputShape);
            Assert.False(unsupported.SupportsInnerDeadzone);
        }

        [Fact]
        public void ExistingRawDeadzoneControlsAreVisibleWithoutUnsupportedTuning()
        {
            var page = XDocument.Parse(ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml"));
            XElement Control(string attr, string value) =>
                Assert.Single(page.Descendants(), e => (string)e.Attribute(attr) == value);
            bool Gate(XElement element, string property) =>
                element.AncestorsAndSelf().Any(e =>
                    ((string)e.Attribute("Visibility"))?.StartsWith("{Binding " + property + ",",
                        StringComparison.Ordinal) == true);

            var shape = Control("AutomationProperties.AutomationId", "DeadZoneShapeCombo");
            foreach (var inner in new[]
            {
                shape,
                Control("Value", "{Binding DeadZoneX, Mode=TwoWay}"),
                Control("Value", "{Binding DeadZoneY, Mode=TwoWay}")
            })
            {
                Assert.True(Gate(inner, "SupportsInnerDeadzone"));
                Assert.False(Gate(inner, "SupportsOutputShape"));
            }

            foreach (string value in new[] { "MaxOutput", "GainX", "GainY", "OuterWidthX", "OuterWidthY" })
                Assert.True(Gate(Control("Value", "{Binding " + value + ", Mode=TwoWay}"), "SupportsOutputShape"));

            var vm = ExtrasPageTests.RepoText("PadForge.App", "ViewModels", "PadViewModel.cs");
            Assert.Contains("SupportsRawStickTuning = isExtended", vm);
            Assert.Contains("SupportsOutputShape = OutputType is VirtualControllerType.Xbox or VirtualControllerType.PlayStation", vm);
        }

        [Fact]
        public void RetypeAndServiceCreationUseTheRestoredControllerPolicy()
        {
            var main = ExtrasPageTests.RepoText("PadForge.App", "MainWindow.xaml.cs");
            Assert.Contains("AddChoice(VirtualControllerType.Nintendo", main);
            Assert.Contains("AddChoice(VirtualControllerType.Extended", main);
            Assert.DoesNotContain("AddChoice(VirtualControllerType.KeyboardMouse", main);
            var service = ExtrasPageTests.RepoText("PadForge.App", "Services", "DeviceService.cs");
            Assert.Contains("if (!ControllerOnlyPolicy.AllowsNewController(controllerType)) return -1;", service);
        }
    }
}
