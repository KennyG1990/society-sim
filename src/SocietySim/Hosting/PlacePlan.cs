namespace SocietySim.Hosting;

/// <summary>Something that needs a place.</summary>
/// <param name="ThingId">The host's name for it, which is one of its kinds as well.</param>
public sealed record PlanThing(string ThingId)
{
    /// <summary>How its places are compared. Without one, every place will do.</summary>
    public string? RubricId { get; init; }
    /// <summary>What it is for the rubrics of the other things.</summary>
    public string[]? Kinds { get; init; }
    /// <summary>How many of them. One if left out.</summary>
    public int? Count { get; init; }
    /// <summary>How many more there may be one day. A place is kept free for them.</summary>
    public int? Later { get; init; }
}

/// <summary>Something that stands there already. It stays, and its rubric still counts.</summary>
public sealed record PlanStand(string ThingId, string OptionId);

/// <param name="ActorIds">Those who plan it together, up to 16. Everybody counts the same.</param>
/// <param name="Spots">Where something can go. How they relate only counts once something is there.</param>
public sealed record PlacePlanQuery(string[] ActorIds, PlanThing[] Things, PlaceOption[] Spots)
{
    public PlanStand[]? Stands { get; init; }
    /// <summary>Lists everything that counts for each place.</summary>
    public bool? Explain { get; init; }
}

public sealed record PlannedThing(string ThingId, string? OptionId, PlaceReason[] Reasons)
{
    public long? Score { get; init; }
    public bool? Later { get; init; }
    /// <summary>Why it has no place: limits or room.</summary>
    public string? Blocker { get; init; }
    public PlaceReason[]? Parts { get; init; }
}

/// <param name="Score">Of everything together, with what stands there already.</param>
public sealed record PlacePlan(string[] ActorIds, long Tick, long Score, PlannedThing[] Things);

public sealed partial class EngineSession
{
    /// <summary>Where several things go so that they fit together. Nothing changes, and the same world always gives the same answer.</summary>
    public PlacePlan PlanPlaces(PlacePlanQuery query) => Decisions.PlanPlaces(query, identities!, social);
}

internal sealed partial class Behavior
{
    internal const int MaxPlanners = 16, MaxPlanKinds = 32, MaxPlanned = 64, MaxSpots = 512, MaxPlanRelations = 64;

    internal PlacePlan PlanPlaces(PlacePlanQuery query, ActorIdentities ids, Social? society)
    {
        ArgumentNullException.ThrowIfNull(query);
        string[] who = Names(query.ActorIds, MaxPlanners, "actorIds") ?? throw new ArgumentException("Name the actors who plan.");
        foreach (string actor in who) CheckPresent(actor, ids);
        Require(query.Things is { Length: > 0 and <= MaxPlanKinds }, $"Name 1 to {MaxPlanKinds} things.");
        Require(query.Spots is { Length: > 0 and <= MaxSpots }, $"Name 1 to {MaxSpots} spots.");
        long all = 0;
        foreach (var thing in query.Things)
        {
            ArgumentNullException.ThrowIfNull(thing);
            ModuleCatalog.CheckId(thing.ThingId, "thingId");
            Require(!(thing.Count < 0) && !(thing.Later < 0), "The number of things can't be negative.");
            if (thing.RubricId != null) Require(rubrics.ContainsKey(thing.RubricId), $"Unknown rubric '{thing.RubricId}'.");
            all += (long)(thing.Count ?? 1) + (thing.Later ?? 0);
        }
        Require(all <= MaxPlanned, $"A plan has up to {MaxPlanned} things.");
        Require(query.Things.Select(t => t.ThingId).Distinct(StringComparer.Ordinal).Count() == query.Things.Length, "Name each thing once, with how many of them there are.");
        var spots = Spots(query.Spots);
        var names = spots.Select((s, i) => (s.Id, i)).ToDictionary(s => s.Id, s => s.i, StringComparer.Ordinal);
        var plan = new Layout(this, who, society, query.Things, spots, names, [.. query.Spots.Select(s => Names(s.Blocks, MaxSpots, "blocks"))]);
        foreach (var stand in query.Stands ?? [])
        {
            ArgumentNullException.ThrowIfNull(stand);
            int kind = Array.FindIndex(query.Things, t => t.ThingId == stand.ThingId);
            Require(kind >= 0 && stand.OptionId != null && names.TryGetValue(stand.OptionId, out int at) && plan.Stand(kind, at), "What stands there already has to be one of the things, on a spot of its own.");
        }
        return plan.Solve(query.Explain == true);
    }

