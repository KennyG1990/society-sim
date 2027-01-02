namespace SocietySim.Hosting;

/// <summary>What somebody has found out about an action by doing it.</summary>
/// <param name="Effects">What it did for them. Empty if they felt nothing.</param>
/// <param name="Times">How often they've done it.</param>
/// <param name="At">When they did it last.</param>
public sealed record FoundOut(string ActionId, int Version, NeedEffect[] Effects, int Times, long At)
{
    /// <summary>Needs that were full afterwards each time. It could be good for more than they felt.</summary>
    public string[]? AtLeast { get; init; }
    /// <summary>What it was like then: the looks of the thing and the family of the action.</summary>
    public string[]? Like { get; init; }
}

// Whoever is enrolled with learns knows what they can do, but not what it does for them. They find out by trying. Until then they hope, by what they like and by how similar things went. That's a different matter from Experience, which only says how often something worked.
// Everything that plans goes by what they believe. Only what happens in the end goes by the rule of the game.
internal sealed partial class Behavior
{
    internal const int MostFindings = 64, MostLooks = 8;
    // How many percent of a need somebody hopes for from a thing that's like nothing they know, on top of how much they like what it's like.
    internal const int Hope = 10;

    private static FoundOut? Found(Mind mind, string action, int version) => mind.Findings?.FirstOrDefault(f => f.ActionId == action && f.Version == version);
    private bool Learns(string actor) => minds.TryGetValue(actor, out var mind) && mind.Profile.Learns == true;

    /// <summary>The action as this person sees it. If it's the rest of one that they've begun, it's their part of it.</summary>
    private ActionRule AsTheySeeIt(Mind mind, Participant actor, ActionRule rule, HashSet<string>? lacks = null, int way = 0)
    {
        if (mind.Profile.Learns != true) return rule;
        var found = Found(mind, rule.ActionId, rule.Version);
        NeedEffect[] effects = found is { AtLeast: null } ? [] : Hopes(mind, actor, rule, lacks);
        if (found != null)
        {
            int whole = actions[rule.ActionId].Duration;
            // They'd have noticed if it had been bad for what was full. So there's nothing to fear, only something to hope for.
            NeedEffect[] more = [.. effects.Where(e => found.AtLeast!.Contains(e.NeedId)).Select(e => e with { Delta = Math.Max(1, e.Delta) })];
            effects = rule.Duration == whole ? found.Effects : [.. found.Effects.Select(e => e with { Delta = (int)((long)e.Delta * rule.Duration / whole) }).Where(e => e.Delta != 0)];
            foreach (var hope in more)
                if (hope.Delta > (effects.FirstOrDefault(e => e.NeedId == hope.NeedId)?.Delta ?? 0)) effects = [.. effects.Where(e => e.NeedId != hope.NeedId), hope];
        }
        // With something at 0, they try whatever could still help, and no longer care what else it does. But what they know it costs they must have when they get there. The worse it looks, the less they hope for: as much as from anything new, or next to nothing.
        int Left(NeedEffect e, int ahead) => Level(actor.Levels.First(l => l.NeedId == e.NeedId), tick + ahead);
        bool CouldHelp(NeedEffect e) => Left(e, 0) == 0 && (found == null || found.AtLeast?.Contains(e.NeedId) == true);
        if (Array.Exists(effects, CouldHelp) && (found == null || Array.TrueForAll(effects, e => e.Delta >= 0 || Left(e, way) + e.Delta >= 0)))
        {
            long bad = effects.Where(e => e.Delta < 0).Sum(e => -100L * e.Delta / needs[e.NeedId].Capacity);
            NeedEffect[] little = [.. effects.Where(CouldHelp).Select(e => e with { Delta = (int)Math.Max(1, needs[e.NeedId].Capacity * (10L * Hope - bad) / 1000) })];
            if (Score(actor, rule with { Effects = little }, tick, 0) > Score(actor, rule with { Effects = effects }, tick, 0)) effects = little;
        }
        return rule with { Effects = effects };
    }

    /// <summary>The action as they see it if they've promised it, or somebody has given it to them. What they don't know about it doesn't keep them from it, but they don't count on anything either.</summary>
    private ActionRule AsPromised(Mind mind, Participant actor, ActionRule rule) =>
        mind.Profile.Learns == true && Found(mind, rule.ActionId, rule.Version) == null ? rule with { Effects = [] } : AsTheySeeIt(mind, actor, rule);

    // What a thing and what one does with it are like. It's the same for liking something and for expecting something of it.
    private IEnumerable<string> Like(ActionRule rule)
    {
        foreach (string look in resources[rule.ResourceId].Looks ?? []) yield return look;
        if (rule.Family != null) yield return rule.Family;
    }

    // With nothing left of something they also want what it costs to get more of it.
    private HashSet<string>? InTheWay(Mind mind, Participant actor, HashSet<string>? lacks)
    {
        if (mind.Profile.Learns != true || mind.Findings is not { } all || !Array.Exists(actor.Levels, l => Level(l, tick) == 0)) return lacks;
        int Left(string need) => Level(actor.Levels.First(l => l.NeedId == need), tick);
        string[] more = [.. all.Where(f => f.Effects.Any(e => e.Delta > 0 && Left(e.NeedId) == 0) || f.AtLeast?.Any(need => Left(need) == 0) == true).SelectMany(f => f.Effects).Where(e => e.Delta < 0).Select(e => e.NeedId)];
        return more.Length == 0 ? lacks : [.. lacks ?? [], .. more];
    }

