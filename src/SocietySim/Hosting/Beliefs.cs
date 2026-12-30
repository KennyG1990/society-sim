namespace SocietySim.Hosting;

/// <summary>What a creature is born with. A look draws it, or puts it off.</summary>
/// <param name="Hope">How many percent of the need it hopes for from what looks like that, from -100 to 100.</param>
/// <param name="NeedId">For which need. Left out, it's for all of them.</param>
public sealed record Instinct(string Look, int Hope, string? NeedId = null);

/// <summary>What somebody has found out about an action by doing it.</summary>
/// <param name="Effects">What it did for them. Empty if they felt nothing.</param>
/// <param name="Times">How often they've done it.</param>
/// <param name="At">When they did it last.</param>
public sealed record FoundOut(string ActionId, int Version, NeedEffect[] Effects, int Times, long At);

// Whoever is enrolled with learns knows what they can do, but not what it does for them. They find out by trying. Until then they hope, by what looks like things that did them good or harm before.
// Everything that plans goes by what they believe. Only what happens in the end goes by the rule of the game.
internal sealed partial class Behavior
{
    internal const int MostFindings = 64, MostLooks = 8, MostInstincts = 32;
    // How many percent of a need somebody hopes for from a thing that's like nothing they know.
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

    // Only what bothers them makes them hope. For each look of the thing they go by everything that looks like that: what it did for this need, on average, and the hope they began with counts once.
    private NeedEffect[] Hopes(Mind mind, Participant actor, ActionRule rule)
    {
        string?[] looks = resources[rule.ResourceId].Looks ?? [null];
        var hopes = new List<NeedEffect>();
        foreach (var level in actor.Levels)
        {
            int capacity = needs[level.NeedId].Capacity;
            if (Level(level, tick) * 100L >= capacity * (long)Bothers(mind.Profile, level.NeedId)) continue;
            long sum = 0;
            foreach (string? look in looks)
            {
                var born = mind.Profile.Instincts?.Where(i => i.Look == look && (i.NeedId ?? level.NeedId) == level.NeedId).MaxBy(i => i.NeedId != null);
                long felt = (long)capacity * (born?.Hope ?? Hope), times = 1;
                foreach (var f in mind.Findings ?? [])
                    if (look == null || resources[actions[f.ActionId].ResourceId].Looks?.Contains(look, StringComparer.Ordinal) == true)
                        (felt, times) = (felt + 100L * (f.Effects.FirstOrDefault(e => e.NeedId == level.NeedId)?.Delta ?? 0), times + 1);
                sum += felt / times;
            }
            // As long as nothing speaks against it, there's always a little hope.
            hopes.Add(new(level.NeedId, sum / looks.Length / 100 is var hope && hope != 0 ? (int)hope : sum < 0 ? -1 : 1));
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

    /// <summary>Whether they'd look for it at all: there's something they could still try, or they've felt that it helps.</summary>
    private bool CouldHelp(Mind mind, ActionRule rule, string need) => Found(mind, rule.ActionId, rule.Version)?.Effects.Any(e => e.NeedId == need && e.Delta > 0) != false;

    private static Enrollment NormalizeLearning(Enrollment profile, bool restoring)
    {
        const string Wrong = "Invalid way of learning.";
        if (restoring) Require(profile.Learns != false && profile.Instincts is null or { Length: > 0 }, Wrong);
        var instincts = profile.Instincts is { Length: > 0 } given ? given : null;
        Require(instincts == null || profile.Learns == true, "Instincts are for those who find out by themselves what helps them. Set learns.");
        if (instincts != null)
        {
            Require(instincts.Length <= MostInstincts && instincts.All(i => i is { Hope: >= -100 and <= 100 }), $"Give up to {MostInstincts} instincts, each with a hope from -100 to 100.");
            foreach (var i in instincts)
            {
                ModuleCatalog.CheckId(i.Look, "look");
                if (i.NeedId != null) ModuleCatalog.CheckId(i.NeedId, "needId");
            }
            Require(instincts.DistinctBy(i => (i.Look, i.NeedId)).Count() == instincts.Length, "An instinct is there twice.");
            var sorted = instincts.OrderBy(i => i.Look, StringComparer.Ordinal).ThenBy(i => i.NeedId, StringComparer.Ordinal).ToArray();
            if (restoring) Require(sorted.SequenceEqual(instincts), Wrong);
            instincts = sorted;
        }
        return profile with { Learns = profile.Learns == true ? true : null, Instincts = instincts };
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
