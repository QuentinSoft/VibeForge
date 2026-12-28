using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PadForge.Common.Input;
using PadForge.Resources.Strings;
using PadForge.ViewModels;

namespace PadForge.Views;

public partial class SettingsPage
{
    internal sealed record ControllerLightTarget(PadViewModel Pad, Guid DeviceId, string Label);

    private readonly HashSet<INotifyCollectionChanged> _controllerLightRosters = new();
    private readonly HashSet<PadViewModel.MappedDeviceInfo> _controllerLightMappings = new();
    private static readonly string[] ControllerLightMappingProperties =
    {
        nameof(PadViewModel.MappedDeviceInfo.InstanceGuid), nameof(PadViewModel.MappedDeviceInfo.Name),
        nameof(PadViewModel.MappedDeviceInfo.IsOnline),
    };
    private bool _controllerLightRefreshQueued;

    internal static ControllerLightTarget[] GetControllerLightTargets(MainViewModel model)
    {
        if (model == null) return Array.Empty<ControllerLightTarget>();
        var targets = new List<ControllerLightTarget>();
        foreach (var pad in model.Pads)
        {
            foreach (var mapped in pad.MappedDevices)
            {
                var device = model.Devices.FindByGuid(mapped.InstanceGuid);
                if (!IsControllerLightDevice(device) || pad.PeekDeviceConfig(mapped.InstanceGuid) == null)
                    continue;

                string label = $"{mapped.Name} · {pad.SlotLabel}";
                if (!mapped.IsOnline) label += $" · {Strings.Instance.Common_Offline}";
                targets.Add(new(pad, mapped.InstanceGuid, label));
            }
        }

        // The same retail name can occur twice in one slot. Use the existing
        // Devices identity so neither selecting nor applying depends on the name.
        var ambiguous = targets.GroupBy(t => t.Label).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        return targets.Select(t => ambiguous.Contains(t.Label)
            ? t with { Label = $"{t.Label} · {model.Devices.FindByGuid(t.DeviceId).ScriptId}" }
            : t).ToArray();
    }

    private static bool IsControllerLightDevice(DeviceRowViewModel device)
        // Match the physical DS4/DS5 lightbar routes in UserEffectsDispatcher.
        // A guide/player LED or a virtual controller is not an RGB lightbar.
        => device is { IsInternalVirtual: false, VendorId: 0x054C,
                       ProductId: 0x05C4 or 0x09CC or 0x0BA0 or 0x0CE6 or 0x0DF2 };

    private static DeviceSlotConfig ResolveControllerLightConfig(MainViewModel model, ControllerLightTarget target)
        => model != null && target != null && model.Pads.Contains(target.Pad)
           && IsControllerLightDevice(model.Devices.FindByGuid(target.DeviceId))
           && target.Pad.MappedDevices.Any(d => d.InstanceGuid == target.DeviceId)
            ? target.Pad.PeekDeviceConfig(target.DeviceId) : null;

    internal static bool EditControllerLight(MainViewModel model, ControllerLightTarget target, Func<Color, Color?> pick)
    {
        var config = ResolveControllerLightConfig(model, target);
        if (config == null) return false;

        string profileId = SettingsManager.ActiveProfileId;
        var initial = Color.FromRgb(config.LightbarRed, config.LightbarGreen, config.LightbarBlue);
        // A modal picker still pumps the UI dispatcher. Do not write to a
        // different profile, reassigned device, or replacement config after it closes.
        if (pick(initial) is not Color color || profileId != SettingsManager.ActiveProfileId
            || !ReferenceEquals(config, ResolveControllerLightConfig(model, target)))
            return false;

        if (config.LightbarMode == LightbarMode.Static && initial == Color.FromRgb(color.R, color.G, color.B))
            return false;

        config.LightbarRed = color.R;
        config.LightbarGreen = color.G;
        config.LightbarBlue = color.B;
        config.LightbarMode = LightbarMode.Static;
        // Settings does not change PadPage's selected device. Its active-config
        // autosave event may therefore be for another controller; mark dirty explicitly.
        target.Pad.ConfigItemDirtyCallback?.Invoke();
        return true;
    }

    private void ControllerLightTarget_Loaded(object sender, RoutedEventArgs e) => RefreshControllerLightTargets();

