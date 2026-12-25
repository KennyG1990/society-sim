#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>A storm that lasts longer than they remember places. Whoever can get to a roof gets there, and nobody walks in circles (#495, #498).</summary>
internal static partial class DangerOnTheWayContract
{
    private static void Storm(Land land, string id = "storm", int severity = 50, int revision = 1, int? lasts = null, bool active = true) =>
        Require(land.Game.ReportHazard(new(id, "global", severity, "rain", land.Now, land.Now + lasts, revision, "watch", null, active)), "Setup: storm.");

    private static string Walks(Land land, long from) => string.Join(" ", land.Log.Where(e => e.Kind == "arrived" && e.Tick >= from).Select(e => $"{e.Tick - from}:{e.SiteId}"));

    private static void Roof(Land land, string place, string what) =>
        Require(land.Mind is { Step: null, Shelter.Status: "sheltered" } m && m.Place == place && m.Looked == null, $"{what}: they get to the roof at {place}. They're at {land.Mind.Place}, {JsonSerializer.Serialize(land.Mind.Shelter)}. {land}");

    // Opening a save takes much longer than a tick, so it isn't done after every one.
    private static void Go(Land land, long tick, bool reopen)
    {
        while (land.Now < tick) land.To(reopen ? Math.Min(tick, land.Now + 7) : tick, reopen, jump: reopen);
    }

