using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using PadForge.Common.Input;
using PadForge.Engine.Data;

namespace PadForge.Services
{
    internal static class StickTraceAnalysis
    {
        internal static TracePoint Point(StickTraceFrame f, bool right, int lane) => lane switch
        {
            0 => right ? f.RawRight : f.RawLeft,
            1 => f.Mapped.Stick(right),
            _ => f.Processed.Stick(right)
        };

        // Fresh, isolated runtime, same production transform as the benchmark
        // tests. Recorded time deltas and button/trigger states are preserved.
        // Never creates an InputManager or submits a virtual controller report.
        internal static TracePoint[] Replay(StickTraceDocument doc, PadSetting settings, bool right)
        {
            doc.Validate();
            var session = new InputManager.StickTuningTestSession(settings);
            var results = new TracePoint[doc.Frames.Length];
            long origin = doc.Frames[0].Ticks;
            for (int i = 0; i < results.Length; i++)
            {
                var f = doc.Frames[i];
                var gp = f.Mapped.ToGamepad();
                session.Apply(ref gp, 1 + f.Ticks - origin, doc.Frequency);
                results[i] = TracePad.From(gp).Stick(right);
            }
            return results;
        }

        private static string P(double value) => (value * 100).ToString("F2", CultureInfo.InvariantCulture) + "%";
        internal static string Describe(StickTraceDocument doc, bool right)
        {
            doc.Validate();
            var b = new StringBuilder();
            double elapsed = doc.Frames[^1].Ticks / (double)doc.Frequency;
            b.AppendLine($"{doc.Source} | {(right ? "Right" : "Left")} stick | {doc.Completion}");
            b.AppendLine(FormattableString.Invariant($"Samples: {doc.Frames.Length:N0}; last observation {elapsed:F2}s."));
            double maxGap = 0;
            for (int i = 1; i < doc.Frames.Length; i++)
                maxGap = Math.Max(maxGap, (doc.Frames[i].Ticks - doc.Frames[i - 1].Ticks) / (double)doc.Frequency);
            b.AppendLine(FormattableString.Invariant($"Largest observation gap: {maxGap * 1000:F2} ms (engine observations, not USB polling)."));
            if (doc.Frames[0].Ticks > doc.Frequency / 2 || maxGap > .1 || elapsed < (doc.Purpose == "Calibration" ? 19 : 14) || doc.Completion != "Completed")
                b.AppendLine("CHECK: capture is incomplete or contains gaps. Repeat for comparable results.");
            if (doc.Purpose == "Practice")
            {
                b.AppendLine("Practice recording: use the mechanics analyzer below. Center/rim/release calibration estimates are not applicable.");
                return b.ToString();
            }
            foreach (int lane in new[] { 0, 1, 2 })
            {
                b.AppendLine().AppendLine(lane == 0 ? "PHYSICAL — engine raw axes" : lane == 1 ? "MAPPED — before tuning" : "PROCESSED — assignment output before combination");
                AnalyzeLane(doc, right, lane, b);
            }
            b.AppendLine().AppendLine("Coverage and stability are observed estimates, not guaranteed hardware resolution, report cadence, or a hardware return delay.");
            b.AppendLine("Circularity assumes a circular target: square/hybrid output intentionally has a different boundary. Only interpret the physical lane as a hardware estimate.");
            return b.ToString();
        }