    private void ControllerLightTarget_Unloaded(object sender, RoutedEventArgs e) => WatchControllerLightRosters(null);

    private void ControllerLightTarget_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (ControllerLightTargetPicker?.IsVisible == true) RefreshControllerLightTargets();
        else WatchControllerLightRosters(null);
    }

    private void ControllerLightTarget_DropDownOpened(object sender, EventArgs e) => RefreshControllerLightTargets();

    private void ControllerLightTarget_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ControllerLightColorButton != null)
            ControllerLightColorButton.IsEnabled = ControllerLightTargetPicker?.SelectedItem is ControllerLightTarget;
    }

    private void ControllerLightColor_Click(object sender, RoutedEventArgs e)
    {
        var owner = Window.GetWindow(this);
        if (ControllerLightTargetPicker.SelectedItem is ControllerLightTarget target)
        {
            string title = $"{Strings.Instance.Settings_ControllerLightColor} — {target.Label}";
            if (EditControllerLight(owner?.DataContext as MainViewModel, target,
                color => RgbColorDialog.ShowPicker(owner, title, color)))
            {
                // This assignment may not be the Pad page's active config,
                // so its LightbarMode notification might not reach InputService.
                InputService?.SyncAudioBassDetector();
            }
        }
        RefreshControllerLightTargets();
    }

    private void RefreshControllerLightTargets()
    {
        if (ControllerLightTargetPicker is not { IsLoaded: true, IsVisible: true } picker) return;
        var model = Window.GetWindow(this)?.DataContext as MainViewModel;
        WatchControllerLightRosters(model);
        var choices = GetControllerLightTargets(model);
        if (picker.ItemsSource is not ControllerLightTarget[] previous || !previous.SequenceEqual(choices))
        {
            var selected = picker.SelectedItem as ControllerLightTarget;
            picker.ItemsSource = choices;
            // Never silently retarget another controller after a disconnect or unassign.
            picker.SelectedItem = selected == null ? null
                : choices.FirstOrDefault(t => t.Pad == selected.Pad && t.DeviceId == selected.DeviceId);
        }
        picker.IsEnabled = choices.Length != 0;
        ControllerLightEmpty.Visibility = choices.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void WatchControllerLightRosters(MainViewModel model)
    {
        var rosters = new HashSet<INotifyCollectionChanged>();
        var mappings = new HashSet<PadViewModel.MappedDeviceInfo>();
        if (model != null)
        {
            rosters.Add(model.Pads);
            rosters.Add(model.Devices.Devices);
            foreach (var pad in model.Pads)
            {
                rosters.Add(pad.MappedDevices);
                mappings.UnionWith(pad.MappedDevices);
            }
        }
        foreach (var old in _controllerLightRosters.Except(rosters))
            CollectionChangedEventManager.RemoveHandler(old, ControllerLightRosterChanged);
        foreach (var next in rosters.Except(_controllerLightRosters))
            CollectionChangedEventManager.AddHandler(next, ControllerLightRosterChanged);
        _controllerLightRosters.Clear();
        _controllerLightRosters.UnionWith(rosters);

        // The input service updates roster entries in place on reconnect and re-key.
        foreach (var old in _controllerLightMappings.Except(mappings))
            foreach (string property in ControllerLightMappingProperties)
                PropertyChangedEventManager.RemoveHandler(old, ControllerLightMappingChanged, property);
        foreach (var next in mappings.Except(_controllerLightMappings))
            foreach (string property in ControllerLightMappingProperties)
                PropertyChangedEventManager.AddHandler(next, ControllerLightMappingChanged, property);
        _controllerLightMappings.Clear();
        _controllerLightMappings.UnionWith(mappings);
    }

    private void ControllerLightRosterChanged(object sender, NotifyCollectionChangedEventArgs e)
        => QueueControllerLightRefresh();

    private void ControllerLightMappingChanged(object sender, PropertyChangedEventArgs e)
        => QueueControllerLightRefresh();

    private void QueueControllerLightRefresh()
    {
        if (_controllerLightRefreshQueued) return;
        _controllerLightRefreshQueued = true;
        // InputService populates the per-device config just after updating
        // MappedDevices; wait for its current UI pass to complete.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _controllerLightRefreshQueued = false;
            RefreshControllerLightTargets();
        }));
    }
}
