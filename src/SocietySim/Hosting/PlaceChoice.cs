using System.Buffers.Binary;
using System.Text.Json;

namespace SocietySim.Hosting;

/// <summary>An attribute must lie within these bounds. An unknown one never does.</summary>
public sealed record RubricLimit(string Attribute, int? Min = null, int? Max = null);

/// <summary>What one unit of an attribute is worth.</summary>
public sealed record RubricWeight(string Attribute, int Points)
{
    /// <summary>How many percent of the weight a full leaning (100) adds. -200 turns the weight around.</summary>
    public Dictionary<string, int>? Leanings { get; init; }
    /// <summary>An activity family. The actor's inclination and experiences with it scale the weight.</summary>
    public string? Family { get; init; }
}

/// <summary>When an actor stops looking. Patience and urgency decide where between the two ends they are.</summary>
public sealed record EnoughRule(long Least, long Most, int Fewest = 1, int MostPlaces = 64)
{
    /// <summary>The leaning that stands for patience.</summary>
    public string? Patience { get; init; }
}

/// <summary>How places or offers are compared. Every number is in points.</summary>
public sealed record Rubric(string RubricId, int Version)
{
    public RubricLimit[]? Limits { get; init; }
    public RubricWeight[]? Weights { get; init; }
    /// <summary>What counts about how a place relates to others.</summary>
    public RubricRelation[]? Relations { get; init; }
    /// <summary>What counts about the way to other places.</summary>
    public RubricWay[]? Ways { get; init; }
    /// <summary>Per tick on the way.</summary>
    public int? Distance { get; init; }
    /// <summary>For somebody there with the highest affinity (100).</summary>
    public int? Peers { get; init; }
    /// <summary>For a kind of place that the actor likes most (100).</summary>
    public int? Kinds { get; init; }
    /// <summary>The largest share of chance, up or down.</summary>
    public int? Chance { get; init; }
    public EnoughRule? Enough { get; init; }
}

/// <summary>How the places where an actor lived shape what they like.</summary>
/// <param name="Until">The tick at which the formative time ends.</param>
/// <param name="Weight">How many times a formative tick counts.</param>
/// <param name="Settle">After this many counted ticks, places weigh as much as what the actor began with.</param>
public sealed record Upbringing(long Until, int Weight, long Settle);

/// <summary>How strongly an actor prefers staying within a comfort radius of their home site, avoiding away errands, returning when displaced, and declining distant offers.</summary>
public sealed record HomeAttachment(
    int Strength,
    int ComfortRadius = 0,
    int AwayPenalty = 25,
    int ReturnBonus = 0,
    int OfferPenalty = 25);

/// <summary>Who an actor is. Only leanings and home attachment can change after the first revision.</summary>
public sealed record Character(string ActorId, int Revision)
{
    public Dictionary<string, int>? Leanings { get; init; }
    public string[]? Parents { get; init; }
    public Dictionary<string, int>? Likings { get; init; }
    public Upbringing? Upbringing { get; init; }
    public HomeAttachment? Attachment { get; init; }
}

/// <summary>Where an actor lives from this tick on, and which kinds of place that is.</summary>
public sealed record HomeReport(string ActorId, int Revision, long Tick, string? SiteId = null, string[]? Kinds = null);

/// <summary>Something to choose that the host names, such as an offer. The actor knows what it's like.</summary>
public sealed record PlaceOption(string OptionId)
{
    public Dictionary<string, int>? Attributes { get; init; }
    public string[]? Kinds { get; init; }
    public string[]? Peers { get; init; }
    public SiteRelation[]? Relations { get; init; }
    /// <summary>To other options and to sites. From there it goes on by the ways that the actor knows.</summary>
    public PlaceWay[]? Ways { get; init; }
    /// <summary>Other options that can't be used together with this one, for example because they overlap. Only a plan asks for that.</summary>
    public string[]? Blocks { get; init; }
    public int? Ticks { get; init; }
}

public sealed record PlaceQuery(string ActorId, string RubricId, int Urgency = 0)
{
    /// <summary>Only these sites. Null for every known one.</summary>
    public string[]? SiteIds { get; init; }
    public PlaceOption[]? Options { get; init; }
    /// <summary>Lists every place that was looked at.</summary>
    public bool? Explain { get; init; }
}

/// <summary>What speaks for the chosen place, compared with the average of the places looked at.</summary>
public sealed record PlaceReason(string Kind, string Id, long Points)
{
    /// <summary>For a relation or a way: with which place.</summary>
    public string? Other { get; init; }
}
public sealed record ScoredPlace(string Id, long Score, PlaceReason[] Parts);