    // If the hill sees the road, the road is seen from the hill. The host only has to say it once.
    private static Candidate[] Spots(PlaceOption[] options)
    {
        var given = options.Select(Checked).ToArray();
        Require(given.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() == given.Length, "Each spot needs its own ID.");
        var names = given.Select((s, i) => (s.Id, i)).ToDictionary(s => s.Id, s => s.i, StringComparer.Ordinal);
        var called = new Dictionary<string, int>(StringComparer.Ordinal);
        // From which spot to which, what it is, how much, and whether each of the two has said so.
        var told = new Dictionary<(int From, int To, int Relation), (int Value, bool There, bool Back)>();
        foreach (var (spot, s) in given.Select((spot, s) => (spot, s)))
            foreach (var r in spot.Relations ?? [])
            {
                if (!names.TryGetValue(r.Other, out int o)) continue;
                if (!called.TryGetValue(r.Relation, out int id)) called.Add(r.Relation, id = called.Count);
                bool back = r.Incoming == true;
                var key = back ? (o, s, id) : (s, o, id);
                bool twice = told.TryGetValue(key, out var before);
                Require(!twice || before.Value == r.Value, $"'{spot.Id}' and '{r.Other}' say something different about '{r.Relation}'.");
                told[key] = (r.Value, before.There || !back, before.Back || back);
            }
        var all = given.Select(s => new List<SiteRelation>(s.Relations ?? [])).ToArray();
        string[] relations = [.. called.Keys];
        foreach (var ((from, to, id), (value, there, back)) in told)
        {
            if (!there) all[from].Add(new(relations[id], given[to].Id, value));
            if (!back) all[to].Add(new(relations[id], given[from].Id, value) { Incoming = true });
        }
        return [.. given.Select((s, i) => s with { Relations = all[i] })];
    }

    /// <summary>Puts one thing after the other where it fits best, and then moves and swaps them as long as the whole gets better.</summary>
    /// <remarks>What's equally good goes by the order in the question, never by a name.</remarks>
    private sealed class Layout
    {
        private const int MaxRounds = 24, MaxWishes = 3, LooseShare = 12;
        private const long MaxLooks = 250_000_000;
        // So that a sum of everything can't overflow. No sensible rubric gets there.
        private const long Most = 1_000_000_000_000_000;

        /// <summary>One line of a rubric about something else that has a place in this plan.</summary>
        private sealed record Rule(int Line, string Kind, string Id, bool Way, int Min, int Max)
        {
            /// <summary>What each value is worth to all of them together.</summary>
            internal long[] Points { get; } = new long[MaxRelation + 1];
            internal bool[] Counts { get; init; } = [];
            /// <summary>For a relation: from each spot to each other one.</summary>
            internal short[]? Values { get; init; }
            /// <summary>The same numbers, to each spot from each other one.</summary>
            internal short[]? Around { get; init; }
            /// <summary>What the spots are by themselves, whatever gets built there.</summary>
            internal (int Value, int Other)[] Base { get; init; } = [];
            // For each spot the best value there is around it and the second best, and whose they are. So it takes little to put something somewhere and to take it away again.
            internal int[] First { get; private set; } = [];
            private int[] firstBy = [], second = [], secondBy = [];
            private const int Nobody = -2, Land = -1;

            internal void Start()
            {
                First = [.. Base.Select(b => b.Value)];
                firstBy = [.. Base.Select(_ => Land)];
                second = [.. Base.Select(_ => None)];
                secondBy = [.. Base.Select(_ => Nobody)];
            }

            internal void Come(int thing, int at, ReadOnlySpan<short> row)
            {
                for (int s = 0; s < First.Length; s++) if (s != at) Add(s, thing, row[s]);
            }

            private void Add(int s, int thing, int value)
            {
                if (Better(value, First[s])) (First[s], firstBy[s], second[s], secondBy[s]) = (value, thing, First[s], firstBy[s]);
                else if (Better(value, second[s])) (second[s], secondBy[s]) = (value, thing);
            }

            /// <summary>Forgets a thing. The spots that need to hear from all the others again come back.</summary>
            internal ReadOnlySpan<int> Go(int thing, int[] room)
            {
                int many = 0;
                for (int s = 0; s < First.Length; s++)
                {
                    if (firstBy[s] != thing && secondBy[s] != thing) continue;
                    (First[s], firstBy[s], second[s], secondBy[s]) = (Base[s].Value, Land, None, Nobody);
                    room[many++] = s;
                }
                return room.AsSpan(0, many);
            }

            /// <summary>What's there if these two were gone. If they're the best and the second best, they stay the best after they've traded places, so the third doesn't matter.</summary>
            internal int Without(int spot, int a, int b) => firstBy[spot] != a && firstBy[spot] != b ? First[spot] : secondBy[spot] != a && secondBy[spot] != b ? second[spot] : Base[spot].Value;

            internal void Again(ReadOnlySpan<int> spots, int thing, int at, ReadOnlySpan<short> row)
            {
                foreach (int s in spots) if (s != at) Add(s, thing, row[s]);
            }

            internal int None => Way ? MaxWay : 0;
            internal bool Better(int a, int b) => Way ? a < b : a > b;
            internal bool Limits => Min > 0 || Max < (Way ? MaxWay : MaxRelation);
            internal int Broken(int value) => value < Min || value > Max ? 1 : 0;
            internal bool TooMuch(int value) => Way ? value < Min : value > Max;
        }

        private readonly record struct Effect(int Broken, long Score)
        {
            internal bool Beats(Effect other) => Broken != other.Broken ? Broken < other.Broken : Score > other.Score;
            public static Effect operator +(Effect a, Effect b) => new(a.Broken + b.Broken, a.Score + b.Score);
            public static Effect operator -(Effect a, Effect b) => new(a.Broken - b.Broken, a.Score - b.Score);
        }

