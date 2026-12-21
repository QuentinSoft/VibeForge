using System;
using PadForge.Common.Input.Telemetry;
using PadForge.Common.Input.Twitch;
using PadForge.Common.Telemetry;
using PadForge.Services;
using PadForge.ViewModels;
using Xunit;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public sealed class VibeForgeLocalOnlyTests
    {
        [Fact]
        public void RetiredServicesCannotBeEnabledByLegacySettings()
        {
            GameTelemetryRuntime.Enabled = true;
            TwitchChatRuntime.Enabled = true;
            VoiceMacroService.Enabled = true;

            Assert.False(GameTelemetryRuntime.Enabled);
            Assert.False(TwitchChatRuntime.Enabled);
            Assert.False(VoiceMacroService.Enabled);
            Assert.Null(VoiceMacroService.Start());
            Assert.False(VoiceMacroService.PadMicWanted(Guid.NewGuid()));

            TelemetryHub.RequestActive();
            Assert.False(TelemetryHub.TryGetCurrent(out _));
        }

        [Theory]
        [InlineData(nameof(DashboardViewModel.EnableWebController))]
        [InlineData(nameof(DashboardViewModel.EnableRemoteLink))]
        [InlineData(nameof(DashboardViewModel.EnableGameModServer))]
        [InlineData(nameof(DashboardViewModel.EnableGameTelemetry))]
        [InlineData(nameof(DashboardViewModel.EnableTwitchChat))]
        [InlineData(nameof(DashboardViewModel.EnableAutomation))]
        [InlineData(nameof(DashboardViewModel.EnablePlugins))]
        [InlineData(nameof(DashboardViewModel.EnableDsuMotionServer))]
        public void LegacyDashboardSwitchCannotStartRetiredFeature(string property)
        {
            var vm = new DashboardViewModel();
            var prop = typeof(DashboardViewModel).GetProperty(property);
            Assert.NotNull(prop);
            prop.SetValue(vm, true);
            Assert.False((bool)prop.GetValue(vm));
        }
    }
}
