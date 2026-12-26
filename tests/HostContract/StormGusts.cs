#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

internal static partial class DangerOnTheWayContract
{
    private static void Gust(Land land, int severity, ref int revision, bool active = true) =>
        Require(land.Game.ReportHazard(new("storm", "global", severity, "rain", land.Now, active ? land.Now + 1_000 : land.Now, ++revision, "watch", null, active)), "Setup: a gust.");

    // Each time they leave the roof: what they did before they were under it again.
    private static List<(long Left, bool Ate)> Trips(Land land, long from)
    {
        var trips = new List<(long Left, bool Ate)>();
        // They start without a roof.
        bool ate = false, roof = false;
        bool first = true;
        long left = 0;
        foreach (var e in land.Log.Where(e => e.Tick >= from))
        {
            if (e.Kind == "act" && e.Step?.ActionId == "eat") ate = true;
            if (e.Kind != "arrived") continue;
            bool now = e.SiteId == "cabin";
            if (roof && !now) (left, ate) = (e.Tick, false);
            if (!roof && now && !first) trips.Add((left, ate));
            first &= !now;
            roof = now;
        }
        return trips;
    }

    // Bread is two roads away from the roof, and the wind changes every few ticks. Either it's worth the strong gusts to them, or they stay in.
    private static void Gusts(string directory)
    {
        foreach (string execution in new[] { "sim", "host" }) foreach (int strong in new[] { 30, 50 }) foreach (int every in new[] { 1, 3 })
        {
            using var land = new Land(Path.Combine(directory, $"{execution}-{strong}-{every}.sim"), "cabin-home:2 home-barn:1", pantries: "barn", decay: 1, retention: 100, execution: execution);
            land.Change("shelter", "cabin");
            land.Learn("barn");
            int revision = 0;
            long from = land.Now;
            for (int i = 0; i < 900; i++) { if (i % every == 0) Gust(land, i / every % 2 == 0 ? strong : 10, ref revision); land.To(land.Now + 1); }
            var trips = Trips(land, from);
            string what = $"{execution}, {strong} every {every}: {trips.Count(t => t.Ate)} trips to the bread, {trips.Count(t => !t.Ate)} given up. {land}";
            // While they walk they can miss a short gust. So it can take them a second try to know how long it stays weak.
            Require(trips.Count(t => !t.Ate) <= 2, what);
            // 50 is worth 10,000, which is as much as a need at 0. So with that they starve, but under the roof.
            Require(strong == 30 ? trips.Count(t => t.Ate) > 3 && land.Level("food") > 0 : trips.All(t => t.Left < from + 100) && land.Mind is { Place: "cabin", Choice.Reason: "sheltered", Storm: { Severity: 50, Lull: var lull } } && lull == every, what);
        }
    }

