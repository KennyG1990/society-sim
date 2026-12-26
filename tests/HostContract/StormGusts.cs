#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>What people learn about a storm that keeps driving them back (#565).</summary>
internal static partial class DangerOnTheWayContract
{
    private static void Gust(Land land, int severity, ref int revision, bool active = true) =>
        Require(land.Game.ReportHazard(new("storm", "global", severity, "rain", land.Now, active ? land.Now + 1_000 : land.Now, ++revision, "watch", null, active)), "Setup: a gust.");

    /// <summary>A roof, bread some way off, and somebody who gets hungry. The wind blows for so many ticks each, again and again. Reported only when it changes.</summary>
    private static Land InTheWind(string slot, int ticks, (int Severity, int Ticks)[] wind, string roads = "cabin-home:2 home-barn:1", string execution = "sim", string? encoding = null, bool reopen = false, bool goal = false)
    {
        var land = new Land(slot, roads, pantries: "barn", decay: 1, retention: 5_000, execution: execution, encoding: encoding);
        land.Change("shelter", "cabin");
        land.Learn("barn");
        land.Log.Clear();
        if (goal) Require(land.Game.SetAmbition(new(Me, "food", 1, land.Now + 5_000, Depth: 3, Budget: 200)), "Setup: a goal.");
        int revision = 0, at = 0;
        for (int i = 0, left = 0; i < ticks; i++)
        {
            if (left == 0) { Gust(land, wind[at].Severity, ref revision); left = wind[at].Ticks; at = (at + 1) % wind.Length; }
            land.To(land.Now + 1, reopen);
            left--;
        }
        return land;
    }

    private static int Meals(Land land) => land.Log.Count(e => e.Kind == "act" && e.Step?.ActionId == "eat");
    private static int Walks(Land land) => land.Log.Count(e => e.Kind == "arrived");
    private static string Learned(Land land) => $"{Meals(land)} meals, {Walks(land)} walks, {JsonSerializer.Serialize(land.Mind.Storm)}";

    // All kinds of weather. Before, they set off in every calm and turned back in every gust. In the first ones that was up to 974 walks for nothing.
    private static void AnyWeather(string directory)
    {
        foreach (var (what, wind, roads, least, most) in new[]
        {
            ("one kind of gust", new[] { (50, 2), (10, 4) }, "cabin-home:2 home-barn:1", 15, 110),
            ("two kinds of gusts", [(50, 2), (10, 5), (60, 2), (10, 5)], "cabin-home:2 home-barn:1", 15, 110),
            ("two kinds of calms", [(50, 2), (10, 5), (50, 2), (10, 3)], "cabin-home:2 home-barn:1", 12, 130),
            ("three calms", [(50, 2), (10, 4), (50, 2), (10, 4), (50, 2), (10, 1)], "cabin-home:2 home-barn:1", 12, 130),
            ("just long enough", [(50, 4), (10, 3)], "cabin-home:2 home-barn:1", 12, 110),
            ("too short", [(50, 4), (10, 4)], "cabin-home:3 home-barn:3", 0, 60),
            ("a gust right when they get there", [(80, 1), (5, 2)], "cabin-home:1 home-barn:1", 12, 120),
            ("gusts that they hardly notice on the road", [(60, 1), (15, 2), (60, 6), (10, 3), (80, 1), (15, 1)], "cabin-home:3 home-barn:2", 5, 110),
            ("calms that look the same", [(80, 4), (15, 5), (80, 2), (5, 3)], "cabin-home:2 home-barn:2", 5, 150),
            ("weak enough to go in any case", [(30, 3), (10, 3)], "cabin-home:2 home-barn:1", 12, 130),
        })
            foreach (string execution in new[] { "sim", "host" })
            {
                // If the game carries it out, they only get there after the next gust has been reported. So what's just long enough is too short then, and all they can learn is to stay at home.
                bool tooShort = execution == "host" && what is "just long enough" or "calms that look the same" or "a gust right when they get there" or "gusts that they hardly notice on the road";
                using var land = InTheWind(Path.Combine(directory, $"{what.GetHashCode(StringComparison.Ordinal):x}-{execution}.sim"), 700, wind, roads, execution);
                Require((tooShort || Meals(land) >= (execution == "host" ? least * 2 / 3 : least)) && Walks(land) <= most * (execution == "host" ? 4 : 3) / 3, $"{what}, {execution}: {Learned(land)}. {land}");
            }
    }

    // Somebody with a goal looks several steps ahead. The whole way counts for them as well.
    private static void WithAGoal(string directory)
    {
        using var land = InTheWind(Path.Combine(directory, "goal.sim"), 700, [(50, 4), (10, 4)], "cabin-home:3 home-barn:3", goal: true);
        Require(Meals(land) > 8 && Walks(land) < 160, $"With a goal: {Learned(land)}. {land}");
    }

