using System.Globalization;

namespace SocietySim.Hosting;

/// <summary>So much of something at places that the group knows. It's an attribute of a site.</summary>
public sealed record LadderSupply(string Kind, int Amount)
{
    /// <summary>What it costs in points to trade for what's missing. Null if nobody trades it.</summary>
    public int? Trade { get; init; }
}
public sealed record LadderSkill(string Domain, int Level);

/// <summary>One way to a capability. Everything in it is needed.</summary>
public sealed record LadderWay(string WayId)
{
    public LadderSupply[]? Supplies { get; init; }
    public string[]? Capabilities { get; init; }
    /// <summary>Kinds of facility.</summary>
    public string[]? Facilities { get; init; }
    public LadderSkill[]? Skills { get; init; }
    /// <summary>Points that this way costs.</summary>
    public int? Effort { get; init; }
    /// <summary>Points for each tick on the way to a supply.</summary>
    public int? Distance { get; init; }
}

/// <summary>What a capability is good for, and the ways to it.</summary>
public sealed record Ladder(string CapabilityId, int Version)
{
    /// <summary>Points for having it.</summary>
    public int? Use { get; init; }
    /// <summary>How many percent of the use a full leaning (100) of the whole group adds.</summary>
    public Dictionary<string, int>? Leanings { get; init; }
    /// <summary>Points for each need, when it couldn't be more pressing.</summary>
    public Dictionary<string, int>? Serves { get; init; }
    public LadderWay[]? Ways { get; init; }
}

/// <param name="SiteId">Where the group starts from.</param>
/// <param name="Sure">How certain news must be before the group builds on it, in percent.</param>
public sealed record CapabilityPlanQuery(string AffiliationId, string SiteId, int Sure = 50)
{
    /// <summary>What the group works toward already. Stay is how many points better something else must be.</summary>
    public string? Current { get; init; }
    public int? Stay { get; init; }
}

/// <summary>Something that a way needs and the group doesn't have: a supply, capability, facility or skill.</summary>
public sealed record LadderGap(string Kind, string Id, long Have, long Need);

/// <summary>What to do about a gap: look, trade or without.</summary>
public sealed record LadderAdvice(string Kind)
{
    /// <summary>Who has the shortest way there.</summary>
    public string? ActorId { get; init; }
    public string? SiteId { get; init; }
}

/// <param name="State">now, next or blocked.</param>
/// <param name="WayId">The best way at this moment. Null if there's none at all.</param>
public sealed record LadderStep(string CapabilityId, string State, string? WayId, long Score, LadderGap[] Missing)
{
    public LadderAdvice? Advice { get; init; }
}

public sealed record CapabilityPlan(string AffiliationId, long Tick, string? Choice, string? WayId, long? Score, PlaceReason[] Reasons, string[] Reached, LadderStep[] Steps);

public sealed partial class EngineSession
{
    public bool DefineLadder(Ladder ladder)
    {
        ArgumentNullException.ThrowIfNull(ladder);
        CheckForkMutation();
        var book = Enabled(queues, "queues");
        return RecordApplied(Decisions.DefineLadder(ladder, book.HasCapability), CurrentMaxTick(), "behavior", "defineLadder", referenceId: ladder.CapabilityId);
    }

    // A capability never goes away, so a saved ladder can't name one that queues doesn't have. An empty row is refused later.
    private static void ValidateLadders(Image loaded)
    {
        var known = (loaded.Queues?.Capabilities ?? []).Select(c => c.CapabilityId).ToHashSet(StringComparer.Ordinal);
        foreach (var l in (loaded.Behavior?.Ladders ?? []).Where(l => l != null))
            foreach (string id in (l.Ways ?? []).SelectMany(w => w?.Capabilities ?? []).Prepend(l.CapabilityId))
                if (!known.Contains(id)) throw new InvalidDataException($"A saved ladder needs capability '{id}', which isn't defined.");
    }

    /// <summary>What a group works toward next. Nothing changes, and the same world always gives the same answer.</summary>
    public CapabilityPlan PlanCapabilities(CapabilityPlanQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var book = Enabled(queues, "queues");
        ModuleCatalog.CheckId(query.AffiliationId, "affiliationId");
        string group = query.AffiliationId;
        return Decisions.PlanCapabilities(query, identities!, social, new(book.EvaluateCapabilities(new(AffiliationId: group), identities!).UnlockedCapabilities,
            book.PrerequisitesOf, kind => book.HasFacility(group, kind), (actor, domain) => skills?.LevelAt(actor, domain, Math.Max(SkillsTick, Decisions.Now)) ?? 0));
    }
}

