using System;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using PadForge.Common;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;
using PadForge.Services;
using PadForge.ViewModels;
using Xunit;

namespace PadForge.Tests
{
    [Collection("SettingsManagerStatics")]
    public class Dev029RocketLeagueProfileTests
    {
        [Fact]
        public void BuiltInChoicesAreAvailableWithoutCreatingHardwareSpecificProfiles()
        {
            var vm = new SettingsViewModel();
            var own = new ProfileListItem { Id = "my-profile", Name = "My setup" };
            vm.ProfileItems.Add(own);
            Assert.Single(vm.ProfileItems);
            Assert.Equal(4, vm.TuningProfileChoices.Count);
            var definitions = RocketLeagueProfileCatalog.All;
            Assert.Equal(3, definitions.Count);
            Assert.Equal(3, definitions.Select(d => d.Id).Distinct().Count());
            foreach (var definition in definitions)
            {
                Assert.True(Guid.TryParseExact(definition.Id, "N", out _));
                var placeholder = Assert.Single(vm.TuningProfileChoices, p => p.Id == definition.Id);
                Assert.True(vm.IsRocketLeagueTemplate(placeholder));
                Assert.DoesNotContain(placeholder, vm.ProfileItems);
            }

            // After first use (including a later load from disk), the real
            // profile replaces the placeholder, retaining the user's name.
            var saved = new ProfileListItem { Id = definitions[0].Id, Name = "My edited RL setup" };
            vm.ProfileItems.Add(saved);
            Assert.Same(saved, Assert.Single(vm.TuningProfileChoices, p => p.Id == saved.Id));
            Assert.False(vm.IsRocketLeagueTemplate(saved));
            Assert.Equal(4, vm.TuningProfileChoices.Count);
            vm.ProfileItems.Remove(saved);
            Assert.True(vm.IsRocketLeagueTemplate(Assert.Single(vm.TuningProfileChoices, p => p.Id == saved.Id)));
            Assert.Same(own, Assert.Single(vm.ProfileItems));
        }

        [Theory]
        [InlineData(0, 3, 4, false)]
        [InlineData(1, 5, 4, true)]
        [InlineData(2, 8, 8, false)]
        public void RecipesAreValidatedAndNeutralOutsideTheRequestedGeometry(int profile, double left, double right, bool hybrid)
        {
            var definition = RocketLeagueProfileCatalog.All[profile];
            var leftPreset = definition.CreateStickPreset(left: true);
            var rightPreset = definition.CreateStickPreset(left: false);
            Assert.Equal(left, leftPreset.DeadZoneX);
            Assert.Equal(left, leftPreset.DeadZoneY);
            Assert.Equal(right, rightPreset.DeadZoneX);
            Assert.Equal(right, rightPreset.DeadZoneY);
            Assert.Equal((int)(hybrid ? StickOutputShape.VerticalHybrid : StickOutputShape.Default), leftPreset.OutputShape);
            Assert.Equal((int)(hybrid ? DeadZoneShape.Axial : DeadZoneShape.ScaledRadial), leftPreset.DeadZoneShape);
            Assert.Equal((int)StickOutputShape.Default, rightPreset.OutputShape);
            Assert.Equal((int)DeadZoneShape.ScaledRadial, rightPreset.DeadZoneShape);
            foreach (var p in new[] { leftPreset, rightPreset })
            {
                p.Validate();
                Assert.Equal(100, p.MaxOutput);
                Assert.Equal(100, p.GainX);
                Assert.Equal(100, p.GainY);
                Assert.Equal(0, p.SmoothingMs);
                Assert.Equal(0, p.JitterAmount);
                Assert.Equal(0, p.AntiSnapbackStrength);
                Assert.Equal(0, p.AntiDeadZoneX);
                Assert.Equal(0, p.AntiDeadZoneY);
                Assert.False(p.TemporaryEdgesEnabled);
                Assert.Equal(RadialResponseCurve.Linear, p.SensitivityCurveX);
                Assert.Equal(RadialResponseCurve.Linear, p.SensitivityCurveY);
            }
        }

        private static (ProfileData Profile, PadSetting Original, Guid First, Guid Second) Snapshot(VirtualControllerType type)
        {
            var original = new PadSetting
            {
                ButtonA = "1",
                LeftThumbCenterOffsetX = "2.5",
                LeftThumbMaxRangeX = "91",
                LeftThumbOutputInvertY = "1",
                LeftThumbBoundaryMap = "calibration-data",
                LeftThumbDeadZoneX = "12",
                LeftThumbAntiDeadZoneX = "9",
                LeftThumbSmoothingMs = "20",
                RightTriggerDeadZone = "11",
                LinkStickTuning = "1",
            };
            original.UpdateChecksum();
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            return (new ProfileData
            {
                Name = "Existing configuration",
                SlotCreated = new[] { true, true },
                SlotEnabled = new[] { true, false },
                SlotControllerTypes = new[] { (int)type, (int)VirtualControllerType.Xbox },
                SlotMappingSets = new[] { new MappingSet(), new MappingSet() },
                PadSettings = new[] { original },
                Entries = new[]
                {
                    new ProfileEntry { InstanceGuid = first, MapTo = 0, PadSettingChecksum = original.PadSettingChecksum },
                    new ProfileEntry { InstanceGuid = second, MapTo = 1, PadSettingChecksum = original.PadSettingChecksum }
                }
            }, original, first, second);
        }

