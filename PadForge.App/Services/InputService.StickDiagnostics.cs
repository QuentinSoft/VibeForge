using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Data;

namespace PadForge.Services
{
    internal sealed record StickTraceTarget(UserDevice Device, UserSetting Assignment)
    {
        public string Label => $"{Device.ResolvedName ?? "Gamepad"} • Slot {Assignment.MapTo + 1}";
    }

    public partial class InputService
    {
        // Only standard-layout gamepads with a live assignment. The physical
        // raw coordinate convention matches the existing stick preview.
        // The diagnostics control is on the UI thread. Refuse stale selections,
        // profile edits, shared settings or mapping transitions rather than
        // applying a measurement to a different device/profile.
        internal long ApplyStickCalibration(StickTraceTarget target, PadSetting profile, long revision,
            StickCalibration correction, bool right)
        {
            if (target == null || profile == null || correction == null || VmMappingsStale || SuppressMappingEditPush)
                throw new InvalidOperationException("Controller mapping is changing. Refresh and calibrate again.");
            if (!StickTraceTargets().Any(t => ReferenceEquals(t.Assignment, target.Assignment) &&
                ReferenceEquals(t.Device, target.Device)) ||
                !ReferenceEquals(target.Assignment.GetPadSetting(), profile) || profile.GetGamepadTuningRevision() != revision)
                throw new InvalidOperationException("Device or profile changed. Repeat calibration.");
            int slot = target.Assignment.MapTo;
            if (slot < 0 || slot >= _mainVm.Pads.Count)
                throw new InvalidOperationException("The controller slot changed.");
            var vm = _mainVm.Pads[slot];
            if (vm.SelectedMappedDevice?.InstanceGuid != target.Device.InstanceGuid)
                throw new InvalidOperationException("Select this device in its controller slot before applying.");
            var assignments = SettingsManager.UserSettings;
            lock (assignments.SyncRoot)
                if (assignments.Items.Any(a => a != null && !ReferenceEquals(a, target.Assignment) &&
                    ReferenceEquals(a.GetPadSetting(), profile)))
                    throw new InvalidOperationException("This configuration is shared by multiple assignments. Use a separate device profile first.");
            using (InputManager.BeginGamepadTuningEdit(profile))
                correction.Write(profile, right);
            LoadPadSettingIntoViewModel(vm, profile, target.Device.InstanceGuid);
            SaveViewModelToPadSetting(vm, target.Device.InstanceGuid, syncMappings: false);
            _settingsService?.MarkDirty();
            return profile.GetGamepadTuningRevision();
        }

        internal StickTraceTarget[] StickTraceTargets()
        {
            if (_inputManager?.IsRunning != true || !RowsAreCurrent()) return Array.Empty<StickTraceTarget>();
            var devices = SettingsManager.UserDevices;
            var settings = SettingsManager.UserSettings;
            if (devices == null || settings == null || !Monitor.TryEnter(devices.SyncRoot)) return Array.Empty<StickTraceTarget>();
            UserDevice[] rows;
            try { rows = devices.Items.ToArray(); }
            finally { Monitor.Exit(devices.SyncRoot); }
            if (!Monitor.TryEnter(settings.SyncRoot)) return Array.Empty<StickTraceTarget>();
            UserSetting[] assignments;
            try { assignments = settings.Items.ToArray(); }
            finally { Monitor.Exit(settings.SyncRoot); }
            var result = new List<StickTraceTarget>();
            foreach (var row in rows)
            {
                if (row == null || !row.IsOnline || row.CapType != InputDeviceType.Gamepad ||
                    row.InputState?.Axis == null || IsVirtualOrShadowDevice(row)) continue;
                foreach (var a in assignments)
                {
                    if (a == null || a.InstanceGuid != row.InstanceGuid ||
                        (uint)a.MapTo >= InputManager.MaxPads || a.GetPadSetting() == null ||
                        !SettingsManager.SlotEnabled[a.MapTo] ||
                        !_inputManager.IsConnectedGameControllerOutput(a.MapTo)) continue;
                    result.Add(new(row, a));
                }
            }
            return result.ToArray();
        }
    }
}
