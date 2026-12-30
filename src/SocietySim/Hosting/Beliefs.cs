namespace SocietySim.Hosting;

/// <summary>What somebody has found out about an action by doing it.</summary>
/// <param name="Effects">What it did for them. Empty if they felt nothing.</param>
/// <param name="Times">How often they've done it.</param>
/// <param name="At">When they did it last.</param>
public sealed record FoundOut(string ActionId, int Version, NeedEffect[] Effects, int Times, long At);

// Whoever is enrolled with learns knows what they can do, but not what it does for them. They find out by trying. Until then they hope, by what looks like things that did them good or harm before.
// Everything that plans goes by what they believe. Only what happens in the end goes by the rule of the game.
internal sealed partial class Behavior
{
    internal const int MostFindings = 64;
    // How many percent of a need somebody hopes for from a thing that's like nothing they know.
    internal const int Hope = 10;

    /// <summary>The action as this person sees it.</summary>
    private ActionRule AsTheySeeIt(Mind mind, Participant actor, ActionRule rule, long at)
    {
        if (mind.Profile.Learns != true) return rule;
        var found = mind.Findings?.FirstOrDefault(f => f.ActionId == rule.ActionId && f.Version == rule.Version);
        return rule with { Effects = found?.Effects ?? Hopes(mind, actor, rule, at) };
    }

    // Only what bothers them makes them hope. For each look of the thing they go by all the things that look like that: what they did for this need, on average, and the hope they began with counts once.
    private NeedEffect[] Hopes(Mind mind, Participant actor, ActionRule rule, long at)
    {
        string[] looks = resources[rule.ResourceId].Looks ?? [];
        var hopes = new List<NeedEffect>();
        foreach (var level in actor.Levels)
        {
            int capacity = needs[level.NeedId].Capacity;
            if (Level(level, at) * 100L >= capacity * (long)Bothers(mind.Profile, level.NeedId)) continue;
            long sum = 0;
            foreach (string? look in looks.Length == 0 ? [null] : looks)
            {
                long felt = capacity * Hope / 100, times = 1;
                foreach (var f in mind.Findings ?? [])
                    if (look == null || actions.TryGetValue(f.ActionId, out var known) && resources[known.ResourceId].Looks?.Contains(look, StringComparer.Ordinal) == true)
                        (felt, times) = (felt + (f.Effects.FirstOrDefault(e => e.NeedId == level.NeedId)?.Delta ?? 0), times + 1);
                sum += 100 * felt / times;
            }
            long hope = sum / Math.Max(1, looks.Length) / 100;
            hopes.Add(new(level.NeedId, (int)(hope == 0 ? 1 : hope)));
        }
        return [.. hopes];
    }

    // They only notice what changes. If they were nearly full, they can't tell how much more it would have done.
    private Mind FindOut(Mind mind, ActionRule rule, LevelState[] before, LevelState[] after)
    {
        if (mind.Profile.Learns != true) return mind;
        var old = mind.Findings?.FirstOrDefault(f => f.ActionId == rule.ActionId && f.Version == rule.Version);
        var felt = new List<NeedEffect>();
        foreach (var effect in rule.Effects)
        {
            int now = after.First(l => l.NeedId == effect.NeedId).Level, delta = now - Level(before.First(l => l.NeedId == effect.NeedId), tick);
            if (now == needs[effect.NeedId].Capacity) delta = Math.Max(delta, old?.Effects.FirstOrDefault(e => e.NeedId == effect.NeedId)?.Delta ?? 0);
            if (delta != 0) felt.Add(effect with { Delta = delta });
        }
        return mind with { Findings = [.. (mind.Findings ?? []).Where(f => f != old).TakeLast(MostFindings - 1), new(rule.ActionId, rule.Version, [.. felt], (old?.Times ?? 0) + 1, tick)] };
    }
}
