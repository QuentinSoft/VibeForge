using PadForge.Common.Input.Twitch;

namespace PadForge.Common.Input
{
    public partial class InputManager
    {
        // Old device records can still be deserialized, but these synthetic
        // network devices can no longer be created by the input engine.
        internal TwitchChatDevice TwitchChat => null;
        public void ShutdownTwitchChatInputs() { }
    }
}
