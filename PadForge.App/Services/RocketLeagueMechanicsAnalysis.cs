using System;
using System.Text;
using PadForge.Common.Input;

namespace PadForge.Services
{
    // Offline only. No engine state, game hooks, or output dependency.
    internal static class RocketLeagueMechanicsAnalysis
    {
        private static readonly string[] Names = { "Perfect cardinals", "Perfect diagonals", "Stall",
            "Speedflip", "Flip cancel", "Half flip" };
        private static double Angle(TracePoint p) => Math.Atan2(p.Ny, p.Nx) * 180 / Math.PI;
        private static double Error(double angle, double target) =>
            Math.Abs(Math.IEEERemainder(angle - target, 360));
        private static double Near(double angle, bool diagonal) =>
            Error(angle, Math.Round((angle - (diagonal ? 45 : 0)) / 90) * 90 + (diagonal ? 45 : 0));
        private static bool Exact(TracePoint p, bool diagonal) => diagonal
            ? Math.Abs(Math.Abs(p.Nx) - Math.Abs(p.Ny)) <= 1.0 / 32767
            : p.X == 0 || p.Y == 0;
        private static string P(TracePoint p) =>
            FormattableString.Invariant($"X {p.Nx:F5}, Y {p.Ny:F5}, angle {Angle(p):F2}°, radius {p.Radius:F3}");

        internal static string Describe(StickTraceDocument doc, bool right, int mode, double tolerance,
            ushort jump, ushort airRoll)
        {
            doc.Validate();
            if ((uint)mode >= Names.Length || !double.IsFinite(tolerance) || tolerance < 0 || tolerance > 45)
                throw new ArgumentException("Select a mechanic and a valid angle tolerance.");
            var b = new StringBuilder();
            b.AppendLine($"PRACTICE — {Names[mode]} | {(right ? "Right" : "Left")} stick");
            b.AppendLine(FormattableString.Invariant($"Angle reference: right 0°, up +90°, left ±180°, down −90°. Tolerance ±{tolerance:F1}°."));
            b.AppendLine("Measured before virtual output combination; no game-side success or hardware latency is inferred.");
            if (doc.Completion != "Completed") b.AppendLine("CHECK: recording ended early; results cover only captured samples.");
            if (mode <= 1)
            {
                Directions(doc, right, mode == 1, tolerance, b);
                return b.ToString();
            }
            if (jump == 0) throw new ArgumentException("Choose the mapped jump button.");
            if (mode == 2 && jump == airRoll) throw new ArgumentException("Choose different jump and air-roll buttons.");
            Events(doc, right, mode, tolerance, jump, airRoll, b);
            return b.ToString();
        }

        private static void Directions(StickTraceDocument doc, bool right, bool diagonal, double tolerance, StringBuilder b)
        {
            // Independent direction bins, for identifying asymmetry rather than
            // averaging left and right errors into one reassuring number.
            string[] labels = diagonal ? new[] { "Up-right", "Up-left", "Down-left", "Down-right" }
                : new[] { "Right", "Up", "Left", "Down" };
            for (int lane = 1; lane <= 2; lane++)
            {
                int[] total = new int[4], near = new int[4], exact = new int[4];
                double[] sum = new double[4], max = new double[4], longest = new double[4], hold = new double[4];
                long previous = -1;
                int prior = -1;
                foreach (var f in doc.Frames)
                {
                    var p = (lane == 1 ? f.Mapped : f.Processed).Stick(right);
                    if (p.Radius < .7) { prior = -1; previous = f.Ticks; continue; }
                    double angle = Angle(p), err = Near(angle, diagonal);
                    int idx = ((int)Math.Round((angle - (diagonal ? 45 : 0)) / 90) % 4 + 4) % 4;
                    total[idx]++; sum[idx] += err; max[idx] = Math.Max(max[idx], err);
                    bool within = err <= tolerance;
                    if (within) near[idx]++;
                    if (Exact(p, diagonal) && err <= 0.01) exact[idx]++;
                    double dt = previous < 0 ? 0 : (f.Ticks - previous) * 1000.0 / doc.Frequency;
                    if (within)
                    {
                        hold[idx] = idx == prior && dt <= 100 ? hold[idx] + dt : 0;
                        longest[idx] = Math.Max(longest[idx], hold[idx]);
                        prior = idx;
                    }
                    else prior = -1;
                    previous = f.Ticks;
                }
                b.AppendLine().AppendLine(lane == 1 ? "BEFORE TUNING" : "AFTER TUNING");
                foreach (int i in new[] { 0, 1, 2, 3 })
                {
                    if (total[i] == 0) { b.AppendLine($"{labels[i]}: not observed."); continue; }
                    b.AppendLine(FormattableString.Invariant($"{labels[i]}: {near[i] * 100.0 / total[i]:F1}% within tolerance, {exact[i]} exact{(diagonal ? " (within one normalized count)" : " (other axis zero)")}/{total[i]} samples; mean error {sum[i] / total[i]:F2}°, max {max[i]:F2}°; longest observed hold {longest[i]:F0} ms."));
                }
            }
            b.AppendLine("Samples include movement toward and away from directions. Hold one direction at a time for comparable results.");
        }

