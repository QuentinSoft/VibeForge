using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;

namespace PadForge.Common.Input
{
    // One opt-in dashboard session, one polling-thread producer and one
    // background consumer. Both buffers are allocated by the UI before it
    // publishes the session. No locks, new arrays, IO or sorting in the loop.
    internal sealed class LivePerformanceSession
    {
        internal sealed record Metric(string Name, string Median, string P95, string P99, string Maximum);
        internal sealed record Snapshot(string Status, Metric[] Metrics, string Report);

        private struct Sample
        {
            internal long Start, Gap, Late, Work, Sdl, Sweep, Read, Map, Virtual, ReadToVirtual, Bytes;
            internal int Rate;
        }

        private sealed class Buffer
        {
            internal readonly Sample[] Samples;
            internal int Count, Rest, Failed, Dropped;
            internal int Gen0, Gen1, Gen2, Gc0End, Gc1End, Gc2End;
            internal TimeSpan GcPause, GcPauseEnd;
            internal long Start, End;
            internal bool Started;
            internal Buffer(int capacity) => Samples = new Sample[capacity];
            internal void Reset() { Count = Rest = Failed = Dropped = 0; Started = false; Start = End = 0; }
        }

        private static LivePerformanceSession _current;
        internal static LivePerformanceSession Current => Volatile.Read(ref _current);

        private Buffer _write, _free, _ready;
        private int _owner, _previousRate;
        private long _last, _readEnd, _firstBytes;
        private Sample _pending;
        private bool _collect;

        internal LivePerformanceSession(int capacity = 16384)
        {
            _write = new Buffer(capacity);
            _free = new Buffer(capacity);
        }

        internal static LivePerformanceSession Start()
        {
            var session = new LivePerformanceSession();
            Interlocked.Exchange(ref _current, session);
            return session;
        }

        internal void Stop() => Interlocked.CompareExchange(ref _current, null, this);

        // A retired poll generation cannot write to the new generation's buffer.
        internal bool TryClaim(int threadId)
        {
            int owner = Interlocked.CompareExchange(ref _owner, threadId, 0);
            return owner == 0 || owner == threadId;
        }

        internal void Release(int threadId)
        {
            if (Volatile.Read(ref _owner) != threadId) return;
            _collect = false;
            _previousRate = 0;
            _write.Reset();
            Interlocked.CompareExchange(ref _owner, 0, threadId);
        }

        private void Window(long now)
        {
            if (!_write.Started)
            {
                _write.Start = now;
                _write.Started = true;
                _write.Gen0 = GC.CollectionCount(0);
                _write.Gen1 = GC.CollectionCount(1);
                _write.Gen2 = GC.CollectionCount(2);
                _write.GcPause = GC.GetTotalPauseDuration();
            }
        }

        internal void BeginPass(long now, long late, int rate, long gap, long bytes)
        {
            Window(now);
            _pending = new Sample { Start = now, Late = Math.Max(0, late), Rate = rate,
                Gap = _previousRate == rate ? Math.Max(0, gap) : 0 };
            _last = _readEnd = now;
            _firstBytes = bytes;
            _collect = true;
        }

        // Reuse PollLoad's timestamps rather than sampling a second clock.
        internal void Mark(int step, long now)
        {
            if (!_collect) return;
            long elapsed = now - _last;
            switch (step)
            {
                case 0: _pending.Sdl = elapsed; break;
                case 1: _pending.Sweep = elapsed; break;
                case 2: _pending.Read = elapsed; _readEnd = now; break;
                case 4: _pending.Map = elapsed; break;
                case 7: _pending.Virtual = elapsed; _pending.ReadToVirtual = now - _readEnd; break;
            }
            _last = now;
        }

        internal void EndPass(long now, long bytes)
        {
            if (!_collect) return;
            _collect = false;
            _pending.Work = now - _pending.Start;
            _pending.Bytes = Math.Max(0, bytes - _firstBytes);
            _previousRate = _pending.Rate;
            if (_write.Count < _write.Samples.Length) _write.Samples[_write.Count++] = _pending;
            else _write.Dropped++;
            Flush(now);
        }

        internal void Rest(long now)
        {
            Window(now);
            _collect = false;
            _previousRate = 0;
            _write.Rest++;
            Flush(now);
        }

        internal void Failed(long now)
        {
            if (!_collect) return;
            _collect = false;
            _previousRate = 0;
            _write.Failed++;
            Flush(now);
        }

        private void Flush(long now)
        {
            if (!_write.Started || now - _write.Start < Stopwatch.Frequency) return;
            // A slow observer must never block the poll thread. Keep recording
            // up to capacity and count omissions while no spare is available.
            Buffer next = Interlocked.Exchange(ref _free, null);
            if (next == null) return;
            Buffer finished = _write;
            finished.End = now;
            finished.Gc0End = GC.CollectionCount(0);
            finished.Gc1End = GC.CollectionCount(1);
            finished.Gc2End = GC.CollectionCount(2);
            finished.GcPauseEnd = GC.GetTotalPauseDuration();
            _write = next;
            _write.Reset();
            Volatile.Write(ref _ready, finished);
        }