    private static void LongStorm(string root)
    {
        string Slot() => Path.Combine(root, $"long-{Guid.NewGuid():N}.sim");
        // All kinds at the same time.
        Parallel.ForEach(new[] { "sim", "host" }.SelectMany(e => new[] { (e, false), (e, true) }), kind =>
            {
                var (execution, reopen) = kind;
                string how = $"{execution}, reopened {reopen}";
                // Their own house burns for longer than they remember it. Then they are one step or two from it, or on a longer road.
                foreach (string roads in new[] { "home-hall:1", "home-hall:1 hall-yard:1", "home-hall:30 hall-yard:30 yard-gate:30" })
                    foreach (int fire in new[] { 50, 150, 250 })
                    {
                        using var land = new Land(Slot(), roads, execution: execution, retention: 100);
                        land.Change("shelter", "home");
                        long from = land.Now;
                        Storm(land);
                        Require(land.Game.ReportHazard(new("fire", "site", 60, "fire", from, from + fire, 1, "watch", ["home"])), "Setup: fire.");
                        Go(land, from + fire, reopen);
                        Require(land.Mind.Place != "home", $"Setup: they got out. {land}");
                        Go(land, from + fire + 200, reopen);
                        Roof(land, "home", $"{how}, {roads}, a fire for {fire} ticks");
                    }

                // They have forgotten the hall by the time they've seen the mill, and the shed is behind it.
                foreach (string roads in new[] { "home-hall:1 hall-barn:60 barn-mill:60 hall-shed:70", "home-hall:1 hall-barn:60 barn-mill:60 mill-well:60 hall-shed:200", "home-hall:1 hall-barn:110 barn-mill:110 hall-shed:120" })
                    foreach (string? roof in new[] { "shed", null })
                    {
                        using var land = new Land(Slot(), roads, execution: execution, retention: 100);
                        if (roof != null) land.Change("shelter", roof);
                        long from = land.Now;
                        Storm(land);
                        Go(land, from + 900, reopen);
                        if (roof != null) Roof(land, roof, $"{how}, {roads}");
                        else Require(land.Mind.Shelter is { Status: "blocked", Roads.Length: > 0 } && !Walks(land, from + 700).Contains(':'), $"{how}, {roads}: without a roof they stop when they've seen everything. {Walks(land, from)}");
                    }

                // Another storm after everything was over. They walk to the last place from tick 7 to 17, or they have been there for a while.
                foreach (string next in new[] { "storm", "hail" })
                    foreach (int ends in new[] { 8, 12, 30 })
                        foreach (bool runsOut in new[] { false, true })
                        {
                            using var land = new Land(Slot(), "home-hall:1 hall-attic:1 attic-loft:1 home-shed:1 shed-cellar:10", execution: execution);
                            land.Learn("hall", "attic", "shed");
                            long from = land.Now;
                            Storm(land, lasts: runsOut ? ends : null);
                            Go(land, from + ends, reopen);
                            if (!runsOut) Storm(land, revision: 2, active: false);
                            Go(land, from + ends + 1, reopen);
                            int before = land.Log.Count(e => e.Kind == "arrived");
                            Storm(land, next, revision: next == "storm" ? 3 : 1);
                            Go(land, from + 100, reopen);
                            string walks = Walks(land, from);
                            Require(new[] { "home", "hall", "attic", "loft", "shed", "cellar" }.All(p => land.Log.Skip(before).Any(e => e.Kind == "arrived" && e.SiteId == p)), $"{how}, {next} after {ends} ticks, runs out {runsOut}: they look everywhere again. {walks}");
                        }

                // While one of two storms goes on, nothing they know about roofs has changed. That's so for whoever is on the way, too.
                foreach (int ends in new[] { 5, 8, 40 })
                    foreach (bool stronger in new[] { false, true })
                    {
                        using var land = new Land(Slot(), "home-hall:1 hall-attic:1 attic-loft:1 home-shed:1 shed-cellar:10", execution: execution);
                        land.Learn("hall", "attic", "shed");
                        long from = land.Now;
                        Storm(land);
                        Storm(land, "hail", stronger ? 60 : 40, lasts: ends);
                        Go(land, from + 100, reopen);
                        Require(Walks(land, from) == "1:hall 2:attic 3:loft 4:attic 5:hall 6:home 7:shed 17:cellar", $"{how}, hail for {ends} ticks, stronger {stronger}: they look once. {Walks(land, from)}");
                    }

                // They go out to eat when they're hungry enough. That's no reason to look at the same places again.
                {
                    using var land = new Land(Slot(), "home-hall:1 hall-attic:1 home-shed:1 shed-cellar:1", pantries: "home", execution: execution);
                    land.Learn("hall", "attic", "shed");
                    long from = land.Now;
                    Storm(land, severity: 20);
                    Go(land, from + 20, reopen);
                    string once = Walks(land, from);
                    Require(land.Mind is { Place: "cellar", Shelter: { Status: "blocked", CheckedSites.Length: 5 }, Looked: null }, $"Setup: they've looked everywhere. {once}");
                    land.Lose("food", 80);
                    Go(land, from + 60, reopen);
                    Require(land.Did("act", "home") && Walks(land, from) is var walks && walks.StartsWith(once) && walks[once.Length..].Count(c => c == ':') == 2, $"{how}: they eat at home and don't look again. {land}");
                }

                // That's so for whatever they go out for. In a storm of 17 a meal is still worth it. Nobody lies down for a nap in a storm.
                foreach (var reason in Reasons.Where(r => r.Known && r.Name != "nap" && (execution == "host" || By(r.Name) == "sim")))
                {
                    using var land = new Land(Slot(), "home-hall:1 hall-attic:1 home-shed:1 shed-cellar:1", execution: execution, more: "toy-attic");
                    land.Learn("hall", "attic", "shed");
                    long from = land.Now;
                    Storm(land, severity: 10);
                    Go(land, from + 20, reopen);
                    Require(land.Mind is { Place: "cellar", Shelter: { Status: "blocked", CheckedSites.Length: 5 } }, $"Setup: they've looked everywhere. {land}");
                    string once = Walks(land, from);
                    // The joy they have left isn't worth a storm, but without any it is.
                    if (reason.Name == "goal") Goal(land, 0); else reason.Give(land);
                    Go(land, from + 80, reopen);
                    string then = string.Join(' ', Walks(land, from)[once.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Split(':')[1]));
                    Require(reason.Reached(land) && then == "shed home hall attic", $"{how}, {reason.Name}: they go there and don't look again. {then}. {land}");
                }
            });

        // More places than any list held before. The roof is near the end.
        foreach (var (places, roof) in new[] { (100, 80), (400, 390) })
        {
            using var land = new Land(Slot(), string.Join(' ', Enumerable.Range(0, places).Select(i => $"{(i == 0 ? "home" : $"p{i:000}")}-p{i + 1:000}:1")), retention: 100);
            land.Change("shelter", $"p{roof:000}");
            long from = land.Now;
            Storm(land);
            land.To(from + roof + 5);
            Roof(land, $"p{roof:000}", $"{places} places");
        }

        // A meal and a roof on different sides, and a storm that's strong and weak in turn. They get to one of them soon, and when they're hungry enough also to the other.
        // Nobody leaves a roof in a storm to look for a meal somewhere they've never been.
        foreach (string roads in new[] { "home-hall:1 hall-attic:1 attic-barn:1 home-shed:1 shed-cellar:1", "home-shed:1 shed-attic:1 attic-barn:1 home-hall:1 hall-cellar:1" })
            foreach (var (first, decay, told) in new[] { (10, 0, false), (30, 0, false), (10, 1, false), (30, 1, false), (10, 0, true), (30, 0, true), (10, 1, true), (30, 1, true) })
            {
                using var land = new Land(Slot(), roads, pantries: "barn", food: 40, decay: decay, retention: 100);
                if (told) land.Learn("barn");
                land.Change("shelter", "cellar");
                long from = land.Now;
                for (int i = 0; i < 100; i++)
                {
                    Storm(land, severity: i % 2 == 0 ? first : 40 - first, revision: i + 1);
                    land.To(from + i + 1);
                }
                bool ate = land.Did("act", "barn"), dry = land.Did("arrived", "cellar");
                bool knows = told || land.Did("arrived", "barn");
                Require(decay == 0 ? ate || dry : dry && ate == knows, $"{roads}, {first} first, {decay} hungrier each tick, told {told}: a meal and a roof. {land}");
                Require(land.Log.Count(e => e.Kind == "arrived" && e.Tick <= from + 20 && e.SiteId == "attic") <= 3, $"{roads}, {first} first: they don't turn back and forth. {land}");
            }
    }

