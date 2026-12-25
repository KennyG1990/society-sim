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
            land.Damaged(roads, me => Roads(me)[0] = null);
            land.Damaged("doesn't allow null values", me => Roads(me)[0]!["exits"] = null);
            land.Damaged(roads, me => Roads(me)[0]!["exits"]!.AsArray().Add("nowhere"));
            land.Damaged(roads, me => Roads(me)[0]!["exits"]!.AsArray().Add((string)Roads(me)[0]!["exits"]![0]!));
            land.Damaged(roads, me => Roads(me)[0]!["costs"]![0]!["ticks"] = 1);
            land.Damaged(roads, me => Roads(me)[0]!["costs"]![0]!["to"] = "well");
            land.Damaged(roads, me => Roads(me)[0]!["costs"]!.AsArray().Add(Roads(me)[0]!["costs"]![0]!.DeepClone()));
            land.Damaged(roads, me => Roads(me)[0]!["costs"]![0] = null);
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
            land.Damaged(looked, me => me["looked"]!["status"] = "seeking");
            land.Damaged(looked, me => me["looked"]!["checkedSites"] = null);
            land.Damaged(looked, me => me["shelter"] = me["looked"]!.DeepClone());
            land.Damaged("Invalid checked shelter site.", me => me["looked"]!["checkedSites"]![0] = "nowhere");
            land.Damaged("Unknown or stale shelter hazard reference.", me => me["looked"]!["conditionId"] = "sun");
        }
    }
}