        private readonly Behavior world;
        private readonly PlanThing[] things;
        private readonly Candidate[] spots;
        private readonly string[] who;
        private readonly long tick;
        private readonly Rule[][] rules;
        // Every line of any rubric that counts things of this kind.
        private readonly Rule[][] about;
        private readonly bool[][] fits;
        private readonly long[][] own;
        // What doesn't depend on the plan, for each kind, person and spot. The number is the line of the rubric about a relation, or -1.
        private readonly (int Line, PlaceReason Part)[][][][] parts;
        // Places outside the plan that a spot relates to. They come after the spots.
        private readonly List<string> elsewhere = [];
        private readonly int[][] blocks;
        private readonly (int Other, int Ticks)[][] ways;
        private readonly short[]?[] far;
        private readonly int[]?[] wishes;

        // What stands there already comes first in these lists.
        private readonly List<int> kinds = [], at = [];
        private readonly List<bool> later = [];
        private readonly int[] holds, blocked, room, broken;
        private readonly long[] score;
        private int standing;
        // How many numbers they've looked at so far. With very many things and rules they stop improving after a while.
        private long looked;
        private bool Enough => looked > MaxLooks;

        internal Layout(Behavior world, string[] who, Social? society, PlanThing[] things, Candidate[] spots, Dictionary<string, int> names, string[]?[] blocks)
        {
            (this.world, this.who, this.things, this.spots, tick) = (world, who, things, spots, world.tick);
            int n = spots.Length;
            (holds, blocked, room, broken, score, far, wishes) = ([.. Enumerable.Repeat(-1, n)], new int[n], new int[n], new int[n], new long[n], new short[n][], new int[things.Length][]);
            var overlap = spots.Select(_ => new SortedSet<int>()).ToArray();
            for (int s = 0; s < n; s++)
                foreach (string other in blocks[s] ?? [])
                {
                    Require(names.TryGetValue(other, out int o) && o != s, "A spot can only block another spot.");
                    overlap[s].Add(o);
                    overlap[o].Add(s);
                }
            this.blocks = [.. overlap.Select(o => o.ToArray())];
            // Ways may lead over places where nothing can be built.
            var stops = new Dictionary<string, int>(names, StringComparer.Ordinal);
            var roads = spots.Select(_ => new List<(int, int)>()).ToList();
            for (int s = 0; s < n; s++)
                foreach (var way in spots[s].Ways ?? [])
                {
                    if (!stops.TryGetValue(way.Other, out int o))
                    {
                        stops.Add(way.Other, o = roads.Count);
                        roads.Add([]);
                    }
                    roads[s].Add((o, way.Ticks));
                    roads[o].Add((s, way.Ticks));
                }
            ways = [.. roads.Select(r => r.ToArray())];
            string[][] called = [.. things.Select(t => (Names(t.Kinds, MaxHomeKinds, "kinds") ?? []).Append(t.ThingId).Distinct(StringComparer.Ordinal).ToArray())];
            var into = new Lazy<Dictionary<string, List<(string, int)>>>(() => world.WaysInto(who[0], new Dictionary<string, Sighting>(), [], spots));
            Require(things.SelectMany(t => t.RubricId == null ? [] : world.rubrics[t.RubricId].Relations ?? []).Select(r => r.Relation).Distinct(StringComparer.Ordinal).Count() <= MaxPlanRelations, $"The rubrics of a plan can ask about up to {MaxPlanRelations} different relations.");
            var values = new Dictionary<(string, bool), short[]>();
            rules = new Rule[things.Length][];
            fits = new bool[things.Length][];
            own = new long[things.Length][];
            parts = new (int, PlaceReason)[things.Length][][][];
            for (int k = 0; k < things.Length; k++)
            {
                (fits[k], own[k], parts[k], rules[k]) = ([.. Enumerable.Repeat(true, n)], new long[n], [], []);
                if (things[k].RubricId is not { } id) continue;
                var rubric = world.rubrics[id];
                // What counts about a certain place or a friend's home doesn't depend on the plan. The rest does.
                var lines = (rubric.Relations ?? []).Select((r, i) => (Line: i, Asked: r)).ToLookup(r => r.Asked.SiteId == null && r.Asked.Peers != true);
                RubricWay[] near = [.. (rubric.Ways ?? []).Where(w => w.Kind != null)];
                var fixedOnes = rubric with { Relations = [.. lines[false].Select(r => r.Asked)], Ways = [.. (rubric.Ways ?? []).Except(near)] };
                var apart = fixedOnes with { Relations = null };
                // Once it stands there, the place is also what the thing is. So somebody who likes gardens likes the garden wherever it is, and not twice where there's one already.
                string[] itself = called[k];
                parts[k] = new (int, PlaceReason)[who.Length][][];
                for (int a = 0; a < who.Length; a++)
                {
                    string actor = who[a];
                    var around = new Surroundings(p => names.TryGetValue(p, out int s) ? spots[s].Kinds : null, world.LikedHomes(fixedOnes, actor, society), names.Keys, () => into.Value);
                    var likings = rubric.Kinds != null && world.characters.GetValueOrDefault(actor) is { } state ? LikingsOf(state, tick) : [];
                    parts[k][a] = new (int, PlaceReason)[n][];
                    for (int s = 0; s < n; s++)
                    {
                        if (!Within(fixedOnes, spots[s], around)) fits[k][s] = false;
                        parts[k][a][s] = [.. lines[false].Select(r => (r.Line, Part: Told(r.Asked, world.Line(r.Asked, spots[s], actor, around)))).Where(r => r.Part.Points != 0),
                            .. world.Parts(apart, spots[s] with { Kinds = [.. (spots[s].Kinds ?? []).Union(itself, StringComparer.Ordinal)], Peers = spots[s].Peers?.Where(p => !world.KnownGone(actor, p)).ToArray() }, actor, likings, around, society).Select(p => (-1, p))];
                        own[k][s] += (long)Int128.Clamp(parts[k][a][s].Aggregate((Int128)0, (sum, p) => sum + p.Part.Points), -Most, Most);
                    }
                }
                bool[] Counts(string? kind) => [.. called.Select(c => kind == null || c.Contains(kind, StringComparer.Ordinal))];
                rules[k] = [.. lines[true].Select(l => (l.Line, r: l.Asked)).Select(l => Weighed(world, new(l.Line, From(l.r), l.r.Relation, false, l.r.Min ?? 0, l.r.Max ?? MaxRelation)
                    { Counts = Counts(l.r.Kind), Values = Matrix(l.r.Relation, l.r.Incoming == true), Around = Matrix(l.r.Relation, l.r.Incoming != true), Base = Standing(l.r) }, l.r.Points, l.r.Leanings)),
                    .. near.Select(w => Weighed(world, new(-1, "wayKind", w.Kind!, true, w.Min ?? 0, w.Max ?? MaxWay) { Counts = Counts(w.Kind), Base = Near(w) }, w.Points, w.Leanings))];
            }

            foreach (var rule in rules.SelectMany(r => r)) rule.Start();
            about = [.. things.Select((_, k) => rules.SelectMany(r => r).Where(r => r.Counts[k]).ToArray())];

            static string From(RubricRelation r) => r.Incoming == true ? "relationFrom" : "relationTo";
            static PlaceReason Told(RubricRelation r, (string? Other, Int128 Points) line) => new(From(r), r.Relation, (long)line.Points) { Other = line.Other };

            Rule Weighed(Behavior world, Rule rule, int? points, Dictionary<string, int>? leanings)
            {
                foreach (string actor in who)
                {
                    long percent = world.Percent(actor, leanings);
                    for (int v = 0; v <= MaxRelation; v++) rule.Points[v] += (long)((Int128)(points ?? 0) * v * percent / 100_00);
                }
                return rule;
            }

            short[] Matrix(string relation, bool incoming)
            {
                if (values.TryGetValue((relation, incoming), out var all)) return all;
                values.Add((relation, incoming), all = new short[n * n]);
                for (int s = 0; s < n; s++)
                    foreach (var r in spots[s].Relations!)
                        if (r.Relation == relation && r.Incoming == true == incoming && names.TryGetValue(r.Other, out int o)) all[s * n + o] = (short)r.Value;
                return all;
            }

            // A spot can be of a kind by itself, such as one at the river. What's no spot counts for everything that takes any place.
            (int, int)[] Standing(RubricRelation r) => [.. spots.Select(s =>
            {
                (int Value, int Other) most = (0, -1);
                foreach (var x in s.Relations!)
                    if (x.Relation == r.Relation && x.Incoming == r.Incoming && x.Value > most.Value &&
                        (names.TryGetValue(x.Other, out int o) ? r.Kind != null && spots[o].Kinds?.Contains(r.Kind, StringComparer.Ordinal) == true : r.Kind == null)) most = (x.Value, names.TryGetValue(x.Other, out o) ? o : Outside(x.Other));
                return most;
            })];
        }