    // On any map, however long the roads are and however little they remember: if there's a way to a roof, they get there. If there's none, they
    // see every place and stay at the last one.
    private static void AnyMapInALongStorm(string root)
    {
        int worlds = int.Parse(Environment.GetEnvironmentVariable("STORMS") ?? "120"), found = 0, forgot = 0;
        Parallel.For(0, worlds, seed =>
        {
            var random = new Random(seed);
            string[] places = ["home", .. Enumerable.Range(1, 3 + random.Next(9)).Select(i => $"p{i}")];
            int longest = random.Next(3) switch { 0 => 5, 1 => 20, _ => 60 }, retention = random.Next(3) == 0 ? 30 : 100;
            var roads = Enumerable.Range(1, places.Length - 1).Select(i => (From: i, To: random.Next(i)))
                .Concat(Enumerable.Range(0, random.Next(4)).Select(_ => (From: random.Next(places.Length), To: random.Next(places.Length)))).Where(r => r.From != r.To)
                .DistinctBy(r => (Math.Min(r.From, r.To), Math.Max(r.From, r.To))).Select(r => $"{places[r.From]}-{places[r.To]}:{1 + random.Next(longest)}").ToArray();
            string[] roofs = [.. places.Skip(1).Where(_ => random.Next(3) == 0).Take(random.Next(3))];
            using var land = new Land(Path.Combine(root, $"anylong-{seed}.sim"), string.Join(' ', roads), execution: random.Next(2) == 0 ? "sim" : "host", retention: retention);
            foreach (string roof in roofs) land.Change("shelter", roof);
            long from = land.Now, end = 40L * places.Length * longest;
            Storm(land);
            int revision = 1;
            bool noted = false;
            for (long i = 0; i < end; i += 1 + random.Next(200))
            {
                if (random.Next(3) == 0) Storm(land, severity: 1 + random.Next(100), revision: ++revision);
                land.To(Math.Min(from + end, from + i), reopen: random.Next(20) == 0, jump: true);
                noted |= land.Mind.Shelter?.Roads != null;
            }
            land.To(from + end, jump: true);
            string world = $"World {seed}: {string.Join(' ', roads)}, roofs {string.Join(' ', roofs)}, they remember {retention} ticks. {Walks(land, from)}";
            if (roofs.Length > 0) Require(roofs.Contains(land.Mind.Place) && land.Mind.Step == null, $"They never get to a roof. {world}");
            else
            {
                Require(places.Skip(1).All(p => land.Did("arrived", p)), $"They haven't looked everywhere. {world}");
                Require(land.Mind is { Step: null, Shelter.Status: "blocked" } && land.Log.Last(e => e.Kind == "arrived").Tick < from + end / 2, $"They don't stop. {world}");
            }
            if (roofs.Length > 0) Interlocked.Increment(ref found);
            if (noted) Interlocked.Increment(ref forgot);
        });
        Require(found > worlds / 4 && found < worlds && forgot > worlds / 8, $"Setup: {found} of {worlds} have a roof, in {forgot} they'd forget something.");
    }

