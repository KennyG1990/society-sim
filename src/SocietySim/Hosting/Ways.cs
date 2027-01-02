using System.Runtime.InteropServices;

namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    // How strong the dangers are at this tick: everywhere out in the open, and at the places that have one of their own.
    private (long Tick, long Changes, int Open, Dictionary<string, int> At)? dangersNow;
    private long hazardChanges;

    private (int Open, Dictionary<string, int> At) DangersNow()
    {
        if (dangersNow is not { } now || now.Tick != tick || now.Changes != hazardChanges)
        {
            int open = 0;
            var at = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var h in hazards.Values)
            {
                if (!IsHazardEffective(h)) continue;
                if (h.Scope == "global") open = Math.Max(open, h.Severity);
                else
                    foreach (string site in h.SiteIds)
                    {
                        ref int worst = ref CollectionsMarshal.GetValueRefOrAddDefault(at, site, out _);
                        worst = Math.Max(worst, h.Severity);
                    }
            }
            dangersNow = now = (tick, hazardChanges, open, at);
        }
        return (now.Open, now.At);
    }

    // What the danger where somebody is right now is worth avoiding. There they see whether it has a roof.
    private long DangerNow(string place)
    {
        var (open, at) = DangersNow();
        return HazardScore(Math.Max(at.GetValueOrDefault(place), sites[place].Sheltered == true ? 0 : open));
    }

    // What the danger at a place is worth avoiding, as far as they know whether it has a roof.
    private long DangerAt(string place, Dictionary<string, Sighting> known)
    {
        var (open, at) = DangersNow();
        int worst = at.GetValueOrDefault(place);
        if (open > worst && !(known.TryGetValue(place, out var seen) && seen.Sheltered == true)) worst = open;
        return HazardScore(worst);
    }

    // Worst site-scoped hazard score at a place, ignoring global storms.
    private long SiteDangerAt(string place) => HazardScore(DangersNow().At.GetValueOrDefault(place));

    // Whether they'd be out in the storm at this place, as far as they know.
    private bool OutInIt(string place, Dictionary<string, Sighting> known) => DangersNow().Open > 0 && !UnderARoof(place, known);
    private static bool UnderARoof(string place, Dictionary<string, Sighting> known) => known.TryGetValue(place, out var seen) && seen.Sheltered == true;

    // The ways from the places they have asked about in this decision. Nothing they know changes while they decide.
    private sealed record WaysNow(Dictionary<string, Sighting> Known, string Actor, long Tick, long Changes)
    {
        internal Dictionary<string, Dictionary<string, Route[]>> From { get; } = new(StringComparer.Ordinal);
        internal bool? Choice { get; set; }
    }
    private WaysNow? waysNow;

    private WaysNow WaysFor(string actor, Dictionary<string, Sighting> known) =>
        waysNow is { } now && ReferenceEquals(now.Known, known) && now.Actor == actor && now.Tick == tick && now.Changes == hazardChanges
            ? now : waysNow = new(known, actor, tick, hazardChanges);

    // If no place they remember is in danger and they don't remember what the roads were like, the way they like best is the fastest, too.
    private bool MayDiffer(string actor, Dictionary<string, Sighting> known) =>
        WaysFor(actor, known).Choice ??= Journey(actor) != null || known.Keys.Any(place => DangerAt(place, known) > 0);

    // Every sensible way to each place: one that no other way beats in both, ticks and the danger at its worst place. The best one comes
    // first, with both added up. So whoever takes one step of a way still finds the rest of it best. Without danger it's just the fastest.
    private Dictionary<string, Route[]> AllWays(string origin, Dictionary<string, Sighting> known, string actor)
    {
        var from = WaysFor(actor, known).From;
        if (from.TryGetValue(origin, out var all)) return all;
        var removed = known.Values.SelectMany(s => s.Removed ?? []).ToHashSet(StringComparer.Ordinal);
        var found = new Dictionary<string, List<Route>>(StringComparer.Ordinal);
        // Of ways that are the same in both, the one with less danger altogether.
        var order = new PriorityQueue<(Route Way, long Sum), (int, long, long, int)>();
        int sequence = 0;
        order.Enqueue((new(origin, origin, 0), 0), (0, 0, 0, 0));
        while (order.TryDequeue(out var next, out _))
        {
            var (here, sum) = next;
            // The faster ones came before. This one only counts if it's less dangerous.
            if (!found.TryGetValue(here.Place, out var before)) found.Add(here.Place, before = []);
            else if (before[^1].Danger <= here.Danger) continue;
            before.Add(here);
            if (!known.TryGetValue(here.Place, out var map)) continue;
            foreach (string to in map.Exits)
            {
                if (removed.Contains(to) || RegionTransitBlocked?.Invoke(actor, here.Place, to) == true) continue;
                long danger = DangerAt(to, known), worst = Math.Max(here.Danger, danger);
                if (found.TryGetValue(to, out var others) && others[^1].Danger <= worst) continue;
                int distance = here.Distance + Travel(map, to);
                order.Enqueue((new(to, here.Distance == 0 ? to : here.First, distance, 100L * (distance + sum + danger), worst) { Open = here.Open || OutInIt(to, known), SiteDanger = Math.Max(here.SiteDanger, SiteDangerAt(to)) }, sum + danger),
                    (distance, worst, sum + danger, ++sequence));
            }
        }
        all = found.ToDictionary(f => f.Key, f => f.Value.OrderBy(w => w.Distance + w.Danger).ThenBy(w => w.Danger).ToArray(), StringComparer.Ordinal);
        from.Add(origin, all);
        return all;
    }

    // First the way they like best and then, if they may take another one, all the others. They take the first that is in time and worth its danger.
    private IEnumerable<Route> Ways(Route liked, string origin, Dictionary<string, Sighting> known, string actor, bool others)
    {
        yield return liked;
        if (!others || liked.Distance == 0 || !MayDiffer(actor, known) || !AllWays(origin, known, actor).TryGetValue(liked.Place, out var ways)) yield break;
        // If it takes as long and is as dangerous, whatever is against the first is against it, too.
        foreach (var way in ways)
            if (way.Distance != liked.Distance || way.Danger != liked.Danger) yield return way;
    }
}
