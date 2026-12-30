namespace SocietySim.Hosting;

/// <summary>What one place is to another, such as how well one is seen from the other. The host decides what the name means.</summary>
/// <param name="Value">From 1 to 1,000. Two places without a relation count as 0.</param>
public sealed record SiteRelation(string Relation, string Other, int Value)
{
    /// <summary>It goes from the other place to this one. Null for one that goes out from here.</summary>
    public bool? Incoming { get; init; }
    /// <summary>Only in what somebody remembers: when they saw it like that, if a border has kept them from seeing it since.</summary>
    public long? Tick { get; init; }
}

/// <summary>What a relation of a place counts, and what it may be at most or has to be at least. Of several other places, the one with the highest value counts.</summary>
public sealed record RubricRelation(string Relation)
{
    /// <summary>From the other place to this one, instead of from here.</summary>
    public bool? Incoming { get; init; }
    /// <summary>Only with this place.</summary>
    public string? SiteId { get; init; }
    /// <summary>Only with places of this kind, as far as the actor knows what kind they are.</summary>
    public string? Kind { get; init; }
    /// <summary>Only with the homes of people whom the actor likes.</summary>
    public bool? Peers { get; init; }
    public int? Min { get; init; }
    public int? Max { get; init; }
    /// <summary>What one unit is worth.</summary>
    public int? Points { get; init; }
    /// <summary>How many percent of the points a full leaning (100) adds.</summary>
    public Dictionary<string, int>? Leanings { get; init; }
}

/// <param name="SiteIds">Up to 64. The answer has every known relation with one of them.</param>
public sealed record RelationQuery(string ActorId, string[] SiteIds);
/// <param name="Tick">When the actor saw it like that.</param>
public sealed record KnownRelation(string From, string To, string Relation, int Value, long Tick);
public sealed record RelationView(string ActorId, long Tick, KnownRelation[] Relations);

public sealed partial class EngineSession
{
    /// <summary>What an actor knows about how places relate. Nothing changes.</summary>
    public RelationView KnownRelations(RelationQuery query) => Decisions.KnownRelations(query);
}

internal sealed partial class Behavior
{
    internal const int MaxSiteRelations = 128, MaxRelation = 1_000;
    private static readonly Limit SiteRelationLimit = new("siteRelations", MaxSiteRelations, "site");

    private static int InOrder(SiteRelation a, SiteRelation b)
    {
        int order = string.CompareOrdinal(a.Relation, b.Relation);
        if (order == 0) order = string.CompareOrdinal(a.Other, b.Other);
        return order != 0 ? order : (a.Incoming == true).CompareTo(b.Incoming == true);
    }

    private static SiteRelation[] Sorted(IEnumerable<SiteRelation> relations) => [.. relations.Order(Comparer<SiteRelation>.Create(InOrder))];

    // Both places have it, so whoever has been at one of them knows it. A sighting shares the list with its place, so a change makes a new one.
    private static void Relate(Dictionary<string, Site> map, string from, string to, string relation, int value)
    {
        SiteRelation leaving = new(relation, to, value), coming = new(relation, from, value) { Incoming = true };
        bool Has(string id, SiteRelation one) => (map[id].Relations ?? []).Any(r => InOrder(r, one) == 0);
        if (value > 0 && !Has(from, leaving))
        {
            SiteRelationLimit.Require(map[from].Relations?.Length ?? 0, from);
            SiteRelationLimit.Require(map[to].Relations?.Length ?? 0, to);
        }
        void Put(string id, SiteRelation next)
        {
            var rest = (map[id].Relations ?? []).Where(r => InOrder(r, next) != 0);
            var all = Sorted(value > 0 ? rest.Append(next) : rest);
            map[id] = map[id] with { Relations = all.Length == 0 ? null : all };
        }
        Put(from, leaving);
        Put(to, coming);
    }

    // Nothing relates to a place that is gone. Whoever hasn't been back still remembers it.
    private static void ForgetRelations(Dictionary<string, Site> map, string id)
    {
        foreach (var r in map[id].Relations ?? [])
            Relate(map, r.Incoming == true ? r.Other : id, r.Incoming == true ? id : r.Other, r.Relation, 0);
    }

    private static void CheckRelation(SiteRelation r, string id)
    {
        ArgumentNullException.ThrowIfNull(r);
        ModuleCatalog.CheckId(r.Relation, "relation");
        ModuleCatalog.CheckId(r.Other, "other");
        Require(r.Other != id && r.Value is >= 1 and <= MaxRelation && r.Incoming != false && r.Tick == null, $"A relation goes to another place and has a value from 1 to {MaxRelation}, and no tick.");
    }