        private int Outside(string place)
        {
            if (!elsewhere.Contains(place)) elsewhere.Add(place);
            return spots.Length + elsewhere.IndexOf(place);
        }

        private string? Name(int other) => other < 0 ? null : other < spots.Length ? spots[other].Id : elsewhere[other - spots.Length];

        private (int, int)[] Near(RubricWay w)
        {
            var nearest = Enumerable.Repeat((MaxWay, -1), spots.Length).ToArray();
            for (int o = 0; o < spots.Length; o++)
                if (spots[o].Kinds?.Contains(w.Kind!, StringComparer.Ordinal) == true)
                {
                    short[] row = Far(o);
                    for (int s = 0; s < spots.Length; s++)
                        if (s != o && row[s] < nearest[s].Item1) nearest[s] = (row[s], o);
                }
            return nearest;
        }

        // How far it is from one spot to all others.
        private short[] Far(int from)
        {
            if (far[from] is { } known) return known;
            short[] ticks = [.. Enumerable.Repeat((short)MaxWay, ways.Length)];
            var next = new PriorityQueue<int, int>();
            ticks[from] = 0;
            next.Enqueue(from, 0);
            while (next.TryDequeue(out int here, out int gone))
            {
                if (gone > ticks[here]) continue;
                foreach (var (other, more) in ways[here])
                    if (gone + more < ticks[other]) next.Enqueue(other, ticks[other] = (short)(gone + more));
            }
            return far[from] = ticks;
        }

        internal bool Stand(int kind, int spot)
        {
            if (holds[spot] >= 0) return false;
            Add(kind, false);
            Put(standing++, spot);
            return true;
        }

        private void Add(int kind, bool notYet)
        {
            kinds.Add(kind);
            at.Add(-1);
            later.Add(notYet);
        }

        private void Put(int thing, int spot)
        {
            at[thing] = spot;
            holds[spot] = thing;
            foreach (int other in blocks[spot]) blocked[other]++;
            looked += (long)about[kinds[thing]].Length * spots.Length;
            foreach (var rule in about[kinds[thing]]) rule.Come(thing, spot, Row(rule, spot));
        }

