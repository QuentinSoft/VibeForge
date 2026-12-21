using System;
using System.IO;
using System.Xml.Serialization;
using PadForge.Engine;
using PadForge.Services;
using Xunit;

namespace PadForge.Tests
{
    public class AutomaticHidHideTests
    {
        [Fact]
        public void ExistingSettingsWithoutTheNewFieldDefaultToAutomaticHiding()
        {
            var serializer = new XmlSerializer(typeof(AppSettingsData));
            using var reader = new StringReader("<AppSettingsData />");
            var settings = (AppSettingsData)serializer.Deserialize(reader);
            Assert.True(settings.AutoHidePhysicalControllers);
        }

        [Fact]
        public void ExplicitOptOutPersists()
        {
            var serializer = new XmlSerializer(typeof(AppSettingsData));
            using var writer = new StringWriter();
            serializer.Serialize(writer, new AppSettingsData { AutoHidePhysicalControllers = false });
            using var reader = new StringReader(writer.ToString());
            var settings = (AppSettingsData)serializer.Deserialize(reader);
            Assert.False(settings.AutoHidePhysicalControllers);
        }

        [Theory]
        [InlineData(true, true, true, VirtualControllerType.Xbox, true)]
        [InlineData(true, true, true, VirtualControllerType.PlayStation, true)]
        [InlineData(true, true, true, VirtualControllerType.Nintendo, true)]
        [InlineData(true, true, true, VirtualControllerType.Extended, true)]
        [InlineData(true, true, false, VirtualControllerType.Xbox, false)]
        [InlineData(true, false, true, VirtualControllerType.Xbox, false)]
        [InlineData(false, true, true, VirtualControllerType.Xbox, false)]
        [InlineData(true, true, true, VirtualControllerType.KeyboardMouse, false)]
        [InlineData(true, true, true, VirtualControllerType.Midi, false)]
        [InlineData(true, true, true, VirtualControllerType.Vr, false)]
        public void OnlyConnectedEnabledGameControllerSlotsQualify(bool created,
            bool enabled, bool connected, VirtualControllerType type, bool expected)
            => Assert.Equal(expected, InputService.IsAutomaticHideSlot(created, enabled, connected, type));

        [Theory]
        [InlineData(true, true, true, true, true)]
        [InlineData(false, true, true, true, false)]
        [InlineData(true, false, true, true, false)]
        [InlineData(true, true, false, true, false)]
        [InlineData(true, true, true, false, false)]
        public void PolicyRequiresAllSafetyGates(bool enabled, bool running,
            bool physical, bool online, bool expected)
            => Assert.Equal(expected, InputService.ShouldAutomaticallyHideController(
                enabled, running, physical, online, new[] { 1 }, slot => slot == 1));

        [Fact]
        public void ControllerStaysHiddenUntilItsLastActiveAssignmentStops()
        {
            var connected = new[] { true, true, false };
            bool Hide() => InputService.ShouldAutomaticallyHideController(
                true, true, true, true, new[] { 0, 1 },
                slot => (uint)slot < (uint)connected.Length && connected[slot]);

            Assert.True(Hide());
            connected[0] = false;
            Assert.True(Hide());
            connected[1] = false;
            Assert.False(Hide());
            connected[2] = true; // unrelated slot
            Assert.False(Hide());
        }

        [Theory]
        [InlineData(@"HID\VID_054C&PID_0CE6\7&1", true)]
        [InlineData(@"USB\VID_045E&PID_0B13\7&1", true)]
        [InlineData("web://VID_054C", false)]
        [InlineData("program://test-controller", false)]
        [InlineData(@"ROOT\VID_045E&PID_028E\1", false)]
        [InlineData(null, false)]
        public void AutomaticHidingRequiresAWindowsDeviceNode(string node, bool expected)
            => Assert.Equal(expected, InputService.IsPhysicalControllerNodePath(node));

        [Fact]
        public void UnassignedControllerIsNeverHidden()
            => Assert.False(InputService.ShouldAutomaticallyHideController(
                true, true, true, true, Array.Empty<int>(), _ => true));
    }
}
