namespace SocietySim.Hosting;

/// <summary>How what people think of each other changes with time. Without rules nothing fades, and time together doesn't count.</summary>
/// <param name="Revision">1 for the first rules, then one more each time.</param>
public sealed record RelationRules(int Revision)
{
    /// <summary>So many ticks take one point of affinity away, liking and dislike alike.</summary>
    public long? Fade { get; init; }
    /// <summary>From this affinity on they are close. 50 if left out.</summary>
    public int? Close { get; init; }
    /// <summary>The same as <see cref="Fade"/> for those who are close. Four times as long if left out.</summary>
    public long? FadeClose { get; init; }
    /// <summary>So many ticks bring trust one point nearer to 50.</summary>
    public long? FadeTrust { get; init; }
    public TimeTogether? Together { get; init; }
    public LeaningFit[]? Fit { get; init; }
}
/// <param name="Points">What it does to their affinity the first time, if neither suits the other particularly well or badly. The nearer somebody's affinity is to the most, the less it adds.</param>
/// <param name="Every">It counts once in so many ticks for the same two.</param>
/// <param name="Most">Time together doesn't raise an affinity beyond this.</param>
public sealed record TimeTogether(int Points, int Every, int Most = 50);
/// <param name="Points">By how many percent time together counts more for two who both lean fully the same way, and less for two who lean opposite ways.</param>
public sealed record LeaningFit(string Leaning, int Points);
/// <param name="Tick">Left out, it's now.</param>
public sealed record TogetherReport(string[] ActorIds, long? Tick = null);
/// <param name="Times">How often it has counted.</param>
/// <param name="LastTick">When it last counted.</param>
public sealed record SharedTime(int Times, long LastTick);
/// <summary>An event that changed what somebody thinks of somebody else, and by how much.</summary>
public sealed record RelationReason(string EventId, string Kind, long Tick, int Trust, int Affinity, string? Value = null);

public sealed partial class EngineSession
{
    /// <summary>Sets how relations change with time from now on.</summary>
    public bool SetRelationRules(RelationRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        CheckForkMutation();
        return RecordApplied(Enabled(social, "social").SetRules(rules, SocialNow), CurrentMaxTick(), "social", "setRelationRules");
    }

    private const long LastTick = Social.LastTick;

    /// <summary>These people have spent time together. Returns for how many pairs it counted.</summary>
    public int RecordTogether(TogetherReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        long at = report.Tick ?? SocialNow;
        CheckForkMutation(at);
        var network = Enabled(social, "social");
        if (network.Rules?.Together == null) throw new InvalidOperationException("The rules for relations don't say yet what time together does.");
        string[] who = report.ActorIds?.ToArray() ?? [];
        if (who.Length is < 2 or > 64 || who.Distinct(StringComparer.Ordinal).Count() != who.Length) throw new ArgumentException("Name 2 to 64 different people.");
        CheckTogether(who, at, network);
        int counted = 0;
        for (int i = 0; i < who.Length; i++)
            for (int j = i + 1; j < who.Length; j++)
                if (network.SpendTime(who[i], who[j], at)) counted++;
        if (counted == 0) return 0;
        // Those who are at a place have told each other already. This is for people who aren't on the map.
        behavior?.ShareNews(who);
        return RecordMutation(counted, at, "social", "together", actorId: who[0], otherActorId: who[1], amount: counted);
    }

    // Somebody who can do something with others now.
    private void CheckHere(string actor, Social network)
    {
        ModuleCatalog.CheckId(actor, "actorIds");
        if (identities!.Resolve(new(ActorId: actor)) == null) throw new ArgumentException($"'{actor}' isn't bound to anybody.");
        if (terminalActors.Contains(actor) || lifecycle?.IsInactive(actor) == true || !network.Present(actor)) throw new ArgumentException($"'{actor}' isn't here any more.");
        if (NetworkInTransit(actor)) throw new ArgumentException($"'{actor}' is on the way with a caravan.");
    }

    // All of them are at the same place at that tick, and nothing later has happened yet.
    private void CheckTogether(string[] who, long at, Social network)
    {
        foreach (string actor in who) CheckHere(actor, network);
        CheckParkedClock(at);
        if (at < network.Tick || at > LastTick) throw new ArgumentException($"Tick {at} is before the latest social event, or too large.");
        foreach (string other in who.Skip(1))
        {
            CheckPositionProvider(who[0], other);
            behavior?.CheckContact(who[0], other, at);
        }
        CheckLatestCommitment(at);
    }
}

