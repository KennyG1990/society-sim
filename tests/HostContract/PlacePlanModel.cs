#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>#742: plans compared with a plain model of the rules, with friends, likings, homes, limits and large numbers. Whoever reviewed the planner wrote the model, without looking at how the engine does it. What a thing is itself was added later.</summary>
internal static class PlacePlanModelContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    internal static void Check(string directory)
    {
        Model(500); Choose(300); WhatLookingAgainBrings();
        Console.WriteLine("PASS: #742 plans are right by an independent model");
    }

    private sealed class World
    {
        internal string[] Who = [], Friends = [], Outside = [], K = [], R = [], A = [], L = [], T = [], S = [];
        internal Rubric[] Rubrics = []; internal PlanThing[] Things = []; internal PlaceOption[] Spots = []; internal PlanStand[] Stands = [];
        internal Dictionary<(string, string), int> Affinity = new(); internal Dictionary<string, string> Homes = new();
        internal Dictionary<string, Dictionary<string, int>> Leanings = new(), Likings = new();
        internal bool Limits;

        internal World(int seed, int spots, int things, bool limits, int huge = 1, Func<string, string>? name = null, int maxCount = 3, bool chance = false, bool shuffleNames = false)
        {
            Limits = limits; var d = new Random(seed); var C = name ?? (x => x);
            string[] N(string p, int n) => [.. Enumerable.Range(0, n).Select(i => C($"{p}{i:D2}"))];
            Who = N("w", d.Next(1, 5)); Friends = N("f", 3); Outside = N("o", 3); K = N("k", 3); R = N("r", 2); A = N("a", 2); L = N("l", 2); T = N("t", things); S = N("s", spots);
            int P(int m = 9) { int p = d.Next(-m, m + 1); return huge == 1 ? p : Math.Clamp(p * huge, -1_000_000, 1_000_000); }
            Dictionary<string, int>? Lean() => d.Next(3) == 0 ? new() { [L[d.Next(2)]] = d.Next(-1000, 1001) } : null;
            string AnyKind() => d.Next(3) == 0 ? T[d.Next(things)] : K[d.Next(3)];
            string AnySite() => d.Next(3) == 0 ? S[d.Next(spots)] : Outside[d.Next(3)];
            Rubrics = [.. Enumerable.Range(0, 3).Select(i =>
            {
                var rel = new List<RubricRelation>(); var ways = new List<RubricWay>();
                for (int j = d.Next(0, 6); j > 0; j--)
                {
                    int what = d.Next(6); bool inc = d.Next(2) == 0; int? lim = limits && d.Next(3) == 0 ? d.Next(1001) : null; bool min = d.Next(4) == 0;
                    rel.Add(new RubricRelation(R[d.Next(2)]) { Incoming = inc ? true : null, SiteId = what == 0 ? AnySite() : null, Peers = what == 1 ? true : null, Kind = what is 2 or 3 or 4 ? AnyKind() : null, Points = d.Next(5) == 0 && lim != null ? null : P(), Max = min ? null : lim, Min = min && lim != null ? lim / 4 : null });
                }
                for (int j = d.Next(0, 5); j > 0; j--)
                {
                    int what = d.Next(5); int? lim = limits && d.Next(3) == 0 ? d.Next(20) : null; bool min = d.Next(3) == 0;
                    ways.Add(new() { SiteId = what == 0 ? AnySite() : null, Peers = what == 1 ? true : null, Kind = what > 1 ? AnyKind() : null, Points = d.Next(5) == 0 && lim != null ? null : P() * 20 is var p && huge > 1 ? Math.Clamp(p, -1_000_000, 1_000_000) : P() * 20, Min = min && lim != null ? lim / 5 : null, Max = min || lim == null ? null : lim + 2 });
                }
                return new Rubric(C($"rub{i}"), 1)
                {
                    Weights = [.. A.Select(a => new RubricWeight(a, P(9) * (huge == 1 ? 30 : 1)) { Leanings = Lean() })], Distance = d.Next(3) == 0 ? P() : null, Peers = d.Next(3) == 0 ? P(300) : null, Kinds = d.Next(3) == 0 ? P(300) : null, Chance = chance && d.Next(2) == 0 ? 50 : null,
                    Limits = limits && d.Next(3) == 0 ? [new(A[0], d.Next(2) == 0 ? d.Next(4) : null, d.Next(5, 10))] : null,
                    Relations = [.. rel.DistinctBy(r => (r.Relation, r.Incoming, r.SiteId, r.Kind, r.Peers)).Select(r => r.Points == null ? r : r with { Leanings = Lean() })],
                    Ways = [.. ways.DistinctBy(r => (r.SiteId, r.Kind, r.Peers)).Select(r => r.Points == null ? r : r with { Leanings = Lean() })],
                };
            })];
            Things = [.. T.Select((t, i) => new PlanThing(t) { RubricId = d.Next(7) == 0 ? null : Rubrics[d.Next(3)].RubricId, Kinds = d.Next(2) == 0 ? [K[d.Next(3)]] : null, Count = d.Next(5) == 0 ? null : d.Next(0, maxCount), Later = d.Next(3) == 0 ? d.Next(1, 3) : null })];
            Spots = [.. S.Select((s, i) => new PlaceOption(s)
            {
                Attributes = d.Next(12) == 0 ? null : new() { [A[0]] = d.Next(0, 10) * (huge > 1 ? 100_000 : 1), [A[1]] = d.Next(-9, 10) }, Kinds = d.Next(5) == 0 ? [K[d.Next(3)]] : null, Ticks = d.Next(0, 9), Peers = d.Next(3) == 0 ? [Friends[d.Next(3)]] : null,
                Ways = [.. Enumerable.Range(0, spots).Where(o => o != i && Math.Abs(o - i) < 4 && d.Next(4) == 0).Select(o => new PlaceWay(S[o], d.Next(1, 7))), .. Outside.Where(_ => d.Next(4) == 0).Select(o => new PlaceWay(o, d.Next(1, 400)))],
                Relations = [.. Enumerable.Range(i + 1, spots - i - 1).SelectMany(o => R.SelectMany(r => new bool?[] { null, true }.Where(_ => d.Next(6) == 0).Select(inc => new SiteRelation(r, S[o], d.Next(4) == 0 ? 500 : d.Next(1, 1001)) { Incoming = inc }))), .. Outside.SelectMany(o => R.Where(_ => d.Next(6) == 0).Select(r => new SiteRelation(r, o, d.Next(1, 1001)) { Incoming = d.Next(2) == 0 ? true : null }))],
                Blocks = Enumerable.Range(0, spots).Where(o => o != i && Math.Abs(o - i) < 3 && d.Next(7) == 0).Select(o => S[o]).ToArray() is { Length: > 0 } b ? b : null
            })];
            Stands = [.. S.Where(_ => d.Next(8) == 0).Select(s => new PlanStand(T[d.Next(things)], s))];
            foreach (string w in Who) { foreach (string f in Friends) if (d.Next(3) > 0) Affinity[(w, f)] = d.Next(-100, 101); Leanings[w] = L.ToDictionary(l => l, _ => d.Next(-100, 101)); Likings[w] = K.ToDictionary(k => k, _ => d.Next(-100, 101)); }
            foreach (string f in Friends) Homes[f] = AnySite();
        }

        internal HostManifest Manifest => new(1, "mine", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]);
        internal EngineSession Start(string? slot = null)
        {
            var g = slot == null ? EngineSession.Connect(Manifest) : EngineSession.Connect(Manifest, slot);
            g.DefineNeed(new("fun", 100, 0)); g.DefineResource(new("toy", 1_000_000)); g.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 1)]));
            string[] sites = [.. Outside, .. S]; foreach (string s in sites.Order(StringComparer.Ordinal)) g.SupplyTarget(new("toy-" + s, "toy", 90_000, 1));
            g.SetupAutonomy(new([.. sites.Select(s => new Site(s, [], ["toy-" + s]))], Retention: 5_000));
            foreach (string w in Who.Concat(Friends)) g.BindActor(new(w, w, "person"));
            foreach (string w in Who) g.SetCharacter(new(w, 1) { Leanings = Leanings[w], Likings = Likings[w] });
            foreach (string f in Friends) { g.SetCharacter(new(f, 1)); g.ReportHome(new(f, 1, 0, Homes[f])); }
            foreach (var ((w, f), a) in Affinity) g.RecordSocial(new($"b-{w}-{f}", 0, w, "bond", f) { Affinity = a });
            foreach (var r in Rubrics) g.DefineRubric(r);
            return g;
        }
        internal PlacePlanQuery Query(bool explain = false) => new(Who, Things, Spots) { Stands = Stands, Explain = explain ? true : null };

        // ---- the model
        int[,]? far; readonly Dictionary<string, int> ix = new(); List<(string Rel, bool Inc, string Other, int Value)>[] rel = [];
        internal bool[,] Block = new bool[0, 0];
        internal void Prepare()
        {
            ix.Clear(); foreach (string s in S.Concat(Outside)) ix.TryAdd(s, ix.Count);
            int n = ix.Count; far = new int[n, n]; for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) far[i, j] = i == j ? 0 : 1000;
            foreach (var s in Spots) foreach (var w in s.Ways ?? []) { int a = ix[s.OptionId], b = ix[w.Other]; far[a, b] = far[b, a] = Math.Min(far[a, b], w.Ticks); }
            for (int k = 0; k < n; k++) for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) far[i, j] = Math.Min(far[i, j], far[i, k] + far[k, j]);
            rel = [.. S.Select(_ => new List<(string, bool, string, int)>())];
            foreach (var s in Spots) foreach (var r in s.Relations ?? [])
                {
                    rel[ix[s.OptionId]].Add((r.Relation, r.Incoming == true, r.Other, r.Value));
                    if (ix[r.Other] < S.Length) rel[ix[r.Other]].Add((r.Relation, r.Incoming != true, s.OptionId, r.Value));
                }
            Block = new bool[S.Length, S.Length]; foreach (var s in Spots) foreach (string b in s.Blocks ?? []) Block[ix[s.OptionId], ix[b]] = Block[ix[b], ix[s.OptionId]] = true;
        }
        PlanThing Thing(string id) => Things.Single(t => t.ThingId == id);
        bool KindAt(string place, string kind, Dictionary<string, string> on) => ix[place] < S.Length && (Spots[ix[place]].Kinds?.Contains(kind) == true || on.TryGetValue(place, out string? t) && (t == kind || Thing(t).Kinds?.Contains(kind) == true));
        IEnumerable<string> LikedHomes(string who) => Friends.Where(f => Affinity.GetValueOrDefault((who, f)) > 0).Select(f => Homes[f]);
        int Rel(RubricRelation r, int s, string who, Dictionary<string, string> on) => rel[s].Where(x => x.Rel == r.Relation && x.Inc == (r.Incoming == true) && (r.SiteId != null ? x.Other == r.SiteId : r.Peers == true ? LikedHomes(who).Contains(x.Other) : r.Kind != null ? KindAt(x.Other, r.Kind, on) : ix[x.Other] >= S.Length || on.ContainsKey(x.Other))).Select(x => x.Value).DefaultIfEmpty(0).Max();
        int Way(RubricWay w, int s, string who, Dictionary<string, string> on) => (w.SiteId != null ? [w.SiteId] : w.Peers == true ? LikedHomes(who) : S.Where(o => KindAt(o, w.Kind!, on))).Where(o => ix[o] != s).Select(o => Math.Min(1000, far![s, ix[o]])).DefaultIfEmpty(1000).Min();
        long Pct(Dictionary<string, int>? e, string who) => 10_000 + (e ?? []).Sum(x => (long)x.Value * Leanings[who].GetValueOrDefault(x.Key));
        internal Int128 Score(string thing, string spot, string who, Dictionary<string, string> on, Dictionary<string, Int128>? by = null)
        {
            if (Thing(thing).RubricId is not { } id) return 0; var r = Rubrics.Single(x => x.RubricId == id); int s = ix[spot]; var o = Spots[s]; Int128 sum = 0;
            void Add(string k, Int128 p) { sum += p; if (by != null) by[k] = by.GetValueOrDefault(k) + p; }
            foreach (var w in r.Weights ?? []) if (o.Attributes?.TryGetValue(w.Attribute, out int v) == true) Add("attribute:" + w.Attribute, (Int128)w.Points * v * Pct(w.Leanings, who) / 10_000);
            foreach (var x in r.Relations ?? []) Add((x.Incoming == true ? "relationFrom:" : "relationTo:") + x.Relation, (Int128)(x.Points ?? 0) * Rel(x, s, who, on) * Pct(x.Leanings, who) / 10_000);
            foreach (var x in r.Ways ?? []) Add(x.SiteId != null ? "waySite:" + x.SiteId : x.Kind != null ? "wayKind:" + x.Kind : "wayPeers:own", (Int128)(x.Points ?? 0) * Way(x, s, who, on) * Pct(x.Leanings, who) / 10_000);
            Add("distance:ticks", (Int128)(r.Distance ?? 0) * (o.Ticks ?? 0));
            if (r.Peers is int p) foreach (string f in o.Peers ?? []) Add("peer:" + f, (Int128)p * Affinity.GetValueOrDefault((who, f)) / 100);
            if (r.Kinds is int kk) foreach (string k in (o.Kinds ?? []).Concat(Thing(thing).Kinds ?? []).Append(thing).Distinct()) Add("kind:" + k, (Int128)kk * Likings[who].GetValueOrDefault(k) / 100);
            return sum;
        }
        /// <summary>Every limit of this thing here, and whether it holds for this planner.</summary>
        internal bool[] LimitsAt(string thing, string spot, Dictionary<string, string> on)
        {
            if (Thing(thing).RubricId is not { } id) return []; var r = Rubrics.Single(x => x.RubricId == id); int s = ix[spot]; var o = Spots[s]; var all = new List<bool>();
            foreach (var l in r.Limits ?? []) all.Add(o.Attributes?.TryGetValue(l.Attribute, out int v) == true && !(v < l.Min) && !(v > l.Max));
            foreach (string who in Who)
            {
                foreach (var x in r.Relations ?? []) if ((x.Min ?? x.Max) != null) { int v = Rel(x, s, who, on); all.Add(!(v < x.Min) && !(v > x.Max)); }
                foreach (var x in r.Ways ?? []) if ((x.Min ?? x.Max) != null) { int v = Way(x, s, who, on); all.Add(!(v < x.Min) && !(v > x.Max)); }
            }
            return [.. all];
        }
        internal Dictionary<string, string> Standing => Stands.ToDictionary(s => s.OptionId, s => s.ThingId);
        internal bool Blocked(string spot, Dictionary<string, string> on) => on.Keys.Any(o => o == spot || Block[ix[o], ix[spot]]);
        /// <summary>Whether this arrangement keeps every limit of what's planned, and those of what stands there that held before.</summary>
        internal string? Broken(Dictionary<string, string> on)
        {
            var before = Standing;
            foreach (var (spot, thing) in on)
            {
                bool[] now = LimitsAt(thing, spot, on);
                if (before.ContainsKey(spot)) { bool[] then = LimitsAt(thing, spot, before); for (int i = 0; i < now.Length; i++) if (then[i] && !now[i]) return $"limit {i} of {thing} that stands at {spot}"; }
                else if (now.Any(x => !x)) return $"limit of {thing} at {spot}: {string.Join(",", now)}";
            }
            return null;
        }
    }

    static Dictionary<string, string> On(World w, PlacePlan p) { var on = w.Standing; foreach (var t in p.Things.Where(t => t.OptionId != null)) { Require(on.TryAdd(t.OptionId!, t.ThingId), $"spot {t.OptionId} used twice"); } return on; }

    /// <summary>Scores, limits, blocks and what could still be placed, by my own model.</summary>
    private static void Model(int many)
    {
        int planned = 0, without = 0, standsBroken = 0; var wrong = new List<string>();
        void Bad(string what, string m) { wrong.Add($"{what}: {m}"); }
        for (int seed = 0; seed < many; seed++)
        {
            var w = new World(seed, 6 + seed % 13, 1 + seed % 6, seed % 4 != 0, huge: seed % 5 == 0 ? 100_000 : 1); w.Prepare(); using var g = w.Start(); PlacePlan p;
            try { p = g.PlanPlaces(w.Query(true)); } catch (Exception x) { Bad("throws", $"{seed}: {x.GetType().Name} {x.Message}"); continue; }
            Dictionary<string, string> on; try { on = On(w, p); } catch (Exception x) { Bad("twice", $"{seed} {x.Message}"); continue; }
            foreach (var t in p.Things.Where(t => t.OptionId != null)) if (on.Keys.Any(o => o != t.OptionId && w.Blocked(t.OptionId!, new() { [o] = "" }))) Bad("blocked", $"{seed} {t.OptionId}");
            if (w.Broken(on) is { } b) Bad("limit", $"{seed}: {b}");
            Int128 whole = 0;
            foreach (var (spot, thing) in on)
            {
                Int128 sum = 0; foreach (string who in w.Who) sum += w.Score(thing, spot, who, on); whole += sum;
                if (w.Standing.ContainsKey(spot)) { if (w.LimitsAt(thing, spot, w.Standing).Any(x => !x)) standsBroken++; continue; }
                planned++; var told = p.Things.Single(t => t.OptionId == spot); if ((Int128)told.Score! != sum / w.Who.Length) Bad("score", $"{seed}: {thing}@{spot} {told.Score} vs {sum}/{w.Who.Length}");
                var by = new Dictionary<string, Int128>(); foreach (string who in w.Who) w.Score(thing, spot, who, on, by);
                string mine = string.Join(" ", by.Select(x => (x.Key, V: x.Value / w.Who.Length)).Where(x => x.V != 0).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.V}")), theirs = string.Join(" ", told.Parts!.OrderBy(x => x.Kind + ":" + x.Id, StringComparer.Ordinal).Select(x => $"{x.Kind}:{x.Id}={x.Points}"));
                var alone = new Dictionary<string, string>(on); alone.Remove(spot); var open = w.S.Where(x => !w.Blocked(x, on) && Fixed(w, thing, x)).ToArray(); var total = new Dictionary<string, Int128>(by); foreach (string f in open) foreach (string who in w.Who) w.Score(thing, f, who, alone, total);
                string why = string.Join(" ", total.Select(x => (x.Key, V: (by.GetValueOrDefault(x.Key) - (open.Length == 0 ? 0 : x.Value / (open.Length + 1))) / w.Who.Length)).Where(x => x.V > 0).OrderByDescending(x => x.V).ThenBy(x => x.Key.Split(':')[0], StringComparer.Ordinal).ThenBy(x => x.Key.Split(':')[1], StringComparer.Ordinal).Take(3).Select(x => $"{x.Key}={x.V}")), said = string.Join(" ", told.Reasons.Select(x => $"{x.Kind}:{x.Id}={x.Points}")); if (why != said) Bad("reasons", $"{seed}: {thing}@{spot}\n  mine {why}\n  told {said}");
                if (mine != theirs) Bad("parts", $"{seed}: {thing}@{spot}\n  mine {mine}\n  told {theirs}");
            }
            if ((Int128)p.Score != whole / w.Who.Length) Bad("whole", $"{seed}: {p.Score} vs {whole}/{w.Who.Length}");
            foreach (var t in w.Things) if (p.Things.Count(x => x.ThingId == t.ThingId && x.Later == null) != (t.Count ?? 1) || p.Things.Count(x => x.ThingId == t.ThingId && x.Later == true) != (t.Later ?? 0)) Bad("number", $"{seed} {t.ThingId}");
            var free = w.S.Where(s => !w.Blocked(s, on)).ToArray();
            foreach (var t in p.Things.Where(t => t.OptionId == null))
            {
                without++; foreach (string s in free) { var more = new Dictionary<string, string>(on) { [s] = t.ThingId }; if (w.Broken(more) == null) Bad("could still be placed", $"{seed}: {t.ThingId} at {s}"); }
                // room if everything that would do is taken, or else limits
                bool any = w.S.Any(s => Fixed(w, t.ThingId, s)), left = free.Any(s => Fixed(w, t.ThingId, s)); if (t.Blocker != (any && !left ? "room" : "limits")) Bad("blocker", $"{seed}: {t.ThingId} {t.Blocker}");
            }
        }
        Require(wrong.Count == 0, $"{wrong.Count} wrong:\n{string.Join("\n", wrong.Take(5))}"); Require(planned > 1_500 && without > 700 && standsBroken > 150, $"Setup: {planned} planned, {without} without a place, {standsBroken} outside their limits.");
    }
    // Limits that don't depend on what else is built.
    static bool Fixed(World w, string thing, string spot)
    {
        if (w.Things.Single(t => t.ThingId == thing).RubricId is not { } id) return true; var full = w.Rubrics; try { w.Rubrics = [.. full.Select(r => r with { Relations = [.. r.Relations!.Where(x => x.SiteId != null || x.Peers == true)], Ways = [.. r.Ways!.Where(x => x.Kind == null)] })]; return w.LimitsAt(thing, spot, w.Standing).All(x => x); } finally { w.Rubrics = full; }
    }

    // The same question to choosePlace afterwards, for one planner, with the parts and `other`. Relations with empty spots are left out, as the guide says that they don't count yet.
    // Lands where a step of the search matters that hardly ever does. The first two get better when everything moves more than once after the rest has got a place.
    // On the next two, more of the later things find a place if somebody would rather leave room than have a slightly better place. On the last one, something else gets a place because the others
    // make way after everything has been filled up.
    private static void WhatLookingAgainBrings()
    {
        foreach (var (seed, now, later, least) in new[] { (839, 4, 0, 423_054), (153, 1, 4, 45_422), (2889, 0, 1, 89_254), (1439, 0, 1, -30_549), (457, 1, 0, -160_946) })
        {
            var w = new World(seed, 6 + seed % 13, 1 + seed % 6, seed % 4 != 0); w.Prepare(); using var g = w.Start(); var p = g.PlanPlaces(w.Query(true));
            int Without(bool then) => p.Things.Count(t => t.OptionId == null && (t.Later == true) == then);
            Require(Without(false) <= now && Without(true) <= later && p.Score >= least, $"Land {seed}: {Without(false)} and later {Without(true)} without a place, {p.Score} points. There's a plan with {now}, {later} and {least}.");
        }
    }

    private static void Choose(int many)
    {
        int same = 0; var wrong = new List<string>();
        void Bad(string what, string m) { wrong.Add($"{what}: {m}"); }
        for (int seed = 0; seed < many; seed++)
        {
            var w = new World(seed, 6 + seed % 9, 1 + seed % 5, seed % 4 == 1, huge: seed % 7 == 0 ? 100_000 : 1, chance: true); w.Prepare(); using var g = w.Start(); var p = g.PlanPlaces(w.Query(true)); var on = On(w, p);
            var both = w.S.ToDictionary(s => s, s => (w.Spots.Single(x => x.OptionId == s).Relations ?? []).ToList());
            foreach (var s in w.Spots) foreach (var r in s.Relations ?? []) if (both.TryGetValue(r.Other, out var there)) there.Add(new(r.Relation, s.OptionId, r.Value) { Incoming = r.Incoming == true ? null : true });
            string[] KindsOf(string s) => [.. (w.Spots.Single(x => x.OptionId == s).Kinds ?? []).Concat(on.TryGetValue(s, out var t) ? (w.Things.Single(x => x.ThingId == t).Kinds ?? []).Append(t) : []).Distinct()];
            bool some = w.Rubrics.Any(r => r.Relations!.Any(x => x.SiteId == null && x.Kind == null && x.Peers == null));
            var named = w.Rubrics.SelectMany(r => r.Relations!).Select(r => r.SiteId).Concat(w.Homes.Values).ToHashSet(); if (some && named.Any(x => x != null && w.S.Contains(x) && !on.ContainsKey(x))) continue;
            var built = w.Spots.Select(s => s with { Kinds = KindsOf(s.OptionId), Blocks = null, Relations = [.. both[s.OptionId].Where(r => !w.S.Contains(r.Other) || on.ContainsKey(r.Other) || (KindsOf(r.Other).Length > 0 || named.Contains(r.Other)) && !some)] }).ToArray();
            foreach (var t in p.Things.Where(t => t.OptionId != null))
            {
                if (w.Things.Single(x => x.ThingId == t.ThingId).RubricId is not { } rub) continue;
                if (some && w.S.Any(s => !on.ContainsKey(s) && (KindsOf(s).Length > 0))) continue;
                long sum = 0; ScoredPlace? one = null; foreach (string who in w.Who) { one = g.ChoosePlace(new(who, rub) { Options = built, Explain = true }).Places?.SingleOrDefault(x => x.Id == t.OptionId); if (one == null) { Bad("not allowed", $"{seed} {t.ThingId}@{t.OptionId} for {who}"); break; } sum += one.Score; }
                if (one == null) continue; same++;
                if (t.Score != sum / w.Who.Length) Bad("score", $"{seed} {t.ThingId}@{t.OptionId}: {t.Score} and {sum}/{w.Who.Length}");
                if (w.Who.Length == 1) { string a = string.Join(" ", t.Parts!.OrderBy(x => x.Kind + x.Id, StringComparer.Ordinal).Select(x => $"{x.Kind}:{x.Id}={x.Points}@{x.Other}")), b = string.Join(" ", one.Parts.OrderBy(x => x.Kind + x.Id, StringComparer.Ordinal).Select(x => $"{x.Kind}:{x.Id}={x.Points}@{x.Other}")); if (a != b) Bad("other", $"{seed} {t.ThingId}@{t.OptionId}\n  plan   {a}\n  choose {b}"); }
            }
        }
        Require(wrong.Count == 0, $"{wrong.Count} wrong:\n{string.Join("\n", wrong.Take(5))}"); Require(same > 350, $"Setup: {same} compared.");
    }
}