    /// <summary>A plain second record of where they have looked, next to the one in the engine. They're compared after every tick.</summary>
    private static void WhereTheyLooked(string root)
    {
        int worlds = int.Parse(Environment.GetEnvironmentVariable("STORMS") ?? "160"), first = int.Parse(Environment.GetEnvironmentVariable("FIRSTSTORM") ?? "0");
        int kept = 0, forgot = 0, wentOut = 0, unclear = 0;
        Parallel.For(first, first + worlds, seed =>
        {
            var random = new Random(seed);
            string[] places = ["home", .. Enumerable.Range(1, 3 + random.Next(6)).Select(i => $"p{i}")];
            int longest = random.Next(3) switch { 0 => 2, 1 => 6, _ => 25 };
            var roads = Enumerable.Range(1, places.Length - 1).Select(i => (From: places[i], To: places[random.Next(i)], Ticks: 1 + random.Next(longest))).ToArray();
            string[] pantries = [.. places.Where(_ => random.Next(3) == 0)];
            using var land = new Land(Path.Combine(root, $"looked-{seed}.sim"), string.Join(' ', roads.Select(r => $"{r.From}-{r.To}:{r.Ticks}")), pantries: string.Join(' ', pantries),
                food: 30 + random.Next(71), decay: random.Next(3), execution: random.Next(2) == 0 ? "sim" : "host", retention: random.Next(3) == 0 ? 200 : 20 + random.Next(40), forgetsStorms: random.Next(2) == 0);
            var exits = places.ToDictionary(p => p, p => roads.Where(r => r.From == p || r.To == p).Select(r => (To: r.From == p ? r.To : r.From, r.Ticks)).OrderBy(e => e.To, StringComparer.Ordinal).ToArray());
            var roofs = new HashSet<string>();
            var storms = new Dictionary<string, (int Revision, long? Until, bool On)>();
            var looked = new SortedSet<string>(StringComparer.Ordinal);
            var seenRoofs = new HashSet<string>();
            // They're looking for a roof, and that was the last thing they decided.
            bool searching = false, lately = false;
            // Where they've set off for, and how strong the strongest storm was since.
            string? aim = null;
            long held = 0;
            var strong = new Dictionary<string, int>();
            long Strongest() => storms.Where(s => s.Value.On && (s.Value.Until == null || land.Now < s.Value.Until)).Max(s => strong[s.Key]) * 200L;
            void Forget()
            {
                looked.Clear();
                seenRoofs.Clear();
                searching = false;
            }
            long fire = 0, turns = -1;
            string last = "", burning = "";
            bool Storming() => storms.Values.Any(s => s.On && (s.Until == null || land.Now < s.Until));
            void Compare(string what)
            {
                var m = land.Mind;
                long now = land.Now;
                if (m.Turns != turns)
                {
                    // They've thought about it. More than once in one tick, only the last time is known.
                    bool sure = m.Turns <= turns + 1;
                    bool shelter = m.Shelter != null && m.Choice is { Reason: "shelter" or "shelterBlocked" } choice && choice.Tick == now;
                    // Under a roof they know enough.
                    if (m.Shelter?.Status == "sheltered" || Storming() && roofs.Contains(m.Place) && !(now < fire && burning == m.Place)) Forget();
                    else if (shelter || searching && lately)
                    {
                        searching = true;
                        if (!roofs.Contains(m.Place)) looked.Add(m.Place);
                    }
                    else if (!sure && Storming() && (m.Shelter ?? m.Looked)?.CheckedSites?.Contains(m.Place) == true && looked.Add(m.Place)) Interlocked.Increment(ref unclear);
                    // On the way to something else, they've given up the place they were going to. That must be worth more than the storm was.
                    bool walks = m.Step is { ActionId: null };
                    if (!Storming()) (aim, held) = (m.Shelter is { Status: "seeking" } from ? from.TargetSiteId : null, 0);
                    else if (!sure) (aim, held) = ((m.Shelter ?? m.Looked) is { Status: "seeking" } now2 ? now2.TargetSiteId : null, (m.Shelter ?? m.Looked)?.Worth ?? 0);
                    else if (m.Shelter is { Status: "seeking" } to && shelter) (aim, held) = (to.TargetSiteId, Math.Max(Strongest(), aim == m.Place ? 0 : held));
                    else if (walks || m.Shelter != null || aim == m.Place)
                    {
                        if (walks && aim != null && aim != m.Place && !roofs.Contains(m.Place) && m.Choice is { Value: not null } reason && reason.Tick == now) Require(reason.Value > held, $"World {seed}, tick {now}, {what}: they turn around for something that's worth {reason.Value}, although it was {held} when they set off. {Now()}");
                        (aim, held) = (null, 0);
                    }
                    if (!Storming()) Require(m.Looked == null && m.Shelter?.Roads == null && (m.Shelter == null || now < fire), $"World {seed}, tick {now}, {what}: the storm is over. {Now()}");
                    turns = m.Turns;
                    lately = shelter;
                }
                // The storm they were hiding from is over, but another one goes on.
                else if (lately && m.Looked != null)
                {
                    if (!roofs.Contains(m.Place)) looked.Add(m.Place);
                    lately = false;
                }
                string Now() => $"{JsonSerializer.Serialize(new { m.Place, m.Shelter, m.Looked, m.Choice, Step = m.Step?.Purpose, Seen = m.Sightings.Select(s => $"{s.SiteId} {s.Tick}") })}, my list {string.Join(' ', looked)}. {last} | {land}";
                Require(m.Shelter == null || m.Looked == null, $"World {seed}, tick {now}, {what}: two lists. {Now()}");
                if (!Storming()) return;
                var list = m.Shelter ?? m.Looked;
                Require(list?.CheckedSites != null == searching, $"World {seed}, tick {now}, {what}: searching {searching}. {Now()}");
                Require(((list?.Status == "seeking" ? list.TargetSiteId : null), list?.Worth ?? 0) == (aim, held), $"World {seed}, tick {now}, {what}: they're going to {aim}, {held}. {Now()}");
                Require((list?.CheckedSites ?? []).SequenceEqual(looked), $"World {seed}, tick {now}, {what}: another list of places. {Now()}");
                var known = list?.Roads ?? [];
                Require(known.All(r => r.SiteId != m.Place && m.Sightings.All(s => s.SiteId != r.SiteId) && (seenRoofs.Contains(r.SiteId) ? r.Sheltered == true : looked.Contains(r.SiteId) && r.Sheltered == null)), $"World {seed}, tick {now}, {what}: roads they don't need. {Now()}");
                if (searching) seenRoofs.UnionWith(m.Sightings.Where(s => s.Sheltered == true).Select(s => s.SiteId));
                Require(looked.Concat(seenRoofs).All(p => p == m.Place || m.Sightings.Any(s => s.SiteId == p) || known.Any(r => r.SiteId == p)), $"World {seed}, tick {now}, {what}: they've forgotten the roads at a place on their list. {Now()}");
                foreach (var r in known)
                    Require(r.Exits.Order(StringComparer.Ordinal).Select(x => (x, r.Costs?.FirstOrDefault(c => c.To == x)?.Ticks ?? 1)).SequenceEqual(exits[r.SiteId]), $"World {seed}, tick {now}, {what}: other roads at {r.SiteId}. {Now()}");
                if (known.Length > 0) Interlocked.Increment(ref forgot);
                if (m.Looked != null) Interlocked.Increment(ref kept);
                if (m.Looked != null && known.Length > 0) Interlocked.Increment(ref wentOut);
            }
            void Do(string what, Action act)
            {
                last = $"{last} {land.Now}:{what}";
                if (last.Length > 400) last = last[^400..];
                act();
                Compare(what);
                Settle();
            }
            // Once the host has said that they've arrived, they think about it in the same tick.
            void Settle()
            {
                long before;
                do
                {
                    before = land.Mind.Turns;
                    land.Once(land.Now);
                    Compare("then");
                } while (land.Mind.Turns != before);
            }
            Compare("start");
            for (int i = 0; i < 400; i++)
            {
                if (random.Next(20) == 0)
                {
                    string id = random.Next(3) == 0 ? "hail" : "storm";
                    storms.TryGetValue(id, out var before);
                    bool on = !before.On || random.Next(3) > 0;
                    int? lasts = random.Next(3) == 0 ? 1 + random.Next(40) : null;
                    int severity = new[] { 1, 5, 10, 17, 20, 30, 50 }[random.Next(7)];
                    bool stormed = Storming();
                    Do($"{id} {(on ? severity : 0)} for {lasts}", () =>
                    {
                        strong[id] = severity;
                        Storm(land, id, severity, before.Revision + 1, lasts, on);
                        storms[id] = (before.Revision + 1, land.Now + lasts, on);
                        if (stormed) return;
                        Forget();
                        // They walk on to where they were going, but it's only worth as much as the new storm.
                        held = 0;
                        if (land.Mind.Shelter?.Status != "seeking") aim = null;
                    });
                }
                if (random.Next(60) == 0 && land.Now >= fire)
                {
                    int lasts = 1 + random.Next(40), heat = random.Next(2) == 0 ? 60 : 1 + random.Next(10);
                    string place = random.Next(2) == 0 ? land.Mind.Place : places[random.Next(places.Length)];
                    (fire, burning) = (land.Now + lasts, place);
                    Do($"fire {heat} at {place} for {lasts}", () => Require(land.Game.ReportHazard(new($"fire{i}", "site", heat, "fire", land.Now, fire, 1, "watch", [place])), "Setup: fire."));
                }
                if (random.Next(150) == 0 && roofs.Count < 2 && places[random.Next(places.Length)] is var roof && roofs.Add(roof))
                    Do($"roof at {roof}", () => { land.Change("shelter", roof); Forget(); });
                if (random.Next(40) == 0 && land.Level("food") is > 0 and var food) Do("hungry", () => land.Lose("food", 1 + random.Next(food)));
                if (random.Next(50) == 0) Do("reopened", land.Reopen);
                land.Once(land.Now + 1);
                Compare("next");
                Settle();
            }
        });
        Console.WriteLine($"{worlds} worlds: {kept} ticks with a list while they did something else, {forgot} with places they'd have forgotten, {wentOut} with both, {unclear} unclear.");
        if (first == 0) Require(kept > worlds && forgot > worlds && wentOut > worlds / 4 && unclear < worlds / 2, "Setup: too little happens.");
    }