/// <param name="Known">The places that the actor knows and can reach, or the number of options.</param>
/// <param name="Allowed">Those within the limits.</param>
/// <param name="Looked">Those compared before the actor stopped looking.</param>
public sealed record PlaceChoice(string ActorId, string RubricId, long Tick, string? Choice, long? Score, int Known, int Allowed, int Looked, PlaceReason[] Reasons)
{
    /// <summary>Why there's no choice: unknown or limits.</summary>
    public string? Blocker { get; init; }
    /// <summary>What the actor asks of a place. Null without a rule for enough.</summary>
    public long? Mark { get; init; }
    public ScoredPlace[]? Places { get; init; }
}

public sealed record CharacterQuery(string ActorId);
public sealed record CharacterView(string ActorId, long Tick, int Revision, Dictionary<string, int> Leanings, Dictionary<string, int> Likings, HomeReport? Home)
{
    public HomeAttachment? Attachment { get; init; }
}

public sealed partial class EngineSession
{
    public bool DefineRubric(Rubric rubric)
    {
        ArgumentNullException.ThrowIfNull(rubric);
        CheckForkMutation();
        return RecordApplied(Decisions.DefineRubric(rubric), CurrentMaxTick(), "behavior", "defineRubric", referenceId: rubric.RubricId);
    }

    public bool SetCharacter(Character input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation();
        return RecordApplied(Decisions.SetCharacter(input, identities!), CurrentMaxTick(), "behavior", "setCharacter", actorId: input.ActorId, isPrivate: true);
    }

    public bool ReportHome(HomeReport input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        var before = Decisions.WhereaboutsOf([input.ActorId]);
        bool applied = Decisions.ReportHome(input, identities!);
        if (applied) Decisions.NoteChanges(before, identities!.ActorIds);
        return RecordApplied(applied, input.Tick, "behavior", "reportHome", actorId: input.ActorId, siteId: input.SiteId);
    }

    public CharacterView CharacterStatus(CharacterQuery query) => Decisions.CharacterStatus(query);

    /// <summary>Which place an actor takes. Nothing changes, and the same world always gives the same answer.</summary>
    public PlaceChoice ChoosePlace(PlaceQuery query) => Decisions.ChoosePlace(query, identities!, social);
}

/// <param name="Start">The likings that the actor began with.</param>
/// <param name="Lived">Counted ticks up to the last home report.</param>
internal sealed record CharacterState(Character Given)
{
    public Dictionary<string, int>? Start { get; init; }
    public HomeReport? Home { get; init; }
    public long? Lived { get; init; }
    public Dictionary<string, long>? LivedIn { get; init; }
}

internal sealed record PlaceChoiceImage(Rubric[]? Rubrics = null, CharacterState[]? Characters = null)
{
    public HomeBelief[]? Beliefs { get; init; }
}

internal sealed partial class Behavior
{
    internal const int MaxSiteAttributes = 32, MaxLeanings = 32, MaxLikings = 64, MaxHomeKinds = 16, MaxOptions = 256, MaxPoints = 1_000_000;
    private static readonly Limit RubricLimits = new("rubrics", 256);
    private static readonly Limit SiteAttributeLimit = new("siteAttributes", MaxSiteAttributes, "site");
    private static readonly Limit LikingLimit = new("likings", MaxLikings, "actor");
    private readonly SortedDictionary<string, Rubric> rubrics = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, CharacterState> characters = new(StringComparer.Ordinal);