internal sealed record RulesFrom(long Tick, RelationRules Rules);
/// <summary>What one of them thinks of the other, from everything that has happened between them. Without time together it follows from the events alone.</summary>
/// <param name="At">Up to which tick what fades has been taken off.</param>
/// <param name="Rest">Ticks up to then that weren't enough to take off a point.</param>
/// <param name="Part">Ten-thousandths of a point that weren't enough to add one.</param>
internal sealed record Feeling(int Affinity, long At, long Rest = 0, int Part = 0);
/// <param name="OfB">What A thinks of B.</param>
internal sealed record Shared(string A, string B, int Times, long Last, Feeling OfB, Feeling OfA);
internal sealed record RelationsImage(RulesFrom[] Rules, Shared[]? Together = null);

internal sealed partial class Social
{
    private const int MaxRuleChanges = 100, MostReasons = 3, MaxFit = 300;
    private const long MaxFade = 1_000_000_000;
    internal const long LastTick = 1_000_000_000_000;
    private static readonly Limit RuleChangeLimit = new("relationRules", MaxRuleChanges);
    private readonly List<RulesFrom> rules = [];
    private readonly Dictionary<string, Dictionary<string, Shared>> shared = new(StringComparer.Ordinal);
    /// <summary>How much somebody leans one way, from -100 to 100.</summary>
    internal Func<string, string, int>? LeaningOf { get; set; }
    internal LimitUse RuleChanges() => RuleChangeLimit.Use(rules.Count);
    internal RelationRules? Rules => rules.Count == 0 ? null : rules[^1].Rules;

    /// <summary>For going through the same events once more. What fades does so by the same rules.</summary>
    internal Social Replay()
    {
        var copy = new Social();
        copy.rules.AddRange(rules);
        return copy;
    }

    private static RelationRules Checked(RelationRules r)
    {
        static bool Ticks(long? t) => t is null or >= 1 and <= MaxFade;
        if (r.Revision < 1) throw new ArgumentException("The first revision is 1.");
        if (!Ticks(r.Fade) || !Ticks(r.FadeClose) || !Ticks(r.FadeTrust)) throw new ArgumentException($"fade, fadeClose and fadeTrust go from 1 to {MaxFade} ticks for one point.");
        if (r.Close is < 1 or > 100) throw new ArgumentException("close goes from 1 to 100.");
        if (r.Fade == null && (r.Close != null || r.FadeClose != null)) throw new ArgumentException("close and fadeClose only go with fade.");
        if (r.Together is { } t && (t.Points is < 1 or > 100 || t.Every < 1 || t.Most is < 1 or > 100)) throw new ArgumentException("together needs points and most from 1 to 100, and every from 1.");
        if (r.Fit == null) return r;
        if (r.Together == null) throw new ArgumentException("fit only goes with together.");
        if (r.Fit.Length > Behavior.MaxLeanings || r.Fit.Any(f => f == null || f.Points is < -MaxFit or > MaxFit)) throw new ArgumentException($"fit takes up to {Behavior.MaxLeanings} leanings, with points from -{MaxFit} to {MaxFit}.");
        foreach (var f in r.Fit) ModuleCatalog.CheckId(f.Leaning, "leaning");
        if (r.Fit.Select(f => f.Leaning).Distinct(StringComparer.Ordinal).Count() != r.Fit.Length) throw new ArgumentException("fit names a leaning twice.");
        return r with { Fit = r.Fit.Length == 0 ? null : [.. r.Fit.OrderBy(f => f.Leaning, StringComparer.Ordinal)] };
    }

    private static bool Same(RelationRules a, RelationRules b) =>
        a with { Fit = null } == b with { Fit = null } && (a.Fit ?? []).SequenceEqual(b.Fit ?? []);

    internal bool SetRules(RelationRules input, long at)
    {
        var next = Checked(input);
        if (Rules?.Revision == next.Revision)
        {
            if (!Same(Rules, next)) throw new InvalidOperationException("Conflicting revision of the rules for relations.");
            return false;
        }
        if (next.Revision != (Rules?.Revision ?? 0) + 1) throw new InvalidOperationException("Expected the next revision of the rules for relations.");
        // Another module can be further than that.
        if (at > LastTick) throw new InvalidOperationException($"Tick {at} is too late for new rules. The last one is {LastTick}.");
        at = Math.Max(at, rules.Count == 0 ? 0 : rules[^1].Tick);
        // Rules that never held for a tick don't matter to anything.
        if (rules.Count > 0 && rules[^1].Tick == at) rules.RemoveAt(rules.Count - 1);
        else RuleChangeLimit.Require(rules.Count);
        rules.Add(new(at, next));
        return true;
    }

