#nullable enable

using SocietySim.Hosting;

/// <summary>
/// The rule itself, written down once more in the plainest way: look at every way there is. The one they like best has the least ticks and danger,
/// added up. If it's too slow or its worst place too dangerous, they take the first of the others that isn't, by its ticks and its worst place.
/// On random maps they have to go exactly there, step by step, whatever takes them there (#458).
/// </summary>
internal static partial class DangerOnTheWayContract
{
    private sealed record Fire(string[] Places, int Severity, long Until);

    private sealed class Map
    {
        internal const string Goal = "attic";
        internal readonly Dictionary<(string From, string To), int> Roads = [];
        internal readonly HashSet<string> Roofs = [];
        internal readonly List<Fire> Fires = [];
        /// <summary>A storm everywhere that has no roof.</summary>
        internal Fire? Storm;
        internal long Deadline = long.MaxValue;
        /// <summary>The highest severity that is surely worth it, less what the way costs.</summary>
        internal int Worth;
        /// <summary>When something worth more opens at home, for five ticks. The work takes two of them.</summary>
        internal long? Opens;
        internal const int WorthMore = 40;
        /// <summary>They have never seen the attic, so they don't know whether it has a roof.</summary>
        internal bool Unseen;
        /// <summary>Nobody lies down for a nap where there's any danger.</summary>
        internal bool Nap;
        internal bool TooClose { get; private set; }
        /// <summary>The way they like best didn't fit, but another one did.</summary>
        internal bool Other { get; private set; }

        internal string Text => string.Join(" ", Roads.Select(r => $"{r.Key.From}>{r.Key.To}:{r.Value}"));
        internal IEnumerable<string> Places => Roads.Keys.SelectMany(r => new[] { r.From, r.To }).Distinct();

        internal int Danger(string place, long tick)
        {
            int worst = Fires.Where(f => tick < f.Until && f.Places.Contains(place)).Select(f => f.Severity).DefaultIfEmpty(0).Max();
            return Storm is { } s && tick < s.Until && (!Roofs.Contains(place) || Unseen && place == Goal) ? Math.Max(worst, s.Severity) : worst;
        }

        private sealed record Way(string First, long Ticks, long Sum, long Worst);

        private List<Way> Ways(string from, long tick, string to = Goal)
        {
            var found = new List<Way>();
            void Walk(string at, string? first, long ticks, long sum, long worst, string[] been)
            {
                if (at == to) { found.Add(new(first!, ticks, sum, worst)); return; }
                foreach (var ((a, b), length) in Roads)
                {
                    if (a != at || been.Contains(b)) continue;
                    long danger = 200L * Danger(b, tick);
                    Walk(b, first ?? b, ticks + length, sum + danger, Math.Max(worst, danger), [.. been, b]);
                }
            }
            Walk(from, null, 0, 0, 0, [from]);
            return found;
        }

        internal long Longest => Ways("home", 0).Max(w => w.Ticks);

        /// <summary>Where they may go from here now. Empty if they stay. Several if ways are equally good.</summary>
        internal string[] Next(string from, long tick)
        {
            var ways = Ways(from, tick);
            // They come back the same way they'd go home from here, or another one that is worth it for what they do before.
            long atWorst = 0;
            var back = Opens == null ? [] : Ways(Goal, tick, "home").Where(w => w.Worst < 200L * WorthMore).ToList();
            if (Opens is { } then && from != "home")
            {
                var home = Ways(from, tick, "home").Where(w => tick + w.Ticks <= then + 3 && w.Worst < 200L * WorthMore).ToArray();
                atWorst = home.Length == 0 ? 0 : home.Min(w => w.Worst);
            }
            bool InTime(long there)
            {
                if (Opens is not { } opens) return true;
                if (there >= opens - 5 && there <= opens + 3) TooClose = true;
                var some = back.Where(b => b.Worst <= 200L * Worth || b.Worst <= atWorst).Select(b => there + 2 + b.Ticks).ToArray();
                if (some.Any(t => t >= opens - 4 && t <= opens + 8)) TooClose = true;
                return there < opens && some.Any(t => t < opens);
            }
            bool Fits(Way w)
            {
                if (tick + w.Ticks >= Deadline - 10 && tick + w.Ticks <= Deadline + 2) TooClose = true;
                return tick + w.Ticks < Deadline && w.Worst <= 200L * Worth && InTime(tick + w.Ticks);
            }
            static string[] Best(IEnumerable<Way> ways, Func<Way, long> cost)
            {
                var all = ways.ToArray();
                if (all.Length == 0) return [];
                var least = all.Min(w => (cost(w), w.Worst));
                return [.. all.Where(w => (cost(w), w.Worst) == least).Select(w => w.First).Distinct()];
            }
            if (ways.Count == 0 || Nap && Danger(Goal, tick) > 0) return [];
            var (cost, worst) = ways.Min(w => (w.Ticks + w.Sum, w.Worst));
            var liked = ways.Where(w => w.Ticks + w.Sum == cost && w.Worst == worst).ToArray();
            // If several are equally good, it's open which one they look at first.
            if (liked.Any(Fits) && liked.All(Fits)) return [.. liked.Select(w => w.First).Distinct()];
            var others = Best(ways.Where(Fits), w => w.Ticks + w.Worst);
            Other |= others.Length > 0 && !liked.Any(Fits);
            return liked.Any(Fits) ? [.. others.Concat(liked.Where(Fits).Select(w => w.First)).Distinct()] : others;
        }
    }

