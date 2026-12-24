using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using PadForge.Engine;
using PadForge.Engine.Data;

namespace PadForge.Common.Input
{
    internal readonly record struct TracePoint(short X, short Y)
    {
        internal double Nx => X < 0 ? X / 32768.0 : X / 32767.0;
        internal double Ny => Y < 0 ? Y / 32768.0 : Y / 32767.0;
        internal double Radius => Math.Sqrt(Nx * Nx + Ny * Ny);
    }

    internal readonly record struct TracePad(short LX, short LY, short RX, short RY, ushort Buttons,
        ushort LT, ushort RT, bool Share, bool MicMute, bool LeftPaddle, bool RightPaddle, bool LeftFunction, bool RightFunction)
    {
        internal TracePoint Stick(bool right) => right ? new(RX, RY) : new(LX, LY);
        internal static TracePad From(Gamepad p) => new(p.ThumbLX, p.ThumbLY, p.ThumbRX, p.ThumbRY,
            p.Buttons, p.LeftTrigger, p.RightTrigger, p.Share, p.MicMute, p.LeftPaddle, p.RightPaddle, p.LeftFunction, p.RightFunction);
        internal Gamepad ToGamepad() => new()
        {
            ThumbLX = LX, ThumbLY = LY, ThumbRX = RX, ThumbRY = RY, Buttons = Buttons,
            LeftTrigger = LT, RightTrigger = RT, Share = Share, MicMute = MicMute,
            LeftPaddle = LeftPaddle, RightPaddle = RightPaddle, LeftFunction = LeftFunction, RightFunction = RightFunction
        };
    }

    internal readonly record struct StickTraceFrame(long Ticks, TracePoint RawLeft, TracePoint RawRight,
        TracePad Mapped, TracePad Processed);

    internal sealed record StickTraceDocument(int Version, long Frequency, string Source, string Completion, StickTraceFrame[] Frames, string Purpose = "Movement")
    {
        internal const int MaxFrames = 120000;
        internal const long MaxFileBytes = 96 * 1024 * 1024;

        internal void Validate()
        {
            if (Version != 1 || Frequency <= 0 || Frequency > 10000000000L ||
                Frames == null || Frames.Length == 0 || Frames.Length > MaxFrames ||
                Source == null || Source.Length > 512 || Completion == null || Completion.Length > 512)
                throw new InvalidDataException("Unsupported or incomplete VibeForge stick trace.");
            long previous = -1;
            foreach (var f in Frames)
            {
                if (f.Ticks < 0 || f.Ticks < previous || f.Ticks > Frequency * 20)
                    throw new InvalidDataException("Trace timestamps must be ordered within the capture window.");
                previous = f.Ticks;
            }
        }

