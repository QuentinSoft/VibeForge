using System;

namespace PadForge.Services
{
    // Audio format conversion test seam, without a recognition engine.
    internal interface IVoicePcmSink
    {
        void Write(ReadOnlySpan<byte> pcm16k);
        void Dispose();
    }
}
