namespace SocietySim.Hosting;

/// <summary>What somebody has found out about an action by doing it.</summary>
/// <param name="Effects">What it did for them. Empty if they felt nothing.</param>
/// <param name="Times">How often they've done it.</param>
/// <param name="At">When they did it last.</param>
public sealed record FoundOut(string ActionId, int Version, NeedEffect[] Effects, int Times, long At);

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
    private ActionRule AsTheySeeIt(Mind mind, Participant actor, ActionRule rule)
    {
        if (mind.Profile.Learns != true) return rule;
        if (Found(mind, rule.ActionId, rule.Version) is not { } found) return rule with { Effects = Hopes(mind, actor, rule) };
        int whole = actions[rule.ActionId].Duration;
        return rule with { Effects = rule.Duration == whole ? found.Effects : [.. found.Effects.Select(e => e with { Delta = (int)((long)e.Delta * rule.Duration / whole) }).Where(e => e.Delta != 0)] };
    }

    // What a thing and what one does with it are like. It's the same for liking something and for expecting something of it.
    private IEnumerable<string> Like(ActionRule rule)
    {
        foreach (string look in resources[rule.ResourceId].Looks ?? []) yield return look;
        if (rule.Family != null) yield return rule.Family;
    }

    // Only what bothers them makes them hope. For each thing that it's like, they go by everything else that's like that: what it did for this need, on average, and what they'd hope for without knowing anything counts once. What they like about it counts in full, however much else there is to it.
    private NeedEffect[] Hopes(Mind mind, Participant actor, ActionRule rule)
    {
        string?[] likes = [.. Like(rule).Distinct(StringComparer.Ordinal)];
        if (likes.Length == 0) likes = [null];
        var hopes = new List<NeedEffect>();
        foreach (var level in actor.Levels)
        {
            int capacity = needs[level.NeedId].Capacity;
            if (Level(level, tick) * 100L >= capacity * (long)Bothers(mind.Profile, level.NeedId)) continue;
            long sum = 0;
            foreach (string? like in likes)
            {
                long felt = (long)capacity * (Hope + likes.Length * Affinity(actor.ActorId, like)), times = 1;
                foreach (var f in mind.Findings ?? [])
                    if (like == null || Like(actions[f.ActionId]).Contains(like, StringComparer.Ordinal))
                        (felt, times) = (felt + 100L * (f.Effects.FirstOrDefault(e => e.NeedId == level.NeedId)?.Delta ?? 0), times + 1);
                sum += felt / times;
            }
            // As long as nothing speaks against it, there's always a little hope. With nothing left, they try even what looks bad.
            int hope = (int)Math.Clamp(sum / likes.Length / 100, -capacity, capacity);
            hopes.Add(new(level.NeedId, hope > 0 ? hope : sum >= 0 || Level(level, tick) == 0 ? 1 : Math.Min(hope, -1)));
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
        return mind with { Findings = [.. (mind.Findings ?? []).Where(f => f != old).TakeLast(MostFindings - 1), new(rule.ActionId, rule.Version, [.. felt], (int)Math.Min(MaxLevel, (old?.Times ?? 0) + 1L), tick)] };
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
                f.Effects.DistinctBy(e => e.NeedId, StringComparer.Ordinal).Count() == f.Effects.Length, Wrong);
        Require(all.Zip(all.Skip(1)).All(p => p.First.At <= p.Second.At) && all.DistinctBy(f => (f.ActionId, f.Version)).Count() == all.Length, Wrong);
    }
}