        private int Take(int thing)
        {
            int spot = at[thing];
            if (spot < 0) return spot;
            at[thing] = holds[spot] = -1;
            foreach (int other in blocks[spot]) blocked[other]--;
            looked += (long)about[kinds[thing]].Length * spots.Length;
            foreach (var rule in about[kinds[thing]])
            {
                var again = rule.Go(thing, room);
                looked += (long)again.Length * kinds.Count;
                for (int u = 0; u < kinds.Count && again.Length > 0; u++) if (at[u] >= 0 && rule.Counts[kinds[u]]) rule.Again(again, u, at[u], Row(rule, at[u]));
            }
            return spot;
        }

        // What one line of a rubric says about each spot if the other thing is at this one. A way takes as long in both directions.
        private ReadOnlySpan<short> Row(Rule rule, int other) => rule.Way ? Far(other).AsSpan(0, spots.Length) : rule.Around!.AsSpan(other * spots.Length, spots.Length);
        // The same the other way round: what each spot would be to the one that asks.
        private ReadOnlySpan<short> Asked(Rule rule, int spot) => rule.Way ? Far(spot).AsSpan(0, spots.Length) : rule.Values!.AsSpan(spot * spots.Length, spots.Length);

        private int Between(Rule rule, int spot, int other) => rule.Way ? Far(other)[spot] : rule.Values![spot * spots.Length + other];

        // The value of one line for a thing at this spot, and which spot it comes from.
        private (int Value, int Other) Value(Rule rule, int spot, int among = int.MaxValue)
        {
            var best = rule.Base[spot];
            for (int u = 0; u < kinds.Count && u < among; u++)
                if (at[u] >= 0 && at[u] != spot && rule.Counts[kinds[u]] && Between(rule, spot, at[u]) is int value && (rule.Better(value, best.Value) || value == best.Value && value != rule.None && at[u] < best.Other)) best = (value, at[u]);
            return best;
        }

        private Effect Own(int kind, int spot)
        {
            var sum = new Effect(0, own[kind][spot]);
            foreach (var rule in rules[kind])
            {
                int value = rule.First[spot];
                sum += new Effect(rule.Broken(value), rule.Points[value]);
            }
            return sum;
        }

        private Effect Whole()
        {
            var sum = new Effect();
            for (int t = 0; t < kinds.Count; t++) if (at[t] >= 0) sum += Own(kinds[t], at[t]);
            return sum;
        }

        // What each of the others has now, so that putting one more thing somewhere only has to look at what changes.
        private List<(Rule Rule, int Spot, int Value)> Touched(int kind)
        {
            var all = new List<(Rule, int, int)>();
            for (int u = 0; u < kinds.Count; u++)
                if (at[u] >= 0)
                    foreach (var rule in rules[kinds[u]])
                        if (rule.Counts[kind]) all.Add((rule, at[u], rule.First[at[u]]));
            return all;
        }

        // The best free spot for a thing that has none at the moment. If it had one, only a better one will do.
        private bool Settle(int thing, int before, bool whole, bool sparing = false, bool toTaste = false)
        {
            int kind = kinds[thing];
            Array.Clear(broken);
            own[kind].CopyTo(score, 0);
            foreach (var rule in rules[kind])
            {
                int[] values = rule.First;
                long[] points = rule.Points;
                for (int s = 0; s < values.Length; s++) score[s] += points[values[s]];
                if (rule.Limits) for (int s = 0; s < values.Length; s++) broken[s] += rule.Broken(values[s]);
            }
            looked += (long)rules[kind].Length * spots.Length;
            foreach (var (rule, there, now) in Touched(kind))
            {
                looked += spots.Length;
                var asked = Asked(rule, there);
                // Without the thing, this one's limit may be broken because it needs it nearby. What counts is how it was before.
                int brokenNow = rule.Broken(whole && before >= 0 && rule.Better(asked[before], now) ? asked[before] : now);
                long[] points = rule.Points;
                for (int s = 0; s < asked.Length; s++)
                {
                    int value = asked[s];
                    if (!rule.Better(value, now))
                    {
                        if (whole && rule.Limits) broken[s] += Math.Max(rule.Broken(now) - brokenNow, 0);
                        continue;
                    }
                    score[s] += points[value] - points[now];
                    if (rule.Limits) broken[s] += whole ? Math.Max(rule.Broken(value) - brokenNow, 0) : rule.Broken(value) - brokenNow;
                }
            }
            // How many of the free spots it would take from those that have none yet.
            int[] waiting = sparing ? [.. Enumerable.Range(0, kinds.Count).Where(t => t != thing && at[t] < 0).Select(t => kinds[t]).Distinct()] : [];
            bool[] wanted = [.. spots.Select((_, s) => waiting.Length > 0 && holds[s] < 0 && blocked[s] == 0 && waiting.Any(k => fits[k][s]))];
            (int Spot, int Takes, Effect Effect)? best = before >= 0 ? (before, 0, new(broken[before], score[before])) : null;
            for (int s = 0; s < spots.Length; s++)
            {
                if (s == before || holds[s] >= 0 || blocked[s] > 0 || !fits[kind][s]) continue;
                var effect = new Effect(broken[s], score[s]);
                if (whole && effect.Broken > 0) continue;
                int takes = waiting.Length == 0 ? 0 : blocks[s].Append(s).Count(o => wanted[o]);
                if (best is not { } b || (effect.Broken == b.Effect.Broken && takes != b.Takes ? takes < b.Takes : effect.Beats(b.Effect))) best = (s, takes, effect);
            }
            if (best is not { } found) return false;
            if (toTaste) found.Spot = Liked(thing, before, (found.Spot, found.Effect.Score));
            Put(thing, found.Spot);
            return found.Spot != before;
        }

