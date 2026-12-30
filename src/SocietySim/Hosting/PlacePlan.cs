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
    /// <summary>How many more there may be one day. They get what's left, and it's kept free for them.</summary>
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
    internal const int MaxPlanners = 16, MaxPlanKinds = 32, MaxPlanned = 64, MaxSpots = 512;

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
        var known = given.ToDictionary(s => s.Id, s => (s.Relations ?? []).ToDictionary(r => (r.Relation, r.Other, r.Incoming), r => r.Value), StringComparer.Ordinal);
        foreach (var spot in given)
            foreach (var r in spot.Relations ?? [])
                if (known.TryGetValue(r.Other, out var there))
                {
                    var mirrored = (r.Relation, spot.Id, r.Incoming == true ? null : (bool?)true);
                    if (!there.TryAdd(mirrored, r.Value)) Require(there[mirrored] == r.Value, $"'{spot.Id}' and '{r.Other}' say something different about '{r.Relation}'.");
                }
        return [.. given.Select(s => s with { Relations = [.. known[s.Id].Select(r => new SiteRelation(r.Key.Relation, r.Key.Other, r.Value) { Incoming = r.Key.Incoming })] })];
    }

    /// <summary>Puts one thing after the other where it fits best, and then moves and swaps them as long as the whole gets better.</summary>
    /// <remarks>What's equally good goes by the order in the question, never by a name.</remarks>
    private sealed class Layout
    {
        private const int MaxRounds = 24;
        // So that a sum of everything can't overflow. No sensible rubric gets there.
        private const long Most = 1_000_000_000_000_000;

        /// <summary>One line of a rubric about something else that has a place in this plan.</summary>
        private sealed record Rule(string Kind, string Id, bool Way, int Min, int Max)
        {
            /// <summary>What each value is worth to all of them together.</summary>
            internal long[] Points { get; } = new long[MaxRelation + 1];
            internal bool[] Counts { get; init; } = [];
            /// <summary>For a relation: from each spot to each other one.</summary>
            internal int[]? Values { get; init; }
            /// <summary>What the spots are by themselves, whatever gets built there.</summary>
            internal (int Value, int Other)[] Base { get; init; } = [];
            internal int None => Way ? MaxWay : 0;
            internal bool Better(int a, int b) => Way ? a < b : a > b;
            internal int Broken(int value) => value < Min || value > Max ? 1 : 0;
        }

        private readonly record struct Effect(int Broken, long Score)
        {
            internal bool Beats(Effect other) => Broken != other.Broken ? Broken < other.Broken : Score > other.Score;
            public static Effect operator +(Effect a, Effect b) => new(a.Broken + b.Broken, a.Score + b.Score);
            public static Effect operator -(Effect a, Effect b) => new(a.Broken - b.Broken, a.Score - b.Score);
        }

        private readonly PlanThing[] things;
        private readonly Candidate[] spots;
        private readonly string[] who;
        private readonly long tick;
        private readonly Rule[][] rules;
        private readonly bool[][] fits;
        private readonly long[][] own;
        private readonly List<PlaceReason>[][][] parts;
        private readonly int[][] blocks;
        private readonly (int Other, int Ticks)[][] ways;
        private readonly int[]?[] far;

        // What stands there already comes first in these lists.
        private readonly List<int> kinds = [], at = [];
        private readonly List<bool> later = [];
        private readonly int[] holds, blocked;
        private int standing;

        internal Layout(Behavior world, string[] who, Social? society, PlanThing[] things, Candidate[] spots, Dictionary<string, int> names, string[]?[] blocks)
        {
            (this.who, this.things, this.spots, tick) = (who, things, spots, world.tick);
            int n = spots.Length;
            (holds, blocked, far) = ([.. Enumerable.Repeat(-1, n)], new int[n], new int[n][]);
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
            var into = new Lazy<Dictionary<string, List<(string, int)>>>(() => world.WaysInto(who[0], new Dictionary<string, Sighting>(), spots));
            var values = new Dictionary<(string, bool), int[]>();
            rules = new Rule[things.Length][];
            fits = new bool[things.Length][];
            own = new long[things.Length][];
            parts = new List<PlaceReason>[things.Length][][];
            for (int k = 0; k < things.Length; k++)
            {
                (fits[k], own[k], parts[k], rules[k]) = ([.. Enumerable.Repeat(true, n)], new long[n], [], []);
                if (things[k].RubricId is not { } id) continue;
                var rubric = world.rubrics[id];
                // What counts about a certain place or a friend's home doesn't depend on the plan. The rest does.
                RubricRelation[] open = [.. (rubric.Relations ?? []).Where(r => r.SiteId == null && r.Peers != true)];
                RubricWay[] near = [.. (rubric.Ways ?? []).Where(w => w.Kind != null)];
                var fixedOnes = rubric with { Relations = [.. (rubric.Relations ?? []).Except(open)], Ways = [.. (rubric.Ways ?? []).Except(near)] };
                parts[k] = new List<PlaceReason>[who.Length][];
                for (int a = 0; a < who.Length; a++)
                {
                    string actor = who[a];
                    var around = new Surroundings(p => names.TryGetValue(p, out int s) ? spots[s].Kinds : null, world.LikedHomes(fixedOnes, actor, society), names.Keys, () => into.Value);
                    var likings = rubric.Kinds != null && world.characters.GetValueOrDefault(actor) is { } state ? LikingsOf(state, tick) : [];
                    parts[k][a] = new List<PlaceReason>[n];
                    for (int s = 0; s < n; s++)
                    {
                        if (!Within(fixedOnes, spots[s], around)) fits[k][s] = false;
                        parts[k][a][s] = world.Parts(fixedOnes, spots[s] with { Peers = spots[s].Peers?.Where(p => !world.KnownGone(actor, p)).ToArray() }, actor, likings, around, society);
                        own[k][s] += (long)Int128.Clamp(parts[k][a][s].Aggregate((Int128)0, (sum, p) => sum + p.Points), -Most, Most);
                    }
                }
                bool[] Counts(string? kind) => [.. called.Select(c => kind == null || c.Contains(kind, StringComparer.Ordinal))];
                rules[k] = [.. open.Select(r => Weighed(world, new(r.Incoming == true ? "relationFrom" : "relationTo", r.Relation, false, r.Min ?? 0, r.Max ?? MaxRelation)
                    { Counts = Counts(r.Kind), Values = Matrix(r.Relation, r.Incoming == true), Base = Standing(r) }, r.Points, r.Leanings)),
                    .. near.Select(w => Weighed(world, new("wayKind", w.Kind!, true, w.Min ?? 0, w.Max ?? MaxWay) { Counts = Counts(w.Kind), Base = Near(w) }, w.Points, w.Leanings))];
            }

            Rule Weighed(Behavior world, Rule rule, int? points, Dictionary<string, int>? leanings)
            {
                foreach (string actor in who)
                {
                    long percent = world.Percent(actor, leanings);
                    for (int v = 0; v <= MaxRelation; v++) rule.Points[v] += (long)((Int128)(points ?? 0) * v * percent / 100_00);
                }
                return rule;
            }

            int[] Matrix(string relation, bool incoming)
            {
                if (values.TryGetValue((relation, incoming), out var all)) return all;
                values.Add((relation, incoming), all = new int[n * n]);
                for (int s = 0; s < n; s++)
                    foreach (var r in spots[s].Relations!)
                        if (r.Relation == relation && r.Incoming == true == incoming && names.TryGetValue(r.Other, out int o)) all[s * n + o] = r.Value;
                return all;
            }

            // A spot can be of a kind by itself, such as one at the river. What's no spot counts for everything that takes any place.
            (int, int)[] Standing(RubricRelation r) => [.. spots.Select(s =>
            {
                (int Value, int Other) most = (0, -1);
                foreach (var x in s.Relations!)
                    if (x.Relation == r.Relation && x.Incoming == r.Incoming && x.Value > most.Value &&
                        (names.TryGetValue(x.Other, out int o) ? r.Kind != null && spots[o].Kinds?.Contains(r.Kind, StringComparer.Ordinal) == true : r.Kind == null)) most = (x.Value, names.GetValueOrDefault(x.Other, -1));
                return most;
            })];
        }

        private (int, int)[] Near(RubricWay w)
        {
            var nearest = Enumerable.Repeat((MaxWay, -1), spots.Length).ToArray();
            for (int o = 0; o < spots.Length; o++)
                if (spots[o].Kinds?.Contains(w.Kind!, StringComparer.Ordinal) == true)
                {
                    int[] row = Far(o);
                    for (int s = 0; s < spots.Length; s++)
                        if (s != o && row[s] < nearest[s].Item1) nearest[s] = (row[s], o);
                }
            return nearest;
        }

        // How far it is from one spot to all others.
        private int[] Far(int from)
        {
            if (far[from] is { } known) return known;
            int[] ticks = [.. Enumerable.Repeat(MaxWay, ways.Length)];
            var next = new PriorityQueue<int, int>();
            ticks[from] = 0;
            next.Enqueue(from, 0);
            while (next.TryDequeue(out int here, out int gone))
            {
                if (gone > ticks[here]) continue;
                foreach (var (other, more) in ways[here])
                    if (gone + more < ticks[other]) next.Enqueue(other, ticks[other] = gone + more);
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
        }

        private int Take(int thing)
        {
            int spot = at[thing];
            if (spot < 0) return spot;
            at[thing] = holds[spot] = -1;
            foreach (int other in blocks[spot]) blocked[other]--;
            return spot;
        }

        private int Between(Rule rule, int spot, int other) => rule.Way ? Far(other)[spot] : rule.Values![spot * spots.Length + other];

        // The value of one line for a thing at this spot, and which spot it comes from.
        private (int Value, int Other) Value(Rule rule, int spot)
        {
            var best = rule.Base[spot];
            for (int u = 0; u < kinds.Count; u++)
                if (at[u] >= 0 && at[u] != spot && rule.Counts[kinds[u]] && Between(rule, spot, at[u]) is int value && (rule.Better(value, best.Value) || value == best.Value && value != rule.None && at[u] < best.Other)) best = (value, at[u]);
            return best;
        }

        private Effect Own(int kind, int spot)
        {
            var sum = new Effect(0, own[kind][spot]);
            foreach (var rule in rules[kind])
            {
                int value = Value(rule, spot).Value;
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
                        if (rule.Counts[kind]) all.Add((rule, at[u], Value(rule, at[u]).Value));
            return all;
        }

        private Effect With(int kind, int spot, List<(Rule Rule, int Spot, int Value)> touched)
        {
            var sum = Own(kind, spot);
            foreach (var (rule, there, before) in touched)
            {
                int value = Between(rule, there, spot);
                if (rule.Better(value, before)) sum += new Effect(rule.Broken(value) - rule.Broken(before), rule.Points[value] - rule.Points[before]);
            }
            return sum;
        }

        // The best free spot for a thing that has none at the moment. If it had one, only a better one will do.
        private bool Settle(int thing, int before, bool whole)
        {
            int kind = kinds[thing];
            var touched = Touched(kind);
            (int Spot, Effect Effect)? best = before >= 0 ? (before, With(kind, before, touched)) : null;
            for (int s = 0; s < spots.Length; s++)
            {
                if (s == before || holds[s] >= 0 || blocked[s] > 0 || !fits[kind][s]) continue;
                var effect = With(kind, s, touched);
                if (whole && (effect.Broken > 0 || Own(kind, s).Broken > 0)) continue;
                if (best is not { } b || effect.Beats(b.Effect)) best = (s, effect);
            }
            if (best is not { } found) return false;
            Put(thing, found.Spot);
            return found.Spot != before;
        }

        private bool Swap(int a, int b)
        {
            int x = at[a], y = at[b];
            if (kinds[a] == kinds[b] || x < 0 || y < 0 || !fits[kinds[a]][y] || !fits[kinds[b]][x]) return false;
            Take(b);
            Take(a);
            Effect Both(int first, int second)
            {
                var sum = With(kinds[a], first, Touched(kinds[a]));
                (at[a], holds[first]) = (first, a);
                sum += With(kinds[b], second, Touched(kinds[b]));
                (at[a], holds[first]) = (-1, -1);
                return sum;
            }
            bool better = Both(y, x).Beats(Both(x, y));
            Put(a, better ? y : x);
            Put(b, better ? x : y);
            return better;
        }

        internal PlacePlan Solve(bool explain)
        {
            foreach (bool notYet in new[] { false, true })
                for (int k = 0; k < things.Length; k++)
                    for (int i = (notYet ? things[k].Later : things[k].Count ?? 1) ?? 0; i > 0; i--) Add(k, notYet);
            // What's only for later always goes last. Once they start with what fits in the fewest places and once in the order of the question, and the better plan counts.
            int[] choices = [.. fits.Select(f => f.Count(x => x))];
            int[] listed = [.. Enumerable.Range(standing, kinds.Count - standing).OrderBy(t => later[t])], tight = [.. listed.OrderBy(t => later[t]).ThenBy(t => choices[kinds[t]])];
            Improve(tight);
            if (!tight.SequenceEqual(listed))
            {
                var (first, spotsThen) = (Rated(), at.ToArray());
                foreach (int t in listed) Take(t);
                Improve(listed);
                if (!Rated().Beats(first)) Return(listed, spotsThen);
            }
            Obey(listed);
            return Answer(explain);
        }

        // Something without a place is worse than any score.
        private Effect Rated() => Whole() + new Effect(at.Count(s => s < 0), 0);

        private void Return(int[] order, int[] before)
        {
            foreach (int t in order) Take(t);
            foreach (int t in order) if (before[t] >= 0) Put(t, before[t]);
        }

        private void Improve(int[] order)
        {
            foreach (int t in order) Settle(t, -1, whole: false);
            int[][] alike = [.. order.GroupBy(t => kinds[t]).Select(g => g.ToArray())];
            bool changed = true;
            for (int round = 0; changed && round < MaxRounds; round++)
            {
                changed = false;
                foreach (int t in order) changed |= Settle(t, Take(t), whole: false);
                if (changed) continue;
                for (int i = 0; i < order.Length; i++)
                    for (int j = i + 1; j < order.Length; j++) changed |= Swap(order[i], order[j]);
                // One field alone doesn't cross the river if the others are over there. All of them together do.
                foreach (int[] these in alike.Where(a => a.Length > 1)) changed |= Anew(these);
            }
        }

        private bool Anew(int[] these)
        {
            var (rated, before) = (Rated(), at.ToArray());
            foreach (int t in these) Take(t);
            foreach (int t in these) Settle(t, -1, whole: false);
            if (Rated().Beats(rated)) return true;
            Return(these, before);
            return false;
        }

        // A limit is a limit. Whatever can't keep to one, or makes something else break one, gets no place.
        private void Obey(int[] order)
        {
            var without = new List<int>();
            while (true)
            {
                int now = Whole().Broken, worst = -1, least = now;
                foreach (int t in order.Reverse())
                {
                    if (at[t] < 0) continue;
                    bool outside = Own(kinds[t], at[t]).Broken > 0;
                    int spot = Take(t), left = Whole().Broken;
                    Put(t, spot);
                    // What's outside its own limits has to go, even if something else needs it there.
                    if (left < least || outside && worst < 0) (worst, least) = (t, Math.Min(left, least));
                }
                if (worst < 0) break;
                Take(worst);
                without.Add(worst);
            }
            foreach (int t in order) if (without.Contains(t)) Settle(t, -1, whole: true);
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
                    foreach (var p in actor[s]) sums[(p.Kind, p.Id)] = sums.GetValueOrDefault((p.Kind, p.Id)) + p.Points;
            return sums;
        }

        // What speaks for this spot, compared with the average of it and those that are still free.
        private (PlaceReason[] Reasons, PlaceReason[] Parts) Reasons(int kind, int spot, int[] free, Dictionary<(string Kind, string Id), Int128> fixedOnes)
        {
            var here = new Dictionary<(string Kind, string Id), (Int128 Points, Int128 Most, string? Other)>();
            var total = new Dictionary<(string Kind, string Id), Int128>(fixedOnes);
            void Count(string about, string id, Int128 points, string? other)
            {
                var before = here.GetValueOrDefault((about, id));
                here[(about, id)] = (before.Points + points, Int128.Max(before.Most, Int128.Abs(points)), before.Other == null || Int128.Abs(points) > before.Most ? other : before.Other);
                total[(about, id)] = total.GetValueOrDefault((about, id)) + points;
            }
            foreach (var actor in parts[kind])
                foreach (var p in actor[spot]) Count(p.Kind, p.Id, p.Points, p.Other);
            int thing = holds[spot];
            foreach (var rule in rules[kind])
            {
                var (value, other) = Value(rule, spot);
                Count(rule.Kind, rule.Id, rule.Points[value], other < 0 ? null : spots[other].Id);
            }
            Take(thing);
            foreach (var rule in rules[kind])
                foreach (int s in free) total[(rule.Kind, rule.Id)] += rule.Points[Value(rule, s).Value];
            Put(thing, spot);
            PlaceReason[] about = [.. here.Where(p => p.Value.Points / who.Length != 0).Select(p => new PlaceReason(p.Key.Kind, p.Key.Id, (long)(p.Value.Points / who.Length)) { Other = p.Value.Other })];
            return ([.. total.Select(t => (t.Key, Points: (here.GetValueOrDefault(t.Key).Points - (free.Length == 0 ? 0 : t.Value / (free.Length + 1))) / who.Length))
                .Where(t => t.Key.Kind != "chance" && t.Points > 0).OrderByDescending(t => t.Points).ThenBy(t => t.Key.Kind, StringComparer.Ordinal).ThenBy(t => t.Key.Id, StringComparer.Ordinal).Take(3)
                .Select(t => new PlaceReason(t.Key.Kind, t.Key.Id, (long)t.Points) { Other = here.GetValueOrDefault(t.Key).Other })], about);
        }
    }
}