    // The host names each relation once, at the place it goes out from. A save has both ends, and they have to fit together.
    private static void AddRelations(Dictionary<string, Site> map, bool saved, HashSet<string>? retired = null)
    {
        if (map.Values.All(s => s.Relations == null)) return;
        var all = map.Keys.ToDictionary(id => id, _ => new List<SiteRelation>(), StringComparer.Ordinal);
        foreach (var site in map.Values)
            foreach (var given in site.Relations ?? [])
            {
                var r = !saved && given is { Incoming: false } ? given with { Incoming = null } : given;
                CheckRelation(r, site.SiteId);
                Require(map.ContainsKey(r.Other) && retired?.Contains(r.Other) != true && retired?.Contains(site.SiteId) != true, "A relation names an unknown or retired site.");
                Require(saved || r.Incoming == null, "Name each relation once, at the site it goes out from.");
                if (r.Incoming == true) continue;
                all[site.SiteId].Add(r);
                all[r.Other].Add(new(r.Relation, site.SiteId, r.Value) { Incoming = true });
            }
        foreach (var (id, relations) in all)
        {
            var sorted = Sorted(relations);
            Require(sorted.Length <= MaxSiteRelations && sorted.Zip(sorted.Skip(1)).All(p => InOrder(p.First, p.Second) != 0),
                $"A site has up to {MaxSiteRelations} relations, and each only once.");
            var kept = sorted.Length == 0 ? null : sorted;
            Require(!saved || Same(kept, map[id].Relations), "Invalid saved site relations.");
            map[id] = map[id] with { Relations = kept };
        }
    }

    private void CheckSeenRelations(Sighting seen)
    {
        if (seen.Relations is not { } relations) return;
        Require(relations.Length is > 0 and <= MaxSiteRelations, "Invalid saved sighting relations.");
        foreach (var r in relations)
        {
            ArgumentNullException.ThrowIfNull(r);
            CheckRelation(r with { Tick = null }, seen.SiteId);
            Require(sites.ContainsKey(r.Other) && !(r.Tick < 0) && !(r.Tick > seen.Tick), "Invalid saved sighting relations.");
        }
        Require(relations.Zip(relations.Skip(1)).All(p => InOrder(p.First, p.Second) < 0), "Invalid saved sighting relations.");
    }

    // Nobody learns from it that there's something behind a border. But what they already knew, they keep as they last saw it.
    private SiteRelation[]? RelationsAt(Mind m, Site site)
    {
        if (RegionSites?.Invoke() is not { Count: > 0 } bound) return site.Relations;
        bool Hidden(string other) => bound.Contains(other) && HiddenFrom(m.Profile.ActorId, site.SiteId, other);
        var all = site.Relations ?? [];
        var open = all.Where(r => !Hidden(r.Other)).ToArray();
        SiteRelation[] kept = m.Sightings.All(s => s.Relations == null) ? [] : [.. Related([.. m.Sightings.Where(s => (s.SiteId == site.SiteId || bound.Contains(s.SiteId)) && tick - s.Tick < World.Retention)])
            .Select(r => r.Site == site.SiteId ? r.Relation with { Tick = r.Tick } : r.Relation.Other == site.SiteId ? Mirrored(r.Relation, r.Site) with { Tick = r.Tick } : null).OfType<SiteRelation>()
            .Where(r => Hidden(r.Other)).DistinctBy(r => (r.Relation, r.Other, r.Incoming)).OrderByDescending(r => r.Tick).ThenBy(r => r, Comparer<SiteRelation>.Create(InOrder)).Take(MaxSiteRelations - open.Length)];
        return kept.Length > 0 ? Sorted(open.Concat(kept)) : open.Length == all.Length ? site.Relations : open.Length == 0 ? null : open;
    }

    private static SiteRelation Mirrored(SiteRelation r, string from) => new(r.Relation, from, r.Value) { Incoming = r.Incoming == true ? null : true };

    // Whoever has been at one of the two places knows how they relate, as it was then. If they've been at both, the later visit counts. The visits are in the order in which they were made, so that also goes for two in the same tick.
    private IEnumerable<(string Site, SiteRelation Relation, long Tick)> Related(Sighting[] visits)
    {
        var places = visits.Select((s, i) => (s.SiteId, i)).ToDictionary(s => s.SiteId, s => s.i, StringComparer.Ordinal);
        for (int i = 0; i < visits.Length; i++)
            foreach (var r in visits[i].Relations ?? [])
            {
                long when = r.Tick ?? visits[i].Tick;
                if (r.Tick != null && tick - when >= World.Retention) continue;
                bool both = places.TryGetValue(r.Other, out int other);
                if (both && (visits[other].Tick > when || visits[other].Tick == when && other > i)) continue;
                yield return (visits[i].SiteId, r, when);
                if (both) yield return (r.Other, Mirrored(r, visits[i].SiteId), when);
            }
    }

