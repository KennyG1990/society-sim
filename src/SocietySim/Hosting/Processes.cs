namespace SocietySim.Hosting;

// The host supplies allowed transitions and observations, not a finished recipe.
public sealed record Material(string Good,string[] Properties);
public sealed record Transformation(string Id,string Requires,string ToolProperty,string Output,
    string? AdditiveProperty=null,int Waste=0);
public sealed record ProcessQuery(string EventId,string ActorId,long Tick,string Batch,string Tool,
    string Goal,Material[] Materials,Transformation[] Operations,string? Additive=null,int Depth=6,int Budget=256);
public sealed record ProcessDecision(string State,int Attempts,string[] Sequence,Trade? Next=null);
public sealed record Conversion(string Operation,Lot Input,Lot Tool,Lot? Additive=null);

public sealed partial class EngineSession
{
    public ProcessDecision PlanProcess(ProcessQuery q)
    {
        ArgumentNullException.ThrowIfNull(q);
        CheckParkedClock(q.Tick);
        if (behavior!=null && behavior.Now!=q.Tick || Departed(q.ActorId) || NetworkInTransit(q.ActorId) || social?.Tick>q.Tick ||
            institution?.Tick>q.Tick || CoalitionsTick>q.Tick || NetworkTick>q.Tick ||
            identities!=null && identities.Resolve(new(ActorId:q.ActorId))==null)
            throw new ArgumentException("Use a current participant and the shared tick.");
        var book=Enabled(commerce,"commerce");
        var decision=book.Process(q);
        if (decision.Next!=null) CheckConversion(decision.Next);
        return decision;
    }

    private void CheckConversion(Trade t)
    {
        CheckParkedClock(t.Tick);
        var id=t.ActorId;
        if (NetworkInTransit(id) || social?.Attending(id,t.Tick)==true || institution?.Worked(id,t.Tick)==true ||
            image.Institution?.Entries.Any(e=>e.Act.Tick==t.Tick && (e.Act.Kind=="serve" && e.Act.Other==id ||
                e.Act.Kind=="instruct" && (e.Act.Other==id || e.Act.Reference==id)))==true ||
            ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(id) ||
            behavior?.FreightReady(id,t.Site??"",identities)==false || behavior==null &&
                image.Behavior?.Autonomy?.Minds.Any(m=>m.Profile.ActorId==id)==true)
            throw new ArgumentException("The maker is unavailable.");
    }
}