    // Only what bothers them makes them hope. For each thing that it's like, they go by everything else that's like that: what it did for this need, on average, and what they'd hope for without knowing anything counts once. What they like about it counts in full, however much else there is to it.
    private NeedEffect[] Hopes(Mind mind, Participant actor, ActionRule rule, HashSet<string>? lacks)
    {
        string?[] likes = [.. Like(rule).Distinct(StringComparer.Ordinal)];
        if (likes.Length == 0) likes = [null];
        var hopes = new List<NeedEffect>();
        foreach (var level in actor.Levels)
        {
            int capacity = needs[level.NeedId].Capacity;
            int now = Level(level, tick);
            if (now * 100L >= capacity * (long)Bothers(mind.Profile, level.NeedId) &&
                now >= WatchBelow(mind, level.NeedId, tick) &&
                lacks?.Contains(level.NeedId) != true) continue;
            long sum = 0;
            foreach (string? like in likes)
            {
                long felt = (long)capacity * (Hope + likes.Length * Affinity(actor.ActorId, like)), times = 1;
                foreach (var f in mind.Findings ?? [])
                {
                    if (like != null && f.Like?.Contains(like, StringComparer.Ordinal) != true) continue;
                    int did = f.Effects.FirstOrDefault(e => e.NeedId == level.NeedId)?.Delta ?? 0;
                    // Whoever had enough of it couldn't notice anything.
                    if (did > 0 || f.AtLeast?.Contains(level.NeedId) != true) (felt, times) = (felt + 100L * did, times + 1);
                }
                sum += felt / times;
            }
            // As long as nothing speaks against it, there's always a little hope.
            int hope = (int)Math.Clamp(sum / likes.Length / 100, -capacity, capacity);
            hopes.Add(new(level.NeedId, hope > 0 ? hope : sum >= 0 ? 1 : Math.Min(hope, -1)));
        }
        return [.. hopes];
    }

    // They only notice what changes. If a need was nearly full or nearly at 0, they can't tell how much more it would have been. After a part of the work they can tell what all of it does.
    private Mind FindOut(Mind mind, ActionRule rule, int ticks, LevelState[] before, LevelState[] after)
    {
        if (mind.Profile.Learns != true) return mind;
        var old = Found(mind, rule.ActionId, rule.Version);
        var felt = new List<NeedEffect>();
        foreach (var effect in rule.Effects)
        {
            int now = after.First(l => l.NeedId == effect.NeedId).Level, known = old?.Effects.FirstOrDefault(e => e.NeedId == effect.NeedId)?.Delta ?? 0;
            int delta = (int)((long)(now - Level(before.First(l => l.NeedId == effect.NeedId), tick)) * rule.Duration / ticks);
            if (now == needs[effect.NeedId].Capacity) delta = Math.Max(delta, known);
            else if (now == 0) delta = Math.Min(delta, known);
            if (delta != 0) felt.Add(effect with { Delta = delta });
        }
        // It could be good for whatever was full, only that they couldn't notice it. Once they've done it without that, they know.
        string[] more = [.. after.Where(l => Level(l, tick) == needs[l.NeedId].Capacity && (old == null || old.AtLeast?.Contains(l.NeedId) == true)).Select(l => l.NeedId)], like = [.. Like(rule).Distinct(StringComparer.Ordinal)];
        return mind with { Findings = [.. (mind.Findings ?? []).Where(f => f != old).TakeLast(MostFindings - 1), new(rule.ActionId, rule.Version, [.. felt], (int)Math.Min(MaxLevel, (old?.Times ?? 0) + 1L), tick) { AtLeast = more.Length > 0 ? more : null, Like = like.Length > 0 ? like : null }] };
    }

    private static Enrollment NormalizeLearning(Enrollment profile, bool restoring)
    {
        Require(!restoring || profile.Learns != false, "Invalid way of learning.");
        return profile.Learns == false ? profile with { Learns = null } : profile;
    }

    private static string[]? NormalizeLooks(string[]? looks)
    {
        if (looks is not { Length: > 0 }) return null;
        Require(looks.Length <= MostLooks, $"A resource has up to {MostLooks} looks.");
        foreach (string look in looks) ModuleCatalog.CheckId(look, "looks");
        Require(looks.Distinct(StringComparer.Ordinal).Count() == looks.Length, "A look is there twice.");
        return [.. looks.Order(StringComparer.Ordinal)];
    }

    private void ValidateFindings(Mind mind)
    {
        if (mind.Findings is not { } all) return;
        const string Wrong = "Invalid saved findings.";
        var levels = actors[mind.Profile.ActorId].Levels;
        Require(mind.Profile.Learns == true && all.Length is > 0 and <= MostFindings, Wrong);
        foreach (var f in all)
            Require(f is { ActionId: not null, Effects: not null, Times: > 0 and <= MaxLevel } && actions.TryGetValue(f.ActionId, out var rule) && f.Version > 0 && f.Version <= rule.Version && f.At >= 0 && f.At <= tick &&
                f.Effects.All(e => e != null && e.Delta is not 0 and >= -MaxLevel and <= MaxLevel && levels.Any(l => l.NeedId == e.NeedId)) &&
                f.Effects.DistinctBy(e => e.NeedId, StringComparer.Ordinal).Count() == f.Effects.Length &&
                (f.AtLeast == null || f.AtLeast.Length > 0 && f.AtLeast.All(n => levels.Any(l => l.NeedId == n)) && f.AtLeast.Distinct(StringComparer.Ordinal).Count() == f.AtLeast.Length) &&
                (f.Like == null || f.Like.Length is > 0 and <= MostLooks + 1 && f.Like.All(l => l != null) && f.Like.Distinct(StringComparer.Ordinal).Count() == f.Like.Length), Wrong);
        Require(all.Zip(all.Skip(1)).All(p => p.First.At <= p.Second.At) && all.DistinctBy(f => (f.ActionId, f.Version)).Count() == all.Length, Wrong);
    }
}
