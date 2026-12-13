namespace SocietySim.Hosting;

public sealed record Ambition(string ActorId, string NeedId, long Revision, long Deadline,
    int Importance = 2, int Depth = 4, int Budget = 128, string? Suggestion = null);
public sealed record SearchResultView(int Expansions, int Depth, string Reason, long Value);
public sealed record Reading(string EventId, string Study, string ActorId, int Input, int Output)
{
    public string? Mode { get; init; }
}
public sealed record Inquiry(string Study, int? Input = null);
public sealed record Finding(string Status, int Measurements, int Contradictions, int NextInput,
    string? Author = null, string? Replicator = null, long? Prediction = null)
{
    public string[]? Candidates { get; init; }
    public int[]? Parameters { get; init; }
    public int? Origin { get; init; }
    public int? Direction { get; init; }
}
internal sealed record DeliberationImage(Ambition[] Goals, Reading[] Readings);

internal sealed class Deliberation
{
    private readonly Dictionary<string, Ambition> goals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Reading> log = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Experiment> studies = new(StringComparer.Ordinal);
    internal static Dictionary<(string Study,string Digest),Finding> HistoricalFindings(
        Reading[] readings,HashSet<(string Study,string Digest)> needed)
    {
        var names=needed.Select(k=>k.Study).ToHashSet(StringComparer.Ordinal);
        var trials=new Dictionary<string,Experiment>(StringComparer.Ordinal);
        var ends=new Dictionary<string,string>(StringComparer.Ordinal);
        var results=new Dictionary<(string,string),Finding>();
        foreach (var r in readings)
        {
            if (!names.Contains(r.Study)) continue;
            if (!trials.TryGetValue(r.Study,out var trial)) trials.Add(r.Study,trial=new(r.Mode=="compare"));
            trial.Add(r);
            string digest=Chain(ends.GetValueOrDefault(r.Study),r);
            ends[r.Study]=digest;
            if (needed.Contains((r.Study,digest))) results.Add((r.Study,digest),trial.View(1));
        }
        return results;
    }
    private readonly Dictionary<string,string> digests=new(StringComparer.Ordinal);
    internal string Digest(string study)=>digests[study];
    internal static string Chain(string? previous,Reading reading)=>Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            new { previous,reading },EngineSession.Json)));
    public Ambition? Goal(string id) => goals.GetValueOrDefault(id);
    public bool Set(Ambition goal, Behavior behavior, bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(goal);
        var last = Goal(goal.ActorId);
        if (last == goal) return false;
        if (goal.Revision < 1 || !restore && goal.Revision-1 != (last?.Revision ?? 0) ||
            goal.Deadline < (restore ? 0 : behavior.Now) || goal.Deadline > 1_000_000_000_000 ||
            goal.Importance is < 1 or > 10 || goal.Depth is < 3 or > 6 || goal.Budget is < 1 or > 512 ||
            !behavior.ValidGoal(goal)) throw new ArgumentException("Invalid ambition, revision or unsupported suggestion.");
        goals[goal.ActorId] = goal;
        return true;
    }

    // The engine supplies a linear hypothesis family. Measurements come from the host.
    // Fit on two readings, predict a held-out input, then require an independent probe.
    private sealed class Experiment(bool compare)
    {
        private readonly ComparisonStudy? comparison=compare ? new() : null;
        private Reading? start, second;
        private int passed, failures, count;
        private string? peer;
        private readonly HashSet<int> seen = [];
        private long? Predict(int x)
        {
            if (start == null || second == null) return null;
            long numerator = (long)(second.Output - start.Output) * (x - start.Input);
            int denominator = second.Input - start.Input;
            return numerator % denominator == 0 ? start.Output + numerator / denominator : null;
        }
        private int Next()
        {
            if (start == null) return 0;
            for (int i=1; i<=seen.Count+1; i++)
            {
                int x = start.Input > 500000 ? start.Input-i : start.Input+i;
                if (!seen.Contains(x)) return x;
            }
            throw new InvalidOperationException();
        }
        public void Add(Reading reading)
        {
            if (reading.Mode!=null && (reading.Mode!="compare" || comparison==null))
                throw new ArgumentException("Select compare when opening a new study.");
            if (comparison!=null) { comparison.Add(reading); return; }
            if (count >= 4096) throw new InvalidOperationException("Study full.");
            if (start != null && (reading.Input != Next() ||
                passed == 0 && reading.ActorId != start.ActorId ||
                passed == 1 && reading.ActorId == start.ActorId))
                throw new ArgumentException("Use the requested novel input and appropriate observer.");
            if (start == null) start=reading;
            else if (second == null) second=reading;
            else if (Predict(reading.Input) != reading.Output)
            {
                failures++;
                start=reading;
                second=null;
                passed=0;
                peer=null;
                seen.Clear();
            }
            else
            {
                passed++;
                if (passed == 2) peer=reading.ActorId;
            }
            seen.Add(reading.Input);
            count++;
        }
        public Finding View(int? input) => comparison?.View(input) ?? new Finding(second==null ? "sampling" : passed==0 ? "predicting" :
            passed==1 ? "awaitingReplication" : "replicated",count,failures,Next(),start?.ActorId,peer,
            Predict(input ?? Next()));
    }

    public bool Measure(Reading r, ActorIdentities ids, bool restore=false)
    {
        ArgumentNullException.ThrowIfNull(r);
        ModuleCatalog.CheckId(r.Study,"study");
        ModuleCatalog.CheckId(r.EventId,"event");
        if (log.TryGetValue(r.EventId,out var prior))
        {
            if (r!=prior) throw new ArgumentException("Conflicting measurement.");
            return false;
        }
        if (ids.Resolve(new(ActorId:r.ActorId))==null || r.Input is < -1000000 or > 1000000 ||
            r.Output is < -1000000 or > 1000000) throw new ArgumentException("Invalid measurement.");
        if (!restore) ids.Require(r.ActorId,"witness");
        if (r.Mode!=null && r.Mode!="compare") throw new ArgumentException("Unknown study mode.");
        if (!studies.TryGetValue(r.Study,out var study)) studies.Add(r.Study,study=new(r.Mode=="compare"));
        study.Add(r);
        digests[r.Study]=Chain(digests.GetValueOrDefault(r.Study),r);
        log.Add(r.EventId,r);
        return true;
    }
    public Finding View(Inquiry query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Input is < -1000000 or > 1000000) throw new ArgumentException("Prediction outside bounds.");
        return studies[query.Study].View(query.Input);
    }
    public DeliberationImage Capture() => new(goals.Values.OrderBy(g=>g.ActorId,StringComparer.Ordinal).ToArray(),log.Values.ToArray());
    public static Deliberation Restore(DeliberationImage image, Behavior behavior, ActorIdentities ids)
    {
        var state = new Deliberation();
        foreach (var goal in image.Goals)
            if (state.goals.ContainsKey(goal.ActorId) || !state.Set(goal,behavior,true)) throw new InvalidDataException("Duplicate goal.");
        foreach (var sample in image.Readings)
            if (!state.Measure(sample,ids,true)) throw new InvalidDataException("Duplicate reading.");
        return state;
    }
}