        private static void AnalyzeLane(StickTraceDocument doc, bool right, int lane, StringBuilder b)
        {
            var rest = new List<TracePoint>();
            var xs = new HashSet<short>(); var ys = new HashSet<short>();
            double[] rim = new double[36];
            double xp = 0, xn = 0, yp = 0, yn = 0;
            var returns = new List<double>();
            long lastFar = -1, near = -1, previous = -1;
            foreach (var f in doc.Frames)
            {
                TracePoint p = Point(f, right, lane);
                double t = f.Ticks / (double)doc.Frequency;
                if (t <= 3) rest.Add(p);
                if (t > 3 && t <= 10)
                {
                    xs.Add(p.X); ys.Add(p.Y);
                    double r = p.Radius;
                    if (r >= .25)
                    {
                        double a = Math.Atan2(p.Ny, p.Nx);
                        int idx = (int)Math.Floor((a + Math.PI) / (2 * Math.PI) * rim.Length) % rim.Length;
                        rim[idx] = Math.Max(rim[idx], r);
                    }
                    xp = Math.Max(xp, p.Nx); xn = Math.Max(xn, -p.Nx);
                    yp = Math.Max(yp, p.Ny); yn = Math.Max(yn, -p.Ny);
                }
                if (t > 10 && doc.Purpose != "Calibration")
                {
                    if (previous >= 0 && f.Ticks - previous > doc.Frequency / 10) { lastFar = near = -1; }
                    if (p.Radius >= .7) { lastFar = f.Ticks; near = -1; }
                    else if (p.Radius <= .08 && lastFar >= 0)
                    {
                        if (near < 0) near = f.Ticks;
                        if (f.Ticks - near >= doc.Frequency / 10)
                        { returns.Add((near - lastFar) * 1000.0 / doc.Frequency); lastFar = near = -1; }
                    }
                    else near = -1;
                    previous = f.Ticks;
                }
            }
            if (rest.Count > 1)
            {
                double x = rest.Average(p => p.Nx), y = rest.Average(p => p.Ny);
                double rms = Math.Sqrt(rest.Average(p => (p.Nx-x)*(p.Nx-x)+(p.Ny-y)*(p.Ny-y)));
                b.AppendLine($"Center mean X {P(x)}, Y {P(y)}; drift magnitude {P(Math.Sqrt(x*x+y*y))}; noise RMS {P(rms)}; peak radius {P(rest.Max(p => p.Radius))}.");
            }
            else b.AppendLine("Center: insufficient observations.");
            var covered = rim.Where(r => r > 0).ToArray();
            b.AppendLine($"Rim coverage {covered.Length}/{rim.Length} sectors; axis extrema L {P(xn)} R {P(xp)} D {P(yn)} U {P(yp)}.");
            b.AppendLine($"L/R asymmetry {P(Math.Abs(xp-xn))}; U/D asymmetry {P(Math.Abs(yp-yn))}.");
            if (covered.Length >= 30)
                b.AppendLine($"Circle-reference mean absolute radial error {P(covered.Average(r => Math.Abs(r-1)))}; weakest sector {P(covered.Min())}.");
            else b.AppendLine("Circularity estimate withheld: rotate around the full rim for at least 30 sectors.");
            b.AppendLine($"Observed distinct values X {xs.Count}, Y {ys.Count}; smallest observed step X {SmallestStep(xs)}, Y {SmallestStep(ys)} (raw signed counts, not sensor bit depth).");
            if (returns.Count != 0)
                b.AppendLine(FormattableString.Invariant($"Observed release transitions to within 8% radius (stable 100 ms): {returns.Count}; mean last ≥70% to first near-center {returns.Average():F2} ms."));
            else if (doc.Purpose != "Calibration") b.AppendLine("Return-to-center: no qualifying release detected; flick and release during the last phase.");
        }

        private static string SmallestStep(HashSet<short> values)
        {
            if (values.Count < 2) return "n/a";
            var sorted = values.OrderBy(x => x).ToArray();
            int gap = int.MaxValue;
            for (int i = 1; i < sorted.Length; i++) gap = Math.Min(gap, sorted[i] - (int)sorted[i-1]);
            return gap.ToString(CultureInfo.InvariantCulture);
        }

        internal static string Compare(StickTraceDocument doc, TracePoint[] replay, bool right, string label)
        {
            if (replay.Length != doc.Frames.Length) throw new ArgumentException("Trace length mismatch.");
            double sum = 0, max = 0; int count = 0, exact = 0;
            for (int i = 0; i < replay.Length; i++)
            {
                if (doc.Frames[i].Ticks - doc.Frames[0].Ticks < doc.Frequency) continue;
                var observed = doc.Frames[i].Processed.Stick(right);
                double dx = replay[i].Nx-observed.Nx, dy = replay[i].Ny-observed.Ny;
                double e = Math.Sqrt(dx*dx+dy*dy);
                sum += e*e; max = Math.Max(max,e); count++;
                if (replay[i] == observed) exact++;
            }
            return count == 0 ? "Replay: insufficient samples after the first-second warmup." :
                $"Offline replay ({label}): exact pairs {exact}/{count}; RMS difference {P(Math.Sqrt(sum/count))}; largest {P(max)}.\n" +
                "Replay starts with fresh filter history and uses observed mapping timestamps. Differences may reflect initial history, timing, configuration or mapping; not proof of a game-input defect.";
        }
    }
}