    // It gets weaker and stays like that. At the latest once that's longer than ever, and as long as the way, they go. Saved and opened in every tick it's the same.
    private static void WeakerForGood(string directory)
    {
        string? steady = null;
        foreach (string? encoding in new[] { "no saves", null, "br1", "br2" })
        {
            bool reopen = encoding != "no saves";
            using var land = InTheWind(Path.Combine(directory, $"good-{encoding}.sim"), 60, [(50, 2), (10, 2)], encoding: reopen ? encoding : null, reopen: reopen);
            Require(land.Mind.Storm is { Wind.Length: > 3 }, $"Setup: she knows this storm. {Learned(land)}");
            int revision = 100;
            Gust(land, 50, ref revision); land.To(land.Now + 1, reopen);
            Gust(land, 10, ref revision);
            long weaker = land.Now;
            land.To(weaker + 40, reopen);
            long ate = land.Log.FirstOrDefault(e => e.Tick >= weaker && e.Kind == "act" && e.Step!.ActionId == "eat")?.Tick ?? long.MaxValue;
            Require(ate - weaker <= 7, $"{encoding}: she eats {ate - weaker} ticks later. {land}");
            // The storm is over, and she's forgotten it at once. The next one is a new one.
            Gust(land, 10, ref revision, active: false);
            Require(land.Mind.Storm == null, "It's over.");
            string all = string.Join(" ", land.Log.Select(e => $"{e.Tick}{e.Kind}{e.SiteId}"));
            Require(all == (steady ??= all), $"{encoding}: the save has all of it.");
        }
    }

    // She's been out in it and stays under the roof. What she can get to without leaving it isn't worth any less to her, whether there's a bit of smoke on the way or not.
    private static void UnderTheRoof(string directory)
    {
        foreach (int smoke in new[] { 0, 20 })
        {
            using var land = new Land(Path.Combine(directory, $"covered-{smoke}.sim"), "cabin-home:2 home-barn:1 cabin-cellar:2", pantries: "barn", more: "altar-cellar", decay: 1);
            foreach (string roof in new[] { "cabin", "cellar" }) land.Change("shelter", roof);
            land.Game.AddNeed(new(Me, "faith", 100));
            land.Learn("cellar", "barn");
            int revision = 0;
            for (int i = 0; i < 200 && land.Mind is not { Place: "cabin", Step: null, Storm: { Severity: 10 } }; i++) { Gust(land, i % 2 == 0 ? 50 : 10, ref revision); land.To(land.Now + 1); }
            Require(land.Mind is { Place: "cabin", Step: null, Storm: { Severity: 10 } }, $"Setup: she has been driven back, and it's weak right now. {land}");
            long doubt = land.Now;
            if (smoke > 0) Require(land.Game.ReportHazard(new("smoke", "site", smoke, "smoke", doubt, null, 1, "watch", ["cellar"])), "Setup: smoke.");
            land.Lose("faith", 100);
            land.To(doubt + 4);
            Require(land.Log.FirstOrDefault(e => e.Tick >= doubt && e.Kind == "act" && e.Step!.ActionId == "pray")?.Tick == doubt + 2, $"She goes at once, under a roof all the way. Doubt at {doubt}, smoke {smoke}: {land}");
        }
    }

    // The only roof is gone. Whoever stands in the rain anyway doesn't wait for a better moment.
    private static void NoRoofAnyMore(string directory)
    {
        using var land = InTheWind(Path.Combine(directory, "gone.sim"), 60, [(50, 2), (10, 2)]);
        Require(land.Mind.Storm != null, $"Setup: she knows this storm. {Learned(land)}");
        land.Change("expose", "cabin");
        int revision = 100, before = Meals(land);
        for (int i = 0; i < 300; i++) { if (i % 2 == 0) Gust(land, i % 4 == 0 ? 50 : 10, ref revision); land.To(land.Now + 1); }
        Require(Meals(land) - before > 4, $"She eats: {Learned(land)}. {land}");
    }

    // The strong storm ends by itself, and a weaker one has been there all the time. She notices when it changes, also if nothing makes her think about it.
    private static void TwoStorms(string directory)
    {
        using var land = new Land(Path.Combine(directory, "two.sim"), "cabin-home:2 home-barn:1", pantries: "barn", decay: 1);
        land.Change("shelter", "cabin");
        land.Learn("barn");
        Require(land.Game.ReportHazard(new("rain", "global", 10, "rain", land.Now, land.Now + 5_000, 1, "watch")), "Setup: rain.");
        int storms = 0;
        for (int i = 0; i < 200 && land.Mind is not { Place: "cabin", Step: null, Storm: not null }; i++)
        {
            if (i % 4 == 0) Require(land.Game.ReportHazard(new("storm", "global", 50, "storm", land.Now, land.Now + 2, ++storms, "watch")), "Setup: a storm.");
            land.To(land.Now + 1);
        }
        Require(land.Mind is { Place: "cabin", Storm: not null }, $"Setup: she has been driven back. {land}");
        land.Game.ReportNeedDelta(new("danger", "fed", Me, "food", 100 - land.Level("food"), land.Now, "guild", "fed"));
        long ends = land.Now + 15;
        Require(land.Game.ReportHazard(new("storm", "global", 50, "storm", land.Now, ends, ++storms, "watch")), "Setup: the last one.");
        land.To(ends + 2);
        Require(land.Mind.Storm is { Severity: 10 } now && now.Since == ends, $"It's only rained since {ends}: {JsonSerializer.Serialize(land.Mind.Storm)}");
    }

