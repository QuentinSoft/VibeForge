namespace PadForge.Services
{
    // UI thread only. It never gates engine polling, input state, settings
    // synchronization, reconnects or gameplay overlays.
    internal sealed class DisplayCadenceGate
    {
        internal const int InactiveIntervalMs = 200;
        private long _last;
        private bool _hasLast, _wasActive;

        internal bool ShouldRefresh(long now, bool canRender, bool active)
        {
            if (!canRender)
            {
                _hasLast = false;
                _wasActive = false;
                return false;
            }
            bool due = active || !_hasLast || _wasActive || now - _last >= InactiveIntervalMs || now < _last;
            _wasActive = active;
            if (due) { _last = now; _hasLast = true; }
            return due;
        }

        internal void Reset()
        {
            _hasLast = false;
            _wasActive = false;
        }
    }
}