    // It gets weaker and stays like that. Once it's been weaker for longer than between two gusts, and for as long as the way takes, they go.
    private static void WeakerForGood(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            string? expected = null;
            foreach (bool reopen in new[] { false, true })
            {
                if (!reopen && encoding != null) continue;
                using var land = new Land(Path.Combine(directory, $"{encoding}-{reopen}.sim"), "cabin-home:2 home-barn:1", pantries: "barn", decay: 1, retention: 100, encoding: encoding);
                land.Change("shelter", "cabin");
                land.Learn("barn");
                int revision = 0;
                long from = land.Now;
                for (int i = 0; i < 60; i++) { Gust(land, i % 2 == 0 ? 50 : 10, ref revision); land.To(land.Now + 1, reopen); }
                Require(land.Mind.Storm is { Severity: 50 }, $"Setup: she has been out in it. {land}");
                Gust(land, 10, ref revision);
                long weaker = land.Now;
                land.To(weaker + 150, reopen);
                Require(land.Log.Any(e => e.Tick > weaker && e.Kind == "act" && e.Step!.ActionId == "eat"), $"{encoding}: she never goes. Weaker since {weaker}: {land} {JsonSerializer.Serialize(land.Mind)}");
                long ate = land.Log.First(e => e.Tick > weaker && e.Kind == "act" && e.Step!.ActionId == "eat").Tick;
                // It's been weak for a tick by then. After three she knows that it stays weak for as long as the way takes, and the way takes three as well.
                Require(ate - weaker == 5, $"{encoding}: she eats {ate - weaker} ticks after that. {land}");
                // The storm is over. The next one is a new one.
                Gust(land, 10, ref revision, active: false);
                land.To(land.Now + 1, reopen);
                Require(land.Mind.Storm == null, "It's over.");
                string all = string.Join(" ", land.Log.Where(e => e.Tick > from).Select(e => $"{e.Tick - from}{e.Kind}{e.SiteId}"));
                if (encoding == null && !reopen) steady = all;
                expected = steady;
                Require(all == expected, $"{encoding}: the save has all of it.");
            }
        }
    }
    private static string? steady;

    // The gusts come at regular times. If it stays weak for longer than the way takes, they go at the start of a lull and get to the bread. If not, they stay in.
    private static void BetweenTwoGusts(string directory)
    {
        foreach (var (weak, goes) in new[] { (2, false), (3, false), (4, true), (6, true), (12, true) })
        {
            using var land = new Land(Path.Combine(directory, $"{weak}.sim"), "cabin-home:2 home-barn:1", pantries: "barn", decay: 1, retention: 5_000);
            land.Change("shelter", "cabin");
            land.Learn("barn");
            int revision = 0;
            long from = land.Now;
            for (int i = 0; i < 1_000; i++)
            {
                if (i % (weak + 4) == 0) Gust(land, 50, ref revision);
                if (i % (weak + 4) == 4) Gust(land, 10, ref revision);
                land.To(land.Now + 1);
            }
            var trips = Trips(land, from);
            string what = $"weak for {weak}: {trips.Count(t => t.Ate)} trips to the bread, {trips.Count(t => !t.Ate)} given up. {land}";
            Require(trips.Count(t => !t.Ate) <= 2 && (goes ? trips.Count(t => t.Ate) > 5 && land.Level("food") > 0 : trips.All(t => t.Left < from + 100)), what);
        }
    }

    // Any wind, from a breeze to a gale, and for as long as it likes. They still get to eat. Without what they learn they give up 495 trips here.
    private static void AnyWind(string directory)
    {
        int ate = 0, givenUp = 0;
        for (int seed = 0; seed < 30; seed++)
        {
            var random = new Random(seed);
            using var land = new Land(Path.Combine(directory, $"{seed}.sim"), $"cabin-home:{random.Next(1, 4)} home-barn:{random.Next(1, 3)}", pantries: "barn", decay: 1, retention: 5_000, execution: seed % 2 == 0 ? "sim" : "host");
            land.Change("shelter", "cabin");
            land.Learn("barn");
            int revision = 0, longest = random.Next(2, 30);
            long from = land.Now;
            for (long next = from; land.Now < from + 1_500; land.To(land.Now + 1))
                if (land.Now >= next) { Gust(land, new[] { 5, 10, 30, 50, 80 }[random.Next(5)], ref revision); next = land.Now + random.Next(1, longest); }
            var trips = Trips(land, from);
            Require(trips.Count(t => t.Ate) > 20 && land.Level("food") > 0, $"Wind {seed}: {trips.Count(t => t.Ate)} meals, food {land.Level("food")}. {land}");
            ate += trips.Count(t => t.Ate);
            givenUp += trips.Count(t => !t.Ate);
        }
        Require(ate > 900 && givenUp < 450, $"{ate} meals, and {givenUp} trips given up.");
    }

    // She's been out in it and stays under the roof. What she can get to without leaving it isn't worth any less to her.
    private static void UnderTheRoof(string directory)
    {
        using var land = new Land(Path.Combine(directory, "covered.sim"), "cabin-home:2 home-barn:1 cabin-cellar:2", pantries: "barn", more: "altar-cellar", decay: 1);
        foreach (string roof in new[] { "cabin", "cellar" }) land.Change("shelter", roof);
        land.Game.AddNeed(new(Me, "faith", 100));
        land.Learn("cellar", "barn");
        int revision = 0;
        for (int i = 0; i < 200 && land.Mind is not { Place: "cabin", Step: null, Storm.Since: not null }; i++) { Gust(land, i % 2 == 0 ? 50 : 10, ref revision); land.To(land.Now + 1); }
        Require(land.Mind is { Place: "cabin", Step: null, Storm: { Severity: 50, Since: not null } }, $"Setup: she has been driven back, and it's weak right now. {land}");
        long doubt = land.Now;
        land.Game.ReportNeedDelta(new("danger", "doubt", Me, "faith", -100, doubt, "guild", "doubt"));
        land.To(doubt + 4);
        Require(land.Log.FirstOrDefault(e => e.Tick >= doubt && e.Kind == "act" && e.Step!.ActionId == "pray")?.Tick is long prays && prays == doubt + 2, $"She goes at once, under a roof all the way. Doubt at {doubt}: {land}");
    }

    // It always stays weak for six ticks. This time it goes on for longer. She's at the bread and always hungry, so she just keeps eating. What's right here isn't a way through a storm.
    private static void AtTheBread(string directory)
    {
        using var land = new Land(Path.Combine(directory, "bread.sim"), "cabin-home:2 home-barn:1", pantries: "barn", decay: 1);
        land.Change("shelter", "cabin");
        land.Learn("barn");
        int revision = 0;
        for (int i = 0; i < 400 && !(land.Mind.Storm is { Lull: 6 } && i % 10 == 4 && land.Mind.Place == "cabin"); i++)
        {
            if (i % 10 == 0) Gust(land, 50, ref revision);
            if (i % 10 == 4) Gust(land, 10, ref revision);
            land.To(land.Now + 1);
        }
        Require(land.Mind.Storm is { Lull: 6 }, $"Setup: she knows how long it stays weak. {JsonSerializer.Serialize(land.Mind.Storm)}");
        long weak = land.Now;
        Gust(land, 10, ref revision);
        while (land.Now < weak + 9)
        {
            if (land.Level("food") > 0) land.Game.ReportNeedDelta(new("danger", $"hungry-{land.Now}", Me, "food", -land.Level("food"), land.Now, "guild", "hungry"));
            land.To(land.Now + 1);
        }
        string meals = string.Join(" ", land.Log.Where(e => e.Tick >= weak && e.Kind == "act").Select(e => e.Tick - weak));
        Require(meals == "3 4 5 6 7 8 9", $"One meal after the other: {meals}. {land}");
    }

    // The strong storm ends by itself, and a weaker one has been there all the time. She notices when it changes, and doesn't think it has been weak for all that time.
    private static void TwoStorms(string directory)
    {
        using var land = new Land(Path.Combine(directory, "two.sim"), "cabin-home:2 home-barn:1", pantries: "barn", decay: 1);
        land.Change("shelter", "cabin");
        land.Learn("barn");
        Require(land.Game.ReportHazard(new("rain", "global", 10, "rain", land.Now, land.Now + 5_000, 1, "watch")), "Setup: rain.");
        land.To(land.Now + 30);
        int storms = 0;
        for (int i = 0; i < 200 && land.Mind is not { Place: "cabin", Storm: not null }; i++)
        {
            if (i % 4 == 0) Require(land.Game.ReportHazard(new("storm", "global", 50, "storm", land.Now, land.Now + 2, ++storms, "watch")), "Setup: a storm.");
            land.To(land.Now + 1);
        }
        Require(land.Mind is { Place: "cabin", Storm.Severity: 50 }, $"Setup: she has been driven back. {land}");
        long ends = land.Now + 10;
        Require(land.Game.ReportHazard(new("storm", "global", 50, "storm", land.Now, ends, ++storms, "watch")), "Setup: the last one.");
        land.To(ends + 2);
        Require(land.Mind.Storm is { Since: long since } && since >= ends - 1, $"It's only rained since {ends}: {JsonSerializer.Serialize(land.Mind.Storm)}");
    }

    // Whoever has died isn't waiting for better weather.
    private static void DiesInAStorm(string directory)
    {
        using var land = new Land(Path.Combine(directory, "dies.sim"), "cabin-home:2 home-barn:1", pantries: "barn", decay: 1);
        land.Change("shelter", "cabin");
        land.Learn("barn");
        int revision = 0;
        for (int i = 0; i < 200 && land.Mind is not { Place: "cabin", Storm: not null, Step: null }; i++) { Gust(land, i % 2 == 0 ? 50 : 10, ref revision); land.To(land.Now + 1); }
        Require(land.Mind is { Storm: not null }, $"Setup: she has been driven back. {land}");
        land.Game.RecordLifecycle(new("seed", land.Now, Me, "seed", "adult"));
        land.Game.RecordLifecycle(new("end", land.Now, Me, "death"));
        Require(land.Mind is { RetiredAt: not null, Storm: null }, "It's over.");
    }

    // They've promised to work somewhere and don't know where. The only way on leads through a fire. They look there if the work is worth it to them. In a storm nobody looks around for work.
    private static void WorkPastTheFire(string directory)
    {
        foreach (var (what, severity, goes) in new[] { ("fire", 1, true), ("fire", 40, true), ("fire", 60, false), ("storm", 1, false) })
        {
            using var land = new Land(Path.Combine(directory, $"work-{what}-{severity}.sim"), "home-gate:1 gate-yard:2", pantries: "") { Danger = "gate" };
            land.Change("shelter", "home");
            land.Report(severity, 200, global: what == "storm");
            land.Commit("job", 100, "yard", ticks: 150);
            land.To(land.Now + 100);
            Require(goes == (land.Done("job") != null) && (goes || !land.Did("arrived", "gate")), $"A {what} of {severity}: {land}");
        }
    }

    // As long as nobody has left a roof in a storm, they go by what it's like right now. Then there's nothing about it in the save.
    private static void NeverLeft(string directory)
    {
        using var land = new Land(Path.Combine(directory, "never.sim"), "cabin-home:2 home-barn:1", pantries: "barn", retention: 100);
        land.Change("shelter", "cabin");
        // She has been for a walk, but that was before the storm.
        land.Learn("barn");
        land.To(land.Now + 10);
        int revision = 0;
        for (int i = 0; i < 20; i++) { Gust(land, i % 2 == 0 ? 50 : 10, ref revision); land.To(land.Now + 1); }
        Require(land.Mind is { Place: "cabin", Storm: null }, $"She has fled to the roof and stays there. {land}");
        Require(!JsonSerializer.Serialize(land.Mind, EngineSession.Json).Contains("\"storm\":"), "Nothing about it is saved.");
        // Neither does she if she came somewhere long before the storm and has just been standing there.
        using (var yard = new Land(Path.Combine(directory, "yard.sim"), "home>shed:1 shed-cabin:2 shed-yard:4", pantries: "", food: 50))
        {
            yard.Change("shelter", "cabin");
            yard.To(60);
            Require(yard.Mind is { Place: "yard", LastResult: { Kind: "arrived", Tick: < 50 } }, $"Setup: she has looked everywhere and can't get home. {yard}");
            Gust(yard, 50, ref revision);
            yard.To(80);
            Require(yard.Mind is { Place: "cabin", Storm: null }, $"She flees, but the storm hasn't ended a trip. {yard} {JsonSerializer.Serialize(yard.Mind.Storm)}");
        }
        // Now something makes her leave it.
        land.Game.ReportNeedDelta(new("danger", "hungry", Me, "food", -80, land.Now, "guild", "hungry"));
        for (int i = 0; i < 40 && land.Mind.Storm == null; i++) { Gust(land, i % 2 == 0 ? 50 : 10, ref revision); land.To(land.Now + 1); }
        Require(land.Mind.Storm is { Severity: 50 }, $"It drives her back. {land}");
        foreach (var (field, wrong) in new[] { ("severity", 0), ("severity", 101), ("lull", -1), ("lull", 9_999), ("since", -1), ("since", 9_999), ("tick", -1), ("tick", 9_999) })
            land.Damaged("Invalid memory of a storm.", mind => mind["storm"]![field] = wrong);
    }
}