    // What takes them there, and by when at the latest. Without a deadline they get the number of ticks as well.
    private static readonly (string Name, bool Known, bool Deadline, Action<Land, int> Give, Func<Land, bool> Reached)[] Errands =
    [
        ("meal", true, false, (w, _) => w.Lose("food", 60), w => w.Did("act", "attic")),
        ("loan", true, false, (w, _) => Loan(w), w => w.Did("returnAsset", "attic")),
        ("job", true, true, (w, ticks) => w.Commit("job", 50, "attic", ticks: ticks), w => w.Done("job") != null),
        ("lead", false, true, (w, ticks) => w.Commit("job", 50, "attic", lead: true, ticks: ticks), w => w.Done("job") != null),
        ("order", true, true, (w, ticks) => Order(w, "torn", ticks), w => w.Did("deliver", "attic")),
        ("delivery", true, true, (w, ticks) => Order(w, "whole", ticks), w => w.Did("deliver", "attic")),
        ("ticket", true, true, Ticket, w => w.Did("deliver", "attic")),
        ("goal", true, true, (w, ticks) =>
        {
            // It counts ten times as much as other needs, but they don't need it.
            w.Game.DefineNeed(new("fame", 100, 0, 10));
            w.Game.DefineAction(new("perform", 1, "toy", 1, 1, [new("fame", 60)]));
            w.Game.AddNeed(new(Me, "fame", 80));
            Require(w.Game.SetAmbition(new(Me, "fame", 1, w.Now + ticks) { Rivals = [new("pay", w.Now + ticks)] }), "Setup: a goal.");
        }, w => w.Did("act", "attic")),
        ("nap", true, true, (w, ticks) =>
        {
            // A short one, so it's worth the same until shortly before the end.
            w.Game.DefineSustainedActivity(new("nap", 1, "attic", 1, 1, 3, [new("rest", 20)], WindowStart: w.Now, WindowEnd: w.Now + ticks, Importance: 50));
            w.Game.AddNeed(new(Me, "rest", 40));
        }, w => w.Did("sustainedStart", "attic")),
    ];

    // The same with something worth more at home later on. A nap doesn't look ahead yet (#429).
    private const string BeforeAJob = "meal job lead goal";

    private static void AnyMap(string root)
    {
        int seeds = int.TryParse(Environment.GetEnvironmentVariable("DANGER_MAPS"), out int n) ? n : 150;
        int first = int.TryParse(Environment.GetEnvironmentVariable("DANGER_FROM"), out int f) ? f : 0;
        Parallel.ForEach(Errands.Select(e => (e, false)).Concat(Errands.Where(e => BeforeAJob.Split(' ').Contains(e.Name)).Select(e => (e, true))), new() { MaxDegreeOfParallelism = 4 }, which =>
        {
            var (errand, later) = which;
            // How much danger it's worth, on the shortest way.
            int worth = 0;
            for (int step = 32; step > 0; step /= 2)
            {
                using var land = new Land(Path.Combine(root, $"map-{errand.Name}-{later}-worth-{worth + step}.sim"), Row, execution: By(errand.Name), more: "toy-attic");
                land.Learn(errand.Known ? ["hall", "attic"] : ["hall"]);
                land.Report(worth + step, 4_000);
                errand.Give(land, 3_000);
                land.To(land.Now + 40);
                if (errand.Reached(land)) worth += step;
            }
            Require(worth is > 10 and < 63, $"Setup: {errand.Name} is worth severity {worth}.");
            int used = 0, detours = 0, stayed = 0;
            for (int seed = first; seed < first + seeds; seed++)
            {
                string? went = OnMap(root, errand.Name, errand.Known, errand.Deadline, errand.Give, errand.Reached, worth, seed, later, out int other);
                if (went == null) continue;
                used++;
                detours += other;
                if (went == "") stayed++;
            }
            if (first == 0 && seeds >= 150) Require(used >= seeds / 3 && detours > 0 && stayed > 0, $"{errand.Name}, something later {later}: {used} of {seeds} maps, {detours} with another way than the best, {stayed} where they stayed.");
        });
    }