internal sealed partial class Behavior
{
    internal Deliberation? Planner { get; set; }
    internal bool ValidGoal(Ambition goal) => minds.ContainsKey(goal.ActorId) &&
        actors[goal.ActorId].Levels.Any(l=>l.NeedId==goal.NeedId) &&
        (goal.Suggestion==null || actions.ContainsKey(goal.Suggestion));

    private Plan? Extend(ref Mind mind, Participant actor, ActorIdentity identity, Dictionary<string,Sighting> known,
        List<Route> routes, Plan? fallback)
    {
        var goal = Planner?.Goal(identity.ActorId);
        if (goal == null) return fallback;
        if (tick >= goal.Deadline)
        {
            mind = mind with { Search = new(0,0,"deadline",0) };
            return fallback;
        }
        var options=Options(mind,identity,known,routes).Take(16).OrderByDescending(o=>o.Rule.ActionId==goal.Suggestion).ToArray();
        var used=new Dictionary<string,int>(StringComparer.Ordinal);
        var distances=new Dictionary<string,Dictionary<string,int>>(StringComparer.Ordinal);
        var history=mind;
        int expanded=0, length=0;
        Plan? best=null;
        // Compare gain per elapsed tick. Replanning must not let a successful preparatory
        // step keep collecting the entire value of a distant outcome on every turn.
        // Compare fractions exactly, including positive gains smaller than one unit per tick.
        long bestGain = fallback?.Value ?? 0;
        long bestTime = fallback == null ? 1 : fallback.First.Route.Distance + fallback.First.Rule.Duration;
        void Explore(LevelState[] levels, long at, string place, int depth, long cost, Option? first, string? follow)
        {
            if (depth>=goal.Depth || expanded>=goal.Budget) return;
            if (!distances.TryGetValue(place,out var paths))
                distances[place]=paths=(Journey(identity.ActorId)==null ? Routes(place,known,identity.ActorId) :
                    WeightedRoutes(place,known,null)).ToDictionary(x=>x.Place,x=>x.Distance);
            foreach (var o in options)
            {
                if (expanded>=goal.Budget) break;
                expanded++;
                if (!paths.TryGetValue(o.Route.Place,out int distance)) continue;
                long end=at+distance+o.Rule.Duration;
                string id=o.Target.TargetId;
                int prior=used.GetValueOrDefault(id);
                if (end>goal.Deadline || prior+o.Rule.Units>o.Target.Available) continue;
                var next=(LevelState[])levels.Clone();
                bool valid=true, improves=false;
                foreach (var effect in o.Rule.Effects)
                {
                    int i=Array.FindIndex(next,x=>x.NeedId==effect.NeedId);
                    int priorLevel=Level(next[i],end);
                    int after=priorLevel+effect.Delta;
                    if (after<0) { valid=false; break; }
                    next[i]=next[i] with { At=end,Level=Math.Min(after,needs[effect.NeedId].Capacity) };
                    improves |= next[i].Level > priorLevel;
                }
                if (!valid || !improves) continue;
                long expense=cost+distance+o.Rule.Cost;
                long score=-expense;
                for (int i=0;i<next.Length;i++)
                {
                    var rule=needs[next[i].NeedId];
                    long before=rule.Capacity-Level(actor.Levels[i],end), after=rule.Capacity-Level(next[i],end);
                    score+=rule.Weight*(before*before-after*after)*(rule.NeedId==goal.NeedId?goal.Importance:1);
                }
                var head=first ?? o;
                if (first==null && o.Route.Distance!=distance)
                    head=o with { Route=WeightedRoutes(place,known,null).First(r=>r.Place==o.Route.Place) };
                var second=depth==1 ? o.Rule.ActionId : follow;
                // Learn from failures, but do not credit a familiar first step with
                // more than the full utility of all its unexecuted successors.
                long value=Math.Min(score,Expected(history,head,score));
                long duration=end-tick;
                if ((Int128)value * bestTime > (Int128)bestGain * duration)
                {
                    bestGain=value;
                    bestTime=duration;
                    best=new(head,value,second);
                    length=depth+1;
                }
                used[id]=prior+o.Rule.Units;
                Explore(next,end,o.Route.Place,depth+1,expense,head,second);
                used[id]=prior;
            }
        }
        Explore(actor.Levels,tick,mind.Place,0,0,null,null);
        best ??= fallback;
        mind=mind with { Search=new(expanded,length,expanded>=goal.Budget?"budget":best==null?"noPlan":"scored",best?.Value??0) };
        return best;
    }
}
