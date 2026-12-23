namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    // A site's lists are sorted and only grow. After years a busy place holds many thousands, so nothing may search them one by one.
    private static bool Lists(string[] sorted, string id) => Array.BinarySearch(sorted, id, StringComparer.Ordinal) >= 0;

    private static string[] Insert(string[] sorted, string id)
    {
        int at = ~Array.BinarySearch(sorted, id, StringComparer.Ordinal);
        var longer = new string[sorted.Length + 1];
        Array.Copy(sorted, longer, at);
        longer[at] = id;
        Array.Copy(sorted, at, longer, at + 1, sorted.Length - at);
        return longer;
    }

    // Many changes in a row would copy and count the lists of a busy place every time. Until Finish, this holds them as
    // sets and keeps count. The lists in the sites themselves are out of date until then.
    private sealed class MapWork(Dictionary<string, Site> sites, HashSet<string> retired, HashSet<string> detached)
    {
        private sealed class Place
        {
            internal required HashSet<string> Exits, Targets;
            internal int OpenExits, OpenTargets;
            internal bool Grown;
        }

        private readonly Dictionary<string, Place> places = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Place>> leadingTo = new(StringComparer.Ordinal);

        private Place At(string id)
        {
            if (places.TryGetValue(id, out var place)) return place;
            var site = sites[id];
            place = new()
            {
                Exits = new(site.Neighbors, StringComparer.Ordinal), Targets = new(site.Targets, StringComparer.Ordinal),
                OpenExits = ExitsInUse(site, retired), OpenTargets = TargetsInUse(site, detached)
            };
            foreach (string exit in place.Exits) LeadsTo(exit, place);
            places.Add(id, place);
            return place;
        }

        private void LeadsTo(string exit, Place from)
        {
            if (!leadingTo.TryGetValue(exit, out var all)) leadingTo.Add(exit, all = []);
            all.Add(from);
        }

        internal bool HasExit(string id, string exit) => At(id).Exits.Contains(exit);
        internal bool HasTarget(string id, string target) => At(id).Targets.Contains(target);
        internal int OpenExits(string id) => At(id).OpenExits;
        internal int OpenTargets(string id) => At(id).OpenTargets;

        internal void AddExit(string id, string exit)
        {
            var place = At(id);
            place.Exits.Add(exit);
            place.OpenExits++;
            place.Grown = true;
            LeadsTo(exit, place);
        }

        internal void AddTarget(string id, string target)
        {
            var place = At(id);
            place.Targets.Add(target);
            place.OpenTargets++;
            place.Grown = true;
        }

        internal void Detached(string id) => At(id).OpenTargets--;
        internal void Reattached(string id) => At(id).OpenTargets++;

        internal void Retired(string id)
        {
            if (leadingTo.TryGetValue(id, out var all))
                foreach (var place in all) place.OpenExits--;
        }

        internal void Finish()
        {
            foreach (var (id, place) in places)
                if (place.Grown)
                    sites[id] = sites[id] with
                    {
                        Neighbors = [.. place.Exits.Order(StringComparer.Ordinal)], Targets = [.. place.Targets.Order(StringComparer.Ordinal)]
                    };
        }
    }

    // The map at any revision that is still known. Stops are checked against it. It reads each change once and starts over
    // when changes have been folded.
    private sealed class MapPast(Habitat setup)
    {
        private readonly Dictionary<string, Site> first = setup.Sites.ToDictionary(s => s.SiteId, StringComparer.Ordinal);
        private readonly Dictionary<string, Site> folded = new(StringComparer.Ordinal);
        private readonly HashSet<(string, string)> closed = [];
        private readonly Dictionary<(string, string), int> ticks = [];
        private readonly Dictionary<(string, string), List<HabitatChange>> roads = [];
        private readonly Dictionary<string, int> retired = new(StringComparer.Ordinal);
        private FoldedHabitat? map;
        private int read;

        internal void Read(FoldedHabitat? now, List<HabitatChange> changes)
        {
            if (!ReferenceEquals(map, now))
            {
                map = now;
                read = 0;
                folded.Clear();
                closed.Clear();
                ticks.Clear();
                roads.Clear();
                retired.Clear();
                foreach (var site in now?.Sites ?? []) folded.Add(site.SiteId, site);
                foreach (var road in now?.Disconnected ?? []) closed.Add((road.From, road.To));
                foreach (var road in now?.TravelCosts ?? []) ticks.Add((road.From, road.To), road.Ticks);
                foreach (string site in now?.RetiredSites ?? []) retired.Add(site, now!.FoldedThroughRevision);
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

        internal bool Retired(string site, int revision) => retired.TryGetValue(site, out int at) && at <= revision;

        internal bool Connected(string from, string to, int revision)
        {
            if (revision > 0)
            {
                if (LastChange(from, to, revision, any: true) is { } change) return change.Kind == "connect";
                if (map != null) return folded.TryGetValue(from, out var site) && Lists(site.Neighbors, to) && !closed.Contains((from, to));
            }
            return first.TryGetValue(from, out var start) && Lists(start.Neighbors, to);
        }

        internal int Ticks(string from, string to, int revision) =>
            LastChange(from, to, revision, any: false)?.Cost ?? (ticks.TryGetValue((from, to), out int cost) ? cost : 1);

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