        internal static StickTraceDocument Load(string path)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > MaxFileBytes) throw new InvalidDataException("Trace file is too large.");
            var doc = JsonSerializer.Deserialize<StickTraceDocument>(stream, new JsonSerializerOptions { MaxDepth = 12 });
            if (doc == null) throw new InvalidDataException("Empty trace.");
            doc.Validate();
            return doc;
        }

        internal void Save(string path)
        {
            Validate();
            using var stream = File.Create(path);
            JsonSerializer.Serialize(stream, this);
        }
    }

    // One opt-in capture, preallocated on the UI thread. The Step 3 producer
    // writes immutable frames to distinct indexes and publishes Count last.
    // No disk access, sorting, allocation or waits while collecting.
    internal sealed class StickTraceCapture
    {
        internal const int Seconds = 15;
        internal int DurationSeconds { get; }
        internal bool Calibration { get; }
        internal bool Practice { get; }
        internal PadSetting LiveProfile => _profile;
        internal long Revision => _revision;
        private static StickTraceCapture _current;
        internal static StickTraceCapture Current => Volatile.Read(ref _current);
        private readonly StickTraceFrame[] _frames = new StickTraceFrame[StickTraceDocument.MaxFrames];
        private readonly UserSetting _assignment;
        private readonly UserDevice _device;
        private readonly PadSetting _profile;
        private readonly long _revision, _start = Stopwatch.GetTimestamp();
        private int _count, _owner;
        private string _reason;
        internal PadSetting ProfileSnapshot { get; }
        internal int Slot { get; }
        internal double Elapsed => (Stopwatch.GetTimestamp() - _start) / (double)Stopwatch.Frequency;
        internal int Count => Volatile.Read(ref _count);
        internal bool IsCollecting => Volatile.Read(ref _reason) == null && Elapsed < DurationSeconds;

        internal StickTraceCapture(UserSetting assignment, UserDevice device, bool calibration = false, bool practice = false)
        {
            Calibration = calibration; Practice = practice; DurationSeconds = calibration ? 20 : Seconds;
            _assignment = assignment;
            _device = device;
            Slot = assignment.MapTo;
            if ((uint)Slot >= InputManager.MaxPads) throw new InvalidOperationException("Controller assignment changed.");
            _profile = assignment.GetPadSetting() ?? throw new InvalidOperationException("No assigned profile.");
            _revision = _profile.GetGamepadTuningRevision();
            ProfileSnapshot = _profile.CloneDeep();
            if (_revision != _profile.GetGamepadTuningRevision())
                throw new InvalidOperationException("Profile changed while capturing its settings.");
        }

        internal static StickTraceCapture Start(UserSetting assignment, UserDevice device, bool calibration = false, bool practice = false)
        {
            var c = new StickTraceCapture(assignment, device, calibration, practice);
            var prior = Interlocked.Exchange(ref _current, c);
            prior?.Stop("Replaced by another capture");
            return c;
        }

        internal void Stop(string reason)
        {
            Interlocked.CompareExchange(ref _reason, reason, null);
            Interlocked.CompareExchange(ref _current, null, this);
        }

        internal void Append(UserSetting assignment, UserDevice device, PadSetting profile, Gamepad mapped, Gamepad processed)
        {
            if (!ReferenceEquals(_assignment, assignment) || Volatile.Read(ref _reason) != null) return;
            int thread = Environment.CurrentManagedThreadId;
            int owner = Volatile.Read(ref _owner);
            if (owner == 0) owner = Interlocked.CompareExchange(ref _owner, thread, 0);
            if (owner != 0 && owner != thread) { Stop("Polling engine restarted"); return; }
            long ticks = Stopwatch.GetTimestamp() - _start;
            if (ticks >= DurationSeconds * Stopwatch.Frequency) { Stop("Completed"); return; }
            if (!ReferenceEquals(_device, device) || !ReferenceEquals(_profile, profile) ||
                assignment.MapTo != Slot || profile.GetGamepadTuningRevision() != _revision)
            { Stop("Device, slot or tuning changed; repeat without edits"); return; }
            var axis = device.InputState?.Axis;
            if (axis == null || axis.Length < 5) { Stop("Physical stick axes unavailable"); return; }
            int i = _count;
            if (i >= _frames.Length) { Stop("Sample capacity reached"); return; }
            _frames[i] = new(ticks, new(Axis(axis[0]), AxisY(axis[1])),
                new(Axis(axis[3]), AxisY(axis[4])), TracePad.From(mapped), TracePad.From(processed));
            Volatile.Write(ref _count, i + 1);
            if (i + 1 >= _frames.Length) Stop("Sample capacity reached");
        }

        private static short Axis(int value) => (short)(Math.Clamp(value, 0, 65535) - 32768);
        private static short AxisY(int value) => (short)Math.Clamp(-Axis(value), short.MinValue, short.MaxValue);

        internal StickTraceDocument Snapshot()
        {
            Stop(Elapsed >= DurationSeconds ? "Completed" : "Stopped early");
            int count = Count;
            var frames = new StickTraceFrame[count];
            Array.Copy(_frames, frames, count);
            string source = (_device.ResolvedName ?? "Gamepad");
            if (source.Length > 512) source = source.Substring(0, 512);
            return new(1, Stopwatch.Frequency, source, Volatile.Read(ref _reason), frames, Calibration ? "Calibration" : Practice ? "Practice" : "Movement");
        }
    }
}
