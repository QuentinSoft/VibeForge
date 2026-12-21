using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using PadForge.Common;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Common;
using PadForge.Engine.Data;
using PadForge.ViewModels;

namespace PadForge.Services
{
    public partial class InputService
    {
        private const int AutomaticControllerHideCheckMs = 250;
        private const int AutomaticControllerHideRetryMs = 3000;
        private HashSet<Guid> _lastAutomaticControllerHides;
        private long _nextAutomaticControllerHideTick;
        private bool _automaticHidHideRetry;

        // A disabled/deleted slot or an in-progress/failed virtual device must
        // never be sufficient to hide its physical source.
        internal static bool IsAutomaticHideSlot(bool created, bool enabled,
            bool connected, VirtualControllerType type)
            => created && enabled && connected
                && type is VirtualControllerType.Xbox or VirtualControllerType.PlayStation
                    or VirtualControllerType.Nintendo or VirtualControllerType.Extended;

        // The resolver is supplied by the UI-side policy, not the input polling
        // path. The pure condition also lets the tests exercise one-to-many
        // assignments without creating kernel virtual devices.
        internal static bool ShouldAutomaticallyHideController(bool automaticEnabled,
            bool engineRunning, bool eligiblePhysicalController, bool online,
            IEnumerable<int> assignedSlots, Func<int, bool> slotIsActive)
            => automaticEnabled && engineRunning && eligiblePhysicalController && online
                && assignedSlots != null && assignedSlots.Any(slotIsActive);

        internal static bool IsPhysicalControllerNodePath(string node)
            => HidHideController.IsDeviceNodeId(node) &&
                (node.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase)
                 || node.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase)
                 || node.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase)
                 || node.StartsWith(@"BTHLEDEVICE\", StringComparison.OrdinalIgnoreCase)
                 || node.StartsWith(@"XUSB\", StringComparison.OrdinalIgnoreCase));

        private HashSet<Guid> GetAutomaticControllerHides(UserDevice[] snapshot)
        {
            var result = new HashSet<Guid>();
            var manager = _inputManager;
            if (!_mainVm.Settings.EnableInputHiding || !_mainVm.Settings.AutoHidePhysicalControllers
                || manager == null || !manager.IsRunning || !manager.VirtualControllersEnabled
                || Volatile.Read(ref _stopped) != 0 || !RowsAreCurrent())
                return result;

            // At most MaxPads slots. Compute once, then use membership for
            // each assignment rather than touching a virtual device per row.
            var active = new bool[InputManager.MaxPads];
            bool any = false;
            for (int i = 0; i < active.Length; i++)
            {
                active[i] = IsAutomaticHideSlot(SettingsManager.SlotCreated[i],
                    SettingsManager.SlotEnabled[i], manager.IsConnectedGameControllerOutput(i),
                    manager.SlotControllerTypes[i]);
                any |= active[i];
            }

            if (!any) return result;
            foreach (var ud in snapshot)
            {
                if (ud == null || !ud.IsOnline || !SettingsService.IsControllerClassDevice(ud)
                    || string.IsNullOrEmpty(ud.DevicePath) || !DeviceRowViewModel.HidHideCanCloakPath(ud.DevicePath)
                    || IsVirtualOrShadowDevice(ud) || ServedByPadForgeDriver(ud))
                    continue;

                // Only real Windows HID paths or XInput device identities.
                // Never use a web/test/aggregate source or a blind VID/PID
                // match for an arbitrary logical device.
                var id = HidHideController.DevicePathToInstanceId(ud.DevicePath);
                if (!IsPhysicalControllerNodePath(id)
                    && !XInputSlotIdentity.TryParseSlot(ud.DevicePath, out _))
                    continue;

                if (ShouldAutomaticallyHideController(true, true, true, ud.IsOnline,
                    SettingsManager.GetAssignedSlots(ud.InstanceGuid),
                    i => (uint)i < (uint)active.Length && active[i]))
                    result.Add(ud.InstanceGuid);
            }
            return result;
        }

        private void TickAutomaticControllerHiding()
        {
            long now = Environment.TickCount64;
            if (now < _nextAutomaticControllerHideTick || _deviceHidingApplying) return;
            _nextAutomaticControllerHideTick = now + AutomaticControllerHideCheckMs;

            if (!_mainVm.Settings.EnableInputHiding)
            {
                if (_automaticHidHideRetry)
                {
                    try { HidHideController.RemoveManagedDevices(); } catch { }
                    _automaticHidHideRetry = HidHideController.HasManagedDevices;
                    _nextAutomaticControllerHideTick = now + AutomaticControllerHideRetryMs;
                }
                return;
            }

            var devices = SettingsManager.UserDevices;
            if (devices == null) return;
            UserDevice[] snapshot;
            lock (devices.SyncRoot)
                snapshot = devices.Items.ToArray();

            var desired = GetAutomaticControllerHides(snapshot);
            if (_lastAutomaticControllerHides != null
                && _lastAutomaticControllerHides.SetEquals(desired) && !_automaticHidHideRetry) return;

            ApplyAutomaticDeviceHiding();
            if (_automaticHidHideRetry)
                _nextAutomaticControllerHideTick = now + AutomaticControllerHideRetryMs;
        }
    }
}