        private static void Events(StickTraceDocument doc, bool right, int mode, double tolerance, ushort jump, ushort roll, StringBuilder b)
        {
            int edges = 0, pairs = 0, qualifying = 0, reversals = 0;
            long first = -1, second = -1;
            double initialAngle = 0;
            var frames = doc.Frames;
            bool held = (frames[0].Processed.Buttons & jump) != 0;
            for (int i = 1; i < frames.Length; i++)
            {
                var f = frames[i];
                bool down = (f.Processed.Buttons & jump) != 0;
                var p = f.Processed.Stick(right);
                long delta = f.Ticks - frames[i - 1].Ticks;
                if (delta > doc.Frequency / 10)
                {
                    // Unknown button transitions or timing through a data gap.
                    first = second = -1; held = down; continue;
                }
                bool rising = down && !held;
                held = down;
                if (rising)
                {
                    edges++;
                    if (mode == 2)
                    {
                        double err = Math.Min(Error(Angle(p), 0), Error(Angle(p), 180));
                        bool side = p.Radius >= .7 && err <= tolerance;
                        bool rollHeld = roll != 0 && (f.Processed.Buttons & roll) != 0;
                        if (side && (roll == 0 || rollHeld)) qualifying++;
                        if (edges <= 12) b.AppendLine(FormattableString.Invariant(
                            $"Jump #{edges} at {f.Ticks * 1000.0 / doc.Frequency:F0} ms: {P(p)}; horizontal error {err:F2}°, Y zero: {p.Y == 0}, air roll: {(roll == 0 ? "not specified" : rollHeld ? "held" : "not held")}."));
                        continue;
                    }
                    if (first < 0 || f.Ticks - first > doc.Frequency * 1.5)
                    {
                        // Do not infer a jump prior to the first observed edge.
                        first = f.Ticks; second = -1;
                        continue;
                    }
                    pairs++;
                    double gap = (f.Ticks - first) * 1000.0 / doc.Frequency;
                    first = -1; second = f.Ticks; initialAngle = Angle(p);
                    double targetError = mode == 3 ? Error(initialAngle, 90)
                        : mode == 5 ? Error(initialAngle, -90) : 0;
                    if (pairs <= 12)
                    {
                        string note = mode == 3 ? FormattableString.Invariant($"; angle from forward {targetError:F2}°.") :
                            mode == 5 ? FormattableString.Invariant($"; angle from backward {targetError:F2}°.") : ".";
                        b.AppendLine(FormattableString.Invariant($"Jump pair #{pairs}: {gap:F1} ms between edges; second-edge {P(p)}") + note);
                    }
                    if (p.Radius < .7) second = -1;
                }
                if (second >= 0)
                {
                    if (f.Ticks - second > doc.Frequency) { second = -1; continue; }
                    // Measure opposite-stick motion, not whether a car flip
                    // was cancelled. For half flips, the reference is up.
                    double target = mode == 5 ? 90 : mode == 3 ? -90 : initialAngle + 180;
                    if (p.Radius >= .7 && Error(Angle(p), target) <= tolerance && f.Ticks > second)
                    {
                        reversals++;
                        if (pairs <= 12) b.AppendLine(FormattableString.Invariant(
                            $"  Direction change: {(f.Ticks - second) * 1000.0 / doc.Frequency:F1} ms after second edge; {P(p)}; reference error {Error(Angle(p), target):F2}°."));
                        second = -1;
                    }
                }
            }
            if (mode == 2)
            {
                b.AppendLine($"Observed {edges} jump edges; {qualifying} with horizontal input within tolerance{(roll == 0 ? " (air roll not checked)" : " and selected air roll held")}.");
                b.AppendLine("Use the appropriate opposite air-roll binding for the side you practice; this report cannot determine your Rocket League bindings.");
            }
            else
            {
                b.AppendLine($"Observed {edges} jump edges, {pairs} non-overlapping pairs within 1.5 s, {reversals} direction changes within 1 s of the second edge.");
                b.AppendLine(mode == 5 ? "Direction-change reference: forward. Pairing alone does not establish a backflip."
                    : mode == 3 ? "Direction-change reference: down. This is a measurement reference, not a required speedflip angle."
                    : "Direction-change reference: opposite of the stick angle at the second jump edge. This is a measurement reference, not a required Rocket League angle.");
            }
            if (edges > 0) b.AppendLine("Only the first 12 individual events/pairs are shown; the counts include the whole trace.");
        }
    }
}
