namespace PadForge.Common.Telemetry
{
    // Compatibility surface for legacy wheel settings and display code.
    // No source registration, socket, shared-memory mapping or background thread.
    internal static class TelemetryHub
    {
        public const int DefaultForzaPort = 5300;
        public static void SetForzaPort(int port) { }
        public static void YieldPort(int port) { }
        public static void ReclaimPort(int port) { }
        internal static bool IsPortYielded(int port) => false;
        public static void RequestActive() { }
        public static bool TryGetCurrent(out GameTelemetrySnapshot snap)
        {
            snap = default;
            return false;
        }
    }
}
