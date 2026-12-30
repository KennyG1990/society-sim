namespace SocietySim.Hosting;

/// <summary>What somebody has noticed about a kind of thing that wasn't there any more and then was again.</summary>
/// <param name="Within">How long that took at most.</param>
/// <param name="Units">How much of it was there then.</param>
/// <param name="At">When they noticed it last.</param>
public sealed record Comeback(string ResourceId, long Within, int Units, long At);

// What somebody remembers is how it was when they looked. Whether it still is, they can only wonder, or know from experience.
internal sealed partial class Behavior
{
    internal const int MostComebacks = 64;

    // Enough for anything that somebody could do with it.
    private bool Enough(SeenTarget seen) => !byResource.TryGetValue(seen.ResourceId, out var rules) || rules.Count == 0 || rules.Exists(r => r.Units <= seen.Available);

    // They compare what they see with what they remember of this place.
    private Mind Notice(Mind mind, Sighting? old, SeenTarget[] seen)
    {
        for (int i = 0; i < seen.Length; i++)
        {
            var now = seen[i];
            long? since = old?.Targets.FirstOrDefault(t => t.TargetId == now.TargetId && t.ResourceId == now.ResourceId)?.Since;
            var known = mind.Comebacks?.FirstOrDefault(c => c.ResourceId == now.ResourceId);
            // If it should have been there again by now, somebody else must have taken it.
            if (!Enough(now)) seen[i] = now with { Since = since is { } gone && !(tick - gone >= known?.Within) ? gone : tick };
            else if (since is { } was)
                mind = mind with { Comebacks = [.. (mind.Comebacks ?? []).Where(c => c != known).TakeLast(MostComebacks - 1), new(now.ResourceId, Math.Max(1, Math.Min(known?.Within ?? long.MaxValue, tick - was)), now.Available, tick)] };
        }
        return mind;
    }

    // Once as much time has passed as it took to come back before, they count on it.
    private Sighting AsTheyExpect(Mind mind, Sighting seen) => mind.Comebacks == null || seen.SiteId == mind.Place || !Array.Exists(seen.Targets, t => t.Since != null) ? seen : seen with
    {
        Targets = [.. seen.Targets.Select(t => t.Since is { } since && mind.Comebacks.FirstOrDefault(c => c.ResourceId == t.ResourceId) is { } back && tick - since >= back.Within ? t with { Available = Math.Max(t.Available, back.Units) } : t)]
    };

    // They've never been there. Or something was missing there that would help, and they've never seen anything like it come back. It had been missing for a while when they looked last. After as long again they wonder whether it still is.
    private bool WorthALook(Mind mind, Dictionary<string, Sighting> known, string place, string? need) => !known.TryGetValue(place, out var seen) || place != mind.Place && tick > seen.Tick &&
        Array.Exists(seen.Targets, t => t.Since is { } since && tick - seen.Tick >= seen.Tick - since && mind.Comebacks?.Any(c => c.ResourceId == t.ResourceId) != true && Helps(mind, t, need));

    private void ValidateComebacks(Mind mind)
    {
        if (mind.Comebacks is not { } all) return;
        Require(all.Length is > 0 and <= MostComebacks && all.All(c => c is { ResourceId: not null, Within: > 0, Units: > 0 } && resources.ContainsKey(c.ResourceId) && c.At >= c.Within && c.At <= tick) &&
            all.DistinctBy(c => c.ResourceId, StringComparer.Ordinal).Count() == all.Length && all.Zip(all.Skip(1)).All(p => p.First.At <= p.Second.At), "Invalid memory of what came back.");
    }

    private bool Helps(Mind mind, SeenTarget seen, string? need) => byResource.TryGetValue(seen.ResourceId, out var rules) && actors.TryGetValue(mind.Profile.ActorId, out var actor) &&
        rules.Exists(r => r.Discretionary != true && AsTheySeeIt(mind, actor, r).Effects.Any(e => e.Delta > 0 && (need == null || e.NeedId == need)));
}
