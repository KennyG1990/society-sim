#nullable enable

using SocietySim.Hosting;

/// <summary>A storm gets stronger or weaker while they look for a roof. They don't look at the same places again (#493).</summary>
internal static partial class DangerOnTheWayContract
{
    private static readonly string[] Storms = ["the same", "strength", "end", "kind", "strength of one of two"];

    /// <summary>Where they go in 60 ticks of storm. They know home, hall, attic and shed. The host reports the storm again and again.</summary>
    private static string Shelter(string root, string storm, string? roof, int every, string execution, bool reopen = false, bool jump = false, Action<Land, int>? also = null, string? encoding = null)
    {
        using var land = new Land(Path.Combine(root, $"storm-{Guid.NewGuid():N}.sim"), "home-hall:1 hall-attic:1 attic-loft:1 home-shed:1 shed-cellar:2", execution: execution, encoding: encoding);
        if (roof != null) land.Change("shelter", roof);
        land.Learn("hall", "attic", "shed");
        long from = land.Now;
        for (int i = 0; i < 60; i += every)
        {
            int turn = i / every;
            if (i == 0 || storm != "the same")
                Require(land.Game.ReportHazard(new("storm", "global", storm.StartsWith("strength") ? 50 + turn % 3 : 50, storm == "kind" ? "rain" + turn % 2 : "rain", land.Now,
                    storm == "end" ? land.Now + 100 + turn : null, turn + 1, "watch")), "Setup: storm.");
            if (i == 0 && storm == "strength of one of two") Require(land.Game.ReportHazard(new("hail", "global", 51, "hail", land.Now, null, 1, "watch")), "Setup: another storm.");
            also?.Invoke(land, i);
            land.To(from + i + every, reopen, jump);
        }
        return string.Join(" ", land.Log.Where(e => e.Kind == "arrived").Select(e => $"{e.Tick - from}:{e.SiteId}"));
    }

    private static void ChangingStorm(string root)
    {
        foreach (string execution in new[] { "sim", "host" })
        {
            // They have to go on from the attic to find the roof. Without one they look everywhere once.
            foreach (var (roof, walks) in new[] { ("loft", "1:hall 2:attic 3:loft"), ("cellar", "1:hall 2:attic 3:loft 4:attic 5:hall 6:home 7:shed 9:cellar"), (null, "1:hall 2:attic 3:loft 4:attic 5:hall 6:home 7:shed 9:cellar"), ("home", "") })
                foreach (string storm in Storms)
                    foreach (int every in new[] { 1, 3, 20 })
                        Require(Shelter(root, storm, roof, every, execution) is var life && life == walks, $"{execution}, a roof at {roof ?? "no place"}, {storm} changes every {every}: {life} instead of {walks}.");
        }
        foreach (string storm in Storms)
        {
            string walks = Shelter(root, storm, "cellar", 5, "sim");
            Require(Shelter(root, storm, "cellar", 5, "sim", jump: true) == walks, $"{storm}: one call for several ticks changes something.");
            foreach (string? encoding in new[] { null, "br1", "br2" })
                Require(Shelter(root, storm, "cellar", 5, "sim", reopen: true, encoding: encoding) == walks, $"{storm}, {encoding}: reopening changes something.");
        }
    }

