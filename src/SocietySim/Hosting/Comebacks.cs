namespace SocietySim.Hosting;

/// <summary>Something that's been missing at a place since before they looked there last: a target with too little left to do anything with it, or a way that's closed.</summary>
/// <param name="Since">When they noticed it first.</param>
public sealed record Missing(long Since)
{
    public string? TargetId { get; init; }
    public string? To { get; init; }
}

/// <summary>What somebody has noticed about a kind of thing that was gone and then was there again.</summary>
/// <param name="Within">How long after they'd first seen it gone it was there again. The shortest time counts. It can have been gone for longer, because they weren't there when it went.</param>
/// <param name="Units">How much of it was there then.</param>
/// <param name="At">When they noticed it last.</param>
public sealed record Comeback(long Within, int Units, long At)
{
    /// <summary>Null if it's about ways that were closed.</summary>
    public string? ResourceId { get; init; }
}

// What somebody remembers is how it was when they looked. Whether it still is, they can only wonder, or know from experience. It's the same for everything that can be gone and come back.
internal sealed partial class Behavior
{
    // They'd rather look where they've never been. A place where they'd only look again counts as if it was so many times as far.
    internal const int MostComebacks = 64, Again = 10;

    private readonly record struct Absence(string? Target, string? To, string? Kind, long Since);

    // What was missing there when they looked last, and since when as far as they know.
    private IEnumerable<Absence> WasGone(Mind mind, Sighting seen)
    {
        long Since(string? target, string? to) => seen.Missing?.FirstOrDefault(m => m.TargetId == target && m.To == to)?.Since ?? seen.Tick;
        foreach (var t in seen.Targets)
            if (Lacks(mind, t).Any()) yield return new(t.TargetId, null, t.ResourceId, Since(t.TargetId, null));
        foreach (string to in seen.Closed ?? []) yield return new(null, to, null, Since(null, to));
    }

    // What they could do with it themselves if there was more of it.
    private IEnumerable<ActionRule> Lacks(Mind mind, SeenTarget seen) => !byResource.TryGetValue(seen.ResourceId, out var rules) ? [] : rules.Where(r => r.Units > seen.Available && r.Discretionary != true &&
        (r.RequiredTag == null || ResolveIdentity?.Invoke(mind.Profile.ActorId)?.Tags.Contains(r.RequiredTag) == true) && (r.AgreementOnly != true || HasRightTo(mind.Profile.ActorId, r)));
    private static Comeback? Back(Mind mind, string? kind) => mind.Comebacks?.FirstOrDefault(c => c.ResourceId == kind);

    // They compare what they see with what they remember of this place.
    private (Mind, Sighting) Compare(Mind mind, Sighting? old, Sighting now)
    {
        if (old == null) return (mind, now);
        var still = new List<Missing>();
        foreach (var was in WasGone(mind, old))
        {
            if (was.Since == tick) continue;
            var target = was.Target == null ? null : now.Targets.FirstOrDefault(t => t.TargetId == was.Target && t.ResourceId == was.Kind);
            // It's back as soon as they can do something with it that they couldn't do before.
            if (was.To == null ? target != null && Lacks(mind, old.Targets.First(t => t.TargetId == was.Target)).Any(r => r.Units <= target.Available) : now.Exits.Contains(was.To))
                mind = mind with { Comebacks = [.. (mind.Comebacks ?? []).Where(c => c.ResourceId != was.Kind).TakeLast(MostComebacks - 1), new(Math.Min(Back(mind, was.Kind)?.Within ?? long.MaxValue, tick - was.Since), target?.Available ?? 1, tick) { ResourceId = was.Kind }] };
            else if (was.To == null ? target != null && Lacks(mind, target).Any() : now.Closed?.Contains(was.To) == true) still.Add(new(was.Since) { TargetId = was.Target, To = was.To });
        }
        return (mind, still.Count == 0 ? now : now with { Missing = [.. still] });
    }

    // Once as much time has passed as it took to come back before, they count on it. If it wasn't there then either, they give it half as long again as it's been gone. What they see right now they never count on, however quick it was before.
    private Sighting AsTheyExpect(Mind mind, Sighting seen)
    {
        if (mind.Comebacks == null) return seen;
        foreach (var gone in WasGone(mind, seen).ToArray())
        {
            if (Back(mind, gone.Kind) is not { } back || tick - gone.Since < back.Within || seen.Tick - gone.Since >= back.Within && tick - seen.Tick <= (seen.Tick - gone.Since) / 2) continue;
            seen = gone.To != null ? seen with { Exits = [.. seen.Exits, gone.To], Closed = [.. seen.Closed!.Where(to => to != gone.To)], Costs = travel.GetValueOrDefault((seen.SiteId, gone.To), 1) is > 1 and var ticks ? [.. seen.Costs ?? [], new(gone.To, ticks)] : seen.Costs }
                : seen with { Targets = [.. seen.Targets.Select(t => t.TargetId == gone.Target ? t with { Available = Math.Max(t.Available, back.Units) } : t)] };
        }
        return seen;
    }

    // They've never been there. Or something was missing there, and they wonder whether it still is. If they know how long such a thing takes to come back, they give it that long. Otherwise at least as long as the way there and back takes.
    // And in any case half as long again as it had been missing when they looked last. So they go back less and less often to what never comes back, also if it did once.
    private bool WorthALook(Mind mind, List<Route> routes, Dictionary<string, Sighting> known, Route way, string? need) => !known.TryGetValue(way.Place, out var seen) || way.Distance > 0 && tick > seen.Tick &&
        WasGone(mind, seen).Any(gone => tick - seen.Tick >= Math.Max(Back(mind, gone.Kind)?.Within ?? 2L * way.Distance, (seen.Tick - gone.Since) / 2) && (gone.To == null ? Helps(mind, seen.Targets.First(t => t.TargetId == gone.Target), need) : !routes.Exists(r => r.Place == gone.To)));

    private bool Helps(Mind mind, SeenTarget seen, string? need) => actors.TryGetValue(mind.Profile.ActorId, out var actor) &&
        Lacks(mind, seen).Any(r => AsTheySeeIt(mind, actor, r).Effects.Any(e => e.Delta > 0 && (need == null || e.NeedId == need)));

    private static void ValidateMissing(Sighting seen)
    {
        if (seen.Missing is not { } all) return;
        Require(all.Length > 0 && all.All(m => m != null && m.Since >= 0 && m.Since < seen.Tick && (m.TargetId == null ? m.To != null && seen.Closed?.Contains(m.To) == true : m.To == null && seen.Targets.Any(t => t.TargetId == m.TargetId))) &&
            all.DistinctBy(m => (m.TargetId, m.To)).Count() == all.Length, "Invalid memory of what was missing.");
    }

    private void ValidateComebacks(Mind mind)
    {
        if (mind.Comebacks is not { } all) return;
        Require(all.Length is > 0 and <= MostComebacks && all.All(c => c is { Within: > 0, Units: > 0 } && (c.ResourceId == null ? c.Units == 1 : resources.TryGetValue(c.ResourceId, out var res) && c.Units <= res.Capacity) && c.At >= c.Within && c.At <= tick) &&
            all.DistinctBy(c => c.ResourceId, StringComparer.Ordinal).Count() == all.Length && all.Zip(all.Skip(1)).All(p => p.First.At <= p.Second.At), "Invalid memory of what came back.");
    }
}