    internal RelationView KnownRelations(RelationQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        Require(query.SiteIds is { Length: > 0 and <= 64 }, "Name 1 to 64 sites.");
        var asked = query.SiteIds.ToHashSet(StringComparer.Ordinal);
        foreach (string id in asked) ModuleCatalog.CheckId(id, "siteIds");
        return new(query.ActorId, tick, [.. Related([.. Seen(minds[query.ActorId])]).Where(r => asked.Contains(r.Site) || asked.Contains(r.Relation.Other))
            .Select(r => r.Relation.Incoming == true ? new KnownRelation(r.Relation.Other, r.Site, r.Relation.Relation, r.Relation.Value, r.Tick)
                : new KnownRelation(r.Site, r.Relation.Other, r.Relation.Relation, r.Relation.Value, r.Tick)).Distinct()
            .OrderBy(r => r.From, StringComparer.Ordinal).ThenBy(r => r.To, StringComparer.Ordinal).ThenBy(r => r.Relation, StringComparer.Ordinal)]);
    }

    private static SiteRelation[]? Checked(SiteRelation[]? relations, string id)
    {
        if (relations is not { Length: > 0 }) return null;
        Require(relations.Length <= MaxSiteRelations, $"Up to {MaxSiteRelations} relations are allowed.");
        var kept = Sorted(relations.Select(r => { CheckRelation(r is { Incoming: false } ? r with { Incoming = null } : r, id); return r is { Incoming: false } ? r with { Incoming = null } : r; }));
        Require(kept.Zip(kept.Skip(1)).All(p => InOrder(p.First, p.Second) != 0), "Name each relation once.");
        return kept;
    }

    private static RubricRelation[]? Checked(RubricRelation[]? relations)
    {
        if (relations is not { Length: > 0 }) return null;
        var result = new List<RubricRelation>();
        foreach (var r in relations)
        {
            ArgumentNullException.ThrowIfNull(r);
            ModuleCatalog.CheckId(r.Relation, "relation");
            if (r.SiteId != null) ModuleCatalog.CheckId(r.SiteId, "siteId");
            if (r.Kind != null) ModuleCatalog.CheckId(r.Kind, "kind");
            Require((r.SiteId != null ? 1 : 0) + (r.Kind != null ? 1 : 0) + (r.Peers == true ? 1 : 0) <= 1, "Name a site, a kind or peers for a relation, not several of them.");
            Require(r.Points != null || r.Min != null || r.Max != null, "A relation needs points, a min or a max.");
            Require(r.Min is null or (>= 0 and <= MaxRelation) && r.Max is null or (>= 0 and <= MaxRelation) && !(r.Min > r.Max), $"Min and max of a relation go from 0 to {MaxRelation}, and min can't be above max.");
            Require(Math.Abs((long)(r.Points ?? 0)) <= MaxPoints && (r.Points != null || r.Leanings is not { Count: > 0 }), $"Points go up to {MaxPoints}, and leanings need points.");
            result.Add(r with { Incoming = r.Incoming == true ? true : null, Peers = r.Peers == true ? true : null, Leanings = Levels(r.Leanings, MaxLeanings, 1_000, "effects of leanings") });
        }
        Require(result.Count <= MaxSiteAttributes && result.DistinctBy(r => (r.Relation, r.Incoming, r.SiteId, r.Kind, r.Peers)).Count() == result.Count,
            $"A rubric has up to {MaxSiteAttributes} relations, and each of them once.");
        return [.. result.OrderBy(r => r.Relation, StringComparer.Ordinal).ThenBy(r => r.Incoming == true).ThenBy(r => r.SiteId, StringComparer.Ordinal)
            .ThenBy(r => r.Kind, StringComparer.Ordinal).ThenBy(r => r.Peers == true)];
    }

    // The highest value among all the places that the rubric asks about, and whose it is. 0 if there's none.
    private static (int Value, string? Other) Highest(RubricRelation asked, Candidate place, Surroundings around)
    {
        (int Value, string? Other) most = (0, null);
        foreach (var r in place.Relations ?? [])
            if (r.Relation == asked.Relation && r.Incoming == asked.Incoming && (r.Value > most.Value || r.Value == most.Value && string.CompareOrdinal(r.Other, most.Other) < 0) &&
                (asked.SiteId == null || r.Other == asked.SiteId) && (asked.Kind == null || around.Kinds(r.Other)?.Contains(asked.Kind, StringComparer.Ordinal) == true) &&
                (asked.Peers != true || around.Homes.Contains(r.Other)))
                most = (r.Value, r.Other);
        return most;
    }

    /// <summary>What the actor knows about the places around: which kinds they are, and which are homes of people they like.</summary>
    private sealed record Surroundings(Func<string, string[]?> Kinds, HashSet<string> Homes);
}