    // What is left of so many points after some time. The ticks that aren't enough for a point are kept, so it doesn't matter how often somebody looks.
    private static (int Points, long Over) Fade(int points, long rest, long ticks, long? each, int close, long eachClose)
    {
        if (each is not long far) return (points, 0);
        int left = Math.Abs(points);
        while (left > 0)
        {
            bool near = left >= close;
            long one = near ? eachClose : far, passed = Math.Min(rest, one - 1) + ticks;
            int border = near ? left - close + 1 : left;
            if (passed / one < border) return (Math.Sign(points) * (left - (int)(passed / one)), passed % one);
            (left, ticks, rest) = (left - border, passed - border * one, 0);
        }
        return (0, 0);
    }

    // From one tick to another, by the rules that held at each time.
    private (int Points, long Over) Faded(int points, long rest, long from, long to, bool trust = false)
    {
        for (int i = 0; i < rules.Count && points != 0; i++)
        {
            long start = Math.Max(from, rules[i].Tick), end = Math.Min(to, i + 1 < rules.Count ? rules[i + 1].Tick : long.MaxValue);
            if (start >= end) continue;
            var r = rules[i].Rules;
            (points, rest) = trust ? Fade(points, rest, end - start, r.FadeTrust, 101, 1) : Fade(points, rest, end - start, r.Fade, r.Close ?? 50, r.FadeClose ?? 4 * (r.Fade ?? 0));
        }
        return points == 0 ? (0, 0) : (points, rest);
    }

    private Relationship Faded(Relationship r, long at)
    {
        if (rules.Count == 0 || at <= r.At) return r;
        var (affinity, rest) = Faded(r.Affinity, r.AffinityRest, r.At, at);
        var (trust, trustRest) = Faded(r.Trust - 50, r.TrustRest, r.At, at, trust: true);
        return r with { Affinity = affinity, AffinityRest = rest, Trust = 50 + trust, TrustRest = trustRest, At = at };
    }

    private Shared? SharedBy(string who, string other) => shared.TryGetValue(who, out var map) ? map.GetValueOrDefault(other) : null;
    private Feeling Faded(Feeling f, long at)
    {
        if (at <= f.At) return f;
        var (affinity, rest) = Faded(f.Affinity, f.Rest, f.At, at);
        return f with { Affinity = affinity, Rest = rest, At = at };
    }

    private Feeling? FeelingFor(string who, string other) => SharedBy(who, other) is not { } s ? null : who == s.A ? s.OfB : s.OfA;

    // In percent: more than 100 for two who suit each other, less for two who don't, and below 0 they get on each other's nerves.
    private int Suit(string one, string two, LeaningFit[]? fit)
    {
        long points = 0;
        foreach (var f in fit ?? []) points += (long)f.Points * (LeaningOf?.Invoke(one, f.Leaning) ?? 0) * (LeaningOf?.Invoke(two, f.Leaning) ?? 0);
        return 100 + (int)Math.Clamp(points / 10_000, -MaxFit, MaxFit);
    }

    internal bool SpendTime(string one, string two, long at)
    {
        if (Rules?.Together is not { } t) return false;
        var (a, b) = string.CompareOrdinal(one, two) < 0 ? (one, two) : (two, one);
        var old = SharedBy(a, b);
        if (old != null && at < old.Last + t.Every) return false;
        long time = (long)t.Points * Suit(a, b, Rules.Fit) * 100;
        Feeling After(string who, string other)
        {
            var events = Edge(who, other);
            var before = Faded(FeelingFor(who, other) ?? new(events.Affinity, events.At, events.AffinityRest), at);
            // The first hours count most: with half of the most reached, it's half as much. What is beyond it already stays there. One evening doesn't reconcile them either.
            long gain = before.Part + time * Math.Clamp(t.Most - Math.Sign(time) * before.Affinity, 0, t.Most) / t.Most;
            return Moved(before, (int)Math.Clamp(before.Affinity + gain / 10_000, Math.Min(before.Affinity, -t.Most), Math.Max(before.Affinity, t.Most))) with { Part = (int)(gain % 10_000) };
        }
        Keep(new(a, b, (old?.Times ?? 0) + 1, at, After(a, b), After(b, a)));
        Tick = Math.Max(Tick, at);
        return true;
    }

