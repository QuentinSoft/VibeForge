using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace PadForge.Common.Input
{
    // One instance per polling run, enabled only by an explicit environment variable.
    // Reuses PollLoad's timestamps. Fixed storage; no per-pass allocations, sorting,
    // logging or file IO while collecting. This measures software stages, not USB
    // arrival or game latency. Keep the engine's behavior unchanged.
    internal sealed class Dev053LatencyCapture
    {
        private struct Sample
        {
            internal long Start, Late, Gap, Work, Bytes, ReadToVirtual;
            internal long Sdl, Sweep, Read, Engage, Map, Macros, Motion, Virtual, Output;
            internal long Reopen, NativeUpdate, MenuWait, ReadGate, DeviceListWait, DeviceListWork, DeviceRead, MaxDeviceRead, DeviceFeedback;
            internal bool Detailed;
            internal int Rate;
        }

        private readonly Sample[] _samples;
        private readonly long _warmupTicks, _durationTicks;
        private readonly string _directory;
        private long _first = -1, _start = -1, _end, _last, _readEnd, _firstBytes;
        private int _previousRate, _count, _rests, _failures, _gen0, _gen1, _gen2;
        private TimeSpan _gcStart, _gcEnd;
        private int _gc0End, _gc1End, _gc2End;
        private Sample _pending;
        private bool _collect, _sealed, _capped, _completed, _published;
        internal bool Finished => _sealed;
        internal bool Collecting => _collect;

        // DEV075: non-overlapping, capture-only timings. DeviceRead and Feedback
        // are sums across the devices read in this pass; MaxDeviceRead is the
        // largest one-device wrapper call. No strings or allocations here.
        internal enum Detail { Reopen, NativeUpdate, MenuWait, ReadGate, DeviceListWait, DeviceListWork, DeviceRead, DeviceFeedback }

        internal void AddDetail(Detail detail, long ticks)
        {
            if (!_collect) return;
            ticks = Math.Max(0, ticks);
            _pending.Detailed = true;
            switch (detail)
            {
                case Detail.Reopen: _pending.Reopen += ticks; break;
                case Detail.NativeUpdate: _pending.NativeUpdate += ticks; break;
                case Detail.MenuWait: _pending.MenuWait += ticks; break;
                case Detail.ReadGate: _pending.ReadGate += ticks; break;
                case Detail.DeviceListWait: _pending.DeviceListWait += ticks; break;
                case Detail.DeviceListWork: _pending.DeviceListWork += ticks; break;
                case Detail.DeviceRead:
                    _pending.DeviceRead += ticks;
                    _pending.MaxDeviceRead = Math.Max(_pending.MaxDeviceRead, ticks);
                    break;
                case Detail.DeviceFeedback: _pending.DeviceFeedback += ticks; break;
            }
        }
        private string _scheduling = "Not recorded";
        internal void SetScheduling(string status) => _scheduling = status + "; GC latency mode: " + System.Runtime.GCSettings.LatencyMode;

        internal Dev053LatencyCapture(string directory, long warmupTicks, long durationTicks, int capacity)
        {
            _directory = directory;
            _warmupTicks = warmupTicks;
            _durationTicks = durationTicks;
            _samples = new Sample[capacity];
        }

        internal static Dev053LatencyCapture TryStart()
        {
            try
            {
                string directory = Environment.GetEnvironmentVariable("VIBEFORGE_LATENCY_CAPTURE_DIR");
                if (string.IsNullOrWhiteSpace(directory)) return null;
                string requested = Environment.GetEnvironmentVariable("VIBEFORGE_LATENCY_CAPTURE_SECONDS");
                int seconds = int.TryParse(requested, out int parsed) ? Math.Clamp(parsed, 5, 60) : 30;
                return new Dev053LatencyCapture(Path.GetFullPath(directory), 5 * Stopwatch.Frequency,
                    seconds * Stopwatch.Frequency, Math.Min(seconds * 10000, 300000));
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("VibeForge latency capture unavailable: " + ex.Message);
                return null;
            }
        }

        internal void BeginPass(long now, long late, int rate, long gap, long bytes)
        {
            if (_sealed) return;
            _collect = false;
            if (_first < 0) _first = now;
            if (now - _first < _warmupTicks) return;
            if (_start < 0)
            {
                _start = now;
                _gen0 = GC.CollectionCount(0);
                _gen1 = GC.CollectionCount(1);
                _gen2 = GC.CollectionCount(2);
                _gcStart = GC.GetTotalPauseDuration();
            }
            if (now - _start >= _durationTicks) { Seal(now, true); return; }
            _pending = new Sample { Start = now, Late = Math.Max(0, late),
                Gap = _count > 0 && rate == _previousRate ? Math.Max(0, gap) : 0, Rate = rate };
            _last = now;
            _readEnd = now;
            _firstBytes = bytes;
            _collect = true;
        }

        // Index order matches InputManager.PollStep. No extra clock reads.
        internal void Mark(int step, long now)
        {
            if (!_collect) return;
            long elapsed = now - _last;
            switch (step)
            {
                case 0: _pending.Sdl = elapsed; break;
                case 1: _pending.Sweep = elapsed; break;
                case 2: _pending.Read = elapsed; _readEnd = now; break;
                case 3: _pending.Engage = elapsed; break;
                case 4: _pending.Map = elapsed; break;
                case 5: _pending.Macros = elapsed; break;
                case 6: _pending.Motion = elapsed; break;
                case 7: _pending.Virtual = elapsed; _pending.ReadToVirtual = now - _readEnd; break;
                case 8: _pending.Output = elapsed; break;
            }
            _last = now;
        }

        internal void EndPass(long now, long bytes)
        {
            if (!_collect) return;
            _collect = false;
            _pending.Work = now - _pending.Start;
            _pending.Bytes = Math.Max(0, bytes - _firstBytes);
            _samples[_count++] = _pending;
            _previousRate = _pending.Rate;
            if (now - _start >= _durationTicks) Seal(now, true);
            else if (_count == _samples.Length) { _capped = true; Seal(now, false); }
        }

        internal void FailedPass()
        {
            if (_collect) _failures++;
            _collect = false;
            _previousRate = 0;
        }

        internal void Rest(long now)
        {
            if (_sealed || _start < 0) return;
            _rests++;
            _previousRate = 0;
            if (now - _start >= _durationTicks) Seal(now, true);
        }

        internal void Seal(long now, bool complete)
        {
            if (_sealed) return;
            _collect = false;
            _sealed = true;
            _completed = complete;
            _end = now;
            _gc0End = GC.CollectionCount(0);
            _gc1End = GC.CollectionCount(1);
            _gc2End = GC.CollectionCount(2);
            _gcEnd = GC.GetTotalPauseDuration();
        }

        internal void Publish()
        {
            if (!_sealed || _published) return;
            _published = true;
            // Do not wait on the poll thread. Results are immutable after Seal.
            _ = Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(_directory);
                    string name = "engine-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture)
                        + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt";
                    File.WriteAllText(Path.Combine(_directory, name), BuildReport());
                }
                catch (Exception ex) { Trace.TraceWarning("VibeForge latency export failed: " + ex.Message); }
            });
        }

        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
        private static double Quantile(double[] sorted, int count, double p)
        {
            double index = (count - 1) * p;
            int lo = (int)index, hi = Math.Min(lo + 1, count - 1);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (index - lo);
        }

        internal string BuildReport()
        {
            var b = new StringBuilder(2048);
            b.AppendLine("VibeForge DEV053 - active polling pipeline (NOT controller-to-game latency)");
            b.AppendLine("DEV059 scheduling: " + _scheduling);
            b.AppendLine(FormattableString.Invariant($"Window: {(_start < 0 ? 0 : Ms(_end - _start) / 1000):F3}s / requested {Ms(_durationTicks) / 1000:F1}s; samples: {_count}; resting passes: {_rests}; failed active passes: {_failures}."));
            b.AppendLine(_completed && !_capped ? "Capture window completed." : "INCOMPLETE: run stopped early or sample capacity reached.");
            if (_count == 0) { b.AppendLine("No completed active passes. Start Vibing and move a connected controller."); return b.ToString(); }

            int minRate = int.MaxValue, maxRate = 0, behind = 0, overruns = 0, intervals = 0, detailed = 0;
            double sumGap = 0;
            for (int i = 0; i < _count; i++)
            {
                Sample s = _samples[i];
                if (s.Detailed) detailed++;
                minRate = Math.Min(minRate, s.Rate); maxRate = Math.Max(maxRate, s.Rate);
                double period = Stopwatch.Frequency / (double)s.Rate;
                if (s.Late >= period) behind++;
                if (s.Work >= period) overruns++;
                if (s.Gap > 0) { intervals++; sumGap += s.Gap; }
            }
            b.AppendLine(FormattableString.Invariant($"Requested poll rate: {minRate}..{maxRate} Hz; valid consecutive intervals: {intervals}; observed cadence: {(sumGap > 0 ? intervals * Stopwatch.Frequency / sumGap : 0):F1} Hz."));
            b.AppendLine(FormattableString.Invariant($"Passes at least one period late: {behind}/{_count}; measured work >= one period: {overruns}/{_count}."));
            b.AppendLine(FormattableString.Invariant($"Process GC collections (inclusive counts): gen0={_gc0End - _gen0}, gen1={_gc1End - _gen1}, gen2={_gc2End - _gen2}; total GC pause={(_gcEnd - _gcStart).TotalMilliseconds:F3}ms."));
            double[] scratch = new double[_count];
            void Metric(string name, Func<Sample, double> select, string unit = "ms")
            {
                int n = 0;
                for (int i = 0; i < _count; i++)
                {
                    double value = select(_samples[i]);
                    if (!double.IsNaN(value)) scratch[n++] = value;
                }
                if (n == 0) { b.AppendLine(name + ": no observations"); return; }
                Array.Sort(scratch, 0, n);
                b.AppendLine(FormattableString.Invariant($"{name}: n={n}, median={Quantile(scratch,n,.5):F4}, p95={Quantile(scratch,n,.95):F4}, p99={Quantile(scratch,n,.99):F4}, max={scratch[n-1]:F4} {unit}"));
            }
            Metric("Poll interval", s => s.Gap > 0 ? Ms(s.Gap) : double.NaN);
            Metric("Poll jitter (absolute interval error)", s => s.Gap > 0 ? Math.Abs(Ms(s.Gap) - 1000.0/s.Rate) : double.NaN);
            Metric("Schedule lateness", s => Ms(s.Late));
            Metric("Measured pipeline work", s => Ms(s.Work));
            Metric("SDL update + reopen work", s => Ms(s.Sdl));
            Metric("Device sweep + database work", s => Ms(s.Sweep));
            Metric("Input state copy", s => Ms(s.Read));
            Metric("Engage + motion snapshots", s => Ms(s.Engage));
            Metric("Mapping + tuning + combination", s => Ms(s.Map));
            Metric("Hook / read-gate work", s => Ms(s.Macros));
            Metric("Motion / DSU work", s => Ms(s.Motion));
            Metric("Virtual device update phase", s => Ms(s.Virtual));
            Metric("Input copy complete -> virtual update complete", s => Ms(s.ReadToVirtual));
            Metric("Feedback / output work", s => Ms(s.Output));
            Metric("Polling thread allocations per measured pass", s => s.Bytes, "bytes");
            if (detailed > 0)
            {
                b.AppendLine();
                b.AppendLine("DEV075 - detailed stall attribution (wall time, not CPU time)");
                Metric("USIO reopen check", s => s.Detailed ? Ms(s.Reopen) : double.NaN);
                Metric("Native SDL_UpdateJoysticks call", s => s.Detailed ? Ms(s.NativeUpdate) : double.NaN);
                Metric("Menu publication gate acquisition", s => s.Detailed ? Ms(s.MenuWait) : double.NaN);
                Metric("Read-gate update", s => s.Detailed ? Ms(s.ReadGate) : double.NaN);
                Metric("Device-list lock acquisition", s => s.Detailed ? Ms(s.DeviceListWait) : double.NaN);
                Metric("Device-list work under lock", s => s.Detailed ? Ms(s.DeviceListWork) : double.NaN);
                Metric("Device wrapper reads (sum per pass)", s => s.Detailed ? Ms(s.DeviceRead) : double.NaN);
                Metric("Longest individual wrapper read per pass", s => s.Detailed ? Ms(s.MaxDeviceRead) : double.NaN);
                Metric("Device feedback (sum per pass)", s => s.Detailed ? Ms(s.DeviceFeedback) : double.NaN);
                // Read includes the menu-publication acquisition and all of Step 2.
                // Keep uninstrumented work visible rather than attributing it to a lock.
                double RemainingRead(Sample s) => Ms(Math.Max(0, s.Read - s.MenuWait - s.ReadGate -
                    s.DeviceListWait - s.DeviceListWork - s.DeviceRead - s.DeviceFeedback));
                Metric("Other input-phase work", s => s.Detailed ? RemainingRead(s) : double.NaN);
                var stalls = new List<Sample>();
                for (int i = 0; i < _count; i++)
                    if (_samples[i].Detailed && Ms(_samples[i].Work) >= 5)
                        stalls.Add(_samples[i]);
                stalls.Sort((a, z) => z.Work.CompareTo(a.Work));
                b.AppendLine($"Passes with work >=5 ms: {stalls.Count}; showing up to 30 longest.");
                b.AppendLine("Times are milliseconds except offset (seconds); gate/list are acquisition wait, not proof of lock contention.");
                for (int i = 0; i < Math.Min(30, stalls.Count); i++)
                {
                    Sample s = stalls[i];
                    b.AppendLine(FormattableString.Invariant(
                        $"STALL +{Ms(s.Start - _start) / 1000:F3}s total={Ms(s.Work):F3} native={Ms(s.NativeUpdate):F3} reopen={Ms(s.Reopen):F3} sweep={Ms(s.Sweep):F3} input={Ms(s.Read):F3} menuGate={Ms(s.MenuWait):F3} readGate={Ms(s.ReadGate):F3} listWait={Ms(s.DeviceListWait):F3} listWork={Ms(s.DeviceListWork):F3} wrapperSum={Ms(s.DeviceRead):F3} wrapperMax={Ms(s.MaxDeviceRead):F3} feedback={Ms(s.DeviceFeedback):F3} otherInput={RemainingRead(s):F3} map={Ms(s.Map):F3} virtual={Ms(s.Virtual):F3}"));
                }
                b.AppendLine("Wrapper reads may contain several native calls; a slow native call can be waiting on another thread. This is attribution, not proof of the underlying cause.");
                b.AppendLine();
            }
            if (minRate != maxRate) b.AppendLine("NOTE: rate changed; jitter excludes intervals crossing a rate change. Repeat at a fixed rate for comparison.");
            if (_rests != 0 || _failures != 0) b.AppendLine("NOTE: idle/suspended or failed passes are excluded from stage percentiles. Repeat during continuous active input for a comparable window.");
            if (behind != 0 || overruns != 0) b.AppendLine("CHECK: some passes exceeded their timing budget. Compare stage tails and GC pause across repeated runs.");
            b.AppendLine("Stages include surrounding work; virtual update completion is not proof of report receipt. Intervals are engine passes, not USB report intervals. Observer overhead is not yet quantified.");
            return b.ToString();
        }
    }
}