        // Nobody plans a village to the last step. They know roughly where everything goes, and then each thing in turn gets a place a few steps from there that somebody likes and that's about as good.
        private void Loosen(int[] order)
        {
            foreach (int t in order) if (at[t] >= 0) Settle(t, Take(t), whole: true, toTaste: true);
        }

        private int Liked(int thing, int before, (int Spot, long Score) best)
        {
            long[] free = [.. Enumerable.Range(0, spots.Length).Where(s => Open(s)).Select(s => score[s]).Order()];
            // What's about as good is measured by an ordinary place. The worst ones can be bad beyond measure.
            long least = best.Score - (best.Score - free[free.Length / 2]) * LooseShare / 100;
            // They take turns, so everybody has a say.
            return ways[before].Select(w => w.Other).Where(s => s < spots.Length).Append(before).Where(s => Open(s) && score[s] >= least).DefaultIfEmpty(best.Spot)
                .MaxBy(s => world.Own("plans", who[thing % who.Length], $"{things[kinds[thing]].ThingId} {spots[s].Id}", 1_000));
            bool Open(int s) => s == before || holds[s] < 0 && blocked[s] == 0 && fits[kinds[thing]][s] && broken[s] == 0;
        }

        private bool Swap(int a, int b)
        {
            int x = at[a], y = at[b];
            if (kinds[a] == kinds[b] || x < 0 || y < 0 || !fits[kinds[a]][y] || !fits[kinds[b]][x]) return false;
            Effect change = new(), before = new();
            looked += (long)kinds.Count * rules[kinds[a]].Length;
            for (int u = 0; u < kinds.Count; u++)
            {
                if (at[u] < 0) continue;
                int spot = u == a ? y : u == b ? x : at[u];
                foreach (var rule in rules[kinds[u]])
                {
                    if (spot == at[u] && !rule.Counts[kinds[a]] && !rule.Counts[kinds[b]]) continue;
                    int value = rule.Without(spot, a, b), now = rule.First[at[u]];
                    if (u != a && rule.Counts[kinds[a]] && Row(rule, y)[spot] is var one && rule.Better(one, value)) value = one;
                    if (u != b && rule.Counts[kinds[b]] && Row(rule, x)[spot] is var two && rule.Better(two, value)) value = two;
                    change += new Effect(rule.Broken(value), rule.Points[value]);
                    before += new Effect(rule.Broken(now), rule.Points[now]);
                }
            }
            change += new Effect(0, own[kinds[a]][y] + own[kinds[b]][x]);
            before += new Effect(0, own[kinds[a]][x] + own[kinds[b]][y]);
            if (!change.Beats(before)) return false;
            Take(b);
            Take(a);
            Put(a, y);
            Put(b, x);
            return true;
        }

        internal PlacePlan Solve(bool explain)
        {
            foreach (bool notYet in new[] { false, true })
                for (int k = 0; k < things.Length; k++)
                    for (int i = (notYet ? things[k].Later : things[k].Count ?? 1) ?? 0; i > 0; i--) Add(k, notYet);
            int[] all = [.. Enumerable.Range(standing, kinds.Count - standing).OrderBy(t => later[t])], now = [.. all.Where(t => !later[t])];
            Arrange(all);
            // Nothing that's needed now goes without a place because of something for later. So if something does, they also try it with what's for later taking what's left.
            if (now.Length < all.Length && now.Count(t => at[t] < 0) is int missing and > 0)
            {
                var (rated, together) = (Rated(all), at.ToArray());
                foreach (int t in all) Take(t);
                Arrange(now);
                Fill(all);
                int still = now.Count(t => at[t] < 0);
                if (still > missing || still == missing && !Rated(all).Beats(rated)) Return(all, together);
            }
            if (world.Judges) Loosen(all);
            return Answer(explain);
        }

        // Once they start with what fits in the fewest places and once in the order of the question, and the better plan counts.
        private void Arrange(int[] listed)
        {
            int[] choices = [.. fits.Select(f => f.Count(x => x))], tight = [.. listed.OrderBy(t => later[t]).ThenBy(t => choices[kinds[t]])];
            Improve(tight);
            if (!Enough && !tight.SequenceEqual(listed))
            {
                var (first, spotsThen) = (Rated(listed), at.ToArray());
                foreach (int t in listed) Take(t);
                Improve(listed);
                if (!Rated(listed).Beats(first)) Return(listed, spotsThen);
            }
            Obey(listed);
            Fill(listed);
            if (Enough || listed.All(t => at[t] >= 0)) return;
            // Not all of them have a place. So they start once more with everything where it takes up the least room.
            var (soFar, spotsNow) = (Rated(listed), at.ToArray());
            foreach (int t in listed) Take(t);
            foreach (int t in tight) Settle(t, -1, whole: false, sparing: true);
            Improve(listed);
            Obey(listed);
            Fill(listed);
            if (!Rated(listed).Beats(soFar)) Return(listed, spotsNow);
        }

