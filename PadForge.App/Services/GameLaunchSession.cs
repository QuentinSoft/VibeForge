using System;
using System.Collections.Generic;
using System.Linq;
using PadForge.Services.Automation;

namespace PadForge.Services
{
    // UI-thread state machine, isolated from OS process discovery, the input
    // service and HidHide. The callbacks are the existing profile/lifecycle
    // operations. Tests can supply inert callbacks and synthetic observations.
    internal sealed class GameLaunchSession
    {
        private bool _session, _override, _ownsEngine, _exitStopping, _selected;
        private string _previous, _current;
        private int _missing, _currentMissing;
        private long _manualVersion, _engineVersion;

        private static string NormalizeImagePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            path = path.Trim().Trim('"').Replace('/', '\\');
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                path = @"\\" + path.Substring(8);
            else if (path.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
                path = path.Substring(4);
            // Do not infer identity from a basename; a launcher with a similar
            // name or an unrelated installation must not activate a profile.
            if (!(path.StartsWith(@"\\", StringComparison.Ordinal) ||
                (path.Length >= 3 && path[1] == ':' && path[2] == '\\'))) return null;
            try { return System.IO.Path.GetFullPath(path); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.IO.IOException)
            { return null; }
        }

        internal static string[] Match((string Id, string Paths)[] rules, IEnumerable<string> imagePaths)
        {
            var paths = imagePaths.Select(NormalizeImagePath).Where(p => p != null)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return rules.Where(r => !string.IsNullOrWhiteSpace(r.Paths) &&
                r.Paths.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(NormalizeImagePath).Any(p => p != null && paths.Contains(p))).Select(r => r.Id).Distinct().ToArray();
        }

        internal void Clear()
        {
            _session = _override = _ownsEngine = _exitStopping = _selected = false;
            _previous = _current = null;
            _missing = _currentMissing = 0;
        }

        internal void Pause()
        {
            _session = _override = true;
            _ownsEngine = false;
            _exitStopping = false;
        }

        internal void Observe(string[] running, bool autoEngine, bool pinned, string active,
            long manualVersion, long engineVersion, AutomationEngineState state,
            Func<string, string> activate, Func<(AutomationEngineState State, long Version)> start, Action stop)
        {
            // Unknown discovery results are not evidence of a game exiting.
            if (running == null || state == AutomationEngineState.Stopping) return;
            if (_exitStopping)
            {
                bool restore = state == AutomationEngineState.Stopped && !_override && !pinned &&
                    engineVersion == _engineVersion + 1 && manualVersion == _manualVersion && active == _current;
                if (restore) active = activate(_previous);
                Clear();
                // If the user started/selected something while the automatic
                // teardown was in flight, don't immediately overwrite it.
                if (!restore && running.Length != 0) { Pause(); return; }
            }

            if (!autoEngine) _ownsEngine = false;
            bool engineRunning = state is AutomationEngineState.Running or AutomationEngineState.Idle;
            if (_session && (pinned || _manualVersion != manualVersion || _current != active ||
                _engineVersion != engineVersion || (_ownsEngine && !engineRunning)))
            {
                _override = true;
                _ownsEngine = false;
            }

            if (running.Length == 0)
            {
                _currentMissing = 0;
                if (!_session || ++_missing < 2) return;
                if (!_override)
                {
                    if (_ownsEngine && engineRunning)
                    {
                        _exitStopping = true;
                        stop();
                        return;
                    }
                    if (active != _previous) activate(_previous);
                }
                Clear();
                return;
            }
            _missing = 0;
            if (!_session)
            {
                _session = true;
                _previous = _current = active;
                _manualVersion = manualVersion;
                _engineVersion = engineVersion;
                _override = pinned;
                _selected = running.Contains(_current);
            }
            if (_override) return;

            if (!running.Contains(_current))
            {
                // Debounce even when the selected game happened to be the
                // profile active before the session began.
                if (_selected && ++_currentMissing < 2) return;
                string requested = running[0];
                _current = activate(requested);
                if (_current != requested) { Pause(); return; }
                _selected = true;
            }
            _currentMissing = 0;

            if (autoEngine && !engineRunning)
            {
                var result = start();
                _engineVersion = result.Version;
                _ownsEngine = result.State is AutomationEngineState.Running or AutomationEngineState.Idle;
                if (!_ownsEngine) Pause(); // never retry in a tight loop
            }
        }
    }
}
