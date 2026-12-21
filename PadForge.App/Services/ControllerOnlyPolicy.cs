using System;
using System.Collections.Generic;
using System.Linq;
using PadForge.Engine;
using PadForge.Engine.Common;
using PadForge.Engine.Data;
using PadForge.Engine.Menus;
using PadForge.ViewModels;

namespace PadForge.Services
{
    // One policy for saved configuration, import, editor choices and runtime.
    // Keep the old enum values/XML shapes readable: never reuse an old keyboard
    // slot's numeric index or reinterpret its settings as gamepad settings.
    internal static class ControllerOnlyPolicy
    {
        internal static bool DesktopMappingEnabled => false;

        // New outputs are conventional controllers only. MIDI and VR remain
        // readable/runnable for existing profiles; never reinterpret their slots.
        internal static bool AllowsNewController(VirtualControllerType type)
            => type is VirtualControllerType.Xbox or VirtualControllerType.PlayStation
                or VirtualControllerType.Nintendo or VirtualControllerType.Extended;

        internal static bool AllowsOutput(VirtualControllerType type)
            => AllowsNewController(type) || type is VirtualControllerType.Midi or VirtualControllerType.Vr;

        internal static bool AllowsDevice(UserDevice device)
            => device != null && device.CapType is not
                (InputDeviceType.Keyboard or InputDeviceType.Mouse or InputDeviceType.AnalogKeyboard
                or InputDeviceType.LogitechGKeys or InputDeviceType.KeyboardScreenKeys
                or InputDeviceType.ConsumerControl or InputDeviceType.Touchpad or InputDeviceType.Tablet
                or InputDeviceType.HandheldButtons);

