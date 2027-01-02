namespace SocietySim.Hosting;

public sealed record Ambition(string ActorId, string NeedId, long Revision, long Deadline,
    int Importance = 2, int Depth = 4, int Budget = 128, string? Suggestion = null)
{
    public Objective[]? Rivals { get; init; }
    public int? AdviceLimit { get; init; }
}
public sealed record SearchResultView(int Expansions, int Depth, string Reason, long Value)
{
    public int? Cursor { get; init; }
    public string? Frontier { get; init; }
    public string? Objective { get; init; }
    public string? AdviceId { get; init; }
    public int? Rechecked { get; init; }
}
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
internal sealed record DeliberationImage(Ambition[] Goals, Reading[] Readings)
{
    public ProposalReceipt[]? Advice { get; init; }
}

internal sealed partial class Deliberation
{
    private static readonly Limit StudyLimit = new("studyReadings", 4096, "study");
    internal LimitUse ReadingLimit() => StudyLimit.Fullest(studies.Select(s => (s.Key, s.Value.Count)));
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
        if (last!=null && last with { Rivals=goal.Rivals } == goal &&
            (last.Rivals==null ? goal.Rivals==null : goal.Rivals!=null && last.Rivals.SequenceEqual(goal.Rivals))) return false;
        if (goal.Revision < 1 || !restore && goal.Revision-1 != (last?.Revision ?? 0) ||
            goal.Deadline < (restore ? 0 : behavior.Now) || goal.Deadline > 1_000_000_000_000 ||
            goal.Importance is < 1 or > 10 || goal.Depth is < 3 or > 6 || goal.Budget is < 1 or > 512 ||
            !behavior.ValidGoal(goal)) throw new ArgumentException("Invalid ambition, revision or unsupported suggestion.");
        behavior.CheckProject(goal,restore);
        goals[goal.ActorId] = goal with { Rivals=goal.Rivals?.ToArray() };
        advice.Remove(goal.ActorId);
        if (!restore && goal.Rivals!=null) behavior.WakeProject(goal.ActorId);
        return true;
    }

    // The engine supplies a linear hypothesis family. Measurements come from the host.
    // Fit on two readings, predict a held-out input, then require an independent probe.
    private sealed class Experiment(bool compare)
    {
        private readonly ComparisonStudy? comparison=compare ? new() : null;
        private Reading? start, second;
        private int passed, failures, count;
        public int Count => comparison?.Count ?? count;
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
        if (study.Count>=StudyLimit.Allowed) throw new InvalidOperationException(StudyLimit.Reached(r.Study));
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
    public DeliberationImage Capture() => new(goals.Values.OrderBy(g=>g.ActorId,StringComparer.Ordinal).ToArray(),log.Values.ToArray())
    {
        Advice=advice.Count==0 ? null : advice.Values.OrderBy(r=>r.Input.ActorId,StringComparer.Ordinal).ToArray()
    };
    public static Deliberation Restore(DeliberationImage image, Behavior behavior, ActorIdentities ids)
    {
        var state = new Deliberation();
        foreach (var goal in image.Goals)
            if (state.goals.ContainsKey(goal.ActorId) || !state.Set(goal,behavior,true)) throw new InvalidDataException("Duplicate goal.");
        foreach (var r in image.Advice??[])
            if (!state.Suggest(r.Input,behavior,r)) throw new InvalidDataException("Duplicate suggestion.");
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

    // The last action of a chain they think about, with the way they'd take to it. It fits if they could do all of it now.
    private sealed record Move(Route Way,LevelState[] Next,long[] Left,long End,long Expense,long Value,Option Head,string? Follow,string? Winner,
        long Preference,long Danger,Option Option,bool Fits)
    {
        // Whether they'd be out in the storm on the way there.
        internal bool Open { get; init; }
        // The worst site hazard along the path, even if the storm is worse.
        internal long SiteDanger { get; init; }
        // How long they're out at most from one roof to the next, or to the last place. What they do there doesn't make it any longer.
        internal long Walked { get; init; }
        // When they left the last roof.
        internal long LeftAt { get; init; }
        // Whether this prefix is waiting under a roof for a calm long enough, so deeper extensions must not bypass waiting.
        internal bool StormWaits { get; init; }
        internal (int Distance, string Place)? Risk { get; init; }
    }

    // What someone has set off for, and what it was worth to them then.
    private static Plan? UnderWay(Mind mind, IEnumerable<Option> options) =>
        mind.LastResult is { Step: { Worth: long worth } step } &&
        options.FirstOrDefault(o => o.Target.TargetId == step.TargetId && o.Rule.ActionId == step.NextAction) is { } option ? new(option, worth) : null;

    private Plan? Extend(ref Mind mind, Participant actor, ActorIdentity identity, Dictionary<string,Sighting> known,
        List<Route> routes, Plan? fallback, Func<List<Appointment>> later, bool hazardActive, long hereHazardScore, bool observeStorm = false,
        List<(Route Way, long Gain, Route? SetsOff, long Time, Option First)>? searchStormBlocked = null)
    {
        var cur = mind;
        string here = cur.Place;
        bool PreemptedByUrgent(Option first, IEnumerable<Option> avail, List<Appointment> ah)
        {
            long firstEnd = tick + first.Route.Distance + first.Rule.Duration;
            var th = actor.Levels.Where(l => needs[l.NeedId].Decay > 0 && Level(l, firstEnd) == 0 &&
                !first.Rule.Effects.Any(e => e.NeedId == l.NeedId && e.Delta > 0)).Select(l => l.NeedId).ToHashSet();
            if (th.Count == 0) return false;
            var savedLookAgain = lookAgain;
            var savedWaitsFor = waitsFor;
            var savedKeptByStorm = keptByStorm;
            var savedRisky = risky.Count == 0 ? null : risky.ToDictionary(p => p.Key, p => new HashSet<(int Distance, string Place)>(p.Value));
            try
            {
                return Search(cur, actor, avail.Where(o => o.Rule.Effects.Any(e => e.Delta > 0 && th.Contains(e.NeedId)))
                    .Select(o => Ways(o.Route, here, known, identity.ActorId, hazardActive).FirstOrDefault(w => w.Distance + o.Rule.Duration <= firstEnd - tick) is { } way ? o with { Route = way } : null)
                    .OfType<Option>(), known, () => ah, hazardActive, hereHazardScore).Now != null;
            }
            finally
            {
                lookAgain = savedLookAgain;
                waitsFor = savedWaitsFor;
                keptByStorm = savedKeptByStorm;
                risky.Clear();
                if (savedRisky != null)
                    foreach (var (k, v) in savedRisky) risky[k] = v;
            }
        }
        void FlushSearchRaw()
        {
            if (searchStormBlocked != null)
            {
                long floor = fallback?.Value ?? 0;
                foreach (var blk in searchStormBlocked)
                    if (blk.Gain > floor)
                        NoteStormBlock(blk.Way, blk.Gain, blk.SetsOff);
            }
        }
        var goal = Planner?.Goal(identity.ActorId);
        if (goal == null) { FlushSearchRaw(); return fallback; }
        long horizon=Deliberation.Horizon(goal);
        bool projects=goal.Rivals!=null;
        if (projects && !Outstanding(actor,goal))
        {
            bool Missed(string id,long deadline)=>deadline<=tick &&
                Level(actor.Levels.First(l=>l.NeedId==id),tick)<needs[id].Capacity;
            bool missed=Missed(goal.NeedId,goal.Deadline) || goal.Rivals!.Any(r=>Missed(r.NeedId,r.Deadline));
            mind=mind with { Search=new(0,0,missed?"deadline":"satisfied",fallback?.Value??0) };
            FlushSearchRaw();
            return fallback;
        }
        if (tick >= horizon)
        {
            mind = mind with { Search = new(0,0,"deadline",0) };
            FlushSearchRaw();
            return fallback;
        }
        if (projects && Recovery(actor,fallback))
        {
            mind=mind with { Search=new(0,0,"urgent",fallback!.Value) };
            if (searchStormBlocked != null)
            {
                long floor = fallback!.Value;
                Option[]? recAvail = null;
                List<Appointment>? recAhead = null;
                foreach (var blk in searchStormBlocked)
                {
                    if (blk.Gain <= floor) continue;
                    recAvail ??= Options(cur, identity, known, routes).ToArray();
                    recAhead ??= later();
                    if (!PreemptedByUrgent(blk.First with { Route = blk.SetsOff ?? blk.Way }, recAvail, recAhead))
                        NoteStormBlock(blk.Way, blk.Gain, blk.SetsOff);
                }
            }
            return fallback;
        }
        var hint=Planner!.Advice(identity.ActorId,tick,this);
        var available=Options(mind,identity,known,routes);
        var options=hint==null ? available.Take(16).OrderByDescending(o=>o.Rule.ActionId==goal.Suggestion).ToArray()
            : available.OrderByDescending(o=>o.Rule.ActionId==hint.ActionId).Take(16).ToArray();
        // In danger, what they came for is always among what they think about.
        var trip=hereHazardScore>0 ? UnderWay(mind,available) : null;
        int cameFor=trip==null ? -1 : Array.FindIndex(options,o=>o.Target.TargetId==trip.First.Target.TargetId && o.Rule.ActionId==trip.First.Rule.ActionId);
        if (trip!=null && cameFor<0) options[cameFor=options.Length-1]=trip.First;
        string? wanted=hint==null ? goal.Suggestion : hint.ActionId;
        int suggested=options.TakeWhile(o=>o.Rule.ActionId==wanted).Count();
        // They think of one step first, then of two, and so on. Otherwise someone who can't get through everything only ever thinks of what begins
        // with the first one: have a nap and then work, and after the nap the same again. Working right away comes later, so they never get to it (#749).
        // What somebody suggested to them comes in between: after the single steps they go through everything that begins with that, and then through the rest.
        // Number each node in preorder. Skip entire tried subtrees without materializing them.
        // Only a prefix of at most depth-1 edges needs to be revalidated on a later turn.
        var spans=new int[goal.Depth];
        spans[^1]=1;
        for (int d=goal.Depth-2;d>=0;d--) spans[d]=1+options.Length*spans[d+1];
        var ahead=later();
        // Whoever finds nothing in danger looks through it all again, now with the fastest ways. The one they like best can take too long for what comes after it.
        int rounds=hazardActive && options.Any(o=>Ways(o.Route,here,known,identity.ActorId,true).Any(w=>w.Distance<o.Route.Distance)) ? 2 : 1;
        // Whoever has to be somewhere later starts the search again when that changes. Something they had no time for can fit then.
        string? frontier=projects ? Hash(new { goal.Revision,mind.Place,hint=ahead.Count==0 ? (object?)hint : new { hint,ahead=ahead.Select(a=>new { a.Rule.GoalId,a.Start }) },
            shortFirst=true,dangers=hazardActive ? options.Select(o=>o.Route.Danger).Append(hereHazardScore) : null,
            options=options.Select(o=>new { o.Target.TargetId,o.Rule.ActionId,o.Rule.Version,o.Target.Available,o.Route.Distance }) }) : null;
        int round=spans.Sum()*options.Length, nodes=rounds*round;
        int resume=projects && mind.Search?.Frontier==frontier && mind.Search?.Cursor is int pos && pos>0 && pos<nodes ? pos : 0;
        int cursor=0,rechecked=0,steps=0,from=0,to=options.Length;
        string? selected=null;
        var used=new Dictionary<string,int>(StringComparer.Ordinal);
        var ways=new Dictionary<string,Dictionary<string,Route>>(StringComparer.Ordinal);
        var history=mind;
        int expanded=0, looked=0, length=0;
        // They go over the beginnings again for every length. That isn't counted, but it has an end too.
        bool Enough() => expanded>=goal.Budget || looked>=goal.Budget*goal.Depth;
        Plan? best=null;
        (int Distance, string Place)? bestRisk=null;
        // Compare gain per elapsed tick. Replanning must not let a successful preparatory
        // step keep collecting the entire value of a distant outcome on every turn.
        // Compare fractions exactly, including positive gains smaller than one unit per tick.
        // What they do on the way to something better only has its own value for its own time.
        long bestGain = fallback?.Own ?? fallback?.Value ?? 0;
        long bestTime = fallback == null ? 1 : fallback.First.Route.Distance + fallback.First.Rule.Duration;
        List<(Route Way, long Value, Option Head, long End)>? stormBlocked = null;
        // An action has to be possible with the levels at that time. What it's worth is what it gives back of what is missing
        // now, as for a single action. Otherwise the same place would be worth more the farther away it is (#422).
        long[] now=[.. actor.Levels.Select(l=>(long)needs[l.NeedId].Capacity-Level(l,tick))];
        // Their levels after an action. Nothing if they can't do it by then or it's no use to them.
        LevelState[]? After(LevelState[] levels,ActionRule rule,long end) =>
            Array.Exists(rule.Effects,e=>e.Delta>0 && Level(levels.First(l=>l.NeedId==e.NeedId),end)<needs[e.NeedId].Capacity) ? ApplyNeedEffects(levels,rule.Effects,end) : null;
        // What an action comes to if they take this way to it. Nothing if they can't do it by then or it's no use to them.
        Move? By(Route way,Option o,LevelState[] levels,long[] missing,long at,string place,int depth,long cost,Option? first,string? follow,long prefBps,long danger,long siteDanger,bool open,long walked,long since,bool prefixWaits)
        {
            int distance=way.Distance;
            bool stays=distance==0 && place==here && walked==0;
            long worst=Math.Max(danger,way.Danger);
            long worstSite=Math.Max(siteDanger,way.SiteDanger);
            open|=way.Open;
            // The longest stretch from one roof to the next, with what they do on the way.
            if (distance>0 && UnderARoof(place,known)) since=at;
            if (distance>0) walked=Math.Max(walked,at+distance-since);
            long end=at+distance+o.Rule.Duration;
            if (end>horizon || After(levels,o.Rule,end) is not {} next) return null;
            var left=(long[])missing.Clone();
            foreach (var effect in o.Rule.Effects)
            {
                int i=Array.FindIndex(next,x=>x.NeedId==effect.NeedId);
                left[i]=Math.Max(0,left[i]-effect.Delta);
            }
            long expense=cost+distance+o.Rule.Cost;
            long score=-expense;
            long highest=0;
            string? winner=null;
            for (int i=0;i<next.Length;i++)
            {
                var rule=needs[next[i].NeedId];
                long gain=rule.Weight*(now[i]*now[i]-left[i]*left[i]);
                if (!projects) { score+=gain*(rule.NeedId==goal.NeedId?goal.Importance:1); continue; }
                if (gain<=0) { score+=gain; continue; }
                var rival=goal.Rivals!.FirstOrDefault(r=>r.NeedId==rule.NeedId);
                if (rival==null && rule.NeedId!=goal.NeedId || end>(rival?.Deadline??goal.Deadline)) continue;
                long benefit=gain*(rival?.Importance??goal.Importance)*(rival?.Confidence??100)/100
                    -(rival?.OpportunityCost??0);
                if (benefit>highest) { highest=benefit; winner=rule.NeedId; }
            }
            score+=highest;
            if (score > 0 && AffectBias != null)
                score = Math.Max(1L, (long)((System.Numerics.BigInteger)score * AffectBias(identity.ActorId, o.Rule, tick) / 10_000));
            int stepBps = FondnessBps(identity.ActorId, o.Rule, null, tick);
            long nextPrefBps = prefBps == 10_000 && stepBps == 10_000
                ? 10_000L
                : Math.Clamp(prefBps * stepBps / 10_000L, 3_500L, 20_000L);
            if (score > 0 && nextPrefBps != 10_000L)
                score = Math.Max(1L, (long)((System.Numerics.BigInteger)score * nextPrefBps / 10_000));
            var head=first ?? o;
            if (first==null && (o.Route.Distance!=distance || o.Route.Danger!=way.Danger)) head=o with { Route=way };
            // Learn from failures, but do not credit a familiar first step with
            // more than the full utility of all its unexecuted successors.
            long value=Math.Min(score,Expected(history,head,score));
            var move=new Move(way,next,left,end,expense,value,head,depth==1 ? o.Rule.ActionId : follow,winner,nextPrefBps,worst,o,false) { Open=open,SiteDanger=worstSite,Walked=walked,LeftAt=since };
            if (!hazardActive) return move;
            if (value<=0 || !InTime(move)) return move;
            var checkWay=way with { Danger=worst,SiteDanger=worstSite,Distance=stays ? 0 : (int)Math.Max(1,walked),Open=open };
            bool fits=HazardAllows(checkWay,value,hereHazardScore,head.Route,prefixWaits,recordRisky:false,out bool stormWaits,out var risk);
            if (!fits && observeStorm) (stormBlocked ??= []).Add((checkWay,value,head,end));
            return move with { Fits=fits,StormWaits=stormWaits,Risk=risk };
        }
        bool InTime(Move move) => MayStart(ahead,move.Value,move.Way.Place,move.End-move.Option.Rule.Duration,move.Option.Rule.Duration,
            [.. move.Next.Select((l,i)=>new NeedEffect(l.NeedId,Level(l,move.End)-Level(actor.Levels[i],move.End)))],known,actor);
        void Explore(LevelState[] levels, long[] missing, long at, string place, int depth, long cost, Option? first, string? follow, long prefBps = 10_000, long danger = 0, long siteDanger = 0, bool open = false, long walked = 0, long? since = null, bool prefixWaits = false)
        {
            if (depth>=steps || Enough()) return;
            if (!ways.TryGetValue(place,out var paths))
                ways[place]=paths=(Journey(identity.ActorId)==null ? Routes(place,known,identity.ActorId) :
                    WeightedRoutes(place,known,null,identity.ActorId,careful:true)).ToDictionary(x=>x.Place);
            int start=cursor,span=spans[goal.Depth-steps+depth],begin=depth==0 ? from : 0,end=depth==0 ? to : options.Length;
            for (int index=begin;index<end;index++)
            {
                int atNode=start+(index-begin)*span;
                if (atNode+span<=resume) { cursor=atNode+span; continue; }
                if (Enough()) { cursor=atNode; return; }
                var o=options[index];
                if (atNode<resume) rechecked++;
                else
                {
                    looked++;
                    // The beginning of a plan has been counted already, when it was a plan of its own.
                    if (depth==steps-1) expanded++;
                }
                cursor=atNode+span;
                if (!paths.TryGetValue(o.Route.Place,out var liked)) continue;
                string id=o.Target.TargetId;
                int prior=used.GetValueOrDefault(id);
                if (prior+o.Rule.Units>o.Target.Available) continue;
                // The way they like best, or the first of the others that is in time and worth its danger. If there's none, it can still lead to something that is.
                Move? move=null;
                bool anyStormWaits=false;
                foreach (var way in Ways(liked,place,known,identity.ActorId,hazardActive))
                {
                    if (By(way,o,levels,missing,at,place,depth,cost,first,follow,prefBps,danger,siteDanger,open,walked,since??tick,prefixWaits) is not {} by) continue;
                    if (by.StormWaits) anyStormWaits=true;
                    if (move==null || by.Fits || start>=round && by.Way.Distance<move.Way.Distance) move=by;
                    if (by.Fits) break;
                }
                if (move==null) continue;
                if ((Int128)move.Value * bestTime > (Int128)bestGain * (move.End-tick) && (hazardActive ? move.Fits : InTime(move)))
                {
                    bestGain=move.Value;
                    bestTime=move.End-tick;
                    best=new(move.Head,move.Value,move.Follow);
                    bestRisk=move.Risk;
                    selected=move.Winner;
                    length=depth+1;
                }
                used[id]=prior+o.Rule.Units;
                cursor=atNode+1;
                Explore(move.Next,move.Left,move.End,o.Route.Place,depth+1,move.Expense,move.Head,move.Follow,move.Preference,move.Danger,move.SiteDanger,move.Open,move.Walked,move.LeftAt,prefixWaits || (!move.Fits && move.Open && anyStormWaits));
                used[id]=prior;
                if (Enough()) return;
            }
        }
        void Think()
        {
            void Go(int first,int until,int shortest,int longest)
            {
                (from,to)=(first,until);
                for (steps=shortest;steps<=longest && !Enough();steps++) Explore(actor.Levels,now,tick,here,0,0,null,null);
            }
            Go(0,options.Length,1,1);
            Go(0,suggested,2,goal.Depth);
            Go(suggested,options.Length,2,goal.Depth);
        }
        Think();
        if (rounds>1 && best==null && !Enough()) Think();
        // At every stop they start thinking again. In danger there's no time for that: until they've thought about everything that begins with what they set off for, it's worth
        // what it was worth when they left. So they don't turn back for something smaller that they happen to think of first (#458).
        int after=cameFor<suggested ? (suggested-1-cameFor)*spans[0]+(options.Length-suggested)*spans[..^1].Sum() : (options.Length-1-cameFor)*spans[0];
        List<Route>? tripBlocked=null;
        bool tripWon=false;
        if (trip!=null && cursor<round-after)
        {
            foreach (var way in Ways(trip.First.Route,mind.Place,known,identity.ActorId,true))
            {
                long time=way.Distance+trip.First.Rule.Duration;
                if ((Int128)trip.Value*bestTime<(Int128)bestGain*time || tick+time>horizon || After(actor.Levels,trip.First.Rule,tick+time)==null ||
                    !MayStart(ahead,trip.Value,way.Place,tick+way.Distance,trip.First.Rule.Duration,trip.First.Rule.Effects,known,actor)) continue;
                if (!HazardAllows(way,trip.Value,hereHazardScore,null,false,false,out _,out var tripRisk))
                {
                    if (observeStorm) (tripBlocked ??= []).Add(way);
                    continue;
                }
                (best,bestRisk,selected,length)=(trip with { First=trip.First with { Route=way } },tripRisk,null,0);
                (bestGain,bestTime)=(trip.Value,time);
                tripWon=true;
                break;
            }
        }
        void FlushBlocked()
        {
            if (trip!=null && !tripWon && tripBlocked!=null)
                foreach (var way in tripBlocked)
                    if (!projects || !PreemptedByUrgent(trip.First with { Route=way }, available, ahead))
                        NoteStormBlock(way,trip.Value);
            if (stormBlocked!=null)
                foreach (var blk in stormBlocked)
                    if ((Int128)blk.Value*bestTime>(Int128)bestGain*(blk.End-tick) &&
                        (!projects || !PreemptedByUrgent(blk.Head, available, ahead)))
                        NoteStormBlock(blk.Way,blk.Value,blk.Head.Route);
            if (searchStormBlocked!=null)
                foreach (var blk in searchStormBlocked)
                    if ((Int128)blk.Gain*bestTime>(Int128)bestGain*blk.Time &&
                        (!projects || !PreemptedByUrgent(blk.First with { Route=blk.SetsOff ?? blk.Way }, available, ahead)))
                        NoteStormBlock(blk.Way,blk.Gain,blk.SetsOff);
        }
        if (projects && best!=null)
        {
            var first=best.First;
            long end=tick+first.Route.Distance+first.Rule.Duration;
            var threatened=actor.Levels.Where(l=>needs[l.NeedId].Decay>0 && Level(l,end)==0 &&
                !first.Rule.Effects.Any(e=>e.NeedId==l.NeedId && e.Delta>0)).Select(l=>l.NeedId).ToHashSet();
            if (threatened.Count>0)
            {
                List<(Route Way, long Gain, Route? SetsOff, long Time, Option First)>? urgentBlocked = observeStorm && hazardActive ? [] : null;
                var urgent=Search(mind,actor,available.Where(o=>o.Rule.Effects.Any(e=>e.Delta>0 && threatened.Contains(e.NeedId)))
                    .Select(o=>Ways(o.Route,here,known,identity.ActorId,hazardActive).FirstOrDefault(w=>w.Distance+o.Rule.Duration<=end-tick) is {} way ? o with { Route=way } : null)
                    .OfType<Option>(),known,() => ahead,hazardActive,hereHazardScore,observeStorm:false,deferredStorm:urgentBlocked).Now;
                if (urgent!=null)
                {
                    if (urgentBlocked != null)
                        foreach (var blk in urgentBlocked)
                            if (blk.Gain > urgent.Value)
                                NoteStormBlock(blk.Way, blk.Gain, blk.SetsOff);
                    FlushBlocked();
                    mind=mind with { Search=new(expanded,0,"urgent",urgent.Value) { Rechecked=rechecked } };
                    return urgent;
                }
                if (urgentBlocked != null)
                    foreach (var blk in urgentBlocked)
                        if (blk.Gain > best.Value && (Int128)blk.Gain * bestTime > (Int128)bestGain * blk.Time)
                            NoteStormBlock(blk.Way, blk.Gain, blk.SetsOff);
            }
        }
        FlushBlocked();
        if (best!=null)
        {
            var first=(best.First.Route.Place,best.First.Route.Distance);
            if (bestRisk is {} goalRisk) risky[first]=[goalRisk];
            else risky.Remove(first);
        }
        bool pending=projects && cursor<nodes && selected==null;
        best ??= fallback;
        string reason=pending || !projects && expanded>=goal.Budget ? "budget" :
            best==null?"noPlan":projects && selected==null?"ordinary":"scored";
        mind=mind with { Search=new(expanded,length,reason,best?.Value??0)
        {
            Cursor=pending?cursor:null,Frontier=pending?frontier:null,
            Rechecked=projects?rechecked:null,Objective=selected,AdviceId=hint?.AdviceId
        } };
        return best;
    }
}
