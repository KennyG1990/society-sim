// Compile as a standalone consumer referencing the starter DLL alone.
using SocietySim.Hosting;
using System.Diagnostics;
using System.Security.Cryptography;

static void Check(bool ok,string detail)
{
    if(!ok) throw new Exception(detail);
}
static void Limit()
{
    if(Environment.WorkingSet > 2L*1024*1024*1024) throw new Exception("Working set budget exceeded");
}
static string Id(int i) => $"population/sector-{i%32:D2}/actor-{i:D7}";
static void Sweep(int n)
{
    var manifest = new HostManifest(1,"scale",["actorIds","opportunities","actionOutcomes"],
        ["identity","behavior","social"]);
    var slot=$"sweep-{n}.sim";
    var elapsed=Stopwatch.StartNew();
    using(var s=EngineSession.Connect(manifest,slot))
    {
        s.DefineNeed(new("power",100,0));
        s.DefineResource(new("current",n));
        s.DefineAction(new("draw",1,"current",1,1,[new("power",90)]));
        s.SupplyTarget(new("port","current",n,1));
        s.SetupAutonomy(new([new("bay",[],["port"])],Execution:"mixed"));
        for(int i=0;i<n;i++)
        {
            string id=Id(i);
            s.BindActor(new(id,id,"unit",Capabilities:["witness"]));
            s.AddNeed(new(id,"power",i%10==0 ? 5 : 95));
            s.EnrollActor(new(id,"bay"));
            if(i%100==0)
            {
                s.RecordSocial(new("origin/"+i,0,id,"see",Subject:"bay",Predicate:"light",Value:"blue"));
                s.SetExecutor(new(s.ReadExecution(new()).SessionId,id,"host",1,0,0));
            }
            if(i%4096==0) Limit();
        }
        var setup=elapsed.Elapsed.TotalSeconds;
        elapsed.Restart();
        string session=s.ReadExecution(new()).SessionId;
        var pages=new List<double>();
        int events=0,confirmed=0,completed=0;
        long allocated=GC.GetTotalAllocatedBytes();
        for(long batch=1;;batch++)
        {
            long start=Stopwatch.GetTimestamp();
            var page=s.AdvanceAutonomy(new(1,128,batch){SessionId=session});
            pages.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            events+=page.Events.Length;
            foreach(var e in page.Events)
            {
                if(e.Kind=="completed") completed++;
                if(e.Kind!="awaiting") continue;
                Check(s.RespondExecution(new(session,e.ActorId,1,e.Step!.Token,true)).Kind=="completed","physical");
                confirmed++;
            }
            if(batch%32==0)Limit();
            if(page.CaughtUp && page.Waiting==0) break;
            if(batch>n) throw new Exception("No progress");
        }
        Check(confirmed==n/100 && completed+confirmed==n/10,"unexpected outcomes");
        Check(s.ReadBehavior(new(TargetId:"port")).Stock is { Reserved:0 } stock && stock.Units==n-n/10,"stock");
        var seconds=elapsed.Elapsed.TotalSeconds;
        var allocations=GC.GetTotalAllocatedBytes()-allocated;
        pages.Sort();
        double P(double p)=>pages[(int)Math.Ceiling(p*pages.Count)-1];
        elapsed.Restart();
        s.Save();
        Console.WriteLine($"n={n} setup={setup:F3}s events={events} host={confirmed} advance={seconds:F3}s pages={pages.Count} "+
            $"p50={P(.5):F3} p95={P(.95):F3} p99={P(.99):F3} worst={P(1):F3}ms alloc={allocations} "+
            $"rss={Environment.WorkingSet} save={elapsed.Elapsed.TotalSeconds:F3}s bytes={new FileInfo(slot).Length}");
        Check(P(.99)<250,"p99 budget");
    }
    elapsed.Restart();
    using(var g=EngineSession.Connect(manifest,slot))
    {
        Check(g.ReadExecution(new()).Tick==1 && g.ReadAutonomy(new()).Population==n,"restore count");
        Check(g.ReadBehavior(new(TargetId:"port")).Stock?.Units==n-n/10,"restored balance");
        for(int i=0;i<n;i++)
        {
            var row=g.ReadBehavior(new(Id(i)));
            Check(row.Levels![0].Level==95 && row.LastDecision?.State==(i%10==0?"completed":null),"per-actor outcome");
        }
        Limit();
        Console.WriteLine($"PASS reopened and checked {n} identities in {elapsed.Elapsed.TotalSeconds:F3}s rss={Environment.WorkingSet}");
    }
}

static void Oversize()
{
    const string slot="oversize.sim";
    var manifest=new HostManifest(1,"memory",["actorIds","witnesses"],["memory"]);
    using(var s=EngineSession.Connect(manifest,slot))
    {
        s.RegisterActor("a");
        s.Observe(new("first",0,"baseline",["a"]));
        s.Save();
        var before=SHA256.HashData(File.ReadAllBytes(slot));
        string message=new string('Q',4096);
        for(int i=1;i<=32768;i++) s.Observe(new($"event-{i}",i,message,["a"]));
        Limit();
        try { s.Save(); throw new Exception("Oversize accepted"); }
        catch(InvalidDataException error) when(error.Message.Contains("128 MiB")) {}
        Check(before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(slot))),"original overwritten");
    }
    using var restored=EngineSession.Connect(manifest,slot);
    Check(restored.ReadStats().Observations==1,"recovery");
    Console.WriteLine("PASS 128 MiB size rejection and previous generation preserved");
}

if(args[0]=="limit") Oversize();
else Sweep(int.Parse(args[0]));
