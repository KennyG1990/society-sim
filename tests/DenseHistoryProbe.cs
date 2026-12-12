// Public starter only. Isolated processes make the passive and active memory measurements comparable.
using SocietySim.Hosting;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

static void Check(bool ok,string detail)
{
    if(!ok) throw new InvalidDataException(detail);
}

static string Id(int i) => $"population/sector-{i%32:D2}/actor-{i:D7}";
static void Guard()
{
    using var process=Process.GetCurrentProcess();
    if(process.PeakWorkingSet64>2L*1024*1024*1024) throw new Exception("Working set budget exceeded.");
}

static double Ms(long start)=>Stopwatch.GetElapsedTime(start).TotalMilliseconds;
static double Percentile(List<double> sorted,double q)=>sorted[(int)Math.Ceiling(q*sorted.Count)-1];

int n=int.Parse(args[0]);
bool dense=args[1]=="dense";
Check((n is 1000 or 10000 or 100000) && (args[1] is "idle" or "dense"),"Invalid fixture.");
int rounds=dense?3:0;
var manifest=new HostManifest(1,"dense",["actorIds","opportunities","actionOutcomes","witnesses"],
    ["identity","behavior","memory"]) { CheckpointEncoding=args.Length>2?args[2]:null };
const string slot="history.sim";
byte[] prior;
long setup=Stopwatch.GetTimestamp();
bool durable;
var pages=new List<double>();
var dispatch=new List<double>();
var firstAt=new double[4];
var lastAt=new double[4];
var receipts=new Dictionary<string,string>(StringComparer.Ordinal);
var starts=new int[3];
long events=0,confirmed=0,completed=0,age=0;
double advance,freeze,write,prepare;
long allocated,rss;
using(var s=EngineSession.Connect(manifest,slot))
{
    s.BindActor(new("baseline","baseline","observer",Capabilities:["witness"]));
    s.RegisterActor("baseline");
    s.Observe(new("first",0,"Prior durable generation",["baseline"]));
    var firstTicket=s.BeginSave();
    CheckpointReceipt first;
    while((first=s.SaveStatus(firstTicket)).State=="writing") Thread.Sleep(5);
    Check(first.State=="durable","Initial generation");
    prior=SHA256.HashData(File.ReadAllBytes(slot));
    s.DefineNeed(new("power",100,0));
    s.DefineResource(new("current",3*n+1));
    s.DefineAction(new("draw",1,"current",1,1,[new("power",30)]));
    s.SupplyTarget(new("port","current",3*n,1));
    s.SetupAutonomy(new([new("bay",[],["port"])],Execution:"mixed"));
    var session=s.ReadExecution(new()).SessionId;
    for(int i=0;i<n;i++)
    {
        string id=Id(i);
        s.BindActor(new(id,id,"unit",Capabilities:["witness"]));
        s.RegisterActor(id);
        s.AddNeed(new(id,"power",dense?5:95));
        s.EnrollActor(new(id,"bay"));
        if(i%100==0) s.SetExecutor(new(session,id,"host",1,0,0));
        if(i%4096==0) Guard();
    }
    prepare=Ms(setup);
    long start=Stopwatch.GetTimestamp();
    long allocStart=GC.GetTotalAllocatedBytes();
    for(long batch=1;;batch++)
    {
        long at=Stopwatch.GetTimestamp();
        var page=s.AdvanceAutonomy(new(3,128,batch){SessionId=session});
        pages.Add(Ms(at));
        events+=page.Events.Length;
        foreach(var e in page.Events)
        {
            if(e.Kind=="act") starts[e.Tick]++;
            if(e.Kind is "completed" or "awaiting")
            {
                age=Math.Max(age,e.Tick-e.Step!.DueTick);
                Check(receipts.TryAdd(e.Step.Token,e.ActorId),"Duplicate completion token");
                double sinceStart=Ms(start);
                if(firstAt[e.Tick]==0) firstAt[e.Tick]=sinceStart;
                lastAt[e.Tick]=sinceStart;
            }
            if(e.Kind=="completed") completed++;
            if(e.Kind!="awaiting") continue;
            var result=s.RespondExecution(new(session,e.ActorId,1,e.Step!.Token,true));
            Check(result.Kind=="completed" && result.Tick==e.Tick,"Physical outcome");
            confirmed++;
        }
        dispatch.Add(Ms(at));
        if(batch%32==0) Guard();
        if(page.CaughtUp && page.Waiting==0 && !(s.ReadAutonomy(new()).NextTick<=3)) break;
        Check(batch<=n,"Scheduler stalled.");
    }
    advance=Ms(start);
    allocated=GC.GetTotalAllocatedBytes()-allocStart;
    pages.Sort();
    dispatch.Sort();
    Check(confirmed==rounds*n/100 && completed+confirmed==rounds*n && age==0,"Unexpected completion counts or lag");
    Check(events==(1+2*rounds)*n,"Unexpected event count");
    Check(starts.All(x=>x==(dense?n:0)),"Missing turn");
    double maxTieSpan=lastAt.Zip(firstAt,(last,first)=>last-first).Max();
    void Audit(EngineSession g)
    {
        Check(g.ReadStats().Observations==1+rounds*n && g.ReadExecution(new()).Tick==3 &&
            g.ReadAutonomy(new()).Population==n,"Clock, observation or population mismatch");
        Check(g.ReadBehavior(new(TargetId:"port")).Stock is { Reserved:0 } stock &&
            stock.Units==(3-rounds)*n,"Stock divergence");
        for(int i=0;i<n;i++)
        {
            string who=Id(i);
            var row=g.ReadBehavior(new(who));
            var records=g.Recall(who);
            var owner=g.ReadExecution(new(who));
            Check(owner.Executor==(i%100==0?"host":"sim") && owner.Turns==rounds+1,"Ownership or turns "+who);
            foreach(var record in records)
                Check(record.EventId.StartsWith("behavior/",StringComparison.Ordinal) &&
                    receipts.Remove(record.EventId[9..],out var observed) && observed==who,"Unknown or duplicate remembered outcome");
            Check(row.Levels![0].Level==95 && row.LastDecision?.State==(dense?"completed":null) &&
                records.Length==rounds && (!dense || records[0].Tick==1 && records[1].Tick==2 &&
                records[2].Tick==3 && records[2].EventId=="behavior/"+row.LastDecision!.Intent!.IntentId),
                "Individual divergence "+who);
            if(i%4096==0) Guard();
        }
    }
    var liveReceipts=receipts.ToArray();
    Audit(s);
    Check(receipts.Count==0,"Lost live receipts");
    foreach(var pair in liveReceipts) receipts.Add(pair.Key,pair.Value);
    rss=Environment.WorkingSet;
    var snap=Stopwatch.GetTimestamp();
    var ticket=s.BeginSave();
    freeze=Ms(snap);
    s.Observe(new("later",3,"Must stay out of the snapshot",["baseline"]));
    s.SupplyTarget(new("port","current",1,2));
    Check(s.Recall("baseline").Length==2,"Live change missing.");
    CheckpointReceipt receipt;
    while((receipt=s.SaveStatus(ticket)).State=="writing")
    {
        Guard();
        Thread.Sleep(10);
    }
    write=Ms(snap);
    durable=receipt.State=="durable";
    if(!durable)
    {
        Check(receipt.State=="failed" && receipt.Error?.Contains("128 MiB")==true,"Unexpected persistence failure "+receipt.Error);
        Check(SHA256.HashData(File.ReadAllBytes(slot)).SequenceEqual(prior),"Earlier durable generation was replaced.");
    }
    s.Dispose(); // Release the writer lease before verified reconnect.
    double reopen;
    var reading=Stopwatch.GetTimestamp();
    using(var restored=EngineSession.OpenVerified(manifest,slot,(durable?receipt:first).PayloadSha256!))
    {
        reopen=Ms(reading);
        Check(restored.Recall("baseline").Single().EventId=="first","Snapshot not isolated");
        if(durable) { Audit(restored); Check(receipts.Count==0,"Lost restored receipts"); }
        else Check(restored.ReadStats().Observations==1 && restored.ReadStats().BoundIdentities==1,"Rollback divergence");
    }
    Guard();
    double p99=Percentile(pages,.99);
    Console.WriteLine(JsonSerializer.Serialize(new {
        n,dense,manifest.CheckpointEncoding,rounds,events,confirmed,completed,age,maxTieSpan,pages=pages.Count,prepare,advance,
        eventsPerSecond=events*1000/advance,p50=Percentile(pages,.5),p95=Percentile(pages,.95),
        p99,worst=pages[^1],includingCallbacksP99=Percentile(dispatch,.99),allocated,rss,
        peak=Process.GetCurrentProcess().PeakWorkingSet64,freeze,write,durable,
        bytes=new FileInfo(slot).Length,reopen,integrity=true,schedulerBudget=p99<250
    }));
    Check(p99<250,"Exceeded 250ms page p99");
}
