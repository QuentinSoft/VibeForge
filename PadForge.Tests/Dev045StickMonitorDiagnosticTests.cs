using System;
using System.Text.Json;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.ViewModels;
using Xunit;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public sealed class Dev045StickMonitorDiagnosticTests
    {
        private static (int X, int Y) Axes(JsonElement data, string name)
        {
            var value = data.GetProperty(name);
            return (value.GetProperty("X").GetInt32(), value.GetProperty("Y").GetInt32());
        }

        [Fact]
        public void CaptureDistinguishesCalibrationDeviceCommandCombinedCommandAndDisplayedOutput()
        {
            var vm = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var item = vm.StickConfigs[0];
            item.CenterOffsetX = .01;
            item.MaxRangeXNeg = 100;
            var raw = new Gamepad { ThumbLX = short.MinValue, ThumbLY = 1928, ThumbRX = 700, ThumbRY = -800 };
            var device = new Gamepad { ThumbLX = -32766, ThumbLY = 0, ThumbRX = 123, ThumbRY = 456 };
            var combined = new Gamepad { ThumbLX = -32765, ThumbLY = 0, ThumbRX = 789, ThumbRY = -123 };
            vm.UpdateDeviceState(raw, device, combinedStickOutput: combined);
            string json = StickMonitorDiagnostic.Capture(item);
            using var doc = JsonDocument.Parse(json);
            var data = doc.RootElement;
            Assert.Equal("Combined slot command", data.GetProperty("DisplaySource").GetString());
            Assert.Equal((-32768, 1928), Axes(data, "Raw"));
            Assert.Equal((-32766, 0), Axes(data, "SelectedDeviceCommand"));
            Assert.Equal((-32765, 0), Axes(data, "CombinedSlotCommand"));
            Assert.Equal((-32765, 0), Axes(data, "DisplayedOutput"));
            Assert.Equal(.01, data.GetProperty("Calibration").GetProperty("CenterOffsetX").GetDouble(), 12);
            Assert.Equal((-32765, 1928), Axes(data.GetProperty("StatelessPreview"), "AfterCalibration"));
            Assert.True(data.TryGetProperty("Tuning", out _));
            Assert.False(data.TryGetProperty("DeviceGuid", out _));
            Assert.False(data.TryGetProperty("ProfileName", out _));
            Assert.Equal((short)-32765, item.RawX); // Capturing does not mutate live readout.
            using var rightDoc = JsonDocument.Parse(StickMonitorDiagnostic.Capture(vm.StickConfigs[1]));
            Assert.Equal((700, -800), Axes(rightDoc.RootElement, "Raw"));
            Assert.Equal((123, 456), Axes(rightDoc.RootElement, "SelectedDeviceCommand"));
            Assert.Equal((789, -123), Axes(rightDoc.RootElement, "CombinedSlotCommand"));
        }

        [Fact]
        public void ClearedLiveCommandDoesNotReusePreviousCombinedSampleAndPreviewMatchesReadout()
        {
            var vm = new PadViewModel(0) { OutputType = VirtualControllerType.Xbox, LinkStickTuning = false };
            var item = vm.StickConfigs[0];
            item.OutputShape = StickOutputShape.VerticalHybrid;
            item.PermanentEdgesEnabled = true;
            item.OuterWidthX = 38;
            var raw = new Gamepad { ThumbLX = short.MinValue, ThumbLY = 1928 };
            vm.UpdateDeviceState(raw, new Gamepad { ThumbLX = -32765 });
            vm.UpdateDeviceState(raw);
            using var doc = JsonDocument.Parse(StickMonitorDiagnostic.Capture(item));
            var data = doc.RootElement;
            Assert.Equal("Stateless preview", data.GetProperty("DisplaySource").GetString());
            Assert.Equal(JsonValueKind.Null, data.GetProperty("SelectedDeviceCommand").ValueKind);
            Assert.Equal(JsonValueKind.Null, data.GetProperty("CombinedSlotCommand").ValueKind);
            Assert.Equal(Axes(data, "DisplayedOutput"),
                Axes(data.GetProperty("StatelessPreview"), "AfterMaxOutput"));
        }

        [Fact]
        public void AStickWithoutAnySampleCannotProduceAMisleadingCapture()
        {
            var item = new StickConfigItem(0, "Left") { SupportsOutputShape = true };
            Assert.Throws<InvalidOperationException>(() => StickMonitorDiagnostic.Capture(item));
        }
    }
}