    // On any map, a storm that gets stronger or weaker sends them the same ways as one that doesn't. Some they know, some they don't.
    private static void AnyMapInAStorm(string root)
    {
        int worlds = int.Parse(Environment.GetEnvironmentVariable("STORMS") ?? "60"), walks = 0;
        for (int seed = 0; seed < worlds; seed++)
        {
            string? calm = null;
            foreach (bool changes in new[] { false, true })
            {
                var random = new Random(seed);
                string[] places = ["home", .. Enumerable.Range(1, 3 + random.Next(6)).Select(i => $"p{i}")];
                // Every place has a road to an earlier one, and some have more.
                var roads = Enumerable.Range(1, places.Length - 1).Select(i => (From: i, To: random.Next(i)))
                    .Concat(Enumerable.Range(0, random.Next(4)).Select(_ => (From: random.Next(places.Length), To: random.Next(places.Length)))).Where(r => r.From != r.To)
                    .DistinctBy(r => (Math.Min(r.From, r.To), Math.Max(r.From, r.To))).Select(r => $"{places[r.From]}-{places[r.To]}:{1 + random.Next(3)}").ToArray();
                string[] knows = [.. places.Skip(1).Where(_ => random.Next(2) == 0)], roofs = [.. places.Where(_ => random.Next(5) == 0)];
                using var land = new Land(Path.Combine(root, $"any-{seed}-{changes}.sim"), string.Join(' ', roads), execution: random.Next(2) == 0 ? "sim" : "host");
                foreach (string roof in roofs) land.Change("shelter", roof);
                if (knows.Length > 0) land.Learn(knows);
                long from = land.Now;
                int every = 1 + random.Next(4);
                for (int i = 0; i < 80; i += every)
                {
                    if (i == 0 || changes)
                        Require(land.Game.ReportHazard(new("storm", "global", 1 + (i == 0 ? 49 : random.Next(100)), "rain", land.Now, null, i / every + 1, "watch")), "Setup: storm.");
                    land.To(from + i + every);
                }
                string life = string.Join(" ", land.Log.Where(e => e.Kind == "arrived").Select(e => $"{e.Tick - from}:{e.SiteId}"));
                Require(life == (calm ??= life), $"World {seed}: {string.Join(' ', roads)}, roofs {string.Join(' ', roofs)}, knows {string.Join(' ', knows)}.\n{calm}\n{life}");
                if (changes && life != "") walks++;
            }
        }
        Require(walks > worlds / 4, $"Setup: only {walks} of {worlds} go out.");
    }

    // It's worth looking again if the storm is somewhere else now, if it's a new one, or if a roof was built.
    private static void AnotherStorm(string root)
    {
        void Report(Land land, int revision, bool everywhere, bool active = true, int severity = 50, int? lasts = null) =>
            Require(land.Game.ReportHazard(new("storm", everywhere ? "global" : "site", severity, "rain", land.Now, land.Now + lasts, revision, "watch", everywhere ? null : ["home", "hall", "attic", "loft", "shed", "cellar"], active)), "Setup: storm.");
        foreach (string execution in new[] { "sim", "host" })
        {
            string once = Shelter(root, "the same", null, 1, execution);
            foreach (var (what, change) in new (string, Action<Land, int>)[]
            {
                ("only some places", (land, i) => { if (i is 30 or 31) Report(land, i, i == 31); }),
                ("only some places for a moment, then stronger", (land, i) => { if (i == 30) { Report(land, i, false); Report(land, i + 1, true); Report(land, i + 2, true, severity: 60); } }),
                ("over", (land, i) => { if (i is 30 or 31) Report(land, i, true, active: i == 31); }),
                ("over and back at once", (land, i) => { if (i == 30) { Report(land, i, true, active: false); Report(land, i + 1, true); } }),
                // From tick 7 to 9 they walk to the last place they haven't seen.
                ("over while they walk", (land, i) => { if (i is 6 or 8) Report(land, i, true, lasts: i == 6 ? 2 : null); }),
                ("a new roof", (land, i) => { if (i == 30) land.Change("shelter", "home"); })
            })
            {
                string life = Shelter(root, "the same", null, 1, execution, also: change);
                Require(life.StartsWith(once) && life.Length > once.Length, $"{execution}, {what}: they look again. {life}");
            }
            string longer = Shelter(root, "the same", null, 1, execution, also: (land, i) => { if (i is 6 or 8) Report(land, i, true, lasts: i == 6 ? 3 : null); });
            Require(longer == once, $"{execution}: it lasts longer than reported at first, so they don't look again. {longer}");
        }
    }
}
