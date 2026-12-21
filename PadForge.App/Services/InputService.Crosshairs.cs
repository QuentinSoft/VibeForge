namespace PadForge.Services
{
    public partial class InputService
    {
        // Legacy crosshair/magnifier configuration remains deserializable,
        // but the controller utility never constructs overlay windows.
        private void ScheduleCrosshairSync() { }
        private void ScheduleMagnifierSync() { }
        private void TickCrosshairs() { }
        internal void ToggleCrosshairs(int mask) { }
        private void CloseCrosshairs() { }
        private void OpenCrosshairs() { }
    }
}