        // Called only on a background worker; a completed buffer has exactly
        // one owner until it has been summarized and returned.
        internal Snapshot TakeSnapshot()
        {
            Buffer b = Interlocked.Exchange(ref _ready, null);
            if (b == null) return null;
            try { return Summarize(b); }
            finally { Volatile.Write(ref _free, b); }
        }

        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        private static string F(double value) => value.ToString("F4", CultureInfo.InvariantCulture);
        private static double Percentile(double[] sorted, int n, double p)
        {
            double at = (n - 1) * p;
            int lo = (int)at, hi = Math.Min(lo + 1, n - 1);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (at - lo);
        }

        private static Snapshot Summarize(Buffer b)
        {
            int minRate = int.MaxValue, maxRate = 0, late = 0, over = 0, gaps = 0;
            double sumGap = 0;
            for (int i = 0; i < b.Count; i++)
            {
                Sample s = b.Samples[i];
                minRate = Math.Min(minRate, s.Rate); maxRate = Math.Max(maxRate, s.Rate);
                if (s.Rate > 0)
                {
                    double period = Stopwatch.Frequency / (double)s.Rate;
                    if (s.Late >= period) late++;
                    if (s.Work >= period) over++;
                }
                if (s.Gap > 0) { gaps++; sumGap += s.Gap; }
            }
            double seconds = (b.End - b.Start) / (double)Stopwatch.Frequency;
            string cadence = sumGap > 0 ? (gaps * Stopwatch.Frequency / sumGap).ToString("F1", CultureInfo.InvariantCulture) + " Hz" : "unavailable";
            string target = b.Count > 0 ? $"{minRate}–{maxRate} Hz" : "no active passes";
            string status = FormattableString.Invariant($"{b.Count} samples / {seconds:F2}s  |  cadence {cadence}  |  target {target}\nLate by ≥1 period: {late}  •  Work ≥1 period: {over}  •  Resting: {b.Rest}  •  Failed: {b.Failed}  •  Omitted: {b.Dropped}");
            status += FormattableString.Invariant($"\nGC pause: {(b.GcPauseEnd - b.GcPause).TotalMilliseconds:F3} ms  •  GC collections (inclusive): {b.Gc0End - b.Gen0}/{b.Gc1End - b.Gen1}/{b.Gc2End - b.Gen2}");
            var scratch = new double[b.Count];
            Metric Measure(string name, Func<Sample, double> read)
            {
                int n = 0;
                for (int i = 0; i < b.Count; i++)
                {
                    double v = read(b.Samples[i]);
                    if (!double.IsNaN(v)) scratch[n++] = v;
                }
                if (n == 0) return new Metric(name, "—", "—", "—", "—");
                Array.Sort(scratch, 0, n);
                return new Metric(name, F(Percentile(scratch,n,.5)), F(Percentile(scratch,n,.95)),
                    F(Percentile(scratch,n,.99)), F(scratch[n-1]));
            }
            Metric[] metrics =
            {
                Measure("Poll interval (ms)", s => s.Gap > 0 ? Ms(s.Gap) : double.NaN),
                Measure("Interval jitter (ms)", s => s.Gap > 0 && s.Rate > 0 ? Math.Abs(Ms(s.Gap) - 1000.0 / s.Rate) : double.NaN),
                Measure("Schedule lateness (ms)", s => Ms(s.Late)),
                Measure("Pipeline work (ms)", s => Ms(s.Work)),
                Measure("SDL update phase (ms)", s => Ms(s.Sdl)),
                Measure("Device sweep (ms)", s => Ms(s.Sweep)),
                Measure("Input copy (ms)", s => Ms(s.Read)),
                Measure("Mapping + tuning (ms)", s => Ms(s.Map)),
                Measure("Virtual update phase (ms)", s => Ms(s.Virtual)),
                Measure("Read → virtual phase end (ms)", s => Ms(s.ReadToVirtual)),
                Measure("Allocations / pass (bytes)", s => s.Bytes)
            };
            var report = new StringBuilder("VibeForge live performance — measured software stages, not controller-to-game latency.\n");
            report.AppendLine(status).AppendLine("Metric | Median | p95 | p99 | Maximum");
            foreach (var m in metrics) report.AppendLine($"{m.Name} | {m.Median} | {m.P95} | {m.P99} | {m.Maximum}");
            if (b.Dropped != 0) report.AppendLine("Some samples were omitted because the observer was busy. Maxima may be understated.");
            if (b.Rest != 0 || b.Failed != 0) report.AppendLine("Resting and failed passes are excluded from stage percentiles.");
            report.AppendLine("Read and virtual update are software phase boundaries, not device report arrival or game receipt. Poll interval is not USB report interval. Jitter excludes rest, startup and rate-change boundaries.");
            return new Snapshot(status, metrics, report.ToString());
        }
    }
}