    private static void WhenAStormPauses(string root)
    {
        // They set off to look in the hall. When they get there, the storm is weak for a moment, and a meal at home is worth it. So they go and eat.
        foreach (string execution in new[] { "sim", "host" })
            foreach (bool weaker in new[] { true, false })
            {
                using var land = new Land(Path.Combine(root, $"pause-{execution}-{weaker}.sim"), "home-hall:5 hall-attic:5", pantries: "home", food: 100, execution: execution);
                Storm(land, severity: 30);
                land.To(land.Now + 1);
                Require(land.Mind.Step is { Purpose: "shelter", Destination: "hall" }, $"Setup: they set off. {land}");
                land.Lose("food", 60);
                land.To(land.Now + 2);
                if (weaker) Storm(land, severity: 10, revision: 2);
                long from = land.Now - 3;
                land.To(from + 11);
                Require(Walks(land, from) == (weaker ? "5:hall 10:home" : "5:hall 10:attic") && land.Did("act", "home") == weaker, $"{execution}, weaker {weaker}: {land}");
            }
        // On the way to a meal one storm ends and another begins. So they look everywhere again.
        foreach (string execution in new[] { "sim", "host" })
            foreach (bool another in new[] { true, false })
            {
                using var land = new Land(Path.Combine(root, $"next-{execution}-{another}.sim"), "home-hall:10 home-shed:1", pantries: "home", execution: execution);
                Storm(land, severity: 20);
                land.To(land.Now + 40);
                Require(land.Mind is { Place: "hall", Step: null, Shelter: { Status: "blocked", CheckedSites.Length: 3 } }, $"Setup: they've looked everywhere. {land}");
                land.Lose("food", 80);
                long from = land.Now;
                land.To(from + 2);
                Require(land.Mind is { Step.Purpose: "seek", Looked: not null }, $"Setup: on the way to a meal. {land}");
                if (another)
                {
                    Storm(land, revision: 2, active: false);
                    Storm(land, "hail", severity: 20);
                    Require(land.Mind.Looked == null, "They know where they've looked in a new storm.");
                }
                land.To(from + 60);
                Require(land.Did("act", "home") && Walks(land, from) == (another ? "10:home 12:shed 13:home 23:hall" : "10:home"), $"{execution}, another storm {another}: {Walks(land, from)}. {land}");
            }
        // A fire at the crossing doesn't change where they want to go next: the nearest place they haven't seen. The way there leads past the farm,
        // and they were there so long ago that they'd have forgotten it.
        using (var land = new Land(Path.Combine(root, "pause-crossing.sim"), "home-x:1 x-farm:1 farm-near:70 x-mill:30 mill-wood:95 home-c:60", retention: 100))
        {
            Storm(land);
            for (int i = 0; i < 200 && land.Mind is not { Place: "home", Sightings.Length: > 3 }; i++) land.To(land.Now + 1);
            Require(land.Mind is { Place: "home", Step.Destination: "c" }, $"Setup: from the mill to c. {land}");
            Require(land.Game.ReportHazard(new("fire", "site", 60, "fire", land.Now, null, 1, "watch", ["x"])), "Setup: fire.");
            land.To(land.Now + 60);
            Require(land.Mind is { Place: "c", Shelter.TargetSiteId: "near" }, $"They want to go somewhere else than the nearest place. {JsonSerializer.Serialize(land.Mind.Shelter)} {land}");
        }
        // One of two storms ends, and the list belongs to it. Then they leave for good, and don't take it along.
        using var two = new Land(Path.Combine(root, "pause-two.sim"), "home-hall:1", execution: "host", forgetsStorms: true);
        Storm(two);
        Storm(two, "hail", severity: 40);
        two.To(two.Now + 10);
        Require(two.Mind is { Step: null, Shelter: { ConditionId: "storm", CheckedSites.Length: 2 } }, $"Setup: they've looked everywhere. {two}");
        Storm(two, revision: 2, active: false);
        Require(two.Mind is { Shelter: null, Looked.ConditionId: "storm" }, "Setup: they still know where they looked.");
        // Storms that are over get dropped, but not while somebody's list belongs to one.
        for (int i = 0; i < 20; i++) Storm(two, $"sleet{i}", active: false);
        two.Reopen();
        Require(two.Mind.Looked is { CheckedSites.Length: 2 } && two.Game.RetireActor(new("danger", "gone", Me, 1, 0, two.Now, "left")), "Setup: they leave.");
        Require(two.Mind is { RetiredAt: not null, Shelter: null, Looked: null }, $"They've left with a list. {JsonSerializer.Serialize(two.Mind.Looked)}");
        two.Damaged("Retired actor cannot retain shelter state.", me => me["looked"] = new JsonObject { ["conditionId"] = "hail", ["revision"] = 1, ["status"] = "blocked", ["checkedSites"] = new JsonArray("home") });
    }