        // Something without a place is worse than any score, most of all if it's needed now.
        private Effect Rated(int[] order) => Whole() + new Effect(order.Sum(t => at[t] >= 0 ? 0 : later[t] ? 1 : 2), 0);

        private void Return(int[] order, int[] before)
        {
            int[] moved = [.. order.Where(t => at[t] != before[t])];
            foreach (int t in moved) Take(t);
            foreach (int t in moved) if (before[t] >= 0) Put(t, before[t]);
        }

        private void Improve(int[] order)
        {
            foreach (int t in order) if (at[t] < 0) Settle(t, -1, whole: false);
            // Who has looked around since anything moved doesn't have to look again.
            int moves = 0;
            int[] asked = [.. kinds.Select(_ => -1)];
            int[][] alike = [.. order.GroupBy(t => kinds[t]).Select(g => g.ToArray())];
            bool changed = true;
            for (int round = 0; changed && round < MaxRounds && !Enough; round++)
            {
                changed = false;
                foreach (int t in order)
                {
                    if (Enough) return;
                    if (asked[t] == moves) continue;
                    if (Settle(t, Take(t), whole: false)) (changed, moves) = (true, moves + 1);
                    asked[t] = moves;
                }
                if (changed) continue;
                for (int i = 0; i < order.Length; i++)
                    for (int j = i + 1; j < order.Length && !Enough; j++) changed |= Swap(order[i], order[j]);
                // One field alone doesn't cross the river if the others are over there. All of them together do.
                foreach (int[] these in alike.Where(a => a.Length > 1 && !Enough)) changed |= Anew(these, order);
                if (!changed) foreach (int[] these in alike.Where(_ => !Enough)) changed |= Insist(these, order);
                moves++;
            }
        }

        // The inn would see the sea if the market made way for it. Each kind gets one of the places it would like best if nothing else had to be built, and the others see how they get along with that.
        private bool Insist(int[] these, int[] order)
        {
            int kind = kinds[these[0]], thing = these.Aggregate((a, b) => at[a] < 0 || at[b] >= 0 && !Own(kind, at[a]).Beats(Own(kind, at[b])) ? a : b);
            foreach (int spot in Wishes(kind))
            {
                if (Enough) return false;
                int[] inTheWay = [.. blocks[spot].Append(spot).Select(s => holds[s]).Where(t => t >= 0 && t != thing)];
                if (at[thing] == spot || inTheWay.Any(t => t < standing)) continue;
                var (rated, before) = (Rated(order), at.ToArray());
                Take(thing);
                foreach (int t in inTheWay) Take(t);
                Put(thing, spot);
                foreach (int t in order) if (t != thing) Settle(t, Take(t), whole: false);
                if (Rated(order).Beats(rated)) return true;
                Return(order, before);
            }
            return false;
        }

        private int[] Wishes(int kind)
        {
            if (wishes[kind] is { } known) return known;
            Effect Alone(int spot)
            {
                var sum = new Effect(0, own[kind][spot]);
                foreach (var rule in rules[kind])
                {
                    int value = Value(rule, spot, standing).Value;
                    sum += new Effect(rule.Broken(value), rule.Points[value]);
                }
                return sum;
            }
            return wishes[kind] = [.. Enumerable.Range(0, spots.Length).Where(s => fits[kind][s]).Select(s => (Spot: s, Effect: Alone(s))).OrderBy(s => s.Effect.Broken).ThenByDescending(s => s.Effect.Score).Take(MaxWishes).Select(s => s.Spot)];
        }

        private bool Anew(int[] these, int[] order)
        {
            var (rated, before) = (Rated(order), at.ToArray());
            foreach (int t in these) Take(t);
            foreach (int t in these) Settle(t, -1, whole: false);
            if (Rated(order).Beats(rated)) return true;
            Return(these, before);
            return false;
        }

        // A limit is a limit. Whatever can't keep to one, or makes something else break one, gets no place.
        private void Obey(int[] order)
        {
            while (true)
            {
                int worst = -1, least = int.MaxValue;
                foreach (int t in order.Reverse())
                {
                    if (at[t] < 0 || Own(kinds[t], at[t]).Broken == 0 && !Harms(t)) continue;
                    int left = Without(t);
                    if (left < least) (worst, least) = (t, left);
                }
                if (worst < 0) return;
                Take(worst);
            }
        }

        // How many limits would still be broken if this thing had no place.
        private int Without(int thing)
        {
            int all = 0;
            for (int u = 0; u < kinds.Count; u++)
                if (u != thing && at[u] >= 0)
                    foreach (var rule in rules[kinds[u]])
                        if (rule.Limits) all += rule.Broken(rule.Counts[kinds[thing]] ? rule.Without(at[u], thing, thing) : rule.First[at[u]]);
            return all;
        }

        // Whether it's too loud or too close for one of the others. If that one's limit was broken before, it doesn't mind, and the thing finds its place again afterwards.
        private bool Harms(int thing)
        {
            for (int u = 0; u < kinds.Count; u++)
                if (u != thing && at[u] >= 0)
                    foreach (var rule in rules[kinds[u]])
                        if (rule.Limits && rule.Counts[kinds[thing]] && rule.TooMuch(Between(rule, at[u], at[thing]))) return true;
            return false;
        }