    private static Feeling Moved(Feeling f, int affinity) => f with { Affinity = affinity, Rest = affinity == 0 ? 0 : f.Rest };

    // Something else has happened between them.
    private void Felt(string who, string other, int affinity, long at)
    {
        if (affinity == 0 || SharedBy(who, other) is not { } s) return;
        var now = Faded(FeelingFor(who, other)!, at);
        now = Moved(now, Math.Clamp(now.Affinity + affinity, -100, 100));
        Keep(who == s.A ? s with { OfB = now } : s with { OfA = now });
    }

    private void Keep(Shared s)
    {
        if (!shared.TryGetValue(s.A, out var mine)) shared.Add(s.A, mine = new(StringComparer.Ordinal));
        if (!shared.TryGetValue(s.B, out var theirs)) shared.Add(s.B, theirs = new(StringComparer.Ordinal));
        mine[s.B] = theirs[s.A] = s;
        liked.Remove(s.A); liked.Remove(s.B);
    }

    // The few events that count most. Once what they think of each other is neutral again, what was before doesn't count any more.
    private static RelationReason[]? WithReason(Relationship before, SocialEvent e, int trust, int affinity)
    {
        var old = before is { Trust: 50, Affinity: 0 } ? null : before.Top;
        if (Math.Abs(trust) + Math.Abs(affinity) < 2) return old;
        var next = new RelationReason(e.EventId, e.Kind, e.Tick, trust, affinity, e.Kind == "bond" ? e.Value : null);
        return [.. (old ?? []).Prepend(next).OrderByDescending(r => Math.Abs(r.Trust) + Math.Abs(r.Affinity)).ThenByDescending(r => r.Tick).Take(MostReasons)];
    }

    private void ApplyBond(SocialEvent e)
    {
        string b = e.Other ?? "";
        Check(b.Length > 0 && (e.Trust != null || e.Affinity != null) && e.Trust is null or >= 0 and <= 100 && e.Affinity is null or >= -100 and <= 100,
            "a bond needs other, and trust from 0 to 100 or affinity from -100 to 100.");
        Check(e.Subject == null && e.Predicate == null && e.Reference == null && e.Until == null && !e.Private, "a bond takes no subject, predicate, reference, until or private.");
        Check(!(edges.TryGetValue(e.ActorId, out var known) && known.ContainsKey(b)) && SharedBy(e.ActorId, b) == null, "this actor knows other already. A bond is how it starts.");
        Change(e.ActorId, b, (e.Trust ?? 50) - 50, e.Affinity ?? 0, e);
    }

    private RelationsImage? CaptureRelations() => rules.Count == 0 ? null : new([.. rules], shared.Count == 0 ? null :
        [.. shared.OrderBy(s => s.Key, StringComparer.Ordinal).SelectMany(s => s.Value.Values.Where(p => p.A == s.Key).OrderBy(p => p.B, StringComparer.Ordinal))]);

    // Before the events, because they fade by these rules.
    private void RestoreRules(RelationsImage? image)
    {
        if (image == null) return;
        Check(image.Rules is { Length: > 0 and <= MaxRuleChanges });
        foreach (var r in image.Rules)
        {
            Check(r?.Rules != null && r.Tick is >= 0 and <= LastTick && (rules.Count == 0 || r.Tick > rules[^1].Tick && r.Rules.Revision > rules[^1].Rules.Revision) && Same(Checked(r.Rules), r.Rules));
            rules.Add(r!);
        }
    }

    private void RestoreShared(RelationsImage? image, ActorIdentities ids)
    {
        foreach (var s in image?.Together ?? [])
        {
            bool Right(Feeling? f) => f is { Affinity: >= -100 and <= 100, Part: > -10_000 and < 10_000, Rest: >= 0 and < 4 * MaxFade } && f.At >= s!.Last && f.At <= LastTick && (f.Affinity != 0 || f.Rest == 0);
            Check(s != null && string.CompareOrdinal(s.A, s.B) < 0 && ids.Known(s.A) && ids.Known(s.B) && SharedBy(s.A, s.B) == null && s.Last >= 0 && s.Times > 0 && Right(s.OfB) && Right(s.OfA));
            Keep(s!);
            Tick = Math.Max(Tick, s!.Last);
        }
    }
}