    private static void BrokenStormSaves(string root)
    {
        using (var land = new Land(Path.Combine(root, "storm-roads.sim"), "home-hall:1 hall-barn:60 barn-mill:60 mill-well:60", retention: 100))
        {
            Storm(land);
            land.To(land.Now + 400);
            Require(land.Mind.Shelter is { Roads.Length: >= 2 }, $"Setup: they've forgotten places. {JsonSerializer.Serialize(land.Mind.Shelter)}");
            static JsonArray Roads(JsonNode me) => me["shelter"]!["roads"]!.AsArray();
            const string roads = "Invalid roads on the way to shelter.";
            land.Damaged(roads, me => me["shelter"]!["roads"] = new JsonArray());
            land.Damaged("A row is empty.", me => Roads(me)[0] = null);
            land.Damaged(roads, me => Roads(me)[0]!["sheltered"] = false);
            land.Damaged("doesn't allow null values", me => Roads(me)[0]!["exits"] = null);
            land.Damaged(roads, me => Roads(me)[0]!["exits"]!.AsArray().Add("nowhere"));
            land.Damaged(roads, me => Roads(me)[0]!["exits"]!.AsArray().Add((string)Roads(me)[0]!["exits"]![0]!));
            land.Damaged(roads, me => Roads(me)[0]!["costs"]![0]!["ticks"] = 1);
            land.Damaged(roads, me => Roads(me)[0]!["costs"]![0]!["to"] = "well");
            land.Damaged(roads, me => Roads(me)[0]!["costs"]!.AsArray().Add(Roads(me)[0]!["costs"]![0]!.DeepClone()));
            land.Damaged("A row is empty.", me => Roads(me)[0]!["costs"]![0] = null);
            land.Damaged(roads, me => Roads(me).Add(Roads(me)[0]!.DeepClone()));
            land.Damaged(roads, me => { var first = Roads(me)[0]; Roads(me).RemoveAt(0); Roads(me).Add(first); });
            land.Damaged(roads, me => me["shelter"]!["checkedSites"]!.AsArray().RemoveAt(me["shelter"]!["checkedSites"]!.AsArray().ToList().FindIndex(c => (string)c! == (string)Roads(me)[0]!["siteId"]!)));
        }
        using (var land = new Land(Path.Combine(root, "storm-looked.sim"), "home-hall:3 hall-attic:3", pantries: "home"))
        {
            Storm(land, severity: 20);
            land.To(land.Now + 20);
            land.Lose("food", 80);
            land.To(land.Now + 2);
            Require(land.Mind is { Shelter: null, Looked.CheckedSites.Length: 3, Step.Purpose: "seek" }, $"Setup: on the way to a meal. {JsonSerializer.Serialize(land.Mind.Looked)}");
            const string looked = "Invalid places where they have looked for shelter.";
            land.Damaged("Seeking shelter requires a known valid target site.", me => me["looked"]!["status"] = "seeking");
            land.Damaged(looked, me => me["looked"]!["checkedSites"] = null);
            land.Damaged(looked, me => me["shelter"] = me["looked"]!.DeepClone());
            land.Damaged("Invalid checked shelter site.", me => me["looked"]!["checkedSites"]![0] = "nowhere");
            land.Damaged("Unknown or stale shelter hazard reference.", me => me["looked"]!["conditionId"] = "sun");
        }
    }
}