    // Null if the map doesn't work for this.
    private static string? OnMap(string root, string name, bool known, bool deadline, Action<Land, int> give, Func<Land, bool> reached, int worth, int seed, bool later, out int other)
    {
        other = 0;
        var random = new Random(seed * 7919 + (later ? 14 : 13));
        string[] places = ["home", "a", "b", "c", "d", Map.Goal];
        var map = new Map { Unseen = !known, Nap = name == "nap" };
        // A bit of everything, only a storm with roofs here and there, so little danger that long roads count as much, or a few ways side by side.
        int style = random.Next(4);
        // Without a deadline only the danger can be against the way they like best: one place that's too much, against several that are just worth it.
        bool several = style == 3 && !deadline && random.Next(2) == 0;
        bool far = style == 2 || random.Next(2) == 0;
        for (int i = 0; style == 3 && i < 4; i++)
        {
            // Each place in between is on a way of its own or follows the last one.
            void Road(string from, string to) => map.Roads[(from, to)] = map.Roads[(to, from)] = 1 + random.Next(random.Next(2) == 0 ? 10 : 300);
            if (several ? i > 1 : i > 0 && random.Next(3) == 0) Road(places[i], places[i + 1]);
            else
            {
                if (i > 0) Road(places[i], Map.Goal);
                Road("home", places[i + 1]);
            }
            if (i == 3) Road("d", Map.Goal);
        }
        for (int i = 0; style != 3 && i <  places.Length; i++)
            for (int j = i + 1; j < places.Length; j++)
            {
                if (random.Next(100) >= 55 || i == 0 && j == places.Length - 1 && random.Next(3) > 0) continue;
                int length = far && random.Next(style == 2 ? 2 : 5) == 0 ? 100 + random.Next(300) : 1 + random.Next(9);
                map.Roads[(places[i], places[j])] = map.Roads[(places[j], places[i])] = length;
            }
        bool Leads(string from, string to, bool through)
        {
            var seen = new HashSet<string> { from };
            var open = new Queue<string>([from]);
            while (open.TryDequeue(out var at))
                foreach (var (a, b) in map.Roads.Keys)
                    if (a == at && (through || at != Map.Goal) && seen.Add(b)) open.Enqueue(b);
            return seen.Contains(to);
        }
        if (places.Any(p => !Leads("home", p, false))) return null;
        // Each tick on the way costs them one, so a long one is worth less danger.
        map.Worth = worth - 1 - (int)(map.Longest / 200);

        using var land = new Land(Path.Combine(root, $"map-{name}-{later}-{seed}.sim"), map.Text, execution: By(name), more: "toy-attic");
        foreach (string p in places.Where((p, i) => i == 0 || random.Next(3) == 0))
        {
            map.Roofs.Add(p);
            land.Change("shelter", p);
        }
        string[] visit = [.. places.Skip(1).Where(p => known || p != Map.Goal)];
        foreach (string place in visit)
        {
            if (land.Mind.Sightings.Any(s => s.SiteId == place)) continue;
            string id = $"see-{place}";
            land.Commit(id, 100, place, lead: true, action: "look");
            for (int i = 0; i < 400 && land.Done(id) == null; i++) land.To(land.Now + 5, jump: true);
        }
        for (int i = 0; i < 400 && land.Mind is not { Place: "home", Step: null }; i++) land.To(land.Now + 5, jump: true);
        // They look around at home once more, so nothing is left to do.
        if (land.Mind is not { Place: "home", Step: null } || visit.Any(p => land.Mind.Sightings.All(s => s.SiteId != p)) || !known && land.Mind.Sightings.Any(s => s.SiteId == Map.Goal)) return null;
        land.Log.Clear();

        long start = land.Now;
        // Tiny, just worth it, or just too much. So the sum of several can be more than one that's too much.
        int Severity() => style == 2 ? 1 + random.Next(3) : style == 3 && random.Next(2) == 0 ? 1 + random.Next(map.Worth) : random.Next(4) switch { 0 => 1 + random.Next(3), 1 => worth + 2 + random.Next(random.Next(3) == 0 ? 30 : 6), _ => Math.Max(1, map.Worth - random.Next(4)) };
        long Until() => start + (random.Next(3) == 0 ? 5 + random.Next(40) : 5_000);
        for (int i = 0; i < 6; i++)
        {
            // One for each place, and one for several.
            string[] at = i < 5 ? [places[i + 1]] : [.. places.Skip(1).Where(_ => random.Next(3) == 0).Order(StringComparer.Ordinal)];
            if (at.Length == 0 || style == 1 || style != 3 && random.Next(4) == 0 || i >= 4 && random.Next(style == 3 ? 4 : 2) == 0) continue;
            var fire = new Fire(at, !several || i > 3 ? Severity() : i == 0 ? worth + 2 + random.Next(6) : Math.Max(1, map.Worth - random.Next(4)), Until());
            map.Fires.Add(fire);
            Require(land.Game.ReportHazard(new($"fire-{i}", "site", fire.Severity, "fire", start, fire.Until, 1, "watch", at)), "Setup: danger.");
        }
        if (style == 1 || random.Next(4) == 0)
        {
            map.Storm = new([], 1 + random.Next(style == 1 ? map.Worth : 4), Until());
            Require(land.Game.ReportHazard(new("storm", "global", map.Storm.Severity, "storm", start, map.Storm.Until, 1, "sky")), "Setup: a storm.");
        }
        // Then nothing else has to be done by a certain time.
        deadline &= !later;
        int ticks = deadline ? 20 + random.Next(random.Next(2) == 0 ? 60 : 700) : 2_000;
        if (deadline) map.Deadline = start + ticks;
        give(land, ticks);
        long end = start + Math.Min(ticks, 1_200);
        if (later)
        {
            int wait = 8 + random.Next(random.Next(2) == 0 ? 40 : 900);
            land.Commit("back", 90, "home", ticks: 5, wait: wait);
            map.Opens = end = start + wait;
        }
        while (land.Now < end && !land.Did("arrived", Map.Goal)) land.To(land.Now + 1);

        bool arrivedThere = land.Did("arrived", Map.Goal);
        if (later) land.To(end + 5);

        // Go along with them and look at every choice.
        string place2 = "home";
        long now = start;
        var arrivals = land.Log.Where(e => e.ActorId == Me && e.Kind == "arrived" && e.Tick <= end).ToArray();
        string What() => $"{name}, map {seed}, worth {map.Worth}, by {(deadline ? map.Deadline : 0)}, at home by {map.Opens}, start {start}, at {place2} at {now}\n  {map.Text}\n  fires {string.Join(" ", map.Fires.Select(f => $"{string.Join("+", f.Places)}:{f.Severity}<{f.Until}"))} storm {map.Storm?.Severity}<{map.Storm?.Until} roofs {string.Join(" ", map.Roofs)}\n  {land}";
        foreach (var arrived in arrivals)
        {
            long left = arrived.Tick - map.Roads[(place2, arrived.SiteId!)];
            Require(left >= now, $"Setup: they can't have walked that fast. {What()}");
            // Until then they had no reason to leave. Nobody tells them that there's a bed now, so they notice when they next look around.
            long since = Enumerable.Range((int)now, (int)(left - now)).Where(t => map.Next(place2, t).Length > 0).Select(t => (long)t).Append(left).Min();
            if (map.TooClose) return null;
            Require(left - since <= (map.Nap ? 16 : 1), $"They should have gone to {string.Join(" or ", map.Next(place2, since))} at {since}. {What()}");
            var next = map.Next(place2, left);
            if (map.TooClose) return null;
            Require(next.Contains(arrived.SiteId), $"They went to {arrived.SiteId} at {left}, not to {(next.Length == 0 ? "nowhere" : string.Join(" or ", next))}. {What()}");
            (place2, now) = (arrived.SiteId!, arrived.Tick);
            if (place2 == Map.Goal) break;
        }
        if (place2 != Map.Goal)
            for (long t = now + 1; t < (later ? end : end - 400); t++)
            {
                var next = map.Next(place2, t);
                if (map.TooClose) return null;
                Require(next.Length == 0, $"They should have gone to {string.Join(" or ", next)} at {t}. {What()}");
            }
        Require(!later || arrivedThere && place2 != Map.Goal || land.Done("back") != null, $"They must be home in time. {What()}");
        other = map.Other ? 1 : 0;
        return string.Join(" ", arrivals.Select(a => a.SiteId));
    }
}