        internal static bool AllowsDescriptor(string descriptor)
        {
            if (string.IsNullOrWhiteSpace(descriptor)) return true;
            var value = descriptor.Trim();
            // Descriptor modifiers precede Axis/POV etc.; don't reject
            // ordinary controller buttons or touchpad/gyro descriptors.
            return !value.StartsWith("Mouse", StringComparison.OrdinalIgnoreCase)
                && !value.StartsWith("Wheel Travel", StringComparison.OrdinalIgnoreCase)
                && !value.StartsWith("Keyboard", StringComparison.OrdinalIgnoreCase)
                && !value.StartsWith("Key ", StringComparison.OrdinalIgnoreCase)
                && !value.StartsWith("Kbm", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool AllowsAction(MacroActionType type)
            => type is not (MacroActionType.KeyPress or MacroActionType.KeyRelease
                or MacroActionType.RepeatKeyWhileHeld or MacroActionType.ToggleKey or MacroActionType.TextBlock
                or MacroActionType.MouseMove or MacroActionType.MouseScroll or MacroActionType.MouseButtonPress
                or MacroActionType.MouseButtonRelease or MacroActionType.ToggleMouseButton
                or MacroActionType.MouseWheelTap or MacroActionType.MouseNudge or MacroActionType.MouseRecenter
                or MacroActionType.MouseFixPosition or MacroActionType.MouseLimitRegion
                or MacroActionType.MoveMouseToScreenPosition or MacroActionType.CenterMouseSteering
                or MacroActionType.ShowKeyboardScreen or MacroActionType.KeyboardScreenMode
                or MacroActionType.PanKeyboardScreen or MacroActionType.SetKeyColors or MacroActionType.ClearKeyColors
                or MacroActionType.PointerModeCycle or MacroActionType.PointerModeSet
                or MacroActionType.CycleTapList);

        private static bool Blocked(string guid, HashSet<Guid> removed)
            => Guid.TryParse(guid, out var parsed) && removed.Contains(parsed);

        private static HashSet<int> KeyboardSlots(int[] types)
        {
            var slots = new HashSet<int>();
            if (types != null)
                for (int i = 0; i < types.Length; i++)
                    if (types[i] == (int)VirtualControllerType.KeyboardMouse) slots.Add(i);
            return slots;
        }

        internal static bool IsKeyboardOnly(ProfileData profile)
        {
            if (profile?.SlotCreated == null || profile.SlotControllerTypes == null) return false;
            var slots = Enumerable.Range(0, profile.SlotCreated.Length)
                .Where(i => profile.SlotCreated[i]).ToArray();
            return slots.Length > 0 && slots.All(i => i < profile.SlotControllerTypes.Length
                && profile.SlotControllerTypes[i] == (int)VirtualControllerType.KeyboardMouse);
        }

        private static void ClearSlots(HashSet<int> slots, bool[] created, bool[] enabled,
            int[] types, MappingSet[] mappings)
        {
            foreach (int i in slots)
            {
                if (created != null && i < created.Length) created[i] = false;
                if (enabled != null && i < enabled.Length) enabled[i] = false;
                if (types != null && i < types.Length) types[i] = (int)VirtualControllerType.Xbox;
                if (mappings != null && i < mappings.Length) mappings[i] = null;
            }
        }

        private static void CleanMappings(MappingSet[] sets, HashSet<Guid> removed)
        {
            if (sets == null) return;
            foreach (var set in sets)
            {
                if (set == null) continue;
                set.Rows?.RemoveAll(row => row == null || !AllowsDescriptor(row.Target));
                if (set.Rows != null)
                    foreach (var row in set.Rows)
                        row.Sources?.RemoveAll(source => source == null
                            || !AllowsDescriptor(source.Descriptor) || !AllowsDescriptor(source.Kind)
                            || Blocked(source.DeviceGuid, removed) || Blocked(source.DescriptorDeviceGuid, removed)
                            || Blocked(source.ParamUpDeviceGuid, removed) || Blocked(source.ParamDownDeviceGuid, removed)
                            || Blocked(source.ParamModifierDeviceGuid, removed) || Blocked(source.ParamTravelSteerDeviceGuid, removed));
                set.ShiftActivators?.RemoveAll(a => a == null
                    || !AllowsDescriptor(a.Descriptor) || !AllowsDescriptor(a.ChordSecondDescriptor)
                    || !AllowsDescriptor(a.CyclePrevDescriptor)
                    || Blocked(a.DeviceGuid, removed) || Blocked(a.ChordSecondDeviceGuid, removed)
                    || Blocked(a.CyclePrevDeviceGuid, removed));
                set.Menus?.RemoveAll(menu => menu == null || menu.Kind == MenuKind.Keyboard);
            }
        }

        private static MacroData[] CleanMacros(MacroData[] macros, HashSet<int> slots, HashSet<Guid> removed)
        {
            if (macros == null) return null;
            // Do not turn a mixed macro into a different sequence by deleting
            // individual actions. Retire the entire obsolete macro.
            return macros.Where(m => m != null && !slots.Contains(m.PadIndex)
                && !Blocked(m.TriggerDeviceGuid, removed)
                && (m.Actions?.All(a => a != null && AllowsAction(a.Type)) ?? true)).ToArray();
        }

        internal static HashSet<Guid> RemovedDevices(IEnumerable<UserDevice> devices)
            => devices == null ? new HashSet<Guid>() : devices
                .Where(d => d != null && !AllowsDevice(d)).Select(d => d.InstanceGuid).ToHashSet();

        internal static void CleanProfile(ProfileData profile, HashSet<Guid> removed)
        {
            if (profile == null) return;
            var slots = KeyboardSlots(profile.SlotControllerTypes);
            ClearSlots(slots, profile.SlotCreated, profile.SlotEnabled, profile.SlotControllerTypes, profile.SlotMappingSets);
            if (profile.Entries != null)
                profile.Entries = profile.Entries.Where(e => e != null && !slots.Contains(e.MapTo)
                    && !removed.Contains(e.InstanceGuid)).ToArray();
            CleanMappings(profile.SlotMappingSets, removed);
            profile.Macros = CleanMacros(profile.Macros, slots, removed);
            profile.KbmConfigs = null;
            profile.KeyboardMouseSlotOrder = null;
            profile.KeyboardScreenPicture = null;
        }

        internal static void CleanSettings(SettingsFileData data)
        {
            if (data == null) return;
            var removed = RemovedDevices(data.Devices);
            if (data.Devices != null) data.Devices = data.Devices.Where(AllowsDevice).ToArray();
            var app = data.AppSettings;
            var active = data.Profiles?.FirstOrDefault(p => p != null && p.Id == app?.ActiveProfileId);
            var activeSlots = KeyboardSlots(active != null ? active.SlotControllerTypes : app?.SlotControllerTypes);
            if (data.Settings != null)
                data.Settings = data.Settings.Where(e => e != null && !removed.Contains(e.InstanceGuid)
                    && !activeSlots.Contains(e.MapTo)).ToArray();
            foreach (int slot in activeSlots)
                if (data.SlotMappingSets != null && slot < data.SlotMappingSets.Length)
                    data.SlotMappingSets[slot] = null;
            CleanMappings(data.SlotMappingSets, removed);
            data.Macros = CleanMacros(data.Macros, activeSlots, removed);
            if (data.Profiles != null)
            {
                data.Profiles = data.Profiles.Where(p => p != null && !IsKeyboardOnly(p)).ToArray();
                foreach (var p in data.Profiles) CleanProfile(p, removed);
            }
            if (app == null) return;
            ClearSlots(KeyboardSlots(app.SlotControllerTypes), app.SlotCreated, app.SlotEnabled, app.SlotControllerTypes, null);
            CleanProfile(app.DefaultProfileSnapshot, removed);
            app.GlobalMacros = app.GlobalMacros?.Where(m => m != null
                && (m.TriggerEntries?.All(e => e != null && !removed.Contains(e.DeviceInstanceGuid)) ?? true)
                && (string.IsNullOrEmpty(m.TargetProfileId) || (data.Profiles?.Any(p => p.Id == m.TargetProfileId) ?? false))).ToArray();
            app.KbmConfigs = null;
            app.KeyboardMouseSlotOrder = null;
            app.GKeysEnabled = false;
            app.AnalogKeyboardsEnabled = false;
            app.KeyboardScreensEnabled = false;
            app.KeyboardScreens = null;
            app.HandheldButtonsEnabled = false;
            app.HandheldButtons = null;
            app.ICadePads = null;
            if (active != null && !(data.Profiles?.Contains(active) ?? false)) app.ActiveProfileId = null;
        }

        internal static void CleanImportedProfile(ProfileData profile)
        {
            var devices = PadForge.Common.Input.SettingsManager.UserDevices;
            HashSet<Guid> removed;
            if (devices == null) removed = new HashSet<Guid>();
            else lock (devices.SyncRoot) removed = RemovedDevices(devices.Items);
            CleanProfile(profile, removed);
        }
    }
}
