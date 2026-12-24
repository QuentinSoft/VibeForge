using System.Diagnostics;
using System.Text;

internal static partial class Program
{
    private readonly record struct ArrivalObservation(int Sequence, long Arrival, long Publication, long Observed);
    private sealed record ArrivalCoverage(int First, int Last, int Unique, int Repeated, int Skipped);

    // One writer (the existing USB HID async reader), one timer observer.
    // The writer publishes a report sequence and the QPC times as a coherent
    // pair. Readers retry at most three times rather than waiting on a lock.
    // All buffers are bounded; neither path writes files while capturing.
    private sealed class ArrivalMailbox
    {
        private long _version, _arrival, _publication;
        private int _sequence;
        internal readonly long[] EventDelays;
        internal ArrivalMailbox(int capacity) => EventDelays = new long[capacity];

        internal void Publish(long arrival)
        {
            Interlocked.Increment(ref _version);
            Volatile.Write(ref _arrival, arrival);
            long now = Stopwatch.GetTimestamp();
            Volatile.Write(ref _publication, now);
            EventDelays[_sequence++] = now - arrival;
            Volatile.Write(ref _version, 2L * _sequence);
        }

        internal bool TryObserve(out ArrivalObservation observation)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                long before = Interlocked.Read(ref _version);
                if (before == 0) break;
                if ((before & 1) != 0) continue;
                long arrival = Volatile.Read(ref _arrival);
                long publication = Volatile.Read(ref _publication);
                if (Interlocked.Read(ref _version) != before) continue;
                observation = new((int)(before / 2), arrival, publication, Stopwatch.GetTimestamp());
                return true;
            }
            observation = default;
            return false;
        }
    }

    private static ArrivalCoverage Coverage(IReadOnlyList<ArrivalObservation> observations)
    {
        if (observations.Count == 0) return new(0, 0, 0, 0, 0);
        int first = observations[0].Sequence, last = first, unique = 1, repeated = 0, skipped = 0;
        for (int i = 1; i < observations.Count; i++)
        {
            int seq = observations[i].Sequence;
            if (seq == last) repeated++;
            else if (seq > last)
            {
                skipped += seq - last - 1;
                unique++;
                last = seq;
            }
        }
        return new(first, last, unique, repeated, skipped);
    }

    private static bool RunArrivalComparison(SonyDevice device, int seconds, int pollHz, string label)
    {
        Console.WriteLine("DEV057: USB DualSense report-arrival versus timer sampling (read-only).");
        Console.WriteLine("Close VibeForge, Rocket League and other controller remappers. Move the sticks and tap Cross repeatedly.");
        Console.WriteLine("Both consumers share one native HID reader. This is not a measurement of SDL or game latency.");
        Console.WriteLine($"Capture: {seconds}s; requested observer rate: {pollHz} Hz.");
        int capacity = Math.Min(600000, seconds * 10000);
        var mailbox = new ArrivalMailbox(capacity);
        var observations = new List<ArrivalObservation>(Math.Min(capacity, seconds * pollHz + 100));
        using var cts = new CancellationTokenSource();
        using var timer = new SampleTimer();
        long start = Stopwatch.GetTimestamp(), end = start + seconds * Stopwatch.Frequency;
        long period = Math.Max(1, (long)Math.Round(Stopwatch.Frequency / (double)pollHz));
        long next = start;
        int unavailable = 0, missedWakes = 0;
        bool observerCapped = false;
        Task<Capture> rawTask = Task.Run(() => ReadSony(device, cts.Token, capacity, mailbox));
        try
        {
            while (!rawTask.IsCompleted)
            {
                long now = Stopwatch.GetTimestamp();
                if (now >= end) break;
                if (now < next) { timer.WaitFor(next - now); continue; }
                if (observations.Count == capacity) { observerCapped = true; break; }
                if (mailbox.TryObserve(out var observation)) observations.Add(observation);
                else unavailable++;
                // Absolute schedule. Skip expired ticks rather than burst
                // repeatedly through the same latest report after a stall.
                long periods = 1 + (now - next) / period;
                missedWakes += (int)(periods - 1);
                next += periods * period;
            }
        }
        finally { cts.Cancel(); }
        if (!rawTask.Wait(TimeSpan.FromSeconds(5)))
            throw new InvalidOperationException("Physical HID reader did not stop; capture invalid.");
        Capture raw = rawTask.GetAwaiter().GetResult();

        observations.RemoveAll(o => o.Sequence < 1 || o.Sequence > raw.Samples.Count || o.Observed > end);
        ArrivalCoverage coverage = Coverage(observations);
        var unique = new List<ArrivalObservation>(coverage.Unique);
        int previous = 0;
        foreach (var o in observations)
        {
            if (o.Sequence != previous) unique.Add(o);
            previous = o.Sequence;
        }
        // Compare edges only across the common report range. An overwritten
        // report is not necessarily a lost control transition (unchanged
        // reports are common), so expose both quantities separately.
        var eventSamples = coverage.Unique > 0
            ? raw.Samples.GetRange(coverage.First - 1, coverage.Last - coverage.First + 1)
            : new List<Sample>();
        var timerSamples = unique.Select(o => raw.Samples[o.Sequence - 1] with { Ticks = o.Observed }).ToList();
        var report = new StringBuilder("VibeForge DEV057 — report-arrival vs timer sampling experiment\n");
        report.AppendLine($"Device: {device.Name}; requested timer rate: {pollHz} Hz; timer: {timer.Mode}");
        report.AppendLine($"Reports decoded: {raw.Samples.Count}; observer polls with a report: {observations.Count}; unavailable snapshots: {unavailable}; scheduled ticks skipped: {missedWakes}");
        report.AppendLine($"Unique reports seen: {coverage.Unique}; repeated observations: {coverage.Repeated}; intervening reports not individually sampled: {coverage.Skipped}");
        report.AppendLine($"Read completion → immediate decoded publication timestamp: {Stats(eventSamples.Select((_, i) => Ms(mailbox.EventDelays[coverage.First - 1 + i])))}");
        report.AppendLine($"Read completion → first timer observation of each sampled report: {Stats(unique.Select(o => Ms(o.Observed - o.Arrival)))}");
        report.AppendLine($"Publication → first timer observation of each sampled report: {Stats(unique.Select(o => Ms(o.Observed - o.Publication)))}");
        report.AppendLine($"Actual timer observation intervals: {Stats(observations.Zip(observations.Skip(1), (a,b) => Ms(b.Observed - a.Observed)))}");
        report.AppendLine($"HID read completion intervals (common observation range): {Stats(Gaps(eventSamples))}");
        var actualEdges = Edges(eventSamples);
        var sampledEdges = Edges(timerSamples);
        report.AppendLine("Threshold crossings / button changes in the shared report range:");
        for (int channel = 0; channel < Channels.Length; channel++)
        {
            int id = channel;
            report.AppendLine($"  {Channels[channel]}: arrival {actualEdges.Count(e => e.Channel == id)}; sampled {sampledEdges.Count(e => e.Channel == id)}");
        }
        if (raw.Error != null) report.AppendLine("Reader: " + raw.Error);
        bool valid = !observerCapped && raw.Error == null && raw.ReadFailures == 0 && raw.UnsupportedReports == 0 && coverage.Unique >= 2;
        if (!valid)
            report.AppendLine("INCOMPLETE / INVALID: repeat with a readable controller, supported reports and sufficient buffer/time.");
        else report.AppendLine("Capture completed. Repeat at the same rate under idle and gaming-like system load.");
        report.AppendLine("Immediate publication is a minimal local event-side operation, not a fully mapped virtual-controller submission. Timer results include observer scheduling and may omit brief transitions; they do not prove a game lost input.");
        report.AppendLine("This compares two consumers of one USB HID stream, not SDL versus HIDMaestro transport or physical-to-game latency. No inputs are sent and VibeForge's production backend is unchanged.");

        string dir = Path.Combine("publish_output", "latency", DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", Inv) + "-" + label);
        Directory.CreateDirectory(dir);
        WriteCsv(Path.Combine(dir, "physical.csv"), raw.Samples, start);
        using (var csv = new StreamWriter(Path.Combine(dir, "arrival-observations.csv")))
        {
            csv.WriteLine("sequence,read_completed_ms,published_ms,observed_ms,read_to_observation_ms");
            foreach (var o in observations)
                csv.WriteLine(FormattableString.Invariant($"{o.Sequence},{Ms(o.Arrival-start):F6},{Ms(o.Publication-start):F6},{Ms(o.Observed-start):F6},{Ms(o.Observed-o.Arrival):F6}"));
        }
        File.WriteAllText(Path.Combine(dir, "summary.txt"), report.ToString());
        Console.WriteLine(report.ToString());
        Console.WriteLine("Saved to: " + dir);
        return valid;
    }

    private static void ArrivalSelfTest(Action<bool, string> check)
    {
        var c = Coverage(new ArrivalObservation[] { new(4, 1, 2, 3), new(4, 1, 2, 4), new(7, 5, 6, 8) });
        check(c.First == 4 && c.Last == 7 && c.Unique == 2 && c.Repeated == 1 && c.Skipped == 2,
            "Arrival comparison separates repeated queries from overwritten reports and capture boundaries");
        var mailbox = new ArrivalMailbox(2);
        check(!mailbox.TryObserve(out _), "No publication is not a neutral report");
        long now = Stopwatch.GetTimestamp();
        mailbox.Publish(now);
        check(mailbox.TryObserve(out var observed) && observed.Sequence == 1 && observed.Arrival == now &&
            observed.Publication >= now && observed.Observed >= observed.Publication, "Arrival mailbox preserves coherent sequence and observation times");
        check(Coverage(Array.Empty<ArrivalObservation>()).Unique == 0, "Empty arrival trace does not invent reports");
    }
}