internal sealed partial class Commerce
{
    private sealed record Trial(string Good,int Units,bool Added,Transformation[] Steps);
    internal ProcessDecision Process(ProcessQuery q)
    {
        foreach (var key in new[]{q.EventId,q.ActorId,q.Goal,q.Batch,q.Tool})
            ModuleCatalog.CheckId(key,"process");
        Check(!log.ContainsKey(q.EventId) && q.Tick>=Tick && q.Tick<=1_000_000_000_000 &&
            q.Depth is >=1 and <=6 && q.Budget is >=1 and <=512 && q.Materials is {Length:>0 and <=64} &&
            q.Operations is {Length:>0 and <=32} && q.Batch!=q.Tool && q.Additive!=q.Batch && q.Additive!=q.Tool);
        var properties=new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        foreach (var m in q.Materials)
        {
            ArgumentNullException.ThrowIfNull(m);
            ModuleCatalog.CheckId(m.Good,"material");
            Check(m.Properties is {Length:>0 and <=16});
            foreach (var p in m.Properties) ModuleCatalog.CheckId(p,"property");
            Check(properties.TryAdd(m.Good,m.Properties.ToHashSet(StringComparer.Ordinal)) &&
                properties[m.Good].Count==m.Properties.Length);
        }
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach (var op in q.Operations)
        {
            ArgumentNullException.ThrowIfNull(op);
            foreach (var key in new[]{op.Id,op.Requires,op.ToolProperty}) ModuleCatalog.CheckId(key,"operation");
            if (op.AdditiveProperty!=null) ModuleCatalog.CheckId(op.AdditiveProperty,"additive property");
            Check(op.Waste>=0 && properties.ContainsKey(op.Output) && ids.Add(op.Id));
        }
        var input=Free(q.Batch,q.ActorId);
        var tool=Free(q.Tool,q.ActorId);
        var extra=q.Additive==null?null:Free(q.Additive,q.ActorId);
        Check(tool.Site==input.Site && tool.Units==1 && properties.ContainsKey(input.Good) &&
            properties.ContainsKey(tool.Good) && (extra==null || extra.Site==input.Site && properties.ContainsKey(extra.Good)));
        if (properties[input.Good].Contains(q.Goal)) return new("satisfied",0,[]);
        if (LastWork(q.ActorId)>=q.Tick || usedTools.GetValueOrDefault(q.Tool,-1)>=q.Tick) return new("busy",0,[]);
        var todo=new Queue<Trial>();
        var visited=new HashSet<(string,int,bool)>{(input.Good,input.Units,false)};
        todo.Enqueue(new(input.Good,input.Units,false,[]));
        var rules=q.Operations.OrderBy(r=>r.Id,StringComparer.Ordinal).ToArray();
        int attempts=0;
        while (todo.TryDequeue(out var node))
        {
            if (node.Steps.Length>=Math.Min(q.Depth,tool.Condition)) continue;
            foreach (var rule in rules)
            {
                if (attempts>=q.Budget) return new("budget",attempts,[]);
                attempts++;
                if (!properties[node.Good].Contains(rule.Requires) ||
                    !properties[tool.Good].Contains(rule.ToolProperty)) continue;
                bool mix=rule.AdditiveProperty!=null;
                if (mix && (node.Added || extra==null || !properties[extra.Good].Contains(rule.AdditiveProperty!))) continue;
                long remaining=(long)node.Units+(mix?1:0)-rule.Waste;
                if (remaining is <=0 or >int.MaxValue) continue;
                if (!visited.Add((rule.Output,(int)remaining,node.Added||mix))) continue;
                Transformation[] steps=[..node.Steps,rule];
                if (properties[rule.Output].Contains(q.Goal))
                {
                    var first=steps[0];
                    var evidence=new Conversion(first.Id,input,tool,first.AdditiveProperty==null?null:extra);
                    var next=new Trade(q.EventId,"produce",q.ActorId,q.Tick,input.Id,Site:input.Site,Good:first.Output,
                        Units:input.Units,Tool:tool.Id,Waste:first.Waste) { Conversion=evidence };
                    return new("ready",attempts,steps.Select(o=>o.Id).ToArray(),next with { Proof=ConversionProof(next) });
                }
                todo.Enqueue(new(rule.Output,(int)remaining,node.Added||mix,steps));
            }
        }
        return new("noSequence",attempts,[]);
    }

    internal string ConversionProof(Trade t)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { world,sequence=dropped+log.Count,terms=t with { Proof=null } },
            EngineSession.Json)));

    private Lot? ValidateConversion(Trade t,Lot input,Lot? tool)
    {
        var step=t.Conversion!;
        ModuleCatalog.CheckId(step.Operation,"operation");
        Check(t.Proof==ConversionProof(t) && step.Input==input && step.Tool==tool && tool is { Units:1 } && t.Site==input.Site &&
            t.Units==input.Units && t.Other==null && t.Wage==0 && t.Price==0 && t.Good!=null &&
            LastWork(t.ActorId)<t.Tick && usedTools.GetValueOrDefault(tool.Id,-1)<t.Tick);
        if (step.Additive is {} extra)
            Check(extra.Id!=input.Id && extra.Id!=tool!.Id && extra.Site==input.Site && Free(extra.Id,t.ActorId)==extra);
        return step.Additive;
    }
}
