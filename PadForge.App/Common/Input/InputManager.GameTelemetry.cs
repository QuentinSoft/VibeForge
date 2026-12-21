using PadForge.Common.Input.Telemetry;

namespace PadForge.Common.Input
{
    public partial class InputManager
    {
        // Old device records can still be deserialized, but these synthetic
        // network devices can no longer be created by the input engine.
        internal GameTelemetryDevice GameTelemetry => null;
        public void ShutdownGameTelemetryInputs() { }
    }
}
