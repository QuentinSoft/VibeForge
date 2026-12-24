using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using PadForge.Common;
using PadForge.Common.Input;
using PadForge.Engine;
using PadForge.Engine.Common;
using PadForge.Engine.Data;
using PadForge.ViewModels;

namespace PadForge.Services
{
    internal sealed record DiagnosticController(string Name, string Node, bool Online,
        bool VirtualLooking, bool DirectDriver, bool AssignedToLiveOutput, string Assignments);
    internal sealed record DiagnosticInventory(bool EngineRunning, bool RowsCurrent, bool AutomaticHiding,
        bool InputHidingEnabled, DiagnosticController[] Devices, string[] Outputs);

    public partial class InputService
    {
        // Called from the visible diagnostics window, not the input thread.
        // If enumeration holds the collection lock, defer to the next tick.
        // No driver IO, PnP walking or process enumeration under this lock.
        internal DiagnosticInventory CaptureControllerDiagnostics()
        {
            var manager = _inputManager;
            bool running = manager?.IsRunning == true;
            bool current = running && RowsAreCurrent();
            var devices = SettingsManager.UserDevices;
            UserDevice[] rows = Array.Empty<UserDevice>();
            if (devices != null)
            {
                if (!Monitor.TryEnter(devices.SyncRoot)) return null;
                try { rows = devices.Items.ToArray(); }
                finally { Monitor.Exit(devices.SyncRoot); }
            }

            var live = new bool[InputManager.MaxPads];
            var outputs = new List<string>();
            var vcs = manager?.GetVirtualControllers();
            for (int i = 0; i < live.Length; i++)
            {
                if (!SettingsManager.SlotCreated[i]) continue;
                var type = manager?.SlotControllerTypes[i];
                var vc = vcs != null && i < vcs.Length ? vcs[i] : null;
                bool connected = running && vc?.IsConnected == true;
                live[i] = running && SettingsManager.SlotEnabled[i] && manager.IsConnectedGameControllerOutput(i);
                string backend = !connected ? "not connected" : vc.GetType().Name == "HMaestroVirtualController"
                    ? "HIDMaestro" : vc.GetType().Name;
                outputs.Add($"Slot {i + 1}: {type?.ToString() ?? "unknown"} • {backend}" +
                    (SettingsManager.SlotEnabled[i] ? "" : " • disabled in profile"));
            }

            var result = new List<DiagnosticController>();
            foreach (UserDevice row in rows)
            {
                if (row == null || !SettingsService.IsControllerClassDevice(row)) continue;
                string path = row.DevicePath;
                string node = HidHideController.DevicePathToInstanceId(path);
                bool exactNode = IsPhysicalControllerNodePath(node);
                bool virtualLooking = IsVirtualOrShadowDevice(row);
                bool directDriver = ServedByPadForgeDriver(row);
                bool xinput = !string.IsNullOrEmpty(path) && XInputSlotIdentity.TryParseSlot(path, out _);
                if (!exactNode && !xinput && !virtualLooking && !directDriver) continue;
                int[] slots = SettingsManager.GetAssignedSlots(row.InstanceGuid)?.Where(i => (uint)i < (uint)live.Length).Distinct().ToArray() ?? Array.Empty<int>();
                string assignment = slots.Length == 0 ? "unassigned" : "slot " + string.Join(", ", slots.Select(i => i + 1));
                result.Add(new DiagnosticController(row.ResolvedName ?? "Controller", exactNode ? node : null,
                    current && row.IsOnline, virtualLooking, directDriver,
                    current && row.IsOnline && slots.Any(i => live[i]), assignment));
            }
            return new DiagnosticInventory(running, current, _mainVm.Settings.AutoHidePhysicalControllers,
                _mainVm.Settings.EnableInputHiding, result.ToArray(), outputs.ToArray());
        }
    }

    // Read-only classification. An engine row and the driver's blacklist are
    // configuration evidence, not proof of what a particular game can see.
    internal static class ControllerDiagnostics
    {
        internal enum Cloak { Unknown, Inactive, NotListed, DirectEntry, RelatedEntry, Inverse }

        internal static string Assess(bool online, bool mapped, bool directDriver, bool virtualLooking,
            Cloak cloak, bool owned, bool knownPresent)
        {
            if (virtualLooking) return "Virtual-looking source: may be VibeForge itself or another remapper; identity is not confirmed.";
            if (directDriver) return "VibeForge driver source; ordinary HidHide visibility cannot be inferred.";
            if (online && mapped)
                return cloak switch
                {
                    Cloak.Inactive => "POSSIBLE DOUBLE INPUT: mapped virtual output is active, but HidHide is inactive.",
                    Cloak.NotListed => "POSSIBLE DOUBLE INPUT: mapped output is active; no matching HidHide entry was found.",
                    Cloak.Inverse => "CHECK VISIBILITY: HidHide uses inverse application cloaking; game access depends on its list.",
                    Cloak.DirectEntry => "Matching blacklist entry found; game visibility still depends on application exceptions.",
                    Cloak.RelatedEntry => "Related blacklist entry found; exact game visibility is unverified.",
                    _ => "CHECK VISIBILITY: mapped output is active, but the physical cloak could not be verified."
                };
            if (knownPresent && (cloak == Cloak.DirectEntry || cloak == Cloak.RelatedEntry))
                return owned ? "CHECK RESTORATION: VibeForge-owned blacklist entry remains without a mapped live output."
                    : "CHECK VISIBILITY: blacklist entry remains without a mapped live output; may be intentional.";
            return online ? "No mapped live output detected." : "Last-known source; current availability is unverified.";
        }