        [Theory]
        [InlineData(VirtualControllerType.Xbox)]
        [InlineData(VirtualControllerType.PlayStation)]
        public void MaterializationRetunesOnlyTheSelectedAssignmentAndSurvivesPersistence(VirtualControllerType type)
        {
            var (snapshot, original, first, second) = Snapshot(type);
            var definition = RocketLeagueProfileCatalog.All[1];
            string before = original.PadSettingChecksum;
            var mappings = snapshot.SlotMappingSets;
            Assert.True(definition.TryApplyToSnapshot(snapshot, 0, first));

            Assert.Equal(before, original.PadSettingChecksum);
            Assert.Equal("12", original.LeftThumbDeadZoneX);
            Assert.Same(mappings, snapshot.SlotMappingSets);
            Assert.Equal(before, snapshot.Entries[1].PadSettingChecksum);
            Assert.Equal(second, snapshot.Entries[1].InstanceGuid);
            Assert.Equal(new[] { true, false }, snapshot.SlotEnabled);
            var tuned = Assert.Single(snapshot.PadSettings, p => p.PadSettingChecksum == snapshot.Entries[0].PadSettingChecksum);
            Assert.NotSame(original, tuned);
            Assert.NotEqual(before, tuned.PadSettingChecksum);
            Assert.Equal(tuned.ComputeChecksum(), tuned.PadSettingChecksum);
            Assert.Equal("5", tuned.LeftThumbDeadZoneX);
            Assert.Equal("4", tuned.RightThumbDeadZoneX);
            Assert.Equal(((int)StickOutputShape.VerticalHybrid).ToString(), tuned.LeftThumbOutputShape);
            Assert.Equal("0", tuned.RightThumbOutputShape);
            Assert.Equal("0", tuned.LeftThumbAntiDeadZoneX);
            Assert.Equal("0", tuned.LeftThumbSmoothingMs);
            Assert.Equal("0", tuned.LinkStickTuning);
            Assert.Equal(original.ButtonA, tuned.ButtonA);
            Assert.Equal(original.LeftThumbCenterOffsetX, tuned.LeftThumbCenterOffsetX);
            Assert.Equal(original.LeftThumbMaxRangeX, tuned.LeftThumbMaxRangeX);
            Assert.Equal(original.LeftThumbOutputInvertY, tuned.LeftThumbOutputInvertY);
            Assert.Equal(original.LeftThumbBoundaryMap, tuned.LeftThumbBoundaryMap);
            Assert.Equal(original.RightTriggerDeadZone, tuned.RightTriggerDeadZone);

            var serializer = new XmlSerializer(typeof(ProfileData));
            using var stream = new MemoryStream();
            serializer.Serialize(stream, snapshot);
            stream.Position = 0;
            var loaded = (ProfileData)serializer.Deserialize(stream);
            var restored = Assert.Single(loaded.PadSettings, p => p.PadSettingChecksum == loaded.Entries[0].PadSettingChecksum);
            Assert.Equal(tuned.LeftThumbOutputShape, restored.LeftThumbOutputShape);
            Assert.Equal(tuned.LeftThumbDeadZoneX, restored.LeftThumbDeadZoneX);
            Assert.Equal(before, loaded.Entries[1].PadSettingChecksum);
        }

        [Fact]
        public void UnsupportedOrUnassignedDevicesDoNotMutateTheSnapshot()
        {
            var definition = RocketLeagueProfileCatalog.All[0];
            var (unsupported, original, first, _) = Snapshot(VirtualControllerType.Nintendo);
            Assert.False(definition.TryApplyToSnapshot(unsupported, 0, first));
            Assert.Single(unsupported.PadSettings);
            Assert.Equal(original.PadSettingChecksum, unsupported.Entries[0].PadSettingChecksum);

            var (supported, _, mapped, _) = Snapshot(VirtualControllerType.Xbox);
            Assert.False(definition.TryApplyToSnapshot(supported, 0, Guid.Empty));
            Assert.False(definition.TryApplyToSnapshot(supported, 0, Guid.NewGuid()));
            Assert.False(definition.TryApplyToSnapshot(supported, 1, mapped));
            Assert.Single(supported.PadSettings);
        }

        [Fact]
        public void CreationUsesTheNormalSavedProfileAndManualSwitchPath()
        {
            var input = ExtrasPageTests.RepoText("PadForge.App", "Services", "InputService.cs");
            var window = ExtrasPageTests.RepoText("PadForge.App", "MainWindow.xaml.cs");
            var page = ExtrasPageTests.RepoText("PadForge.App", "Views", "PadPage.xaml");
            Assert.Contains("if (!definition.TryApplyToSnapshot(snapshot, slot, device)) return null;", input);
            Assert.Contains("snapshot.ExecutableNames = string.Empty;", input);
            Assert.Contains("SettingsManager.Profiles.Add(snapshot);", input);
            Assert.Contains("ActivateTuningProfileChoice(profile)", window);
            Assert.Contains("ActivateProfileFromSwitcher(item);", window);
            Assert.Contains("ItemsSource=\"{Binding TuningProfileChoices}\"", page);
            Assert.Contains("SelectedItem=\"{Binding ActiveTuningProfile, Mode=OneWay}\"", page);
        }
    }
}
