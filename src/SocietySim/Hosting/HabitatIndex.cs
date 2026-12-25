namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    // A site's lists are sorted and only grow. After years a busy place holds many thousands, so nothing may search them one by one.
    private static bool Lists(string[] sorted, string id) => Array.BinarySearch(sorted, id, StringComparer.Ordinal) >= 0;

    // What each place leads to and holds. A change must not copy the lists of a busy place, and nobody may read through all it ever
    // had. So this keeps the whole lists as sets, and what is in use as short lists. The lists in the sites are out of date until Finish.
    private sealed class MapLists(Dictionary<string, Site> sites, HashSet<string> retired, HashSet<(string, string)> disconnected, HashSet<string> detached)
    {
        private sealed class Place
        {
            internal required HashSet<string> Exits, Targets;
            // Sorted, like the lists of a site. A retired neighbor can stay here until its place is needed.
            internal required List<string> OpenExits, OpenTargets;
            internal bool Grown;
        }

        private readonly Dictionary<string, Place> places = new(StringComparer.Ordinal);

        private Place At(string id)
        {
            if (places.TryGetValue(id, out var place)) return place;
            var site = sites[id];
            place = new()
            {
                Exits = new(site.Neighbors, StringComparer.Ordinal), Targets = new(site.Targets, StringComparer.Ordinal),
                OpenExits = [.. site.Neighbors.Where(n => !retired.Contains(n) && !disconnected.Contains((id, n)))],
                OpenTargets = [.. site.Targets.Where(t => !detached.Contains(t))]
            };
            places.Add(id, place);
            return place;
        }

        internal bool HasExit(string id, string exit) => places.TryGetValue(id, out var place) ? place.Exits.Contains(exit) : Lists(sites[id].Neighbors, exit);
        // Which of these places it leads to or ever led to. Reads through the shorter of both lists.
        internal IEnumerable<string> ExitsAmong(string id, IReadOnlyCollection<string> some)
        {
            IReadOnlyCollection<string> all = places.TryGetValue(id, out var place) ? place.Exits : sites[id].Neighbors;
            return all.Count <= some.Count ? all : some.Where(to => HasExit(id, to));
        }
        internal bool HasTarget(string id, string target) => places.TryGetValue(id, out var place) ? place.Targets.Contains(target) : Lists(sites[id].Targets, target);
        internal IEnumerable<string> AllTargets(string id) => places.TryGetValue(id, out var place) ? place.Targets : sites[id].Targets;

        // All that are in use, in order, and a few that aren't. Never more than a site can have in use.
        internal IReadOnlyList<string> Exits(string id) =>
            !places.ContainsKey(id) && sites[id].Neighbors is { Length: <= MaxNeighborsPerSite } all ? all : At(id).OpenExits;
        internal IReadOnlyList<string> Targets(string id) =>
            !places.ContainsKey(id) && sites[id].Targets is { Length: <= MaxTargetsPerSite } all ? all : At(id).OpenTargets;

        // How many places are taken. Counting reads the lists as they are and doesn't open any.
        internal int ExitsInUse(string id) => places.TryGetValue(id, out var place) ? place.OpenExits.Count(n => !retired.Contains(n))
            : sites[id].Neighbors.Count(n => !retired.Contains(n) && !disconnected.Contains((id, n)));
        internal int TargetsInUse(string id) => places.TryGetValue(id, out var place) ? place.OpenTargets.Count
            : sites[id].Targets.Count(t => !detached.Contains(t));

        internal void AddExit(string id, string exit)
        {
            var place = At(id);
            if (place.Exits.Add(exit)) place.Grown = true;
            if (place.OpenExits.Count >= MaxNeighborsPerSite) place.OpenExits.RemoveAll(retired.Contains);
            Insert(place.OpenExits, exit);
        }

        internal void RemoveExit(string id, string exit) => At(id).OpenExits.Remove(exit);

        internal void AddTarget(string id, string target)
        {
            var place = At(id);
            if (place.Targets.Add(target)) place.Grown = true;
            Insert(place.OpenTargets, target);
        }

        internal void RemoveTarget(string id, string target) => At(id).OpenTargets.Remove(target);

        private static void Insert(List<string> sorted, string id) => sorted.Insert(~sorted.BinarySearch(id, StringComparer.Ordinal), id);

        internal void Finish()
        {
            foreach (var (id, place) in places)
            {
                if (!place.Grown) continue;
                sites[id] = sites[id] with
                {
                    Neighbors = [.. place.Exits.Order(StringComparer.Ordinal)], Targets = [.. place.Targets.Order(StringComparer.Ordinal)]
                };
                place.Grown = false;
            }
        }
    }

    // The map before the changes that are still listed. A long game folds a few changes again and again, and that must not copy or
    // sort the whole map. So the form for the save is only made when it's needed.
    private sealed class FoldedPast
    {
        private readonly HashSet<string> detached;
        private readonly Dictionary<(string, string), int> brokenAt;
        private readonly Dictionary<string, int> detachedAt;
        private FoldedHabitat? saved;

        internal FoldedPast(int through, Dictionary<string, Site> sites, HashSet<string> retired, HashSet<(string, string)> disconnected,
            Dictionary<(string, string), int> travel, Dictionary<(string, string), int> brokenAt, HashSet<string> detached, Dictionary<string, int> detachedAt)
        {
            Through = through;
            Sites = new(sites, StringComparer.Ordinal);
            Retired = new(retired, StringComparer.Ordinal);
            Disconnected = [.. disconnected];
            Travel = new(travel);
            this.brokenAt = new(brokenAt);
            this.detached = new(detached, StringComparer.Ordinal);
            this.detachedAt = new(detachedAt, StringComparer.Ordinal);
            Lists = new(Sites, Retired, Disconnected, this.detached);
        }

        internal int Through { get; private set; }
        internal Dictionary<string, Site> Sites { get; }
        internal HashSet<string> Retired { get; }
        internal HashSet<(string, string)> Disconnected { get; }
        internal Dictionary<(string, string), int> Travel { get; }
        internal MapLists Lists { get; }

        internal FoldedPast Copy()
        {
            Lists.Finish();
            return new(Through, Sites, Retired, Disconnected, Travel, brokenAt, detached, detachedAt);
        }

        // The running world has checked and made these changes already.
        internal void Fold(IEnumerable<HabitatChange> next)
        {
            foreach (var c in next)
            {
                ApplyHabitatChange(c, Sites, Retired, Disconnected, Travel, brokenAt, detached, detachedAt, Lists, checkRetireGuards: false, targetExists: null);
                Through = c.Revision;
            }
            saved = null;
        }

        // Always in the same order, so the same map is always saved the same.
        internal FoldedHabitat Saved()
        {
            if (saved != null) return saved;
            Lists.Finish();
            return saved = new(Through,
                Sites.Values.OrderBy(s => s.SiteId, StringComparer.Ordinal).ToArray(),
                Retired.Order(StringComparer.Ordinal).ToArray(),
                Disconnected.OrderBy(x => x.Item1, StringComparer.Ordinal).ThenBy(x => x.Item2, StringComparer.Ordinal)
                    .Select(x => new FoldedEdge(x.Item1, x.Item2)).ToArray(),
                Travel.OrderBy(kv => kv.Key.Item1, StringComparer.Ordinal).ThenBy(kv => kv.Key.Item2, StringComparer.Ordinal)
                    .Select(kv => new FoldedTravelCost(kv.Key.Item1, kv.Key.Item2, kv.Value)).ToArray(),
                brokenAt.OrderBy(kv => kv.Key.Item1, StringComparer.Ordinal).ThenBy(kv => kv.Key.Item2, StringComparer.Ordinal)
                    .Select(kv => new FoldedEdgeRevision(kv.Key.Item1, kv.Key.Item2, kv.Value)).ToArray(),
                detached.Order(StringComparer.Ordinal).ToArray(),
                detachedAt.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => new FoldedRevisionEntry(kv.Key, kv.Value)).ToArray());
        }
    }

    // The map at any revision that is still known. Stops are checked against it. It reads each change once and starts over
    // when changes have been folded.
    private sealed class MapPast(Habitat setup)
    {
        private readonly Dictionary<string, Site> first = setup.Sites.ToDictionary(s => s.SiteId, StringComparer.Ordinal);
        private readonly Dictionary<(string, string), List<HabitatChange>> roads = [];
        private readonly Dictionary<string, int> retired = new(StringComparer.Ordinal);
        private FoldedPast? map;
        private int through, read;

        internal void Read(FoldedPast? now, List<HabitatChange> changes)
        {
            if (!ReferenceEquals(map, now) || now != null && now.Through != through)
            {
                map = now;
                through = now?.Through ?? 0;
                read = 0;
                roads.Clear();
                retired.Clear();
            }
            for (; read < changes.Count; read++)
            {
                var c = changes[read];
                if (c.Kind == "retire") retired.TryAdd(c.SiteId, c.Revision);
                if (c.Kind is not ("connect" or "disconnect")) continue;
                if (!roads.TryGetValue((c.SiteId, c.Other!), out var all)) roads.Add((c.SiteId, c.Other!), all = []);
                all.Add(c);
            }
        }

        internal bool Retired(string site, int revision) =>
            map?.Retired.Contains(site) == true ? through <= revision : retired.TryGetValue(site, out int at) && at <= revision;

        internal bool Connected(string from, string to, int revision)
        {
            if (revision > 0)
            {
                if (LastChange(from, to, revision, any: true) is { } change) return change.Kind == "connect";
                if (map != null) return map.Sites.ContainsKey(from) && map.Lists.HasExit(from, to) && !map.Disconnected.Contains((from, to));
            }
            return first.TryGetValue(from, out var start) && Lists(start.Neighbors, to);
        }

        internal int Ticks(string from, string to, int revision) =>
            LastChange(from, to, revision, any: false)?.Cost ?? map?.Travel.GetValueOrDefault((from, to), 1) ?? 1;

        // A road can't be closed twice in a row, so the last opening is at most one step before the last change.
        private HabitatChange? LastChange(string from, string to, int revision, bool any)
        {
            if (!roads.TryGetValue((from, to), out var all)) return null;
            int low = 0, high = all.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (all[middle].Revision <= revision) low = middle + 1;
                else high = middle;
            }
            for (int i = low - 1; i >= 0; i--)
                if (any || all[i].Kind == "connect") return all[i];
            return null;
        }
    }
}