    private static Dictionary<string, int>? Levels(Dictionary<string, int>? input, int most, int range, string name)
    {
        if (input == null || input.Count == 0) return null;
        Require(input.Count <= most, $"Up to {most} {name} are allowed.");
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, value) in input.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            ModuleCatalog.CheckId(id, name);
            Require(value >= -range && value <= range, $"The {name} go from {-range} to {range}.");
            result.Add(id, value);
        }
        return result;
    }

    private static string[]? Names(string[]? input, int most, string name)
    {
        if (input == null || input.Length == 0) return null;
        foreach (string id in input) ModuleCatalog.CheckId(id, name);
        Require(input.Length <= most && input.Distinct(StringComparer.Ordinal).Count() == input.Length, $"Up to {most} different {name} are allowed.");
        return [.. input.Order(StringComparer.Ordinal)];
    }

    // Lists in records compare by reference, and the order of the entries must not matter.
    private static bool Same<T>(T a, T b) => JsonSerializer.Serialize(a, EngineSession.Json) == JsonSerializer.Serialize(b, EngineSession.Json);

    private static Rubric Checked(Rubric r)
    {
        ModuleCatalog.CheckId(r.RubricId, "rubricId");
        var limits = r.Limits is { Length: > 0 } ? r.Limits : null;
        var weights = r.Weights is { Length: > 0 } ? r.Weights : null;
        foreach (var l in limits ?? [])
        {
            ArgumentNullException.ThrowIfNull(l);
            ModuleCatalog.CheckId(l.Attribute, "attribute");
            Require((l.Min != null || l.Max != null) && !(l.Min > l.Max), "A limit needs a min or a max, and min can't be above max.");
        }
        foreach (var w in weights ?? [])
        {
            ArgumentNullException.ThrowIfNull(w);
            ModuleCatalog.CheckId(w.Attribute, "attribute");
            if (w.Family != null) ModuleCatalog.CheckId(w.Family, "family");
            Require(Math.Abs((long)w.Points) <= MaxPoints, $"Points go up to {MaxPoints}.");
        }
        Require(r.Version > 0 && !(limits?.Length > MaxSiteAttributes) && !(weights?.Length > MaxSiteAttributes) &&
            limits?.DistinctBy(l => l.Attribute).Count() == limits?.Length && weights?.DistinctBy(w => w.Attribute).Count() == weights?.Length,
            $"A rubric has a version from 1 and up to {MaxSiteAttributes} limits and weights, each for another attribute.");
        foreach (int? points in new[] { r.Distance, r.Peers, r.Kinds, r.Chance })
            Require(points == null || Math.Abs((long)points.Value) <= MaxPoints, $"Points go up to {MaxPoints}.");
        Require(!(r.Chance < 0), "Chance can't be negative.");
        if (r.Enough is { } e)
        {
            if (e.Patience != null) ModuleCatalog.CheckId(e.Patience, "patience");
            Require(e.Least >= -MaxTick && e.Least <= e.Most && e.Most <= MaxTick && e.Fewest >= 1 && e.Fewest <= e.MostPlaces &&
                e.MostPlaces <= MaxSites, "Invalid rule for enough.");
        }
        return r with
        {
            Relations = Checked(r.Relations),
            Ways = Checked(r.Ways),
            Limits = limits?.OrderBy(l => l.Attribute, StringComparer.Ordinal).ToArray(),
            Weights = weights?.OrderBy(w => w.Attribute, StringComparer.Ordinal).Select(w => w with { Leanings = Levels(w.Leanings, MaxLeanings, 1_000, "effects of leanings") }).ToArray()
        };
    }

    internal bool DefineRubric(Rubric input)
    {
        var next = Checked(input);
        var old = rubrics.GetValueOrDefault(next.RubricId);
        if (old != null && old.Version == next.Version)
        {
            Require(Same(old, next), "Conflicting rubric version.");
            return false;
        }
        Require(next.Version == (old?.Version ?? 0) + 1, "Expected the next rubric version.");
        if (old == null) RubricLimits.Require(rubrics.Count);
        rubrics[next.RubricId] = next;
        return true;
    }

    private static HomeAttachment? Checked(HomeAttachment? a)
    {
        if (a == null) return null;
        Require(a.Strength is >= 0 and <= 100, "Home attachment strength goes from 0 to 100.");
        Require(a.ComfortRadius is >= 0 and <= MaxWay, $"Home comfort radius goes from 0 to {MaxWay} ticks.");
        Require(a.AwayPenalty is >= 0 and <= MaxPoints && a.ReturnBonus is >= 0 and <= MaxPoints && a.OfferPenalty is >= 0 and <= MaxPoints,
            $"Home attachment weights go from 0 to {MaxPoints}.");
        return a.Strength == 0 ? null : a;
    }

    private static Character Checked(Character c)
    {
        ModuleCatalog.CheckId(c.ActorId, "actorId");
        var parents = Names(c.Parents, 8, "parents");
        Require(c.Revision > 0 && parents?.Contains(c.ActorId, StringComparer.Ordinal) != true, "Invalid character.");
        if (c.Upbringing is { } u)
            Require(u.Until is >= 0 and <= MaxTick && u.Weight is >= 1 and <= 100 && u.Settle is >= 1 and <= MaxTick, "Invalid upbringing.");
        return c with
        {
            Leanings = Levels(c.Leanings, MaxLeanings, 100, "leanings"),
            Likings = Levels(c.Likings, MaxLikings, 100, "likings"),
            Parents = parents,
            Attachment = Checked(c.Attachment)
        };
    }

    internal bool SetCharacter(Character input, ActorIdentities ids)
    {
        bool explicitAttachment = input.Attachment != null;
        var next = Checked(input);
        var old = characters.GetValueOrDefault(next.ActorId);
        // The upbringing stays from the first revision on, so repeating it with a later one is fine.
        // Omitting attachment on a later revision preserves the prior value; passing strength 0 clears it.
        if (next.Revision > 1)
            next = next with
            {
                Upbringing = next.Upbringing ?? old?.Given.Upbringing,
                Attachment = explicitAttachment ? next.Attachment : old?.Given.Attachment
            };
        if (old != null && old.Given.Revision == next.Revision)
        {
            Require(Same(old.Given, next), "Conflicting character revision.");
            return false;
        }
        Require(next.Revision == (old?.Given.Revision ?? 0) + 1, "Expected the next character revision.");
        CheckPresent(next.ActorId, ids);
        if (old != null)
        {
            Require(next.Parents == null && next.Likings == null && next.Upbringing == old.Given.Upbringing, "Only leanings and home attachment can change after the first revision.");
            characters[next.ActorId] = old with { Given = next };
            return true;
        }
        var start = new SortedDictionary<string, int>(StringComparer.Ordinal);
        if (next.Parents is { } parents)
        {
            var theirs = parents.Select(p => LikingsOf(characters.GetValueOrDefault(p) ?? throw new ArgumentException($"Set the character of parent '{p}' first."), EndOf(p))).ToArray();
            foreach (string kind in theirs.SelectMany(t => t.Keys).Distinct(StringComparer.Ordinal))
                start[kind] = theirs.Sum(t => t.GetValueOrDefault(kind)) / theirs.Length;
        }
        foreach (var (kind, level) in next.Likings ?? []) start[kind] = level;
        if (start.Count > MaxLikings) throw new ArgumentException(LikingLimit.Reached(next.ActorId));
        characters.Add(next.ActorId, new(next) { Start = start.Count == 0 ? null : new(start, StringComparer.Ordinal) });
        return true;
    }

    private void CheckPresent(string actor, ActorIdentities ids) =>
        Require(ids.Resolve(new(ActorId: actor)) != null && !Gone(actor) && NetworkTransit?.Invoke(actor) != true, "Unknown, departed, in-transit or retired actor.");

    private bool Gone(string actor) => ActorDeparted?.Invoke(actor) == true || minds.GetValueOrDefault(actor)?.RetiredAt != null;

    private static HomeReport Checked(HomeReport h)
    {
        ModuleCatalog.CheckId(h.ActorId, "actorId");
        if (h.SiteId != null) ModuleCatalog.CheckId(h.SiteId, "siteId");
        Require(h.Revision > 0 && h.Tick is >= 0 and <= MaxTick, "Invalid home report.");
        return h with { Kinds = Names(h.Kinds, MaxHomeKinds, "kinds") };
    }

    internal bool ReportHome(HomeReport input, ActorIdentities ids)
    {
        var next = Checked(input);
        var old = characters.GetValueOrDefault(next.ActorId) ?? throw new ArgumentException("Set the character of this actor first.");
        if (old.Home?.Revision == next.Revision)
        {
            Require(Same(old.Home, next), "Conflicting home revision.");
            return false;
        }
        Require(next.Revision == (old.Home?.Revision ?? 0) + 1, "Expected the next home revision.");
        Require(next.Tick == tick, "Home report tick must match the behavior clock.");
        CheckPresent(next.ActorId, ids);
        if (next.SiteId != null) Require(sites.ContainsKey(next.SiteId) && !retiredSites.Contains(next.SiteId), "Unknown or retired site.");
        var (lived, livedIn) = LivedUntil(old, tick);
        foreach (string kind in next.Kinds ?? []) livedIn.TryAdd(kind, 0);
        if ((old.Start?.Keys ?? Enumerable.Empty<string>()).Union(livedIn.Keys, StringComparer.Ordinal).Count() > MaxLikings)
            throw new ArgumentException(LikingLimit.Reached(next.ActorId));
        characters[next.ActorId] = old with { Home = next, Lived = lived, LivedIn = livedIn.Count == 0 ? null : new(livedIn, StringComparer.Ordinal) };
        return true;
    }

    // A place shapes somebody only as long as they live there. Death, retirement and leaving for good end that.
    private long EndOf(string actor) => new long?[] { tick, minds.GetValueOrDefault(actor)?.RetiredAt, ActorEnded?.Invoke(actor) }.Min()!.Value;

    // Counted by the length of each stay, so it doesn't matter how often anybody asks.
    private static (long Lived, SortedDictionary<string, long> LivedIn) LivedUntil(CharacterState c, long at)
    {
        var livedIn = new SortedDictionary<string, long>(c.LivedIn ?? [], StringComparer.Ordinal);
        long lived = c.Lived ?? 0;
        if (c.Home is not { } home || c.Given.Upbringing is not { } u) return (lived, livedIn);
        at = Math.Max(at, home.Tick);
        long formative = Math.Clamp(u.Until - home.Tick, 0, at - home.Tick);
        long stay = formative * u.Weight + (at - home.Tick - formative);
        foreach (string kind in home.Kinds ?? []) livedIn[kind] = livedIn.GetValueOrDefault(kind) + stay;
        return (lived + stay, livedIn);
    }

    private static Dictionary<string, int> LikingsOf(CharacterState c, long at)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        var (lived, livedIn) = LivedUntil(c, at);
        long settle = c.Given.Upbringing?.Settle ?? 1;
        foreach (string kind in (c.Start?.Keys ?? Enumerable.Empty<string>()).Union(livedIn.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            result.Add(kind, (int)(((Int128)(c.Start?.GetValueOrDefault(kind) ?? 0) * settle + (Int128)100 * livedIn.GetValueOrDefault(kind)) / ((Int128)settle + lived)));
        return result;
    }

    internal int LeaningOf(string who, string leaning) => characters.GetValueOrDefault(who)?.Given.Leanings?.GetValueOrDefault(leaning) ?? 0;

    internal HomeAttachment? HomeAttachmentOf(string actor) => characters.GetValueOrDefault(actor)?.Given.Attachment is { Strength: > 0 } att ? att : null;

    private Dictionary<string, int>? HomeDistances(string actor, Dictionary<string, Sighting> known)
    {
        if (HomeAttachmentOf(actor) == null || HomeOf(actor) is not { } home || !known.ContainsKey(home)) return null;
        var dists = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var route in Routes(home, known, actor, careful: false))
            dists[route.Place] = route.Distance;
        return dists;
    }

    private long HomeAttachmentScoreDelta(string actor, string currentPlace, string targetPlace, Dictionary<string, int> homeDists)
    {
        if (HomeAttachmentOf(actor) is not { } att) return 0;
        int targetDist = homeDists.TryGetValue(targetPlace, out int td) ? td : MaxWay;
        int hereDist = homeDists.TryGetValue(currentPlace, out int hd) ? hd : MaxWay;
        long delta = 0;
        if (targetDist > att.ComfortRadius && att.AwayPenalty > 0)
            delta -= (long)att.AwayPenalty * (targetDist - att.ComfortRadius) * att.Strength / 100;
        if (hereDist > att.ComfortRadius && targetDist < hereDist && att.ReturnBonus > 0)
            delta += (long)att.ReturnBonus * att.Strength / 100;
        return delta;
    }

    private long HomeOfferPenalty(string actor, string targetPlace, Dictionary<string, Sighting> known)
    {
        if (HomeAttachmentOf(actor) is not { OfferPenalty: > 0 } att || HomeOf(actor) is not { } home) return 0;
        if (targetPlace == home) return 0;
        var homeDists = HomeDistances(actor, known);
        if (homeDists == null) return 0;
        int dist = homeDists.TryGetValue(targetPlace, out int d) ? d : MaxWay;
        int excess = Math.Max(0, dist - att.ComfortRadius);
        return excess == 0 ? 0 : (long)att.OfferPenalty * excess * att.Strength / 100;
    }

    internal CharacterView CharacterStatus(CharacterQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var c = characters.GetValueOrDefault(query.ActorId) ?? throw new ArgumentException("This actor has no character.");
        return new(query.ActorId, tick, c.Given.Revision, new(c.Given.Leanings ?? [], StringComparer.Ordinal), LikingsOf(c, EndOf(query.ActorId)),
            c.Home is { } home ? home with { Kinds = home.Kinds?.ToArray() } : null)
        {
            Attachment = c.Given.Attachment
        };
    }

    private sealed record Candidate(string Id, Dictionary<string, int>? Attributes, string[]? Kinds, string[]? Peers, long Ticks)
    {
        internal IReadOnlyList<SiteRelation>? Relations { get; init; }
        internal PlaceWay[]? Ways { get; init; }
    }

    private static bool OnTheWay(Mind m) => m.Step is { } step && step.Destination != m.Place;

    // They look around where they are, but a question isn't a visit, so nobody keeps it. On the way, they know the place they left as it was.
    private IEnumerable<Sighting> Seen(Mind m) => OnTheWay(m)
        ? m.Sightings.Where(s => s.SiteId == m.Place || tick - s.Tick < World.Retention) : Look(m).Sightings;

    // Only what the actor sees and remembers. A place that nobody showed them doesn't exist for them.
    private IEnumerable<Candidate> KnownPlaces(Mind m, Sighting[] visits, Dictionary<string, Sighting> known, string[]? only, bool relate, Social? society)
    {
        string who = m.Profile.ActorId;
        var asked = only?.ToHashSet(StringComparer.Ordinal);
        var related = relate ? Related(visits).ToLookup(r => r.Site, r => r.Relation, StringComparer.Ordinal) : null;
        var homes = (society?.KnownPeers(who) ?? []).Select(p => (Peer: p, Site: HomeFor(who, p))).Where(p => p.Site != null)
            .ToLookup(p => p.Site!, p => p.Peer, StringComparer.Ordinal);
        foreach (var route in Routes(m.Place, known, who))
            if (known.TryGetValue(route.Place, out var seen) && asked?.Contains(route.Place) != false &&
                RegionOperationBlocked?.Invoke(who, route.Place) != true)
                yield return new(route.Place, seen.Attributes, seen.Tags, [.. homes[route.Place]], route.Distance) { Relations = related == null ? null : [.. related[route.Place]] };
    }

    private string? HomeOf(string actor) => Gone(actor) ? null : characters.GetValueOrDefault(actor)?.Home is { } home ? home.SiteId : minds.GetValueOrDefault(actor)?.Profile.Home;

    private static bool Within(Rubric r, Candidate c, Surroundings around) => r.Limits?.All(l => c.Attributes?.TryGetValue(l.Attribute, out int value) == true &&
        !(value < l.Min) && !(value > l.Max)) != false && r.Relations?.All(a => (a.Min ?? a.Max) == null || Highest(a, c, around).Value is int most && !(most < a.Min) && !(most > a.Max)) != false &&
        r.Ways?.All(w => (w.Min ?? w.Max) == null || around.Way(w, c.Id).Value is int far && !(far < w.Min) && !(far > w.Max)) != false;

    // The same number for the same two names, whenever and wherever somebody asks.
    private int Luck(string purpose, string actor, string rubric, string place, int sides) =>
        (int)(BinaryPrimitives.ReadUInt32LittleEndian(Convert.FromHexString(Hash(new[] { world, purpose, actor, rubric, place }).AsSpan(0, 8))) % (uint)sides);

    // In hundredths of a percent, for this actor.
    private long Percent(string who, Dictionary<string, int>? effects) => 100_00 + (effects is not { Count: > 0 } || characters.GetValueOrDefault(who)?.Given.Leanings is not { } leanings ? 0
        : effects.Sum(e => (long)e.Value * leanings.GetValueOrDefault(e.Key)));

    // What one line about a relation comes to, and the place it comes from.
    private (string? Other, Int128 Points) Line(RubricRelation asked, Candidate c, string who, Surroundings around)
    {
        var (value, other) = Highest(asked, c, around);
        return (other, (Int128)(asked.Points ?? 0) * value * Percent(who, asked.Leanings) / 100_00);
    }

    private List<PlaceReason> Parts(Rubric r, Candidate c, string who, Dictionary<string, int> likings, Surroundings around, Social? society)
    {
        var parts = new List<PlaceReason>();
        void Add(string kind, string id, Int128 points) { if (points != 0) parts.Add(new(kind, id, (long)points)); }
        foreach (var w in r.Weights ?? [])
        {
            if (c.Attributes?.TryGetValue(w.Attribute, out int value) != true) continue;
            long percent = Percent(who, w.Leanings);
            Add("attribute", w.Attribute, (Int128)w.Points * value * percent / 100_00 * FamilyPreferenceBps(who, w.Family, tick) / 10_000);
        }
        // A rubric can ask about the same relation more than once. It's one reason, and the place that adds most to it stands for it.
        foreach (var same in (r.Relations ?? []).Where(a => a.Points != null).GroupBy(a => (a.Relation, a.Incoming)))
        {
            var each = same.Select(a => Line(a, c, who, around)).Where(m => m.Points != 0).ToArray();
            Int128 sum = 0;
            foreach (var m in each) sum += m.Points;
            if (sum != 0) parts.Add(new(same.Key.Incoming == true ? "relationFrom" : "relationTo", same.Key.Relation, (long)sum) { Other = each.Where(m => m.Points > 0 == sum > 0).MaxBy(m => Int128.Abs(m.Points)).Other });
        }
        foreach (var w in r.Ways ?? [])
        {
            if (w.Points is not int each) continue;
            var (far, other) = around.Way(w, c.Id);
            var points = (Int128)each * far * Percent(who, w.Leanings) / 100_00;
            if (points != 0) parts.Add(new(w.SiteId != null ? "waySite" : w.Kind != null ? "wayKind" : "wayPeers", w.SiteId ?? w.Kind ?? "own", (long)points) { Other = other });
        }
        if (HomeAttachmentOf(who) is { } att && HomeOf(who) is { } home && around.DistanceFrom(home, c.Id) is int homeDist)
        {
            if (homeDist > att.ComfortRadius && att.AwayPenalty > 0)
            {
                long penalty = -(long)att.AwayPenalty * (homeDist - att.ComfortRadius) * att.Strength / 100;
                if (penalty != 0) parts.Add(new("homeAnchor", home, penalty) { Other = c.Id });
            }
            else if (homeDist <= att.ComfortRadius && att.ReturnBonus > 0)
            {
                long bonus = (long)att.ReturnBonus * att.Strength / 100;
                if (bonus != 0) parts.Add(new("homeAnchor", home, bonus) { Other = home });
            }
        }
        Add("distance", "ticks", (Int128)(r.Distance ?? 0) * c.Ticks);
        if (r.Peers is int close && society != null)
            foreach (string peer in c.Peers ?? [])
                Add("peer", peer, (Int128)close * society.RelationshipSignals(who, peer, tick).Affinity / 100);
        if (r.Kinds is int familiar)
            foreach (string kind in c.Kinds ?? [])
                Add("kind", kind, (Int128)familiar * likings.GetValueOrDefault(kind) / 100);
        if (r.Chance is int chance and > 0) Add("chance", "own", Luck("score", who, r.RubricId, c.Id, 2 * chance + 1) - chance);
        return parts;
    }

    private static Candidate Checked(PlaceOption o)
    {
        ArgumentNullException.ThrowIfNull(o);
        ModuleCatalog.CheckId(o.OptionId, "optionId");
        Require(!(o.Ticks is < 0 or > MaxPoints), "Invalid ticks.");
        return new(o.OptionId, Levels(o.Attributes, MaxSiteAttributes, MaxPoints, "attributes"), Names(o.Kinds, MaxHomeKinds, "kinds"), Names(o.Peers, 64, "peers"), o.Ticks ?? 0) { Relations = Checked(o.Relations, o.OptionId), Ways = Checked(o.Ways, o.OptionId) };
    }

    private HashSet<string> LikedHomes(Rubric rubric, string who, Social? society) => society == null || rubric.Relations?.Any(r => r.Peers == true) != true && rubric.Ways?.Any(w => w.Peers == true) != true ? []
        : [.. society.KnownPeers(who).Where(p => society.RelationshipSignals(who, p, tick).Affinity > 0).Select(p => HomeFor(who, p)).OfType<string>()];

    internal PlaceChoice ChoosePlace(PlaceQuery query, ActorIdentities ids, Social? society)
    {
        ArgumentNullException.ThrowIfNull(query);
        string who = query.ActorId;
        ModuleCatalog.CheckId(who, "actorId");
        ModuleCatalog.CheckId(query.RubricId, "rubricId");
        var rubric = rubrics.GetValueOrDefault(query.RubricId) ?? throw new ArgumentException($"Unknown rubric '{query.RubricId}'.");
        Require(query.Urgency is >= 0 and <= 100, "Urgency goes from 0 to 100.");
        Require(query.SiteIds == null || query.Options == null, "Name sites or options, not both.");
        CheckPresent(who, ids);
        Candidate[] known;
        // Only a rubric that asks about relations or ways, or a home-attached actor, needs to know what's around.
        bool relate = rubric.Relations != null || rubric.Ways != null || (HomeAttachmentOf(who) != null && HomeOf(who) != null);
        var self = minds.GetValueOrDefault(who);
        Sighting[] visits = self != null && (relate || query.Options == null) ? [.. Seen(self)] : [];
        var seen = visits.ToDictionary(s => s.SiteId, StringComparer.Ordinal);
        if (query.Options is { } options)
        {
            Require(options.Length <= MaxOptions, $"Up to {MaxOptions} options are allowed.");
            known = [.. options.Select(Checked).Select(k => k with { Peers = k.Peers?.Where(p => !KnownGone(who, p)).ToArray() })];
            Require(known.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count() == known.Length, "Each option needs its own ID.");
        }
        else
        {
            var mind = self ?? throw new ArgumentException("Only an enrolled actor knows sites. Name the options.");
            // An empty list leaves nothing to choose from. Only a missing one stands for every known site.
            known = query.SiteIds is { Length: 0 } ? [] : [.. KnownPlaces(mind, visits, seen, Names(query.SiteIds, MaxSites, "sites"), rubric.Relations != null, society)];
        }
        var kinds = query.Options == null ? null : known.ToDictionary(k => k.Id, k => k.Kinds, StringComparer.Ordinal);
        var gone = visits.SelectMany(s => s.Removed ?? []).ToHashSet(StringComparer.Ordinal);
        var around = new Surroundings(id => seen.TryGetValue(id, out var there) ? there.Tags : kinds?.GetValueOrDefault(id), LikedHomes(rubric, who, society),
            seen.Keys.Except(gone, StringComparer.Ordinal).Union(query.Options == null ? [] : known.Select(k => k.Id), StringComparer.Ordinal), () => WaysInto(who, seen, gone, query.Options == null ? [] : known));

        var allowed = known.Where(k => Within(rubric, k, around)).ToArray();
        var state = characters.GetValueOrDefault(who);
        long? mark = null;
        int most = allowed.Length;
        if (rubric.Enough is { } enough)
        {
            // From 0, for somebody who takes the first good thing, to 100, for somebody with all the time in the world.
            int patience = (100 + (enough.Patience == null ? 0 : state?.Given.Leanings?.GetValueOrDefault(enough.Patience) ?? 0)) / 2 * (100 - query.Urgency) / 100;
            mark = enough.Least + (enough.Most - enough.Least) * patience / 100;
            most = Math.Min(most, enough.Fewest + (enough.MostPlaces - enough.Fewest) * patience / 100);
        }
        // What's near comes to mind first. With chance, not always in the same order for everybody.
        var order = allowed.OrderBy(k => (k.Ticks + 1) * (100 + (rubric.Chance > 0 ? Luck("order", who, rubric.RubricId, k.Id, 101) : 0))).ThenBy(k => k.Id, StringComparer.Ordinal);
        var likings = state == null || rubric.Kinds == null ? [] : LikingsOf(state, tick);
        var looked = new List<(string Id, long Score, List<PlaceReason> Parts)>();
        (string Id, long Score, List<PlaceReason> Parts)? pick = null;
        foreach (var place in order.Take(most))
        {
            var parts = Parts(rubric, place, who, likings, around, society);
            var scored = (place.Id, Score: parts.Sum(p => p.Points), parts);
            looked.Add(scored);
            if (pick is not { } best || scored.Score > best.Score || scored.Score == best.Score && string.CompareOrdinal(scored.Id, best.Id) < 0) pick = scored;
            if (scored.Score >= mark) break;
        }
        return new(who, rubric.RubricId, tick, pick?.Id, pick?.Score, known.Length, allowed.Length, looked.Count, pick is { } chosen ? Reasons(chosen.Parts, looked) : [])
        {
            Blocker = known.Length == 0 ? "unknown" : allowed.Length == 0 ? "limits" : null, Mark = mark,
            Places = query.Explain == true ? [.. looked.OrderBy(l => l.Id, StringComparer.Ordinal).Select(l => new ScoredPlace(l.Id, l.Score, [.. l.Parts]))] : null
        };
    }

    // What sets the chosen place apart. Chance is no reason that anybody could give.
    private static PlaceReason[] Reasons(List<PlaceReason> chosen, List<(string Id, long Score, List<PlaceReason> Parts)> looked)
    {
        var total = looked.SelectMany(l => l.Parts).GroupBy(p => (p.Kind, p.Id)).ToDictionary(g => g.Key, g => g.Sum(p => p.Points));
        var own = chosen.ToDictionary(p => (p.Kind, p.Id));
        return [.. total.Select(t => new PlaceReason(t.Key.Kind, t.Key.Id, (own.GetValueOrDefault(t.Key)?.Points ?? 0) - (looked.Count == 1 ? 0 : t.Value / looked.Count)) { Other = own.GetValueOrDefault(t.Key)?.Other })
            .Where(p => p.Kind != "chance" && p.Points > 0).OrderByDescending(p => p.Points).ThenBy(p => p.Kind, StringComparer.Ordinal)
            .ThenBy(p => p.Id, StringComparer.Ordinal).Take(3)];
    }

    private PlaceChoiceImage? CapturePlaceChoice() => rubrics.Count == 0 && characters.Count == 0 ? null :
        new(rubrics.Count == 0 ? null : [.. rubrics.Values], characters.Count == 0 ? null : [.. characters.Values]) { Beliefs = CaptureHomeBeliefs() };

    private void RestorePlaceChoice(PlaceChoiceImage? saved, ActorIdentities ids)
    {
        if (saved == null) return;
        Require(saved.Rubrics is not { Length: 0 } && saved.Characters is not { Length: 0 } && (saved.Rubrics ?? (object?)saved.Characters) != null &&
            !(saved.Rubrics?.Length > RubricLimits.Allowed), "Invalid saved place choices.");
        foreach (var r in saved.Rubrics ?? [])
        {
            ArgumentNullException.ThrowIfNull(r);
            Require(Same(Checked(r), r) && rubrics.TryAdd(r.RubricId, r), "Invalid saved rubric.");
        }
        foreach (var c in saved.Characters ?? [])
        {
            ArgumentNullException.ThrowIfNull(c?.Given);
            Require(Same(Checked(c.Given), c.Given) && ids.Resolve(new(ActorId: c.Given.ActorId)) != null &&
                (c.Given.Revision == 1 || c.Given.Parents == null && c.Given.Likings == null), "Invalid saved character.");
            Require(Same(Levels(c.Start, MaxLikings, 100, "likings"), c.Start) && !(c.Lived < 0) && (c.Lived == null) == (c.Home == null) &&
                (c.LivedIn == null || c.Home != null && c.LivedIn.Count is > 0 and <= MaxLikings), "Invalid saved likings.");
            if (c.Home is { } h)
                Require(Same(Checked(h), h) && h.ActorId == c.Given.ActorId && h.Tick <= tick && (h.SiteId == null || sites.ContainsKey(h.SiteId)), "Invalid saved home.");
            // Nobody has lived anywhere for longer than the clock ran, and a formative tick counts as often as their upbringing says.
            long before = c.Home?.Tick ?? 0, formative = Math.Min(before, c.Given.Upbringing?.Until ?? 0);
            Require(!(c.Lived > (c.Given.Upbringing is { } u ? formative * u.Weight + (before - formative) : 0)), "Invalid saved likings.");
            foreach (var (kind, ticks) in c.LivedIn ?? [])
            {
                ModuleCatalog.CheckId(kind, "kinds");
                Require(ticks >= 0 && ticks <= c.Lived, "Invalid saved likings.");
            }
            Require((c.Home?.Kinds ?? []).All(k => c.LivedIn?.ContainsKey(k) == true) &&
                (c.Start?.Keys ?? Enumerable.Empty<string>()).Union(c.LivedIn?.Keys ?? Enumerable.Empty<string>(), StringComparer.Ordinal).Count() <= MaxLikings, "Invalid saved likings.");
            Require(characters.TryAdd(c.Given.ActorId, c), "Duplicate saved character.");
        }
        RestoreHomeBeliefs(saved.Beliefs, ids);
    }
}
