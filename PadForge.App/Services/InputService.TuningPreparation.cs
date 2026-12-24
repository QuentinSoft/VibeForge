using System.Collections.Generic;
using PadForge.Common.Input;
using PadForge.Engine.Data;

namespace PadForge.Services
{
    public partial class InputService
    {
        // The current profile's assigned PadSettings, not the saved profile
        // library. Snapshot references under the collection lock; prepare
        // geometry and LUTs after releasing it, before the input thread starts.
        private static void PrewarmCurrentGamepadTuning()
        {
            var settings = SettingsManager.UserSettings;
            if (settings == null) return;
            var profiles = new HashSet<PadSetting>(ReferenceEqualityComparer.Instance);
            lock (settings.SyncRoot)
            {
                foreach (var setting in settings.Items)
                {
                    if (setting == null || setting.MapTo < 0 || setting.MapTo >= InputManager.MaxPads) continue;
                    if (setting.GetPadSetting() is { } ps) profiles.Add(ps);
                }
            }
            foreach (var ps in profiles)
                InputManager.TryPrewarmGamepadTuning(ps);
        }
    }
}
