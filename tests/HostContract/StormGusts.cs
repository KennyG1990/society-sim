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
            // It's never long enough for the whole way. But when a gust has caught her halfway, the next calm is long enough for the rest.
            ("too short", [(50, 4), (10, 4)], "cabin-home:3 home-barn:3", 10, 110),
            ("a gust right when they get there", [(80, 1), (5, 2)], "cabin-home:1 home-barn:1", 12, 120),
            ("gusts that they hardly notice on the road", [(60, 1), (15, 2), (60, 6), (10, 3), (80, 1), (15, 1)], "cabin-home:3 home-barn:2", 5, 110),
            ("calms that look the same", [(80, 4), (15, 5), (80, 2), (5, 3)], "cabin-home:2 home-barn:2", 5, 150),
            ("weak enough to go in any case", [(30, 3), (10, 3)], "cabin-home:2 home-barn:1", 12, 130),
        })
            foreach (string execution in new[] { "sim", "host" })
            {
                // If the game carries it out, they only get there after the next gust has been reported. So what's just long enough is too short then, and all they can learn is to stay at home.
                bool tooShort = execution == "host" && what is "just long enough" or "too short" or "calms that look the same" or "a gust right when they get there" or "gusts that they hardly notice on the road";
                using var land = InTheWind(Path.Combine(directory, $"{what.GetHashCode(StringComparison.Ordinal):x}-{execution}.sim"), 700, wind, roads, execution);
                Require((tooShort || Meals(land) >= (execution == "host" ? least * 2 / 3 : least)) && Walks(land) <= (what == "too short" && execution == "host" ? 80 : most * (execution == "host" ? 4 : 3) / 3), $"{what}, {execution}: {Learned(land)}. {land}");
            }
    }

    // She has had enough and stays under her roof while the wind blows. When it calms down she gets hungry sooner or later. When does she set off?
    private static void WhenTheyGo(string directory)
    {
        const string Three = "cabin-home:2 home-barn:1", Five = "cabin-home:3 home-barn:2";
        int n = 0;
        foreach (var (what, roads, wind, hungryAt, food, goes) in new (string, string, (int, int)[], int, int, int?)[]
        {
            ("long enough each time", Three, [(50, 2), (10, 5)], 0, 50, 0), ("there's still time", Three, [(50, 2), (10, 5)], 1, 50, 1), ("just enough", Three, [(50, 2), (10, 5)], 2, 20, 2),
            // It has never been this calm for longer than five ticks. So she waits for a better moment, or until it's longer than ever.
            ("too late this time", Three, [(50, 2), (10, 5)], 3, 20, 6),
            ("two strengths, one calm", Three, [(50, 2), (10, 4), (5, 4)], 6, 20, 9), ("two strengths, still early", Three, [(50, 2), (10, 4), (5, 4)], 3, 20, 3),
            ("a long one comes after a short one", Three, [(50, 1), (10, 6), (50, 1), (10, 2)], 0, 50, 0), ("a short one comes after a long one", Three, [(50, 1), (10, 2), (50, 1), (10, 6)], 0, 50, 3),
            // It's longer than any that came after such a calm. So she thinks of the others, and one of them was long enough.
            ("longer than expected", Five, [(50, 1), (10, 2), (50, 1), (10, 9)], 3, 50, 3),
            ("never long enough so far", Five, [(50, 1), (10, 2)], 0, 20, 0), ("longer than ever", Five, [(50, 1), (10, 2)], 3, 20, 5), ("longer than ever, and long gone", Five, [(50, 1), (10, 2)], 9, 20, 9),
            // After a calm of four there was a longer one every third time. By that alone it wouldn't be worth it to her, but no trip has failed yet. So she tries it right away.
            ("sometimes, and she's a bit hungry", Five, [(50, 1), (10, 4), (50, 1), (10, 4), (50, 1), (10, 4), (50, 1), (10, 9), (50, 1), (10, 4)], 0, 50, 0), ("sometimes, and she's very hungry", Five, [(50, 1), (10, 4), (50, 1), (10, 4), (50, 1), (10, 4), (50, 1), (10, 9), (50, 1), (10, 4)], 0, 5, 0),
        })
        {
            using var land = new Land(Path.Combine(directory, $"when-{n++}.sim"), roads, pantries: "barn");
            land.Change("shelter", "cabin"); land.Learn("barn"); land.Lose("food", 90);
            int revision = 0;
            // One gust drives her back, so she hasn't learned anything from trips yet.
            Gust(land, 50, ref revision); land.To(land.Now + 10); Gust(land, 10, ref revision);
            for (int i = 0; i < 60 && land.Mind.Step?.Destination != "barn"; i++) land.To(land.Now + 1);
            Gust(land, 50, ref revision); land.To(land.Now + 10);
            Require(land.Mind is { Place: "cabin", Step: null, Storm: { Losses: 0 } }, $"Setup, {what}: driven back. {Learned(land)}. {land}");
            land.Game.ReportNeedDelta(new("danger", "fed", Me, "food", 100 - land.Level("food"), land.Now, "guild", "fed"));
            // Until they no longer remember anything else.
            for (int i = 0; i < 24 || i % wind.Length != 0; i++) { Gust(land, wind[i % wind.Length].Item1, ref revision); land.To(land.Now + wind[i % wind.Length].Item2); }
            Gust(land, 50, ref revision); land.To(land.Now + 1);
            foreach (var (severity, ticks) in what.StartsWith("two", StringComparison.Ordinal) ? wind[1..] : [(10, 40)])
            {
                if (severity == 5) break;
                Gust(land, severity, ref revision);
            }
            long calm = land.Now;
            void Until(long tick) { for (; land.Now < tick; land.To(land.Now + 1)) if (what.StartsWith("two", StringComparison.Ordinal) && land.Now == calm + 4) Gust(land, 5, ref revision); }
            Until(calm + hungryAt);
            land.Game.ReportNeedDelta(new("danger", "hungry", Me, "food", food - 100, land.Now, "guild", "hungry"));
            Until(calm + 20);
            long? left = land.Log.FirstOrDefault(e => e.Tick >= calm && e.Kind == "seek")?.Tick - calm;
            Require(left == goes && land.Mind.Storm!.Wind.Length == 16, $"{what}: she sets off after {left} ticks instead of {goes}. {JsonSerializer.Serialize(land.Mind.Storm)} {land}");
        }
    }

    // The bread is under a roof as well. A trip that was only just short enough still counts as one that worked out.
    private static void WellUnderARoof(string directory)
    {
        using var land = new Land(Path.Combine(directory, "well.sim"), "cabin-home:2 home-barn:1", pantries: "barn", more: "altar-cabin", decay: 1);
        foreach (string roof in new[] { "cabin", "barn" }) land.Change("shelter", roof);
        land.Game.AddNeed(new(Me, "faith", 100));
        land.Learn("cabin", "barn");
        int revision = 0, i = 0;
        // Four ticks strong and three weak, which is just as long as the way. She wants to eat in one place and to pray in the other.
        void Blow() { if (i % 7 is 0 or 4) Gust(land, i % 7 == 0 ? 50 : 10, ref revision); if (i % 14 == 0 && land.Level("faith") > 20) land.Lose("faith", 20); i++; land.To(land.Now + 1); }
        // One gust drives her back, so she begins to remember.
        Gust(land, 10, ref revision); land.Lose("faith", 80); land.Lose("food", land.Level("food") - 20);
        for (int k = 0; k < 40 && land.Mind.Step?.Destination != "home"; k++) land.To(land.Now + 1);
        Gust(land, 50, ref revision); land.To(land.Now + 6);
        Require(land.Mind.Storm != null, $"Setup: driven back. {land}");
        while (i < 350) Blow();
        Require(land.Mind.Storm is { Wins: > 3 } known && known.Wins > known.Losses && Meals(land) > 2, $"Trips that worked out count: {Learned(land)}. {land}");
        // Halfway there's nothing to do for her any more, so she only looks for a roof. What she does there later says nothing about the trip.
        while (i < 700 && land.Mind is not { Storm.Risky: "barn", Place: "cabin", Step.Destination: "home", Step.ActionId: null }) Blow();
        Require(land.Mind is { Storm.Risky: "barn", Place: "cabin" }, $"Setup: on a trip that's only just short enough. {Learned(land)}");
        int wins = land.Mind.Storm!.Wins, losses = land.Mind.Storm.Losses;
        land.Game.ReportNeedDelta(new("danger", "fed", Me, "food", 100 - land.Level("food"), land.Now, "guild", "fed"));
        int acts = land.Log.Count(e => e.Kind == "act");
        for (int tick = 0; tick < 12; tick++) { if (tick == 6) land.Lose("food", 50); Gust(land, 10, ref revision); land.To(land.Now + 1); }
        Require(land.Mind.Storm is { Risky: null } storm && storm.Wins == wins && storm.Losses <= losses + 1 && land.Log.Count(e => e.Kind == "act") > acts, $"She goes back: {wins} and {losses} before, {Learned(land)}. {land}");
    }

    // Somebody with a goal looks several steps ahead. The whole way counts for them as well.
    private static void WithAGoal(string directory)
    {
        // What she does there doesn't make the way any longer, and the last road isn't all of it.
        foreach (var (calm, least, most) in new[] { (2, 9, 80), (4, 9, 150), (6, 15, 90), (7, 12, 90), (8, 12, 80) })
        {
            using var land = InTheWind(Path.Combine(directory, $"goal-{calm}.sim"), 700, [(50, 4), (10, calm)], "cabin-home:3 home-barn:3", goal: true);
            Require(Meals(land) >= least && Walks(land) <= most, $"With a goal, calms of {calm}: {Learned(land)}. {land}");
            // Seven ticks are longer than the way. So she needn't just try it.
            Require(calm < 7 || land.Mind.Storm is null or { Wins: <= 2, Losses: 0 }, $"With a goal, calms of {calm}, it's long enough: {Learned(land)}.");
        }
    }

    // She has been out so often that the numbers get halved. That can be saved at any time.
    private static void ManyTrips(string directory)
    {
        string slot = Path.Combine(directory, "many.sim");
        using (var land = InTheWind(slot, 120, [(50, 4), (10, 3)])) land.Game.Save();
        var manifest = new HostManifest(1, "danger", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]) { Judgment = "exact" };
        SaveEdits.Open(manifest, slot, save => { var storm = save["behavior"]!["autonomy"]!["minds"]![0]!["storm"]!; storm["wins"] = 60; storm["losses"] = 4; }, game =>
        {
            int revision = 1_000;
            for (int i = 0; i < 300; i++)
            {
                var now = game.ReadAutonomy(new());
                if (i % 7 is 0 or 4) game.ReportHazard(new("storm", "global", i % 7 == 0 ? 50 : 10, "rain", now.Tick, now.Tick + 1_000, ++revision, "watch"));
                game.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1));
            }
            var storm = game.ReadAutonomy(new(Me)).Actor!.Storm!;
            Require(storm.Wins + storm.Losses is > 32 and < 64 && storm.Wins < 60, $"After more trips: {JsonSerializer.Serialize(storm)}");
        });
    }

    // She sleeps under her roof and has promised to work out there. In every calm the job would be worth getting up for, but none is long enough for the way. She tries it a few times, and then she stays in bed.
    private static void StaysInBed(string directory)
    {
        using var land = InTheWind(Path.Combine(directory, "bed.sim"), 60, [(50, 1), (10, 1)]);
        land.Game.DefineSustainedActivity(new("nap", 1, "cabin", 1, 1, 60, [new("rest", 1)], Importance: 30, SafeToInterruptBeforeMin: true));
        int revision = 100, reports = 0, naps = 0;
        Gust(land, 50, ref revision);
        for (int i = 0; i < 40 && land.Mind is not { Place: "cabin", Step: null }; i++) land.To(land.Now + 1);
        land.Game.ReportNeedDelta(new("danger", "fed", Me, "food", 100 - land.Level("food"), land.Now, "guild", "fed"));
        land.Game.AddNeed(new(Me, "rest", 20)); land.Commit("job", 60, "barn");
        for (int i = 0; i < 300; i++)
        {
            Gust(land, i % 6 < 4 ? 50 : 10, ref revision);
            if (land.Game.SustainedActivityStatus(new(Me)).Active.SingleOrDefault() is { } nap)
            {
                string phase = nap.State switch { "entering" => "entered", "releasing" => "released", _ => "occupied" };
                if (phase == "entered") naps++;
                land.Game.ReportSustainedActivity(new("danger", $"nap{reports++}", Me, nap.OccurrenceId, nap.ActivityId, phase, land.Now, Elapsed: phase == "entered" ? 0 : (int)(land.Now - nap.StartedAt), SafeInterrupt: true));
            }
            land.To(land.Now + 1);
        }
        Require(naps is > 0 and < 7 && land.Mind.Place == "cabin", $"{naps} naps, and she's at {land.Mind.Place}. {land}");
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
        // With a goal she has to earn some coins twice, and then she buys something to eat. All of that is in the cellar.
        foreach (string first in new[] { "pray", "earn" })
        foreach (int smoke in new[] { 0, 20 })
        {
            bool goal = first == "earn";
            using var land = new Land(Path.Combine(directory, $"covered-{smoke}-{first}.sim"), "cabin-home:2 home-barn:1 cabin-cellar:2", pantries: "", more: goal ? "altar-barn stall-cellar counter-cellar" : "altar-cellar toy-barn");
            foreach (string roof in new[] { "cabin", "cellar" }) land.Change("shelter", roof);
            foreach (string need in new[] { "faith", "joy" }) land.Game.AddNeed(new(Me, need, 100));
            string outside = goal ? "faith" : "joy";
            land.Learn("cellar", "barn"); land.Lose(outside, 90);
            int revision = 0;
            for (int i = 0; i < 200 && land.Mind is not { Place: "cabin", Step: null, Storm: not null }; i++) { Gust(land, i % 2 == 0 ? 50 : 10, ref revision); land.To(land.Now + 1); }
            land.Game.ReportNeedDelta(new("danger", "enough", Me, outside, 100 - land.Level(outside), land.Now, "guild", "enough"));
            for (int i = 0; i < 20; i++) { Gust(land, i % 2 == 0 ? 50 : 10, ref revision); land.To(land.Now + (i % 2 == 0 ? 2 : 5)); }
            Gust(land, 50, ref revision); land.To(land.Now + 1); Gust(land, 10, ref revision); land.To(land.Now + 4);
            // It has never been calm for more than five ticks. Out in the open, one more tick wouldn't be enough for anything that's two ticks away.
            Require(land.Mind is { Place: "cabin", Step: null, Storm: { Severity: 10 } }, $"Setup: she has been driven back, and it's weak right now. {land}");
            long doubt = land.Now;
            if (smoke > 0) Require(land.Game.ReportHazard(new("smoke", "site", smoke, "smoke", doubt, null, 1, "watch", ["cellar"])), "Setup: smoke.");
            if (goal) { land.Game.AddNeed(new(Me, "coin", 0)); land.Lose("food", 95); Require(land.Game.SetAmbition(new(Me, "food", 1, land.Now + 1_000, 1, Depth: 3, Budget: 200)), "Setup: a goal."); }
            else land.Lose("faith", 100);
            land.To(doubt + 4);
            Require(land.Log.FirstOrDefault(e => e.Tick >= doubt && e.Kind == "act" && e.Step!.ActionId == first)?.Tick == doubt + 2, $"She goes at once, under a roof all the way: {first}, smoke {smoke}, doubt at {doubt}. {string.Join(" ", land.Log.Where(e => e.Tick >= doubt).Select(e => $"{e.Tick}:{e.Kind}@{e.SiteId}"))}");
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
        // A fire breaks out in front of the bread while she's still on the first road. Or a job there is called off, on the first road or on the second.
        foreach (string what in new[] { "fire", "called off, home", "called off, barn", "over, barn" })
        {
            using var land = new Land(Path.Combine(directory, $"first-{what[^4..]}.sim"), "cabin-home:2 home-barn:3", pantries: "barn", decay: 0);
            land.Change("shelter", "cabin"); land.Learn("barn");
            int revision = 0;
            Gust(land, 10, ref revision); land.To(land.Now + 12);
            Require(land.Mind is { Place: "cabin", Step: null, Storm: null }, $"Setup: under the roof. {land}");
            if (what == "fire") land.Lose("food", 60); else land.Commit("job", 50, "barn", ticks: what == "over, barn" ? 8 : 5_000);
            string road = what.EndsWith("barn") ? "barn" : "home";
            for (int i = 0; i < 40 && land.Mind.Step?.Destination != road; i++) land.To(land.Now + 1);
            Require(land.Mind.Step?.Destination == road, $"Setup: on the road. {land}");
            if (what == "fire") Require(land.Game.ReportHazard(new("fire", "site", 90, "fire", land.Now, null, 1, "watch", ["barn"])), "Setup: a fire.");
            else if (what.StartsWith("called")) Require(land.Game.SetCommitment(land.Mind.Goals!.Single(g => g.Rule.GoalId == "job").Rule with { Revision = 2, Active = false }), "Setup: called off.");
            land.To(land.Now + 14);
            Require(land.Mind is { Place: "cabin", Storm: null }, $"{what}: {Learned(land)}. {land}");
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
        foreach (var (field, wrong) in new[] { ("severity", 0), ("severity", 101), ("wins", -1), ("losses", -1), ("wins", 65), ("since", -1), ("since", 9_999), ("failedAt", -1), ("failedAt", 9_999), ("arrives", 5) })
            land.Damaged("Invalid memory of a storm.", mind => mind["storm"]![field] = wrong);
        land.Damaged("Supply a nonblank ID", mind => mind["storm"]!["risky"] = "");
        foreach (var (field, wrong) in new[] { ("severity", 0), ("severity", 101), ("ticks", 0) }) land.Damaged("Invalid memory of a storm.", mind => mind["storm"]!["wind"]![0]![field] = wrong);
        land.Damaged("Invalid memory of a storm.", mind => { var wind = mind["storm"]!["wind"]!.AsArray(); while (wind.Count < 17) wind.Add(wind[0]!.DeepClone()); });
    }
}
