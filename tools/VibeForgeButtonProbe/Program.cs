using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// Read-only observations. No device writes, simulated inputs, game hooks, or
// driver changes. Physical USB HID and virtual XInput use the same QPC clock.
internal static class Program
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly (string Name, ushort Bit)[] Buttons =
    [
        ("Cross/A", 0x1000), ("Circle/B", 0x2000), ("Square/X", 0x4000), ("Triangle/Y", 0x8000),
        ("L1/LB", 0x0100), ("R1/RB", 0x0200), ("Create/Back", 0x0020), ("Options/Start", 0x0010),
        ("L3/LS", 0x0040), ("R3/RS", 0x0080),
        ("DPadUp", 0x0001), ("DPadDown", 0x0002), ("DPadLeft", 0x0004), ("DPadRight", 0x0008)
    ];
    private const ushort Supported = 0xF3FF;
    private static double Ms(long t) => t * 1000.0 / Stopwatch.Frequency;
    private static long Ticks(double ms) => (long)Math.Round(ms * Stopwatch.Frequency / 1000.0);
    private readonly record struct Sample(long T, ushort Mask, long Packet);
    private readonly record struct Press(long Down, long Up);
    private sealed record Capture(List<Sample> Samples, string? Error = null, int Unsupported = 0);
    private sealed record Presses(List<Press> Complete, bool StartsHeld, bool EndsHeld);
    private sealed record Comparison(int Physical, int Virtual, int Matched, int UnmatchedPhysical,
        int UnmatchedVirtual, int AmbiguousPhysical, int NotObservedWhileHeld, double[] DownDeltas, double[] UpDeltas, Press[] SuspectPulses);

    private static int Main(string[] args)
    {
        try
        {
            if (args.SequenceEqual(new[]{"--self-test"})) { SelfTest(); return 0; }
            if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Hardware capture requires Windows. --self-test does not.");
            if (args.SequenceEqual(new[]{"--list"}))
            {
                ListDevices(); return 0;
            }
            var options = Parse(args);
            int seconds = GetInt(options, "--seconds", 30, 5, 120);
            int virtualSlot = GetInt(options, "--virtual", 0, 0, 3);
            int physicalSlot = GetInt(options, "--physical", -1, -1, 3);
            if (physicalSlot == virtualSlot) throw new ArgumentException("Physical and virtual XInput slots must be different.");
            int windowMs = GetInt(options, "--window-ms", 35, 5, 100);
            string dir = options.TryGetValue("--output", out string? d) ? d : Path.Combine("publish_output", "button_reliability", DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", Inv));
            SonyDevice? sony = null;
            if (physicalSlot < 0)
            {
                var devices = EnumerateSony(diagnostics: true);
                if (devices.Count == 0) throw new InvalidOperationException("No readable USB DualSense/DualSense Edge HID found. Connect by USB; close games; check physical controller visibility in VibeForge/HidHide. Nothing was changed.");
                if (devices.Count > 1 && !options.ContainsKey("--sony")) throw new ArgumentException("Multiple Sony devices: use --list and specify --sony.");
                sony = devices[GetInt(options, "--sony", 0, 0, devices.Count - 1)];
            }
            else if (!ReadXbox(physicalSlot, out _)) throw new InvalidOperationException("Physical XInput slot unavailable.");
            if (!ReadXbox(virtualSlot, out _)) throw new InvalidOperationException("Virtual XInput slot unavailable. Start Vibing and use --list.");
            Console.WriteLine("VibeForge button reliability test (observation only)");
            Console.WriteLine($"Physical: {sony?.Name ?? $"XInput {physicalSlot}"}; virtual: XInput {virtualSlot}. Verify these are the intended controllers.");
            Console.WriteLine("Close games and other remappers. Use normal one-to-one button bindings; no toggles, turbo or deliberate remapping.");
            Console.WriteLine("Release all tested buttons for the first 2 seconds. Then tap the problem button rapidly; try slow taps, fast taps, double taps and alternating buttons.");
            Console.WriteLine("Release ALL buttons for the final 3 seconds. No console output during the capture.");
            Console.WriteLine($"Starting in 2 seconds; recording for {seconds} seconds...");
            Thread.Sleep(2000);
            return Run(sony, physicalSlot, virtualSlot, seconds, windowMs, dir);
        }
        catch (Exception ex) { Console.Error.WriteLine("Button probe: " + ex.Message); return 1; }
    }

    private static Dictionary<string,string> Parse(string[] args)
    {
        var result = new Dictionary<string,string>(StringComparer.Ordinal);
        var allowed = new HashSet<string>{"--seconds", "--virtual", "--physical", "--sony", "--window-ms", "--output"};
        for (int i=0; i<args.Length; i+=2)
            if (i+1>=args.Length || !allowed.Contains(args[i]) || !result.TryAdd(args[i],args[i+1]))
                throw new ArgumentException("Use --list, --self-test, or --virtual N [--sony N | --physical N] [--seconds N] [--window-ms N] [--output DIR].");
        if (result.ContainsKey("--sony") && result.ContainsKey("--physical")) throw new ArgumentException("Choose Sony USB or physical XInput, not both.");
        return result;
    }

    private static int GetInt(Dictionary<string,string> o, string key, int fallback, int min, int max)
    {
        if (!o.TryGetValue(key,out var s)) return fallback;
        return int.TryParse(s,NumberStyles.Integer,Inv,out int n) && n>=min && n<=max ? n : throw new ArgumentException($"{key} must be {min}..{max}.");
    }

    private static bool DecodeSony(byte[] b, int count, out ushort mask)
    {
        mask = 0;
        // USB DualSense/Edge 64-byte report 0x01. Never interpret BT or
        // unsupported reports as released buttons.
        // Some Windows HID collections advertise a larger maximum input
        // report size and pad the USB report. Accept a padded ID 01 only
        // after enumeration has verified that this is a Sony USB collection.
        if (count < 64 || count > b.Length || b[0] != 1) return false;
        for(int i=64;i<count;i++) if(b[i]!=0) return false;
        int face=b[8], shoulder=b[9];
        int hat=face&15;
        if (hat>8) return false;
        if (hat is 0 or 1 or 7) mask |= 0x0001;
        if (hat is 3 or 4 or 5) mask |= 0x0002;
        if (hat is 5 or 6 or 7) mask |= 0x0004;
        if (hat is 1 or 2 or 3) mask |= 0x0008;
        if ((face & 0x20)!=0) mask |= 0x1000; // Cross
        if ((face & 0x40)!=0) mask |= 0x2000; // Circle
        if ((face & 0x10)!=0) mask |= 0x4000; // Square
        if ((face & 0x80)!=0) mask |= 0x8000; // Triangle
        if ((shoulder & 1)!=0) mask |= 0x0100; // L1
        if ((shoulder & 2)!=0) mask |= 0x0200; // R1
        if ((shoulder & 0x10)!=0) mask |= 0x0020; // Create
        if ((shoulder & 0x20)!=0) mask |= 0x0010; // Options
        if ((shoulder & 0x40)!=0) mask |= 0x0040; // L3
        if ((shoulder & 0x80)!=0) mask |= 0x0080; // R3
        return true;
    }

    private static bool ReadXbox(int slot, out Sample s)
    {
        uint result=Native.XInputGetState((uint)slot,out XState state);
        s=result==0 ? new(Stopwatch.GetTimestamp(),(ushort)(state.Buttons&Supported),state.Packet) : default;
        return result==0;
    }

    private static async Task<Capture> ReadSony(SonyDevice device, CancellationToken token, int capacity)
    {
        var samples=new List<Sample>(capacity);
        int unsupported=0;
        try
        {
            using SafeFileHandle handle=Native.CreateFile(device.Path,0x80000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
            if(handle.IsInvalid) return new(samples,$"Physical HID cannot be opened, Windows error {Marshal.GetLastWin32Error()}.");
            using var stream=new FileStream(handle,FileAccess.Read,1,true);
            byte[] buf=new byte[device.ReportBytes];
            while(!token.IsCancellationRequested)
            {
                int count=await stream.ReadAsync(buf.AsMemory(),token).ConfigureAwait(false);
                long t=Stopwatch.GetTimestamp();
                if(count==0) return new(samples,"Physical HID stream ended.",unsupported);
                if(!DecodeSony(buf,count,out ushort mask)) { unsupported++; continue; }
                if(samples.Count>=capacity) return new(samples,"Physical capture capacity reached; repeat a shorter test.",unsupported);
                samples.Add(new(t,mask,-1));
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { }
        catch(Exception ex) { return new(samples,"Physical HID read failed: "+ex.Message,unsupported); }
        return new(samples,null,unsupported);
    }

    private static int Run(SonyDevice? sony, int physicalSlot, int virtualSlot, int seconds, int windowMs, string dir)
    {
        // Preallocate both streams. No file writes or console output on capture.
        int capacity=seconds*12000;
        var physical = new List<Sample>(sony is null ? capacity : 0);
        var output = new List<Sample>(capacity);
        using var cts = new CancellationTokenSource();
        using var timer = new SampleTimer();
        long start=Stopwatch.GetTimestamp(), end=start+Ticks(seconds*1000.0);
        Task<Capture>? rawTask=sony is null ? null : Task.Run(()=>ReadSony(sony,cts.Token,capacity));
        string? physicalError=null, outputError=null;
        bool reverse=false;
        try
        {
            while(Stopwatch.GetTimestamp()<end)
            {
                if(physical.Count>=capacity||output.Count>=capacity) { outputError="Capture capacity reached."; break; }
                if(sony is null&&!reverse)
                {
                    if(!ReadXbox(physicalSlot,out var a)) { physicalError="Physical XInput disconnected/read failed."; break; }
                    physical.Add(a);
                }
                if(!ReadXbox(virtualSlot,out var b)) { outputError="Virtual XInput disconnected/read failed."; break; }
                output.Add(b);
                if(sony is null&&reverse)
                {
                    if(!ReadXbox(physicalSlot,out var a)) { physicalError="Physical XInput disconnected/read failed."; break; }
                    physical.Add(a);
                }
                reverse=!reverse;
                if(rawTask?.IsCompleted==true) break;
                // 0.5 ms target observation interval; timer mode and actual gaps
                // are measured, not assumed to be controller report rate.
                timer.Wait();
            }
        }
        finally { cts.Cancel(); }
        Capture raw;
        if(rawTask is null) raw=new(physical,physicalError);
        else if(!rawTask.Wait(TimeSpan.FromSeconds(5))) throw new InvalidOperationException("Physical reader did not stop; capture invalid.");
        else raw=rawTask.GetAwaiter().GetResult();
        var virt = new Capture(output,outputError);
        Directory.CreateDirectory(dir);
        WriteCsv(Path.Combine(dir,"physical.csv"),raw.Samples,start);
        WriteCsv(Path.Combine(dir,"virtual.csv"),virt.Samples,start);
        WriteEdges(Path.Combine(dir,"edges.csv"),raw.Samples,virt.Samples,start);
        string report=Report(raw,virt,seconds,windowMs,timer.Mode,sony?.Name??$"XInput {physicalSlot}",virtualSlot,dir);
        File.WriteAllText(Path.Combine(dir,"summary.txt"),report);
        Console.WriteLine(report);
        return report.Contains("INVALID CAPTURE",StringComparison.Ordinal) ? 2 : 0;
    }

    private static Presses Extract(List<Sample> src, ushort bit)
    {
        var pulses=new List<Press>();
        if(src.Count==0) return new(pulses,false,false);
        bool held=(src[0].Mask&bit)!=0, startsHeld=held;
        long? down=null;
        foreach(var s in src)
        {
            bool now=(s.Mask&bit)!=0;
            if(now==held) continue;
            if(now) down=s.T;
            else if(down.HasValue) { pulses.Add(new(down.Value,s.T)); down=null; }
            held=now;
        }
        return new(pulses,startsHeld,held);
    }

    private static int LowerBound(List<Sample> src,long t)
    {
        int lo=0,hi=src.Count;
        while(lo<hi) { int m=lo+(hi-lo)/2; if(src[m].T<t) lo=m+1; else hi=m; }
        return lo;
    }

    private static bool ObservedReleasedWhileHeld(List<Sample> output,Press p,ushort bit,long window)
    {
        // This is observation evidence, not proof: require at least three
        // virtual reads inside the physical pulse, no down in the extended
        // time window, and no observation gap > 5 ms inside the pulse.
        int j=LowerBound(output,p.Down-window);
        int inside=0;
        long previous=p.Down;
        bool gap=false;
        for(;j<output.Count&&output[j].T<=p.Up+window;j++)
        {
            Sample s=output[j];
            if((s.Mask&bit)!=0) return false;
            if(s.T<p.Down||s.T>p.Up) continue;
            if(s.T-previous>Ticks(5)) gap=true;
            previous=s.T; inside++;
        }
        return inside>=3&&!gap&&p.Up-previous<=Ticks(5);
    }

    private static Comparison Compare(List<Press> a,List<Press> b,List<Sample> output,ushort bit,int windowMs)
    {
        long w=Ticks(windowMs);
        int[] ca=new int[a.Count], cb=new int[b.Count], candidate=new int[a.Count];
        Array.Fill(candidate,-1);
        int start=0;
        // For each physical pulse, only nearby starts may match; compare
        // both edges, not just press counts. Pair only mutually unique
        // candidates, avoiding guessed identities for rapid repeated taps.
        for(int i=0;i<a.Count;i++)
        {
            while(start<b.Count&&b[start].Down<a[i].Down-w) start++;
            for(int j=start;j<b.Count&&b[j].Down<=a[i].Down+w;j++)
            {
                if(Math.Abs(b[j].Up-a[i].Up)>w) continue;
                ca[i]++; cb[j]++; candidate[i]=j;
            }
        }
        int matched=0, ambiguous=0;
        var suspect=new List<Press>();
        var downDeltas=new List<double>();
        var upDeltas=new List<double>();
        for(int i=0;i<a.Count;i++)
        {
            int j=candidate[i];
            if(ca[i]==1&&cb[j]==1)
            {
                matched++;
                downDeltas.Add(Ms(b[j].Down-a[i].Down));
                upDeltas.Add(Ms(b[j].Up-a[i].Up));
            }
            else if(ca[i]>0) ambiguous++;
            else if(ObservedReleasedWhileHeld(output,a[i],bit,w)) suspect.Add(a[i]);
        }
        return new(a.Count,b.Count,matched,a.Count-matched,b.Count-matched,ambiguous,suspect.Count,
            downDeltas.ToArray(),upDeltas.ToArray(),suspect.ToArray());
    }

    private static double Percentile(IEnumerable<double> values,double p)
    {
        double[] a=values.Order().ToArray();
        if(a.Length==0)return double.NaN;
        double i=(a.Length-1)*p; int lo=(int)i, hi=(int)Math.Ceiling(i);
        return a[lo]+(a[hi]-a[lo])*(i-lo);
    }

    private static string GapReport(string name,List<Sample> src)
    {
        var gaps=new double[Math.Max(0,src.Count-1)];
        for(int i=1;i<src.Count;i++) gaps[i-1]=Ms(src[i].T-src[i-1].T);
        return FormattableString.Invariant($"{name}: {src.Count} observations; gap p50={Percentile(gaps,.5):F3} ms, p99={Percentile(gaps,.99):F3} ms, max={(gaps.Length==0?double.NaN:gaps.Max()):F3} ms; gaps >5 ms: {gaps.Count(x=>x>5)}.");
    }

    private static string Report(Capture raw,Capture virt,int seconds,int windowMs,string timer,string source,int slot,string dir)
    {
        var lines=new List<string>{
            "VibeForge v1.2 - Button reliability report",
            $"Physical: {source}; virtual XInput slot {slot}; duration target {seconds}s; match tolerance +/-{windowMs}ms.",
            "Observation times, not controller-to-game latency. XInput may repeat the same report. A missed observation is not proof of the responsible stage.",
            "Scope: standard face/shoulder/stick-click/menu/D-pad buttons; not analog triggers, PS/Guide, mute, touchpad or paddles.",
            $"Virtual observer: {timer}", GapReport("Physical",raw.Samples),GapReport("Virtual",virt.Samples)
        };
        if(raw.Error!=null)lines.Add(raw.Error);
        if(virt.Error!=null)lines.Add(virt.Error);
        if(raw.Unsupported>0)lines.Add($"Unsupported raw reports: {raw.Unsupported}");
        if(raw.Error!=null||virt.Error!=null||raw.Unsupported>0||raw.Samples.Count<2||virt.Samples.Count<2)
        {
            lines.Add("INVALID CAPTURE: missing, failed or unsupported observations; do not infer lost buttons.");
            return string.Join(Environment.NewLine,lines);
        }
        long lo=Math.Max(raw.Samples[0].T,virt.Samples[0].T), hi=Math.Min(raw.Samples[^1].T,virt.Samples[^1].T);
        var a=raw.Samples.Where(s=>s.T>=lo&&s.T<=hi).ToList();
        var b=virt.Samples.Where(s=>s.T>=lo&&s.T<=hi).ToList();
        if(a.Count<2||b.Count<2||Ms(hi-lo)<(seconds-1)*1000.0)
        {
            lines.Add("INVALID CAPTURE: insufficient simultaneous coverage."); return string.Join(Environment.NewLine,lines);
        }
        // Neutral at both ends is necessary for reliable pulse counts. Require
        // a guard longer than the matching window on either side.
        long guard=Ticks(Math.Max(200,windowMs*2));
        if(a.Concat(b).Any(s=>(s.Mask&Supported)!=0&&(s.T<lo+guard||s.T>hi-guard)))
        {
            lines.Add("INVALID CAPTURE: buttons not neutral at the start/end. Repeat with first 2 and last 3 seconds released.");
            return string.Join(Environment.NewLine,lines);
        }
        int totalPhysical=0,totalVirtual=0,totalMatched=0,totalMissing=0,totalAmbiguous=0,totalExtra=0,totalUnmatched=0;
        lines.Add("");
        lines.Add("Button                 Physical  Virtual  Matched  Phys.Unmatched  Virt.Unmatched  Ambiguous  NotObservedHeld");
        foreach(var button in Buttons)
        {
            var pa=Extract(a,button.Bit);
            var pb=Extract(b,button.Bit);
            if(pa.StartsHeld||pa.EndsHeld||pb.StartsHeld||pb.EndsHeld)
            {
                lines.Add("INVALID CAPTURE: incomplete pulse for "+button.Name+". Repeat from neutral.");
                return string.Join(Environment.NewLine,lines);
            }
            if(pa.Complete.Count==0&&pb.Complete.Count==0) continue;
            var m=Compare(pa.Complete,pb.Complete,b,button.Bit,windowMs);
            totalPhysical+=m.Physical; totalVirtual+=m.Virtual; totalMatched+=m.Matched;
            totalMissing+=m.NotObservedWhileHeld; totalAmbiguous+=m.AmbiguousPhysical; totalExtra+=m.UnmatchedVirtual; totalUnmatched+=m.UnmatchedPhysical;
            lines.Add(FormattableString.Invariant($"{button.Name,-20} {m.Physical,8} {m.Virtual,8} {m.Matched,8} {m.UnmatchedPhysical,15} {m.UnmatchedVirtual,15} {m.AmbiguousPhysical,10} {m.NotObservedWhileHeld,16}"));
            if(m.Physical!=m.Virtual) lines.Add($"  COUNT MISMATCH: {(m.Physical>m.Virtual?"fewer":"more")} complete presses observed on virtual output ({Math.Abs(m.Physical-m.Virtual)} difference).");
            foreach(var p in m.SuspectPulses.Take(10))
                lines.Add(FormattableString.Invariant($"  Suspect physical press at {Ms(p.Down-lo):F1}ms in overlap, held {Ms(p.Up-p.Down):F1}ms; virtual remained observed released."));
            if(m.SuspectPulses.Length>10)lines.Add("  More suspect pulses: see CSVs.");
            if(m.DownDeltas.Length>0)lines.Add(FormattableString.Invariant($"  Matched down delta p50/p95: {Percentile(m.DownDeltas,.5):F2}/{Percentile(m.DownDeltas,.95):F2} ms; release delta p50/p95: {Percentile(m.UpDeltas,.5):F2}/{Percentile(m.UpDeltas,.95):F2} ms. Physical shortest press: {pa.Complete.Min(p=>Ms(p.Up-p.Down)):F2} ms."));
        }
        lines.Add("");
        lines.Add($"TOTAL: physical {totalPhysical}; virtual {totalVirtual}; mutually matched {totalMatched}; unmatched physical {totalUnmatched}; unmatched virtual {totalExtra}; ambiguous physical {totalAmbiguous}.");
        lines.Add($"Physical pulses with no matching virtual pulse and multiple virtual released observations throughout the held interval: {totalMissing}.");
        if(totalPhysical==0) lines.Add("INCONCLUSIVE: no complete supported physical presses recorded.");
        else if(totalUnmatched==0&&totalExtra==0)lines.Add("PASS (observed): all recorded complete physical presses matched virtual presses and releases.");
        else lines.Add("INVESTIGATE: count mismatches or unmatched pulses. Ambiguous rapid pulses are not automatically classified as losses. Review sampling gaps and CSVs.");
        lines.Add("NotObservedHeld is evidence of loss somewhere between physical and virtual observations, not proof of a specific VibeForge/HIDMaestro/game bug.");
        lines.Add("Verify identity, identical mappings and observer gaps. A pass cannot prove every hardware/game report was delivered.");
        lines.Add("Saved locally: "+Path.GetFullPath(dir));
        return string.Join(Environment.NewLine,lines);
    }

    private static void WriteCsv(string path,List<Sample> src,long start)
    {
        using var writer=new StreamWriter(path);
        writer.WriteLine("TimeMs,ButtonsHex,Packet");
        foreach(Sample s in src)writer.WriteLine(FormattableString.Invariant($"{Ms(s.T-start):F6},0x{s.Mask:X4},{s.Packet}"));
    }

    private static void WriteEdges(string path,List<Sample> raw,List<Sample> virt,long start)
    {
        // Use the first report only as a baseline. No fabricated initial
        // press/release and no bridging reads after a disconnect.
        static IEnumerable<(long Time,string Source,string Button,string Edge)> Transitions(List<Sample> src,string label)
        {
            if(src.Count==0)yield break;
            ushort prev=src[0].Mask;
            for(int i=1;i<src.Count;i++)
            {
                ushort now=src[i].Mask;
                if(now!=prev)
                {
                    foreach(var b in Buttons)
                        if(((prev^now)&b.Bit)!=0)yield return(src[i].T,label,b.Name,(now&b.Bit)!=0?"Press":"Release");
                }
                prev=now;
            }
        }
        using var writer=new StreamWriter(path);
        writer.WriteLine("TimeMs,Source,Button,Edge");
        foreach(var e in Transitions(raw,"Physical").Concat(Transitions(virt,"Virtual")).OrderBy(e=>e.Time))
            writer.WriteLine(FormattableString.Invariant($"{Ms(e.Time-start):F6},{e.Source},{e.Button},{e.Edge}"));
    }

    private static void SelfTest()
    {
        int count=0;
        void Check(bool ok,string name){if(!ok)throw new Exception("FAIL: "+name); Console.WriteLine("PASS: "+name);count++;}
        const ushort bit=0x1000;
        List<Sample> Sim(params (int Down,int Up)[] pulses)
        {
            var r=new List<Sample>();
            for(int t=0;t<=500;t++) r.Add(new(Ticks(t),pulses.Any(p=>p.Down<=t&&t<p.Up)?bit:(ushort)0,t));
            return r;
        }
        Comparison C(List<Sample> a,List<Sample> b,int window=15)=>Compare(Extract(a,bit).Complete,Extract(b,bit).Complete,b,bit,window);
        var raw=Sim((100,120),(200,230),(300,320));
        var good=Sim((102,122),(202,232),(302,322));
        var m=C(raw,good);
        Check(m.Physical==3&&m.Virtual==3&&m.Matched==3&&Math.Abs(m.DownDeltas[0]-2)<.01,"All three presses and releases matched at a 2 ms observation delay");
        m=C(raw,Sim((102,122),(302,322)));
        Check(m.Physical==3&&m.Virtual==2&&m.UnmatchedPhysical==1&&m.NotObservedWhileHeld==1,"Detect a dropped complete press");
        m=C(raw,Sim((102,122),(152,170),(202,232),(302,322)));
        Check(m.UnmatchedVirtual==1&&m.Matched==3,"Detect an extra virtual press");
        m=C(Sim((100,110),(116,126)),Sim((102,112),(118,128)),5);
        Check(m.Matched==2,"Rapid double presses preserved");
        m=C(Sim((100,110),(116,126)),Sim((102,112),(118,128)),30);
        Check(m.Matched==0&&m.AmbiguousPhysical==2,"Ambiguous identities not falsely paired");
        m=C(Sim((100,110),(116,126)),Sim((102,128)),15);
        Check(m.Physical==2&&m.Virtual==1&&m.UnmatchedPhysical>0,"Merged double press produces count mismatch");
        var sparse=Sim().Where(s=>Ms(s.T)<98||Ms(s.T)>125).ToList();
        m=C(Sim((100,120)),sparse);
        Check(m.UnmatchedPhysical==1&&m.NotObservedWhileHeld==0,"Observer gap cannot be reported as strongly evidenced loss");
        var initial=Extract(Sim((0,20),(200,230)),bit);
        Check(initial.StartsHeld&&initial.Complete.Count==1,"Initial held state does not invent a press");
        byte[] report=new byte[64];report[0]=1;report[8]=0x20|8;report[9]=0x01;
        Check(DecodeSony(report,64,out ushort mask)&&mask==(0x1000|0x0100),"DualSense Cross and L1 masks");
        report[8]=1;report[9]=0;
        Check(DecodeSony(report,64,out mask)&&mask==0x0009,"DualSense diagonal D-pad maps to two digital bits");
        report[0]=0x31;
        Check(!DecodeSony(report,64,out _),"Unsupported report never becomes neutral");
        byte[] padded=new byte[80]; padded[0]=1; padded[8]=0x28;
        Check(DecodeSony(padded,80,out mask)&&mask==0x1000,"Zero-padded USB report accepted");
        padded[79]=1;
        Check(!DecodeSony(padded,80,out _),"Unexpected trailing data rejected");
        Check(Buttons.Aggregate(0,(n,b)=>n|b.Bit)==Supported,"Full supported-button mask");
        Console.WriteLine($"All {count} synthetic diagnostic tests passed. Hardware capture still requires Windows.");
    }

    private static void ListDevices()
    {
        Console.WriteLine("Sony HID discovery (read-only):");
        var devices=EnumerateSony(diagnostics: true);
        Console.WriteLine("Readable USB Sony HID gamepads:");
        for(int i=0;i<devices.Count;i++)Console.WriteLine($"  Sony {i}: {devices[i].Name}");
        if(devices.Count==0)Console.WriteLine("  None; connect by USB and check physical visibility.");
        Console.WriteLine("XInput slots (confirm which is VibeForge's virtual controller):");
        for(int i=0;i<4;i++)Console.WriteLine($"  Slot {i}: {(ReadXbox(i,out _)?"connected":"not connected")}");
    }

    private sealed record SonyDevice(string Path,string Name,int ReportBytes);
    private static List<SonyDevice> EnumerateSony(bool diagnostics=false)
    {
        var results=new List<SonyDevice>();
        void Log(string text) { if(diagnostics) Console.WriteLine("  "+text); }
        Native.HidD_GetHidGuid(out var guid);
        IntPtr set=Native.SetupDiGetClassDevs(ref guid,null,IntPtr.Zero,0x12);
        if(set==new IntPtr(-1))throw new InvalidOperationException($"Could not enumerate HID devices. Windows error {Marshal.GetLastWin32Error()}.");
        int paths=0,sonyPaths=0,detailFailures=0;
        try
        {
            for(uint i=0;;i++)
            {
                var info=new DeviceInterface{Size=Marshal.SizeOf<DeviceInterface>()};
                if(!Native.SetupDiEnumDeviceInterfaces(set,IntPtr.Zero,ref guid,i,ref info))
                {
                    int err=Marshal.GetLastWin32Error();
                    if(err!=259)Log($"HID interface enumeration ended with Windows error {err}.");
                    break;
                }
                int size=0;
                Native.SetupDiGetDeviceInterfaceDetail(set,ref info,IntPtr.Zero,0,ref size,IntPtr.Zero);
                if(size<=0){detailFailures++;continue;}
                IntPtr detail=Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.WriteInt32(detail,IntPtr.Size==8?8:6);
                    if(!Native.SetupDiGetDeviceInterfaceDetail(set,ref info,detail,size,ref size,IntPtr.Zero)){detailFailures++;continue;}
                    string? path=Marshal.PtrToStringUni(detail+4);
                    if(string.IsNullOrEmpty(path))continue;
                    paths++;
                    // Identify Sony USB paths BEFORE opening them so an
                    // access-denied controller is distinguishable from no
                    // controller. PnP visibility is not read access.
                    bool pathSony=path.Contains("vid_054c",StringComparison.OrdinalIgnoreCase);
                    if(pathSony)sonyPaths++;
                    using SafeFileHandle h=Native.CreateFile(path,0,3,IntPtr.Zero,3,0,IntPtr.Zero);
                    if(h.IsInvalid)
                    {
                        if(pathSony)Log($"Sony interface: metadata open FAILED (Windows error {Marshal.GetLastWin32Error()}).");
                        continue;
                    }
                    var attrs=new HidAttributes{Size=Marshal.SizeOf<HidAttributes>()};
                    if(!Native.HidD_GetAttributes(h,ref attrs))
                    {
                        if(pathSony)Log("Sony interface: HidD_GetAttributes failed.");
                        continue;
                    }
                    if(attrs.Vendor!=0x054c||attrs.Product is not (0x0ce6 or 0x0df2))continue;
                    string tag=$"Sony {attrs.Vendor:X4}:{attrs.Product:X4}";
                    if(!Native.HidD_GetPreparsedData(h,out IntPtr data))
                    {
                        Log($"{tag}: HidD_GetPreparsedData failed.");
                        continue;
                    }
                    try
                    {
                        int status=Native.HidP_GetCaps(data,out var caps);
                        if(status!=0x00110000){Log($"{tag}: HidP_GetCaps failed (0x{status:X8}).");continue;}
                        Log($"{tag}: usage page 0x{caps.UsagePage:X4}, usage 0x{caps.Usage:X4}, max input report {caps.InputReportBytes} bytes.");
                        if(caps.UsagePage!=1||caps.Usage is not (4 or 5))
                        {
                            Log("  Skipped: not a joystick/gamepad collection.");continue;
                        }
                        // A longer HID report is accepted only when the path
                        // identifies a USB composite interface and reports
                        // subsequently have USB ID 01 with zero padding.
                        bool usbPath=pathSony&&path.Contains("&mi_",StringComparison.OrdinalIgnoreCase);
                        if(caps.InputReportBytes!=64&&!(usbPath&&caps.InputReportBytes is >64 and <=512))
                        {
                            Log("  Skipped: unsupported report length or transport.");continue;
                        }
                        using SafeFileHandle reader=Native.CreateFile(path,0x80000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
                        if(reader.IsInvalid)
                        {
                            Log($"  READ OPEN FAILED (Windows error {Marshal.GetLastWin32Error()}). Check HidHide device visibility; no driver settings were changed.");
                            continue;
                        }
                        Log("  Read open OK; eligible for capture.");
                        string name=attrs.Product==0x0ce6?"DualSense":"DualSense Edge";
                        results.Add(new(path,$"{name} ({caps.InputReportBytes}-byte USB HID collection)",caps.InputReportBytes));
                    }
                    finally{Native.HidD_FreePreparsedData(data);}
                }
                finally{Marshal.FreeHGlobal(detail);}
            }
        }
        finally{Native.SetupDiDestroyDeviceInfoList(set);}
        Log($"Enumerated HID paths: {paths}; Sony USB path candidates: {sonyPaths}; interface-detail failures: {detailFailures}; readable controllers: {results.Count}.");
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