/// <param name="Before">What queues asks for on top of any way. Null for a capability that's switched off.</param>
internal sealed record LadderFacts(string[] Reached, Func<string, string[]?> Before, Func<string, bool> Facility, Func<string, string, int> Skill);

internal sealed partial class Behavior
{
    private const int MaxWays = 16, MaxGaps = 16;
    // Each capability has one ladder at most, so the limit for capabilities covers this.
    private readonly SortedDictionary<string, Ladder> ladders = new(StringComparer.Ordinal);

    private static Ladder Checked(Ladder l)
    {
        ModuleCatalog.CheckId(l.CapabilityId, "capabilityId");
        var ways = l.Ways is { Length: > 0 } ? l.Ways : null;
        foreach (var w in ways ?? [])
        {
            ArgumentNullException.ThrowIfNull(w);
            ModuleCatalog.CheckId(w.WayId, "wayId");
            foreach (var s in w.Supplies ?? [])
            {
                ArgumentNullException.ThrowIfNull(s);
                ModuleCatalog.CheckId(s.Kind, "supply");
                Require(s.Amount is >= 1 and <= MaxPoints && !(s.Trade is < 0 or > MaxPoints), $"A supply needs an amount from 1 to {MaxPoints}, and a trade can cost that many points.");
            }
            foreach (var s in w.Skills ?? [])
            {
                ArgumentNullException.ThrowIfNull(s);
                ModuleCatalog.CheckId(s.Domain, "skill");
                Require(s.Level is >= 1 and <= 1_000, "A skill level goes from 1 to 1000.");
            }
            Require(!(w.Effort is < 0 or > MaxPoints) && !(w.Distance is < 0 or > MaxPoints), $"Effort and distance go from 0 to {MaxPoints}.");
            Require(!(w.Supplies?.Length > MaxGaps) && !(w.Skills?.Length > MaxGaps) && w.Supplies?.DistinctBy(s => s.Kind).Count() == w.Supplies?.Length &&
                w.Skills?.DistinctBy(s => s.Domain).Count() == w.Skills?.Length, $"A way names up to {MaxGaps} different supplies and skills.");
            Require(w.Capabilities?.Contains(l.CapabilityId, StringComparer.Ordinal) != true, "A capability can't need itself.");
        }
        Require(l.Version > 0 && !(l.Use is < 0 or > MaxPoints) && !(ways?.Length > MaxWays) && ways?.DistinctBy(w => w.WayId).Count() == ways?.Length,
            $"A ladder has a version from 1, a use from 0 to {MaxPoints} and up to {MaxWays} different ways.");
        var serves = Levels(l.Serves, 32, MaxPoints, "points for needs");
        Require(serves?.Values.All(v => v >= 0) != false, "The points for needs can't be negative.");
        return l with
        {
            Leanings = Levels(l.Leanings, MaxLeanings, 1_000, "effects of leanings"),
            Serves = serves,
            Ways = ways?.OrderBy(w => w.WayId, StringComparer.Ordinal).Select(w => w with
            {
                Supplies = w.Supplies is { Length: > 0 } ? [.. w.Supplies.OrderBy(s => s.Kind, StringComparer.Ordinal)] : null,
                Skills = w.Skills is { Length: > 0 } ? [.. w.Skills.OrderBy(s => s.Domain, StringComparer.Ordinal)] : null,
                Capabilities = Names(w.Capabilities, MaxGaps, "capabilities"),
                Facilities = Names(w.Facilities, MaxGaps, "facilities")
            }).ToArray()
        };
    }

    internal bool DefineLadder(Ladder input, Func<string, bool> known)
    {
        var next = Checked(input);
        var old = ladders.GetValueOrDefault(next.CapabilityId);
        if (old != null && old.Version == next.Version)
        {
            Require(Same(old, next), "Conflicting ladder version.");
            return false;
        }
        Require(next.Version == (old?.Version ?? 0) + 1, "Expected the next ladder version.");
        foreach (string id in (next.Ways ?? []).SelectMany(w => w.Capabilities ?? []).Append(next.CapabilityId))
            Require(known(id), $"Define capability '{id}' first.");
        foreach (string id in next.Serves?.Keys ?? Enumerable.Empty<string>())
            Require(needs.ContainsKey(id), $"Unknown need '{id}'.");
        ladders[next.CapabilityId] = next;
        return true;
    }

