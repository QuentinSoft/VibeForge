using System;
using System.Collections.Generic;
using System.Threading;
using NAudio.Wave;
using PadForge.Common.Input;

namespace PadForge.Services
{
    // Compatibility for serialized voice settings and Bluetooth audio paths.
    // There is no recognizer, session, model extraction, or worker.
    public sealed class VoiceMacroService : IDisposable
    {
        public static VoiceMacroService Active => null;
        public static event Action<string, string, float, bool> PhraseHeard { add { } remove { } }
        public static bool Enabled { get => false; set { } }
        public static float MinConfidence = 0.80f;
        public static volatile int ListeningMode;
        private static long _listenHeldUntil;
        public static void NoteListenHeld()
            => Interlocked.Exchange(ref _listenHeldUntil, Environment.TickCount64 + 100);
        public static bool ListenGateOpen
            => ListeningMode == 0 || Environment.TickCount64 < Interlocked.Read(ref _listenHeldUntil);
        public static bool IsAvailable => false;
        public static bool SuppressStart { get => true; set { } }
        public static VoiceMacroService Start() => null;
        public static void Shutdown() { }
        internal static bool IsPadWithEmbeddedMic(PadForge.Engine.Data.UserDevice ud) => false;
        public static bool PadMicWanted(Guid padGuid) => false;
        public static void SubmitPadMic48k(Guid padGuid, ReadOnlySpan<short> interleaved, int channels) { }
        public void Dispose() { }

        internal static int NextWaitMs(long now, IEnumerable<long> dues)
        {
            long due = long.MaxValue;
            foreach (long at in dues)
                if (at > 0 && at < due) due = at;
            if (due == long.MaxValue) return Timeout.Infinite;
            return (int)Math.Clamp(due - now, 1, int.MaxValue);
        }

        internal static IWaveIn StartEndpointCapture(IWaveIn cap, IVoicePcmSink sink,
            Func<bool> producerMuted, string endpointName)
        {
            if (cap == null) return null;
            bool started = false;
            try
            {
                if (sink == null || !CapturePcmFormat.TryCreate(cap.WaveFormat, out var format)) return null;
                int inRate = format.SampleRate;
                int inCh = format.Channels;
                int inStride = format.BlockAlign;
                double pos = 0, step = inRate / 16000.0;
                long capCalls = 0, capBytesOut = 0, capNextLog = 0;
                int capPeak = 0;
                cap.DataAvailable += (_, a) =>
                {
                    int frames = a.BytesRecorded / inStride;
                    if (frames <= 0) return;
                    // Liveness proof: one line on the first callback, then a
                    // 5 s heartbeat with the format and throughput, so a dead
                    // or silent capture names itself in the log.
                    capCalls++;
                    long nowT = Environment.TickCount64;
                    if (capNextLog == 0)
                    {
                        capNextLog = nowT + 5000;
                        Engine.SdlDiagLog.WriteLine("VOICE capture alive: " + endpointName
                            + " fmt=" + inRate + "Hz/" + inCh + "ch/" + format.SampleLabel);
                    }
                    else if (nowT >= capNextLog)
                    {
                        capNextLog = nowT + 5000;
                        Engine.SdlDiagLog.WriteLine("VOICE capture stats: " + endpointName
                            + " callbacks=" + capCalls + " bytesTo16k=" + capBytesOut
                            + " peak16k=" + capPeak + "/32767");
                        capPeak = 0;
                    }
                    if (ListeningMode != 0 && !ListenGateOpen) { pos = 0; return; }
                    // The self-test owns the pipe while it injects: mixing live
                    // room audio into the synthesized phrase shreds both.
                    if (producerMuted?.Invoke() == true) return;
                    float Mono(int f)
                    {
                        float sum = 0f;
                        for (int c = 0; c < inCh; c++)
                            sum += format.Read(a.Buffer, f * inStride + c * format.BytesPerSample);
                        return sum / inCh;
                    }
                    Span<byte> outBuf = stackalloc byte[(int)(frames / step) * 2 + 8];
                    int n = 0;
                    while (pos < frames - 1)
                    {
                        int i0 = (int)pos;
                        float frac = (float)(pos - i0);
                        float s0 = Mono(i0);
                        float v = s0 + (Mono(i0 + 1) - s0) * frac;
                        short q = (short)Math.Clamp((int)(v * 32767f), short.MinValue, short.MaxValue);
                        int aq = q < 0 ? -q : q;
                        if (aq > capPeak) capPeak = aq;
                        outBuf[n++] = (byte)(q & 0xFF);
                        outBuf[n++] = (byte)((q >> 8) & 0xFF);
                        pos += step;
                    }
                    pos -= frames;
                    if (pos < 0) pos = 0;
                    if (n > 0) { capBytesOut += n; sink.Write(outBuf[..n]); }
                };
                cap.StartRecording();
                started = true;
                return cap;
            }
            catch { return null; }
            finally { if (!started) { try { cap.Dispose(); } catch { } } }
        }

    }
}