        // Whatever has no place gets one that breaks no limit, if there is one. That can make another place possible, so they look again. After that, the others move to better ones as long
        // as that breaks none either.
        private void Fill(int[] order)
        {
            for (bool more = true; more;)
            {
                more = false;
                foreach (int t in order) more |= at[t] < 0 && Settle(t, -1, whole: true);
                if (!more) foreach (int t in order) more |= !Enough && Settle(t, Take(t), whole: true);
            }
        }

        private PlacePlan Answer(bool explain)
        {
            var open = Enumerable.Range(0, spots.Length).Where(s => holds[s] < 0 && blocked[s] == 0).ToArray();
            var answer = new List<PlannedThing>();
            for (int k = 0; k < things.Length; k++)
            {
                int now = things[k].Count ?? 1, all = now + (things[k].Later ?? 0);
                int[] free = [.. open.Where(s => fits[k][s])];
                var fixedOnes = Summed(k, free);
                // They're all alike, so the best places are for those that are needed now.
                var placed = Enumerable.Range(standing, kinds.Count - standing).Where(t => kinds[t] == k && at[t] >= 0).Select(t => (Spot: at[t], Own(k, at[t]).Score))
                    .OrderByDescending(p => p.Score).ThenBy(p => p.Spot).ToArray();
                for (int i = 0; i < all; i++)
                {
                    bool? notYet = i >= now ? true : null;
                    if (i >= placed.Length)
                    {
                        answer.Add(new(things[k].ThingId, null, []) { Later = notYet, Blocker = free.Length == 0 && fits[k].Any(f => f) ? "room" : "limits" });
                        continue;
                    }
                    var (spot, score) = placed[i];
                    var (reasons, about) = Reasons(k, spot, free, fixedOnes);
                    answer.Add(new(things[k].ThingId, spots[spot].Id, reasons) { Later = notYet, Score = score / who.Length, Parts = explain ? about : null });
                }
            }
            return new(who, tick, Whole().Score / who.Length, [.. answer]);
        }

        private Dictionary<(string Kind, string Id), Int128> Summed(int kind, int[] free)
        {
            var sums = new Dictionary<(string, string), Int128>();
            foreach (var actor in parts[kind])
                foreach (int s in free)
                    foreach (var (_, p) in actor[s]) sums[(p.Kind, p.Id)] = sums.GetValueOrDefault((p.Kind, p.Id)) + p.Points;
            return sums;
        }

        // What speaks for this spot, compared with the average of it and those that are still free.
        private (PlaceReason[] Reasons, PlaceReason[] Parts) Reasons(int kind, int spot, int[] free, Dictionary<(string Kind, string Id), Int128> fixedOnes)
        {
            var here = new Dictionary<(string Kind, string Id), List<(int Line, string? Other, Int128 Points)>>();
            var total = new Dictionary<(string Kind, string Id), Int128>(fixedOnes);
            void Count(int line, string about, string id, Int128 points, string? other)
            {
                if (!here.TryGetValue((about, id), out var lines)) here.Add((about, id), lines = []);
                int at = lines.FindIndex(l => l.Line == line && l.Other == other);
                if (at < 0) lines.Add((line, other, points));
                else lines[at] = (line, other, lines[at].Points + points);
                total[(about, id)] = total.GetValueOrDefault((about, id)) + points;
            }
            foreach (var actor in parts[kind])
                foreach (var (line, p) in actor[spot]) Count(line, p.Kind, p.Id, p.Points, p.Other);
            int thing = holds[spot];
            foreach (var rule in rules[kind])
            {
                var (value, other) = Value(rule, spot);
                Count(rule.Line, rule.Kind, rule.Id, rule.Points[value], Name(other));
            }
            Take(thing);
            foreach (var rule in rules[kind])
                foreach (int s in free) total[(rule.Kind, rule.Id)] += rule.Points[Value(rule, s).Value];
            Put(thing, spot);
            Int128 Sum((string, string) key) => here.GetValueOrDefault(key)?.Aggregate((Int128)0, (sum, l) => sum + l.Points) ?? 0;
            // As with choosePlace, it's the place that counts most in the same direction as all of them together.
            string? Most((string, string) key) => Sum(key) is var sum && sum != 0 ? here[key].Where(l => l.Points != 0 && l.Points > 0 == sum > 0).OrderBy(l => l.Line).MaxBy(l => Int128.Abs(l.Points)).Other : null;
            PlaceReason[] about = [.. here.Keys.Where(k => Sum(k) / who.Length != 0).Select(k => new PlaceReason(k.Kind, k.Id, (long)(Sum(k) / who.Length)) { Other = Most(k) })];
            return ([.. total.Select(t => (t.Key, Points: (Sum(t.Key) - (free.Length == 0 ? 0 : t.Value / (free.Length + 1))) / who.Length))
                .Where(t => t.Key.Kind != "chance" && t.Points > 0).OrderByDescending(t => t.Points).ThenBy(t => t.Key.Kind, StringComparer.Ordinal).ThenBy(t => t.Key.Id, StringComparer.Ordinal).Take(3)
                .Select(t => new PlaceReason(t.Key.Kind, t.Key.Id, (long)t.Points) { Other = Most(t.Key) })], about);
        }
    }
}