    /// <summary>What a member knows about a place, and whether they are still there.</summary>
    private sealed record Glance(Sighting Look, bool There, string Who) : IComparable<Glance>
    {
        // The newer one counts more. Within one tick, that's whoever is still there, and then the lower ID.
        public int CompareTo(Glance? other) => other == null ? 1
            : (Look.Tick, There).CompareTo((other.Look.Tick, other.There)) is not 0 and var by ? by : string.CompareOrdinal(other.Who, Who);
    }

    /// <summary>What a group knows about one kind of supply: how much it can count on, and what it has only heard of.</summary>
    private sealed record Stock(string Site, long Amount, long Ticks, bool Sure);

    /// <summary>Members whom borders treat the same, and the ways they may use, by where each one leads. The first member stands for all.</summary>
    private sealed record Party(string[] Members, ILookup<string, (string From, long Ticks)> Into);

    /// <summary>The members, what they know together, and the ways from where the group starts.</summary>
    private sealed class GroupView
    {
        internal required Party[] Parties { get; init; }
        internal required Dictionary<string, Sighting> Seen { get; init; }
        internal required Dictionary<string, long> Ticks { get; init; }
        internal required Dictionary<string, List<Stock>> Stocks { get; init; }
        internal required Dictionary<string, int> Leanings { get; init; }
        /// <summary>The best level of any member for each skill.</summary>
        internal required Dictionary<string, int> Skills { get; init; }
        /// <summary>How pressing each need is.</summary>
        internal required Dictionary<string, int> Needs { get; init; }
        internal Dictionary<string, string?> Scouts { get; } = new(StringComparer.Ordinal);
        /// <summary>For each supply, the nearest uncertain news that somebody can check.</summary>
        internal Dictionary<string, (long Ticks, LadderAdvice Look)?> Rumors { get; } = new(StringComparer.Ordinal);
        internal Lazy<LadderAdvice?>? Unseen { get; set; }
    }