    // What drives her back isn't always the storm.
    private static void NotTheStorm(string directory)
    {
        // A fire breaks out in front of the bread while it rains the whole time.
        using (var land = new Land(Path.Combine(directory, "fire.sim"), "cabin-home:2 home-barn:3", pantries: "barn", decay: 1, food: 40))
        {
            land.Change("shelter", "cabin"); land.Learn("barn");
            int revision = 0;
            land.Lose("food", land.Level("food") - 20); Gust(land, 10, ref revision);
            for (int i = 0; i < 60 && land.Mind.Step?.Destination != "barn"; i++) land.To(land.Now + 1);
            Require(land.Mind.Step?.Destination == "barn", $"Setup: on the way. {land}");
            Require(land.Game.ReportHazard(new("fire", "site", 90, "fire", land.Now, null, 1, "watch", ["barn"])), "Setup: fire.");
            land.To(land.Now + 12);
            Require(land.Mind.Storm == null, $"It was the fire: {Learned(land)}. {land}");
        }
        // Somebody feeds her on the way. She goes home because there's nothing to do any more.
        using (var land = new Land(Path.Combine(directory, "fed.sim"), "cabin-home:2 home-barn:3", pantries: "barn", decay: 1, food: 40))
        {
            land.Change("shelter", "cabin"); land.Learn("barn");
            int revision = 0;
            land.Lose("food", land.Level("food") - 20); Gust(land, 10, ref revision);
            for (int i = 0; i < 60 && land.Mind.Step?.Destination != "barn"; i++) land.To(land.Now + 1);
            land.Game.ReportNeedDelta(new("danger", "fed", Me, "food", 100 - land.Level("food"), land.Now, "guild", "fed"));
            land.To(land.Now + 12);
            Require(land.Mind.Storm == null, $"She wasn't hungry any more: {Learned(land)}. {land}");
        }
    }

    // Whoever has died isn't waiting for better weather.
    private static void DiesInAStorm(string directory)
    {
        using var land = InTheWind(Path.Combine(directory, "dies.sim"), 60, [(50, 2), (10, 2)]);
        for (int i = 0; i < 20 && land.Mind.Step != null; i++) land.To(land.Now + 1);
        Require(land.Mind is { Storm: not null, Step: null }, $"Setup: she has been driven back. {Learned(land)}");
        land.Game.RecordLifecycle(new("seed", land.Now, Me, "seed", "adult"));
        land.Game.RecordLifecycle(new("end", land.Now, Me, "death"));
        Require(land.Mind is { RetiredAt: not null, Storm: null }, "It's over.");
    }

    // As long as no storm has driven somebody back, they go by what it's like right now, and there's nothing about it in the save.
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
        land.Game.ReportNeedDelta(new("danger", "hungry", Me, "food", -80, land.Now, "guild", "hungry"));
        for (int i = 0; i < 60 && land.Mind.Storm is not { Wind.Length: > 3 }; i++) { Gust(land, i % 2 == 0 ? 50 : 10, ref revision); land.To(land.Now + 1); }
        Require(land.Mind.Storm is { Wind.Length: > 3 }, $"It drives her back. {land}");
        string said = JsonSerializer.Serialize(land.Mind);
        land.Mind.Storm!.Wind[0] = new(1, 999);
        Require(JsonSerializer.Serialize(land.Mind) == said, "What a game gets is a copy.");
        foreach (var (field, wrong) in new[] { ("severity", 0), ("severity", 101), ("wins", -1), ("losses", -1), ("wins", 65), ("since", -1), ("since", 9_999) })
            land.Damaged("Invalid memory of a storm.", mind => mind["storm"]![field] = wrong);
        land.Damaged("Invalid memory of a storm.", mind => mind["storm"]!["risky"] = false);
        foreach (var (field, wrong) in new[] { ("severity", 0), ("severity", 101), ("ticks", 0) }) land.Damaged("Invalid memory of a storm.", mind => mind["storm"]!["wind"]![0]![field] = wrong);
        land.Damaged("Invalid memory of a storm.", mind => { var wind = mind["storm"]!["wind"]!.AsArray(); while (wind.Count < 17) wind.Add(wind[0]!.DeepClone()); });
    }
}
