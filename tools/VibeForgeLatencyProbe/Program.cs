using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// Read-only, independent of the VibeForge process. No injected inputs, driver
// settings, controller writes or game hooks. Stopwatch uses the same QPC clock
// on both reader threads. Timestamps are observation times, not hardware times.
internal static partial class Program
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
    private const double MatchWindowMs = 100;
    private const double Enter = 0.50, Exit = 0.30;
    private const int MinimumPairs = 10;
    private static readonly string[] Channels = ["Cross / A", "Left -X", "Left +X", "Left -Y", "Left +Y", "Right -X", "Right +X", "Right -Y", "Right +Y"];
    private readonly record struct Sample(long Ticks, double LX, double LY, double RX, double RY, bool A);
    private readonly record struct Edge(long Ticks, int Channel, bool Active);
    private readonly record struct Pair(Edge Physical, Edge Virtual)
    {
        public double Delta => Ms(Virtual.Ticks - Physical.Ticks);
    }
    private sealed record Matches(List<Pair> Pairs, int PhysicalUnmatched, int VirtualUnmatched);
    private sealed record Capture(List<Sample> Samples, int ReadFailures, int UnsupportedReports, string? Error);

    private static int Main(string[] args)
    {
        try
        {
            if (args is ["--self-test"]) { SelfTest(); return 0; }
            if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Live capture requires Windows. --self-test works without a controller.");
            if (args.Length == 0 || args.SequenceEqual(new[] { "--list" })) { ListDevices(); return 0; }
            var options = Parse(args);
            List<SonyDevice> sony = EnumerateSony();
            bool native = options.TryGetValue("--native", out var nativeValue);
            if (native && nativeValue != "true") throw new ArgumentException("Use --native true for a physical-only capture.");
            int? virtualSlot = options.TryGetValue("--virtual", out var v) ? Int(v, 0, 3, "virtual slot") : null;
            if (native == virtualSlot.HasValue) throw new ArgumentException("Choose --native true OR --virtual N (correct XInput index from --list).");
            int seconds = options.TryGetValue("--seconds", out var s) ? Int(s, 5, 120, "seconds") : 30;
            string label = options.GetValueOrDefault("--label", native ? "native" : "neutral");
            if (label.Length > 40 || label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')) throw new ArgumentException("Label: use up to 40 letters, numbers, hyphens or underscores.");
            if (options.ContainsKey("--sony") && options.ContainsKey("--physical-xinput")) throw new ArgumentException("Choose one physical input source.");
            int? physicalSlot = options.TryGetValue("--physical-xinput", out var p) ? Int(p, 0, 3, "physical slot") : null;
            if (virtualSlot.HasValue && physicalSlot == virtualSlot) throw new ArgumentException("Physical and virtual slots must be different.");
            SonyDevice? device = null;
            if (physicalSlot is null)
            {
                if (sony.Count == 0) throw new InvalidOperationException("No readable USB DualSense gamepad found. Connect it by USB, close the game, and make sure it is visible to ordinary apps for this diagnostic. Use --list.");
                int index = options.TryGetValue("--sony", out var d) ? Int(d, 0, sony.Count - 1, "Sony index") : sony.Count == 1 ? 0 : throw new ArgumentException("Multiple Sony devices; specify --sony index from --list.");
                device = sony[index];
            }
            bool arrivalComparison = options.TryGetValue("--arrival-compare", out var arrivalValue);
            if (arrivalComparison)
            {
                if (arrivalValue != "true" || !native || device == null || seconds > 60)
                    throw new ArgumentException("Arrival comparison requires --native true --sony N --arrival-compare true, 5..60 seconds.");
                int pollHz = options.TryGetValue("--poll-hz", out var rate) ? Int(rate, 125, 8000, "observer polling rate") : 1000;
                return RunArrivalComparison(device, seconds, pollHz, options.GetValueOrDefault("--label", "arrival")) ? 0 : 1;
            }
            if (options.ContainsKey("--poll-hz")) throw new ArgumentException("--poll-hz requires --arrival-compare true.");
            if (virtualSlot is int vs && !ReadXbox(vs, out _)) throw new InvalidOperationException("Virtual XInput slot is unavailable. Start Vibing and use --list.");
            if (physicalSlot is int ps && !ReadXbox(ps, out _)) throw new InvalidOperationException("Physical XInput slot is unavailable.");
            Console.WriteLine("Read-only live test: physical " + (device?.Name ?? $"XInput {physicalSlot}") + (native ? " (native only; VibeForge closed)" : $" -> virtual XInput {virtualSlot}"));
            Console.WriteLine(native ? "Close Rocket League and VibeForge; ensure other remappers are stopped. Keep all controls neutral for the first 4 seconds." :
                "Close Rocket League. Ensure normal mappings and the neutral preset on both sticks. Keep the sticks centered and release buttons for the first 4 seconds after this message.");
            Console.WriteLine("Then tap Cross/A repeatedly (about 1/s); move each stick in all four directions to the edge, returning to center between movements. Hold each state at least 250 ms.");
            Console.WriteLine($"Capture: {seconds} seconds. No console output or file writes during capture.");
            Thread.Sleep(2000);
            RunCapture(device, physicalSlot, virtualSlot, seconds, label);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("Latency probe: " + ex.Message); return 1; }
    }

    private static Dictionary<string, string> Parse(string[] args)
    {
        var r = new Dictionary<string, string>(StringComparer.Ordinal);
        var allowed = new HashSet<string> { "--native", "--virtual", "--sony", "--physical-xinput", "--seconds", "--label", "--arrival-compare", "--poll-hz" };
        for (int i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || !allowed.Contains(args[i]) || !r.TryAdd(args[i], args[i + 1])) throw new ArgumentException("Use --list, --self-test, or (--native true | --virtual N) [--sony N | --physical-xinput N] [--seconds N] [--label NAME]. For USB HID comparison add --native true --arrival-compare true --poll-hz N.");
        }
        return r;
    }
    private static int Int(string s, int min, int max, string what) => int.TryParse(s, NumberStyles.None, Inv, out int n) && n >= min && n <= max ? n : throw new ArgumentException($"Invalid {what}; expected {min}..{max}.");
    private static double Axis8(byte b) => b < 128 ? (b - 128) / 128.0 : (b - 128) / 127.0;
    private static double Axis16(short s) => s < 0 ? s / 32768.0 : s / 32767.0;
    private static bool DecodeSony(byte[] b, int n, long t, out Sample s)
    {
        // USB DualSense / DualSense Edge full report 0x01, 64 bytes only.
        if (n != 64 || b[0] != 1) { s = default; return false; }
        s = new(t, Axis8(b[1]), -Axis8(b[2]), Axis8(b[3]), -Axis8(b[4]), (b[8] & 0x20) != 0);
        return true;
    }
    private static bool ReadXbox(int slot, out Sample s)
    {
        uint result = Native.XInputGetState((uint)slot, out XState state);
        long now = Stopwatch.GetTimestamp();
        s = result == 0 ? new(now, Axis16(state.LX), Axis16(state.LY), Axis16(state.RX), Axis16(state.RY), (state.Buttons & 0x1000) != 0) : default;
        return result == 0;
    }

    private static async Task<Capture> ReadSony(SonyDevice device, CancellationToken token, int capacity, ArrivalMailbox? mailbox = null)
    {
        var samples = new List<Sample>(capacity);
        int unsupported = 0;
        try
        {
            using SafeFileHandle handle = Native.CreateFile(device.Path, 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
            if (handle.IsInvalid) return new(samples, 1, 0, $"Cannot read physical controller (Windows error {Marshal.GetLastWin32Error()}); it may be hidden or unavailable.");
            using var stream = new FileStream(handle, FileAccess.Read, 1, true);
            byte[] buf = new byte[64];
            while (!token.IsCancellationRequested)
            {
                int count = await stream.ReadAsync(buf.AsMemory(), token).ConfigureAwait(false);
                long now = Stopwatch.GetTimestamp();
                if (count == 0) return new(samples, 1, unsupported, "Physical HID stream ended.");
                if (DecodeSony(buf, count, now, out var sample))
                {
                    if (mailbox != null && samples.Count >= capacity)
                        return new(samples, 0, unsupported, "Arrival comparison buffer full; repeat a shorter capture.");
                    samples.Add(sample);
                    mailbox?.Publish(sample.Ticks);
                }
                else unsupported++;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { return new(samples, 1, unsupported, "Physical HID read failed: " + ex.GetType().Name); }
        return new(samples, 0, unsupported, null);
    }

    private static void RunCapture(SonyDevice? device, int? physicalSlot, int? virtualSlot, int seconds, string label)
    {
        // Allocate before capture; record raw timestamps and values, process afterwards.
        int capacity = seconds * 2500;
        var physical = new List<Sample>(capacity);
        var output = new List<Sample>(capacity);
        using var cts = new CancellationTokenSource();
        using var timer = new SampleTimer();
        long start = Stopwatch.GetTimestamp();
        long end = start + (long)seconds * Stopwatch.Frequency;
        Task<Capture>? rawTask = device is null ? null : Task.Run(() => ReadSony(device, cts.Token, capacity));
        int physicalFailures = 0, outputFailures = 0;
        bool reverse = false;
        try
        {
            while (Stopwatch.GetTimestamp() < end)
            {
                if (physicalSlot is int p && !reverse)
                {
                    if (ReadXbox(p, out var a)) physical.Add(a); else physicalFailures++;
                }
                if (virtualSlot is int vs)
                {
                    if (ReadXbox(vs, out var b)) output.Add(b); else outputFailures++;
                }
                if (physicalSlot is int q && reverse)
                {
                    if (ReadXbox(q, out var c)) physical.Add(c); else physicalFailures++;
                }
                reverse = !reverse;
                if (rawTask?.IsCompleted == true || outputFailures > 0 || physicalFailures > 0) break;
                if (virtualSlot is null && device is not null) Thread.Sleep(10);
                else timer.Wait();
            }
        }
        finally { cts.Cancel(); }
        Capture raw;
        if (rawTask is null) raw = new(physical, physicalFailures, 0, physicalFailures > 0 ? "Physical XInput disconnected/read failed." : null);
        else if (!rawTask.Wait(TimeSpan.FromSeconds(5))) throw new InvalidOperationException("Physical HID reader did not stop; capture invalid. Check USB connection.");
        else raw = rawTask.GetAwaiter().GetResult();
        var virt = new Capture(output, outputFailures, 0, outputFailures > 0 ? "Virtual XInput disconnected/read failed." : null);
        // Trim to time overlap so startup/shutdown cannot create fake unmatched edges.
        if (raw.Samples.Count > 0 && virt.Samples.Count > 0)
        {
            long lo = Math.Max(raw.Samples[0].Ticks, virt.Samples[0].Ticks);
            long hi = Math.Min(end, Math.Min(raw.Samples[^1].Ticks, virt.Samples[^1].Ticks));
            raw = raw with { Samples = raw.Samples.Where(a => a.Ticks >= lo && a.Ticks <= hi).ToList() };
            virt = virt with { Samples = virt.Samples.Where(a => a.Ticks >= lo && a.Ticks <= hi).ToList() };
        }
        string dir = Path.Combine("publish_output", "latency", DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", Inv) + "-" + label);
        Directory.CreateDirectory(dir);
        WriteCsv(Path.Combine(dir, "physical.csv"), raw.Samples, start);
        string report;
        if (virtualSlot is int slot)
        {
            WriteCsv(Path.Combine(dir, "virtual.csv"), virt.Samples, start);
            report = Report(raw, virt, device?.Name ?? $"XInput {physicalSlot}", slot, timer.Mode, dir, start);
        }
        else
        {
            report = NativeReport(raw, device?.Name ?? $"XInput {physicalSlot}", device is not null, dir);
        }
        File.WriteAllText(Path.Combine(dir, "summary.txt"), report);
        Console.WriteLine(report);
    }

    private static List<Edge> Edges(List<Sample> samples)
    {
        var edges = new List<Edge>();
        if (samples.Count == 0) return edges;
        Span<bool> state = stackalloc bool[9];
        Span<double> values = stackalloc double[9];
        bool first = true;
        foreach (Sample s in samples)
        {
            values[0] = s.A ? 1 : 0;
            values[1] = -s.LX; values[2] = s.LX; values[3] = -s.LY; values[4] = s.LY;
            values[5] = -s.RX; values[6] = s.RX; values[7] = -s.RY; values[8] = s.RY;
            for (int c = 0; c < state.Length; c++)
            {
                bool now = values[c] >= ((!first && state[c]) ? Exit : Enter);
                if (!first && now != state[c]) edges.Add(new(s.Ticks, c, now));
                state[c] = now;
            }
            first = false;
        }
        return edges;
    }

    private static Matches Match(List<Edge> physical, List<Edge> output)
    {
        // Each stream has ordered press/release events. Match within a bounded,
        // signed time window, only the same direction/state. Reject ambiguities
        // rather than force a pairing. Fast taps may be flagged as unmatched.
        var pairs = new List<Pair>();
        int used = 0;
        foreach (int c in Enumerable.Range(0, Channels.Length))
        {
            var a = physical.Where(e => e.Channel == c).ToArray();
            var b = output.Where(e => e.Channel == c).ToArray();
            int j = 0;
            for (int i = 0; i < a.Length; i++)
            {
                while (j < b.Length && Ms(b[j].Ticks - a[i].Ticks) < -MatchWindowMs) j++;
                int candidate = -1, count = 0;
                for (int k = j; k < b.Length && Ms(b[k].Ticks - a[i].Ticks) <= MatchWindowMs; k++)
                    if (b[k].Active == a[i].Active) { candidate = k; count++; }
                if (count != 1) continue;
                // An output must not have two plausible physical counterparts.
                bool ambiguous = false;
                for (int k = i - 1; k >= 0 && Ms(b[candidate].Ticks - a[k].Ticks) <= MatchWindowMs; k--)
                    if (a[k].Active == a[i].Active && Math.Abs(Ms(b[candidate].Ticks - a[k].Ticks)) <= MatchWindowMs) { ambiguous = true; break; }
                for (int k = i + 1; !ambiguous && k < a.Length && Ms(a[k].Ticks - b[candidate].Ticks) <= MatchWindowMs; k++)
                    if (a[k].Active == a[i].Active && Math.Abs(Ms(b[candidate].Ticks - a[k].Ticks)) <= MatchWindowMs) { ambiguous = true; break; }
                if (ambiguous) continue;
                pairs.Add(new(a[i], b[candidate]));
                used++;
                j = candidate + 1;
            }
        }
        return new(pairs, physical.Count - pairs.Count, output.Count - used);
    }
    private static double Percentile(IEnumerable<double> seq, double p)
    {
        var a = seq.Order().ToArray();
        if (a.Length == 0) return double.NaN;
        double i = (a.Length - 1) * p;
        int lo = (int)Math.Floor(i), hi = (int)Math.Ceiling(i);
        return a[lo] + (a[hi] - a[lo]) * (i - lo);
    }
    private static double[] Gaps(List<Sample> samples) => samples.Zip(samples.Skip(1), (a,b) => Ms(b.Ticks-a.Ticks)).ToArray();
    private static string F(double x) => double.IsFinite(x) ? x.ToString("0.000", Inv) : "n/a";
    private static string Stats(IEnumerable<double> seq)
    {
        double[] a = seq.ToArray();
        if (a.Length == 0) return "no samples";
        return $"n={a.Length}, median={F(Percentile(a,.5))}, p95={F(Percentile(a,.95))}, p99={F(Percentile(a,.99))}, max={F(a.Max())} ms";
    }
    private static bool Neutral(Sample s) => !s.A && Math.Abs(s.LX) < Exit && Math.Abs(s.LY) < Exit && Math.Abs(s.RX) < Exit && Math.Abs(s.RY) < Exit;
    private static string NativeReport(Capture raw, string source, bool hid, string dir)
    {
        double[] gaps = Gaps(raw.Samples);
        var lines = new List<string>
        {
            "VibeForge DEV053 - physical-only baseline (NOT controller-to-game latency)",
            $"Source: {source}; observation: {(hid ? "USB HID read completions" : "XInput state queries")}",
            $"Samples: {raw.Samples.Count}; read failures: {raw.ReadFailures}; unsupported HID reports: {raw.UnsupportedReports}",
            $"Physical observation intervals: {Stats(gaps)}",
            $"Observed button transitions: {Edges(raw.Samples).Count(e => e.Channel == 0)}",
        };
        if (gaps.Length > 0)
        {
            double median = Percentile(gaps, .5);
            lines.Add($"Observation jitter (absolute deviation from median interval): {Stats(gaps.Select(g => Math.Abs(g - median)))}");
        }
        if (raw.Error != null) lines.Add(raw.Error);
        if (raw.ReadFailures > 0 || raw.UnsupportedReports > 0 || gaps.Length == 0)
            lines.Add("INVALID CAPTURE: missing or unsupported observations; repeat before comparing.");
        else
            lines.Add("Native baseline captured. Compare observation cadence using the same controller, connection and observer.");
        lines.Add("No virtual stream: no physical-to-virtual edge delay is calculated.");
        lines.Add(hid ? "Read completion intervals include OS scheduling and buffering; they are not USB bus timing." :
            "XInput queries may repeatedly observe the same report. Query cadence is not controller report rate.");
        lines.Add("Saved native summary and physical CSV to: " + dir);
        return string.Join(Environment.NewLine, lines);
    }

    private static string Report(Capture raw, Capture virt, string source, int slot, string timer, string dir, long start)
    {
        var a = Edges(raw.Samples); var b = Edges(virt.Samples); var matched = Match(a,b);
        double[] pg = Gaps(raw.Samples), vg = Gaps(virt.Samples);
        var lines = new List<string> {
            "VibeForge DEV047 - controller observation latency (NOT controller-to-game latency)",
            $"Physical: {source}; virtual XInput slot: {slot}; observer timer: {timer}",
            "Independent software observation times on one Stopwatch/QPC clock. Positive = virtual observed later; negative is retained, not clamped.",
            $"Matching: same state/direction within +/-{MatchWindowMs}ms; analog enter 50%, exit 30%; ambiguous events are not forced to match.",
            $"Physical sample intervals: {Stats(pg)}", $"Virtual observation intervals: {Stats(vg)}",
            $"Physical failures: {raw.ReadFailures}; unsupported HID reports: {raw.UnsupportedReports}; virtual failures: {virt.ReadFailures}",
            $"Matched: {matched.Pairs.Count}; unmatched physical: {matched.PhysicalUnmatched}; unmatched virtual: {matched.VirtualUnmatched}",
            ""
        };
        bool invalid = raw.Error != null || virt.Error != null || raw.UnsupportedReports > 0 || pg.Length == 0 || vg.Length == 0;
        if (raw.Error != null) lines.Add(raw.Error);
        if (virt.Error != null) lines.Add(virt.Error);
        if (raw.Samples.Count > 0 && virt.Samples.Count > 0 && (!Neutral(raw.Samples[0]) || !Neutral(virt.Samples[0]))) { lines.Add("WARNING: both streams did not start neutral; repeat with all controls released."); invalid = true; }
        if (invalid) lines.Add("INVALID CAPTURE: missing/read-failed/non-neutral/unsupported source; do not infer latency.");
        else if (matched.Pairs.Count < MinimumPairs) lines.Add("INSUFFICIENT EVENTS: repeat with at least 10 matched transitions (prefer 20+ button transitions).");
        else lines.Add("Capture contains matched transitions. Review button results first; stick thresholds also include response/calibration differences.");
        if (pg.Length > 0 && vg.Length > 0 && (Percentile(pg,.95) > 2 || Percentile(vg,.95) > 2)) lines.Add("WARNING: observer p95 interval exceeds 2ms. Sub-millisecond claims are not justified; physical report cadence or observer scheduling may limit resolution.");
        if (matched.PhysicalUnmatched + matched.VirtualUnmatched > 0) lines.Add("WARNING: unmatched observations may mean lost transitions, delay beyond the window, wrong mapping, or mismatched capture boundaries; repeat slowly on a neutral profile.");
        if (matched.Pairs.Count > 0 && matched.Pairs.Any(x => x.Delta < 0)) lines.Add("NOTE: some virtual transitions were observed first. Independent readers, report quantization and scheduling can reverse close timestamps. Do not treat negative delays as physical latency.");
        lines.Add("");
        for (int c=0;c<Channels.Length;c++)
        {
            foreach (bool active in new[]{true,false})
            {
                var group = matched.Pairs.Where(x => x.Physical.Channel == c && x.Physical.Active == active).Select(x=>x.Delta).ToArray();
                if (group.Length == 0) continue;
                lines.Add($"{Channels[c]} {(active ? "press/enter" : "release/exit")}: {Stats(group)}; min={F(group.Min())}ms; negative={group.Count(x=>x<0)}" + (group.Length < 10 ? " (small sample)" : ""));
            }
        }
        lines.Add($"Combined button observations (primary comparison): {Stats(matched.Pairs.Where(x=>x.Physical.Channel == 0).Select(x=>x.Delta))}");
        lines.Add("These are software edge observations, not USB polling frequency, actual device-to-driver submission timing, or Rocket League/display latency. Compare repeated captures using the same controller/output and settings; no automatic pass/fail latency threshold.");
        lines.Add("Saved summary and raw/paired CSVs to: " + dir);
        using var writer = new StreamWriter(Path.Combine(dir, "matched.csv"));
        writer.WriteLine("channel,active,physical_ms,virtual_ms,virtual_minus_physical_ms");
        foreach (var m in matched.Pairs.OrderBy(x=>x.Physical.Ticks)) writer.WriteLine(FormattableString.Invariant($"{Channels[m.Physical.Channel]},{m.Physical.Active},{Ms(m.Physical.Ticks-start):F6},{Ms(m.Virtual.Ticks-start):F6},{m.Delta:F6}"));
        return string.Join(Environment.NewLine, lines);
    }
    private static void WriteCsv(string path, List<Sample> samples, long start)
    {
        using var w = new StreamWriter(path);
        w.WriteLine("ms,lx,ly,rx,ry,cross_a");
        foreach(var s in samples) w.WriteLine(FormattableString.Invariant($"{Ms(s.Ticks-start):F6},{s.LX:F7},{s.LY:F7},{s.RX:F7},{s.RY:F7},{s.A}"));
    }

    private static void SelfTest()
    {
        static long T(double ms) => (long)Math.Round(ms * Stopwatch.Frequency/1000);
        static void Check(bool ok, string name) { if (!ok) throw new Exception("Self-test failed: " + name); Console.WriteLine("PASS: " + name); }
        var a = new List<Edge> { new(T(250),0,true), new(T(500),0,false), new(T(750),0,true), new(T(1000),0,false) };
        var v = a.Select(x=>x with { Ticks=x.Ticks+T(12) }).ToList();
        var m = Match(a,v);
        Check(m.Pairs.Count==4 && m.PhysicalUnmatched==0 && m.VirtualUnmatched==0 && m.Pairs.All(x=>Math.Abs(x.Delta-12)<.001), "Known 12ms lag recovered for all press/release edges");
        v = a.Select(x=>x with { Ticks=x.Ticks-T(2) }).ToList();
        m=Match(a,v);
        Check(m.Pairs.Count==4 && m.Pairs.All(x=>Math.Abs(x.Delta+2)<.001), "Negative observations are retained");
        v.RemoveAt(1); m=Match(a,v);
        Check(m.Pairs.Count==3 && m.PhysicalUnmatched==1 && m.VirtualUnmatched==0, "Missing transition not counted as success");
        v = a.Select(x=>x with { Ticks=x.Ticks+T(130) }).ToList();
        Check(Match(a,v).Pairs.Count==0, "Out-of-window transitions not paired");
        var rapid = new List<Edge>{ new(T(100),0,true),new(T(125),0,false),new(T(150),0,true) };
        var ambiguous = new List<Edge>{new(T(130),0,true)};
        Check(Match(rapid,ambiguous).Pairs.Count==0, "Ambiguous same-state physical edges not paired");
        var manyVirtual = new List<Edge>{new(T(200),0,true),new(T(220),0,false),new(T(240),0,true)};
        Check(Match(new(){new(T(210),0,true)},manyVirtual).Pairs.Count==0,"Ambiguous virtual candidates not paired");
        Check(Match(new(),new()).Pairs.Count==0,"No samples stays empty");
        var e = Edges(new(){new(T(0),0,0,0,0,false),new(T(10),.55,0,0,0,true),new(T(20),.40,0,0,0,true),new(T(30),.29,0,0,0,false),new(T(40),-.8,0,0,0,false)});
        Check(e.Count==5 && e.Any(x=>x.Channel==2&&x.Active&&x.Ticks==T(10)) && e.Any(x=>x.Channel==2&&!x.Active&&x.Ticks==T(30)) && e.Any(x=>x.Channel==1&&x.Active),"Stick enter/exit hysteresis and negative direction");
        byte[] report=new byte[64]; report[0]=1; report[1]=0; report[2]=0; report[3]=128;report[4]=255;report[8]=0x20;
        Check(DecodeSony(report,64,0,out Sample sony)&&sony.LX==-1&&sony.LY==1&&sony.RX==0&&sony.RY==-1&&sony.A,"DualSense USB axis and Cross decoding");
        report[0]=0x31;
        Check(!DecodeSony(report,64,0,out _) && !DecodeSony(report,8,0,out _),"Unsupported report not mistaken for neutral");
        Check(Math.Abs(Percentile(new double[]{1,2,3,4,5},.95)-4.8)<1e-10 && double.IsNaN(Percentile(Array.Empty<double>(),.5)),"Percentile calculation and empty guard");
        string native = NativeReport(new Capture(new List<Sample> { new(T(0),0,0,0,0,false), new(T(1),0,0,0,0,true), new(T(2),0,0,0,0,false) }, 0, 0, null), "synthetic", true, ".");
        Check(native.Contains("Native baseline captured") && native.Contains("Observed button transitions: 2") && native.Contains("No virtual stream"), "Physical-only baseline reports cadence without inventing edge delay");
        Check(NativeReport(new Capture(new(), 1, 0, "Disconnected"), "synthetic", false, ".").Contains("INVALID CAPTURE"), "Native read failures invalidate capture");
        Check(Parse(new[] { "--native", "true", "--sony", "0" })["--native"] == "true", "Native CLI accepts the physical-only flag");
        ArrivalSelfTest(Check);
        Console.WriteLine("All synthetic tests passed. Hardware capture still requires Windows and real controllers.");
    }

    private static void ListDevices()
    {
        var sony = EnumerateSony();
        Console.WriteLine("USB DualSense HID gamepads visible to this process (indices are current enumeration order):");
        for (int i=0;i<sony.Count;i++) Console.WriteLine($"  --sony {i}: {sony[i].Name}");
        if(sony.Count==0) Console.WriteLine("  None. Connect via USB and check physical controller visibility.");
        Console.WriteLine("Windows XInput slots (physical/virtual identity must be confirmed by tester):");
        for(int i=0;i<4;i++) Console.WriteLine($"  slot {i}: {(ReadXbox(i,out _) ? "connected" : "not connected")}");
    }
    private sealed record SonyDevice(string Path, string Name);
    private static List<SonyDevice> EnumerateSony()
    {
        var results = new List<SonyDevice>();
        Native.HidD_GetHidGuid(out var guid);
        IntPtr set=Native.SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, 0x12);
        if(set==new IntPtr(-1)) throw new InvalidOperationException("Could not enumerate HID devices.");
        try
        {
            for(uint i=0;;i++)
            {
                var info = new DeviceInterface { Size = Marshal.SizeOf<DeviceInterface>() };
                if(!Native.SetupDiEnumDeviceInterfaces(set,IntPtr.Zero,ref guid,i,ref info)) break;
                int size=0;
                Native.SetupDiGetDeviceInterfaceDetail(set,ref info,IntPtr.Zero,0,ref size,IntPtr.Zero);
                if(size<=0) continue;
                IntPtr detail=Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.WriteInt32(detail,IntPtr.Size==8 ? 8 : 6);
                    if(!Native.SetupDiGetDeviceInterfaceDetail(set,ref info,detail,size,ref size,IntPtr.Zero))continue;
                    string? path=Marshal.PtrToStringUni(detail+4);
                    if(string.IsNullOrEmpty(path)) continue;
                    using SafeFileHandle h=Native.CreateFile(path,0,3,IntPtr.Zero,3,0,IntPtr.Zero);
                    if(h.IsInvalid)continue;
                    var attrs=new HidAttributes{Size=Marshal.SizeOf<HidAttributes>()};
                    if(!Native.HidD_GetAttributes(h,ref attrs)||attrs.Vendor!=0x054c||attrs.Product is not (0x0ce6 or 0x0df2))continue;
                    if(!Native.HidD_GetPreparsedData(h,out IntPtr data))continue;
                    try
                    {
                        if(Native.HidP_GetCaps(data,out var caps)!=0x00110000||caps.UsagePage!=1||caps.Usage!=5||caps.InputReportBytes!=64)continue;
                        results.Add(new(path,attrs.Product==0x0ce6 ? "DualSense (64-byte USB gamepad reports)" : "DualSense Edge (64-byte USB gamepad reports)"));
                    }
                    finally{Native.HidD_FreePreparsedData(data);}
                }
                finally{Marshal.FreeHGlobal(detail);}
            }
        }
        finally{Native.SetupDiDestroyDeviceInfoList(set);}
        return results;
    }

    // Windows 10/11 high-resolution waitable timer, no global timer-resolution
    // setting. Fall back without claiming 1 kHz if unavailable; actual cadence
    // and quality warnings come from measured observation intervals.
    private sealed class SampleTimer : IDisposable
    {
        private IntPtr _handle = Native.CreateWaitableTimerEx(IntPtr.Zero,null,2,0x1F0003);
        private bool _fallback;
        public string Mode => _handle==IntPtr.Zero||_fallback ? "Sleep(1) fallback used" : "high-resolution waitable timer";
        public void Wait() => Wait100Ns(5000);
        internal void WaitFor(long stopwatchTicks)
        {
            if (stopwatchTicks <= 0) return;
            Wait100Ns(Math.Max(1L, (long)Math.Ceiling(stopwatchTicks * (10_000_000.0 / Stopwatch.Frequency))));
        }
        private void Wait100Ns(long duration)
        {
            if(_handle!=IntPtr.Zero&&!_fallback)
            {
                long due=-duration;
                if(Native.SetWaitableTimer(_handle,ref due,0,IntPtr.Zero,IntPtr.Zero,false)&&Native.WaitForSingleObject(_handle,50)==0)return;
                _fallback=true;
            }
            Thread.Sleep(1);
        }
        public void Dispose(){if(_handle!=IntPtr.Zero){Native.CloseHandle(_handle);_handle=IntPtr.Zero;}}
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct XState { public uint Packet; public ushort Buttons; public byte LT,RT; public short LX,LY,RX,RY; }
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInterface { public int Size; public Guid Guid; public int Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    private struct HidAttributes { public int Size; public ushort Vendor,Product,Version; }
    [StructLayout(LayoutKind.Explicit,Size=64)]
    private struct HidCaps { [FieldOffset(0)]public ushort Usage; [FieldOffset(2)]public ushort UsagePage; [FieldOffset(4)]public ushort InputReportBytes; }
    private static class Native
    {
        [DllImport("xinput1_4.dll",ExactSpelling=true)] public static extern uint XInputGetState(uint slot,out XState state);
        [DllImport("kernel32.dll",EntryPoint="CreateFileW",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)] public static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr sec,uint creation,uint flags,IntPtr template);
        [DllImport("hid.dll")]public static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")][return:MarshalAs(UnmanagedType.U1)]public static extern bool HidD_GetAttributes(SafeFileHandle h,ref HidAttributes attrs);
        [DllImport("hid.dll")][return:MarshalAs(UnmanagedType.U1)]public static extern bool HidD_GetPreparsedData(SafeFileHandle h,out IntPtr data);
        [DllImport("hid.dll")][return:MarshalAs(UnmanagedType.U1)]public static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")]public static extern int HidP_GetCaps(IntPtr data,out HidCaps caps);
        [DllImport("setupapi.dll",EntryPoint="SetupDiGetClassDevsW",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]public static extern IntPtr SetupDiGetClassDevs(ref Guid guid,string? enumerator,IntPtr parent,uint flags);
        [DllImport("setupapi.dll",SetLastError=true)]public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set,IntPtr info,ref Guid guid,uint index,ref DeviceInterface data);
        [DllImport("setupapi.dll",EntryPoint="SetupDiGetDeviceInterfaceDetailW",SetLastError=true,ExactSpelling=true)]public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set,ref DeviceInterface data,IntPtr detail,int bytes,ref int needed,IntPtr info);
        [DllImport("setupapi.dll",SetLastError=true)]public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll",EntryPoint="CreateWaitableTimerExW",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]public static extern IntPtr CreateWaitableTimerEx(IntPtr attributes,string? name,uint flags,uint access);
        [DllImport("kernel32.dll",SetLastError=true)]public static extern bool SetWaitableTimer(IntPtr timer,ref long time,int period,IntPtr completion,IntPtr arg,bool resume);
        [DllImport("kernel32.dll")]public static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
        [DllImport("kernel32.dll")]public static extern bool CloseHandle(IntPtr handle);
    }
}