    private GroupView ViewOf(CapabilityPlanQuery q, ActorIdentities ids, Social? society, Ladder[] open, LadderFacts facts)
    {
        var ways = open.SelectMany(l => l.Ways ?? []).ToArray();
        var kinds = ways.SelectMany(w => w.Supplies ?? []).Select(s => s.Kind).ToHashSet(StringComparer.Ordinal);
        string[] members = [.. ids.ActorIds.Where(a => ids.AffiliationsUnsafe(a)!.Contains(q.AffiliationId, StringComparer.Ordinal) && !Gone(a) && NetworkTransit?.Invoke(a) != true)
            .Order(StringComparer.Ordinal)];
        // What borders allow depends only on what somebody belongs to, and of that only on what a region names.
        var named = RegionNames?.Invoke();
        var kin = members.ToLookup(m => named == null ? "" : string.Concat(ids.AffiliationsUnsafe(m)!.Where(named.Contains).Select(a => $"{a.Length}:{a}")), StringComparer.Ordinal);
        bool borders = RegionSites?.Invoke() is { Count: > 0 };
        var looks = new Dictionary<string, Dictionary<string, Glance>>(StringComparer.Ordinal);
        var gone = new HashSet<string>(StringComparer.Ordinal);
        var heard = new Dictionary<(string Site, string Kind), (long Observed, int Certain, int Amount)>();
        var doubts = new Dictionary<(string Site, string Kind), List<(long Observed, int Amount)>>();
        foreach (string who in members)
        {
            // Everybody sees the place that they are in, but a question isn't a visit, so nobody keeps it.
            foreach (var s in minds.TryGetValue(who, out var mind) ? Seen(mind) : [])
            {
                if (!looks.TryGetValue(s.SiteId, out var same)) looks[s.SiteId] = same = new(StringComparer.Ordinal);
                var glance = new Glance(s, s.SiteId == mind!.Place && !OnTheWay(mind), who);
                // Of all looks that hid the same, only the newest one matters. Of a look that doesn't say what was hidden, nobody knows which others are
                // like it, unless there are no borders.
                string hid = s.Hidden == null ? borders ? $"by {who}" : "" : string.Concat(s.Hidden.Select(to => $"{to.Length}:{to}"));
                if (!same.TryGetValue(hid, out var other) || glance.CompareTo(other) > 0) same[hid] = glance;
                gone.UnionWith(s.Removed ?? []);
            }
            if (society == null) continue;
            foreach (var (site, kind, amount, certain, observed) in society.Amounts(who, tick, kinds))
                if (certain < q.Sure)
                {
                    if (!doubts.TryGetValue((site, kind), out var all)) doubts[(site, kind)] = all = [];
                    all.Add((observed, amount));
                }
                else if (!heard.TryGetValue((site, kind), out var other) || (observed, certain, -amount).CompareTo((other.Observed, other.Certain, -other.Amount)) > 0)
                    heard[(site, kind)] = (observed, certain, amount);
        }
        var seen = looks.ToDictionary(l => l.Key, l => Together(l.Value.Values, gone), StringComparer.Ordinal);
        var parties = Parties(q.SiteId, kin, seen);
        // One of them has to go all the way and do something there.
        var ticks = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (string who in parties.Select(p => p.Members[0]))
            foreach (var r in WeightedRoutes(q.SiteId, seen, null, who))
                if (RegionOperationBlocked?.Invoke(who, r.Place) != true && !(ticks.TryGetValue(r.Place, out long other) && other <= r.Distance)) ticks[r.Place] = r.Distance;
        var stocks = new Dictionary<string, List<Stock>>(StringComparer.Ordinal);
        foreach (string kind in kinds)
        {
            var known = new List<Stock>();
            foreach (var (site, way) in ticks)
            {
                (long since, int have) = seen.TryGetValue(site, out var visit) ? (visit.Tick, visit.Attributes?.GetValueOrDefault(kind) ?? 0) : (-1, 0);
                // News counts only if it's newer than the last visit.
                if (heard.TryGetValue((site, kind), out var news) && news.Observed > since) (since, have) = (news.Observed, news.Amount);
                known.Add(new(site, have, way, true));
                // Uncertain news takes nothing away from that, or from other uncertain news. If it's newer and speaks of more, it's worth a look.
                if (doubts.TryGetValue((site, kind), out var rumors) && rumors.Where(r => r.Observed > since && r.Amount > have).Max(r => (int?)r.Amount) is int more) known.Add(new(site, more, way, false));
            }
            stocks[kind] = [.. known.Where(s => s.Amount > 0).OrderBy(s => s.Ticks).ThenBy(s => s.Site, StringComparer.Ordinal)];
        }
        var leanings = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string id in open.SelectMany(l => l.Leanings?.Keys ?? Enumerable.Empty<string>()).Distinct(StringComparer.Ordinal))
            leanings[id] = members.Length == 0 ? 0 : members.Sum(m => characters.GetValueOrDefault(m)?.Given.Leanings?.GetValueOrDefault(id) ?? 0) / members.Length;
        var group = new GroupView
        {
            Parties = parties, Seen = seen, Ticks = ticks, Stocks = stocks, Leanings = leanings,
            Skills = ways.SelectMany(w => w.Skills ?? []).Select(s => s.Domain).Distinct(StringComparer.Ordinal)
                .ToDictionary(d => d, d => members.Select(m => facts.Skill(m, d)).DefaultIfEmpty(0).Max(), StringComparer.Ordinal),
            Needs = open.SelectMany(l => l.Serves?.Keys ?? Enumerable.Empty<string>()).Distinct(StringComparer.Ordinal).ToDictionary(n => n, n => Pressure(n, members), StringComparer.Ordinal)
        };
        group.Unseen = new(() => ticks.Where(t => !seen.ContainsKey(t.Key)).OrderBy(t => t.Value).ThenBy(t => t.Key, StringComparer.Ordinal).Select(t => LookAt(t.Key, group)).FirstOrDefault(a => a != null));
        return group;
    }

    // The newest look at a place counts. But a look says nothing about a way that a border hid, so about that one, older ones know more.
    private Sighting Together(IEnumerable<Glance> looks, HashSet<string> gone)
    {
        var sorted = looks.OrderDescending().ToArray();
        var newest = sorted[0].Look;
        // From looks that don't say what was hidden, only today's borders are known.
        bool Tells(Glance g, string to) => g.Look.Exits.Contains(to, StringComparer.Ordinal) || !(g.Look.Hidden?.Contains(to, StringComparer.Ordinal) ?? HiddenFrom(g.Who, newest.SiteId, to));
        var ways = sorted.SelectMany(g => g.Look.Exits).Distinct(StringComparer.Ordinal).Where(to => !gone.Contains(to))
            .Select(to => (To: to, sorted.First(g => Tells(g, to)).Look))
            .Where(w => w.Look.Exits.Contains(w.To, StringComparer.Ordinal)).ToArray();
        return newest with { Exits = [.. ways.Select(w => w.To)], Costs = [.. ways.Select(w => new RouteCost(w.To, Travel(w.Look, w.To)))] };
    }

    private Party[] Parties(string start, ILookup<string, string> kin, Dictionary<string, Sighting> seen)
    {
        var ways = seen.Values.SelectMany(s => s.Exits.Select(e => (From: s.SiteId, To: e, Ticks: (long)Travel(s, e)))).ToArray();
        string[] places = [.. ways.Select(w => w.To).Union(seen.Keys, StringComparer.Ordinal).Append(start)];
        bool Free(string who, string from, string to) => RegionTransitBlocked?.Invoke(who, from, to) != true;
        return [.. kin.GroupBy(k => string.Concat(ways.Select(w => Free(k.First(), w.From, w.To)).Concat(places.Select(p => RegionOperationBlocked?.Invoke(k.First(), p) != true)).Select(may => may ? '1' : '0')), StringComparer.Ordinal)
            .Select(same => same.SelectMany(k => k).ToArray())
            .Select(m => new Party(m, ways.Where(w => Free(m[0], w.From, w.To)).ToLookup(w => w.To, w => (w.From, w.Ticks), StringComparer.Ordinal)))];
    }

    // How pressing a need is for those who have it, from 0 to 100.
    private int Pressure(string need, string[] members)
    {
        long sum = 0;
        int count = 0;
        foreach (string who in members)
            if (actors.TryGetValue(who, out var actor) && actor.Levels.FirstOrDefault(l => l.NeedId == need) is { } level)
            {
                int most = needs[need].Capacity;
                sum += 100L * (most - Level(who, level, tick)) / most;
                count++;
            }
        return count == 0 ? 0 : (int)(sum / count);
    }

    /// <summary>One way as it looks for this group: what it lacks, and what the known part costs.</summary>
    private sealed record WayView(LadderWay Way, LadderGap[] Missing, long Cost)
    {
        internal bool Only(Func<string, bool> now) => Missing.All(g => g.Kind == "capability" && now(g.Id));
    }

    private static WayView Look(LadderWay way, string[] before, GroupView group, HashSet<string> reached, LadderFacts facts)
    {
        var missing = new List<LadderGap>();
        long cost = way.Effort ?? 0;
        foreach (var supply in way.Supplies ?? [])
        {
            long have = 0;
            foreach (var stock in group.Stocks[supply.Kind].Where(s => s.Sure))
            {
                if (have >= supply.Amount) break;
                have += stock.Amount;
                cost += stock.Ticks * (way.Distance ?? 0);
            }
            if (have < supply.Amount) missing.Add(new("supply", supply.Kind, have, supply.Amount));
        }
        foreach (string id in (way.Capabilities ?? []).Union(before, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            if (!reached.Contains(id)) missing.Add(new("capability", id, 0, 1));
        foreach (string kind in way.Facilities ?? [])
            if (!facts.Facility(kind)) missing.Add(new("facility", kind, 0, 1));
        foreach (var skill in way.Skills ?? [])
        {
            if (group.Skills[skill.Domain] < skill.Level) missing.Add(new("skill", skill.Domain, group.Skills[skill.Domain], skill.Level));
        }
        return new(way, [.. missing], cost);
    }

    internal CapabilityPlan PlanCapabilities(CapabilityPlanQuery q, ActorIdentities ids, Social? society, LadderFacts facts)
    {
        ModuleCatalog.CheckId(q.SiteId, "siteId");
        if (q.Current != null) ModuleCatalog.CheckId(q.Current, "current");
        Require(q.Sure is >= 1 and <= 100 && !(q.Stay is < 0 or > MaxPoints), $"Sure goes from 1 to 100, and stay from 0 to {MaxPoints}.");
        Require(sites.ContainsKey(q.SiteId) && !retiredSites.Contains(q.SiteId), "Unknown or retired site.");
        var reached = facts.Reached.ToHashSet(StringComparer.Ordinal);
        var open = ladders.Values.Where(l => !reached.Contains(l.CapabilityId)).Select(l => (Ladder: l, Before: facts.Before(l.CapabilityId))).Where(l => l.Before != null).ToArray();
        var group = ViewOf(q, ids, society, [.. open.Select(l => l.Ladder)], facts);

        var ways = open.ToDictionary(l => l.Ladder.CapabilityId, l => (l.Ladder.Ways ?? []).Select(w => Look(w, l.Before!, group, reached, facts)).ToArray(), StringComparer.Ordinal);
        var worth = open.ToDictionary(l => l.Ladder.CapabilityId, l => Worth(l.Ladder, group), StringComparer.Ordinal);
        var now = ways.Where(w => w.Value.Any(v => v.Missing.Length == 0)).Select(w => w.Key).ToHashSet(StringComparer.Ordinal);
        // One step further counts half. Every capability that's still missing for it gets the credit.
        // Only what's possible now gets any, so nothing adds up along a chain.
        foreach (var (id, views) in ways.OrderBy(w => w.Key, StringComparer.Ordinal).ToArray())
        {
            if (now.Contains(id)) continue;
            var best = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var view in views.Where(v => v.Only(now.Contains)))
                foreach (var gap in view.Missing)
                    best[gap.Id] = Math.Max(best.GetValueOrDefault(gap.Id), (worth[id].Sum(p => p.Points) - view.Cost) / 2);
            foreach (var (first, points) in best)
                if (points > (worth[first].FirstOrDefault(p => p.Kind == "opens")?.Points ?? 0))
                    worth[first] = [.. worth[first].Where(p => p.Kind != "opens"), new("opens", id, points)];
        }

        var steps = new List<LadderStep>();
        foreach (var (ladder, _) in open)
        {
            string id = ladder.CapabilityId;
            long value = worth[id].Sum(p => p.Points);
            var view = ways[id].OrderBy(v => v.Missing.Length == 0 ? 0 : v.Only(now.Contains) ? 1 : 2).ThenBy(v => v.Cost).ThenBy(v => v.Way.WayId, StringComparer.Ordinal).FirstOrDefault();
            string state = view == null ? "blocked" : view.Missing.Length == 0 ? "now" : view.Only(now.Contains) ? "next" : "blocked";
            LadderAdvice? advice = null;
            // Of blocked ways, the one that they can do most about: rather one that lacks only supplies, and then the cheapest with what a trade costs.
            if (view != null && state == "blocked")
                (view, advice) = ways[id].Select(v => (View: v, Help: Advise(v, value - v.Cost, group))).OrderBy(v => v.Help.Rank == Without).ThenBy(v => v.View.Missing.Any(g => g.Kind != "supply"))
                    .ThenBy(v => v.Help.Rank).ThenBy(v => v.View.Cost + v.Help.Price).ThenBy(v => v.View.Way.WayId, StringComparer.Ordinal).Select(v => (v.View, v.Help.Advice)).First();
            steps.Add(new(id, state, view?.Way.WayId, value - (view?.Cost ?? 0), view?.Missing ?? []) { Advice = advice });
        }
        long Bonus(string id) => id == q.Current ? q.Stay ?? 0 : 0;
        var pick = steps.Where(s => s.State == "now" && s.Score > 0).OrderByDescending(s => s.Score + Bonus(s.CapabilityId)).ThenBy(s => s.CapabilityId, StringComparer.Ordinal).FirstOrDefault();
        return new(q.AffiliationId, tick, pick?.CapabilityId, pick?.WayId, pick?.Score,
            pick == null ? [] : [.. worth[pick.CapabilityId].Where(p => p.Points > 0).OrderByDescending(p => p.Points).ThenBy(p => p.Kind, StringComparer.Ordinal).ThenBy(p => p.Id, StringComparer.Ordinal).Take(3)],
            [.. facts.Reached.Order(StringComparer.Ordinal)], [.. steps]);
    }

    private List<PlaceReason> Worth(Ladder l, GroupView group)
    {
        var parts = new List<PlaceReason>();
        long percent = 100_00;
        foreach (var (leaning, effect) in l.Leanings ?? []) percent += (long)effect * group.Leanings[leaning];
        if (l.Use is int use && use * percent / 100_00 is var points && points != 0) parts.Add(new("use", l.CapabilityId, points));
        foreach (var (need, most) in l.Serves ?? [])
            if ((long)most * group.Needs[need] / 100 is var help && help != 0) parts.Add(new("need", need, help));
        return parts;
    }

    private const int Without = 3;

    // News is cheap to check. Otherwise they trade if it's worth it, look around, or do without. The lower the rank, the better.
    private (int Rank, long Price, LadderAdvice Advice) Advise(WayView view, long score, GroupView group)
    {
        var supplies = view.Missing.Where(g => g.Kind == "supply").ToArray();
        if (score > 0 && supplies.Length > 0)
        {
            if (supplies.Select(g => Rumor(g.Id, group)).OfType<(long Ticks, LadderAdvice Look)>().OrderBy(r => r.Ticks).ThenBy(r => r.Look.SiteId, StringComparer.Ordinal).Select(r => r.Look).FirstOrDefault() is { } check) return (0, 0, check);
            var prices = view.Way.Supplies!.Where(s => supplies.Any(g => g.Id == s.Kind)).Select(s => (long?)s.Trade).ToArray();
            if (supplies.Length == view.Missing.Length && prices.All(p => p != null) && prices.Sum() is long price && price < score) return (1, price, new("trade"));
            if (group.Unseen!.Value is { } explore) return (2, 0, explore);
        }
        return (Without, 0, new("without"));
    }

    private (long Ticks, LadderAdvice Look)? Rumor(string kind, GroupView group)
    {
        if (!group.Rumors.TryGetValue(kind, out var best))
        {
            foreach (var stock in group.Stocks[kind].Where(s => !s.Sure))
                if (LookAt(stock.Site, group) is { } look)
                {
                    best = (stock.Ticks, look);
                    break;
                }
            group.Rumors[kind] = best;
        }
        return best;
    }

    private LadderAdvice? LookAt(string site, GroupView group)
    {
        if (!group.Scouts.TryGetValue(site, out string? who)) group.Scouts[site] = who = Scout(site, group);
        return who == null ? null : new("look") { ActorId = who, SiteId = site };
    }

    // Counts backward from the place, so one search is enough for everybody whom borders treat the same.
    private string? Scout(string site, GroupView group)
    {
        var near = new List<(long Ticks, string Who)>();
        foreach (var party in group.Parties.Where(p => RegionOperationBlocked?.Invoke(p.Members[0], site) != true))
        {
            var far = new Dictionary<string, long>(StringComparer.Ordinal);
            var order = new PriorityQueue<string, long>();
            order.Enqueue(site, 0);
            while (order.TryDequeue(out string? here, out long ticks))
                if (far.TryAdd(here, ticks))
                    foreach (var way in party.Into[here]) order.Enqueue(way.From, ticks + way.Ticks);
            foreach (string who in party.Members)
                if (minds.TryGetValue(who, out var mind) && far.TryGetValue(mind.Place, out long ticks)) near.Add((ticks, who));
        }
        return near.OrderBy(n => n.Ticks).ThenBy(n => n.Who, StringComparer.Ordinal).Select(n => n.Who).FirstOrDefault();
    }

    private Ladder[]? CaptureLadders() => ladders.Count == 0 ? null : [.. ladders.Values];

    private void RestoreLadders(Ladder[]? saved)
    {
        if (saved == null) return;
        Require(saved.Length > 0, "Invalid saved ladders.");
        foreach (var l in saved)
        {
            ArgumentNullException.ThrowIfNull(l);
            Require(Same(Checked(l), l) && (l.Serves?.Keys ?? Enumerable.Empty<string>()).All(needs.ContainsKey) && ladders.TryAdd(l.CapabilityId, l), "Invalid saved ladder.");
        }
    }
}

internal sealed partial class Social
{
    /// <summary>What somebody believes about amounts at places, and since when that was true.</summary>
    internal IEnumerable<(string Site, string Kind, int Amount, int Certain, long Observed)> Amounts(string who, long at, HashSet<string> kinds)
    {
        foreach (var b in Beliefs(who, at))
            if (kinds.Contains(b.Predicate) && int.TryParse(b.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int amount))
                yield return (b.Subject, b.Predicate, amount, b.Confidence, Active(who, at, b.Subject).Where(r => r.Predicate == b.Predicate && r.Value == b.Value).Max(r => r.Observed));
    }
}