        private static readonly HashSet<string> Remappers = new(StringComparer.OrdinalIgnoreCase)
        {
            "DS4Windows", "DSX", "DualSenseX", "reWASD", "reWASDEngine", "InputMapper",
            "x360ce", "BetterJoy", "BetterJoyForCemu", "JoyToKey", "antimicrox", "steam"
        };

        internal static string ReadReport(DiagnosticInventory inventory)
        {
            var b = new StringBuilder("VibeForge controller connections — read-only snapshot\n");
            if (inventory == null) return b.AppendLine("Device enumeration busy; retry on the next refresh.").ToString();
            b.AppendLine(inventory.EngineRunning ? "Vibing engine: running" : "Vibing engine: stopped");
            if (!inventory.RowsCurrent) b.AppendLine("Live input inventory is unavailable; device rows below are last-known records.");
            b.AppendLine($"Input hiding: {(inventory.InputHidingEnabled ? "enabled" : "disabled")}; automatic hiding: {(inventory.AutomaticHiding ? "enabled" : "disabled")}");
            bool? active = null, inverse = null;
            HashSet<string> blacklist = null;
            try
            {
                if (HidHideController.TryProbe(out int error))
                {
                    if (HidHideController.TryGetActive(out bool a)) active = a;
                    if (HidHideController.TryGetInverse(out bool i)) inverse = i;
                    var listed = HidHideController.GetBlacklist();
                    if (listed != null) blacklist = new HashSet<string>(listed, StringComparer.OrdinalIgnoreCase);
                    b.AppendLine($"HidHide: active={active?.ToString() ?? "unknown"}, inverse={inverse?.ToString() ?? "unknown"}, blacklist count={blacklist?.Count.ToString() ?? "unknown"}");
                }
                else b.AppendLine($"HidHide: unavailable (Windows error {error}); visibility could not be verified.");
            }
            catch (Exception ex) { b.AppendLine("HidHide read failed: " + ex.GetType().Name); }

            b.AppendLine().AppendLine("VIRTUAL OUTPUTS");
            if (inventory.Outputs.Length == 0) b.AppendLine("No configured output slots.");
            foreach (string output in inventory.Outputs) b.AppendLine(output);

            b.AppendLine().AppendLine("CONTROLLER SOURCES");
            if (inventory.Devices.Length == 0) b.AppendLine("No known physical or virtual-looking controller sources.");
            foreach (var device in inventory.Devices)
            {
                bool exact = device.Node != null && blacklist?.Contains(device.Node) == true;
                bool related = false, owned = false, present = device.Online;
                if (device.Node != null)
                {
                    try
                    {
                        if (!present) present = HidHideController.IsInstancePresent(device.Node);
                        if (blacklist != null && !exact)
                            related = HidHideController.ChainInstanceIds(device.Node).Any(id => blacklist.Contains(id));
                        if (exact) owned = HidHideController.IsManagedDevice(device.Node);
                    }
                    catch { /* Unknown visibility stays unknown. */ }
                }
                Cloak cloak = active == false ? Cloak.Inactive :
                    active != true ? Cloak.Unknown : inverse == true ? Cloak.Inverse :
                    inverse != false || blacklist == null || device.Node == null ? Cloak.Unknown :
                    exact ? Cloak.DirectEntry : related ? Cloak.RelatedEntry : Cloak.NotListed;
                b.AppendLine($"{device.Name} • {(device.Online ? "online" : present ? "Windows node present" : "last known/offline")} • {device.Assignments} • HidHide: {cloak}");
                b.AppendLine("  " + Assess(device.Online, device.AssignedToLiveOutput, device.DirectDriver, device.VirtualLooking, cloak, owned, present));
            }

            b.AppendLine().AppendLine("OTHER INPUT SOFTWARE");
            var detected = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            bool processRead = false;
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    using (p)
                    {
                        try { if (Remappers.Contains(p.ProcessName)) detected.Add(p.ProcessName); }
                        catch { /* Process exited or denied access. */ }
                    }
                }
                processRead = true;
            }
            catch { }
            if (!processRead) b.AppendLine("Process inventory unavailable.");
            else if (detected.Count == 0) b.AppendLine("No known remapper process names detected (not an exhaustive check).");
            foreach (string name in detected)
                b.AppendLine(name.Equals("steam", StringComparison.OrdinalIgnoreCase)
                    ? "Steam is running. Check the game's Steam Input setting if duplicate input occurs."
                    : name + " is running. Check whether it is also remapping this controller.");
            b.AppendLine().AppendLine("If input is duplicated, compare physical and virtual controllers in Windows Game Controllers (joy.cpl), then check the game's selected input and any Steam Input/remapper settings.");
            b.AppendLine("If the physical controller is missing after Stop Vibing, check the HidHide status and reconnect the controller if needed. This panel never changes driver, device or application settings.");
            b.AppendLine("Blacklist and process-name matches are clues, not proof of game selection or another program holding a device.");
            return b.ToString();
        }
    }
}
