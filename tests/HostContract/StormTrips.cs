#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>Trips between two gusts: which ones have worked out, when they try again, and what has nothing to do with the storm (#565).</summary>
internal static partial class DangerOnTheWayContract
{
    /// <summary>Goes on with the weather from a moment on.</summary>
    private static void Blows(Land land, int ticks, Func<int, int> severity, ref int revision, bool reopen = false)
    {
        for (int i = 0, last = -1; i < ticks; i++)
        {
            if (severity(i) != last) Gust(land, last = severity(i), ref revision);
            land.To(land.Now + 1, reopen);
        }
    }

    // Three short calms and a long one. She has waited for the long one, and nothing else happens in the meantime. Then she brings back what she has borrowed, takes a ticket, or does her job or an order.
    // Each of these has worked out, so the next time she dares more.
    private static void WhateverTheyGoFor(string directory)
    {
        // The second time the short calms are as long as the way. So it's not enough to look once it has been calm for as long as that.
        foreach (int[] calms in new[] { new[] { 2, 2, 2, 12 }, [4, 4, 4, 14] })
        {
        int all = calms.Sum() + 2 * calms.Length, way = calms[0] / 2;
        int Weather(int tick)
        {
            tick %= all;
            foreach (int calm in calms) { if (tick < 2) return 50; if (tick < 2 + calm) return 10; tick -= 2 + calm; }
            return 50;
        }
        foreach (string what in new[] { "a loan", "a job", "a ticket", "an order" })
        {
            using var land = new Land(Path.Combine(directory, $"{what[2..].Trim()}-{way}.sim"), $"cabin-home:2 home-attic:{way}", execution: "host");
            land.Change("shelter", "cabin"); land.Learn("attic"); land.Danger = "nowhere";
            int revision = 0;
            if (what == "a loan")
            {
                land.Game.BindActor(new("house", "house", "institution")); land.Game.BindActor(new("keeper", "keeper", "person")); land.Game.AddNeed(new("keeper", "pay", 100)); land.Game.EnrollActor(new("keeper", "attic"));
            }
            land.Game.ReportFacility(new(Me, "attic", "guild", 1, land.Now, true, true, []));
            Gust(land, 50, ref revision);
            land.To(land.Now + 8);
            land.Commit("first", 50, "attic");
            for (int i = 0; i < 20 && (i < 5 || land.Mind is not { Place: "cabin", Step: null }); i++) Blows(land, all, Weather, ref revision);
            Require(land.Mind is { Place: "cabin", Step: null, Storm: { Risky: null, Wind.Length: > 7 } }, $"Setup: she knows the storm. {Learned(land)} {land}");
            if (what == "a loan") Require(land.Game.BorrowAsset(new("kit", "tool", "house", "house", Me, "guild", "lent", land.Now, "cabin", "good", land.Now + 1, [new AssetReturnSite("attic")], ["keeper"], Importance: 50)), "Setup: a loan.");
            else if (what == "a job") land.Commit("job", 50, "attic");
            else
            {
                land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
                if (what == "a ticket") Require(land.Game.PostShortageOrder(new("ticket", "coat", "coat", 1, "torn", "mending", 1, "whole", "attic", "guild", land.Now + 4_000, Importance: 50)), "Setup: a ticket.");
                else Require(land.Game.OpenOrder(new("coat", Me, "coat", 1, "torn", "mending", 1, "whole", "attic", "guild", land.Now + 4_000, Importance: 50)), "Setup: an order.");
            }
            long start = land.Now;
            Blows(land, all, Weather, ref revision, reopen: what == "a loan");
            var there = land.Log.FirstOrDefault(e => e.Tick >= start && e.SiteId == "attic" && e.Kind is "returnAsset" or "act" or "operate");
            Require(there != null && land.Log.Count(e => e.Tick >= start && e.Kind == "arrived" && e.ActorId == Me) <= (calms[0] == 2 ? 8 : 16), $"{what}, calms of {calms[0]}: done at {there?.Tick - start}. {Learned(land)} {land}");
        }
        }
    }

    // Short gusts, and calms of any length. Whether a trip works out is luck. If it does, that counts, whatever they've gone for. Otherwise they'd soon hardly go any more.
    private static void WorksOut(string directory)
    {
        int lucky = 0;
        for (int seed = 1; seed <= 6; seed++)
        {
            var random = new Random(seed);
            using var land = new Land(Path.Combine(directory, $"luck-{seed}.sim"), "cabin-home:3 home-attic:2", execution: "host");
            land.Change("shelter", "cabin"); land.Learn("attic"); land.Danger = "nowhere";
            land.Game.BindActor(new("house", "house", "institution")); land.Game.BindActor(new("keeper", "keeper", "person")); land.Game.AddNeed(new("keeper", "pay", 100)); land.Game.EnrollActor(new("keeper", "attic"));
            land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 1)]));
            // One order after the other, and after a while something that she has borrowed.
            int revision = 0, reports = 0, orders = 0, calm = 0;
            bool lent = false, back = false;
            int steps = 0;
            for (int i = 0; i < 1_000 || lent && !back && i < 1_500; i++)
            {
                if (i >= reports * 90 && !land.Mind.Waiting) land.Game.ReportFacility(new(Me, "attic", "guild", ++reports, land.Now, true, true, []));
                if (calm-- == 0) Gust(land, 80, ref revision); else if (calm < 0) { Gust(land, 10, ref revision); calm = random.Next(1, 6); }
                if (land.Mind is { LastResult: { Kind: "processed" or "delivered" } done, Storm: { Risky: "attic" } felt } && done.Tick == land.Now)
                {
                    steps++;
                    land.To(land.Now + 1);
                    // After 64 trips both numbers are halved, so that the later ones count for more.
                    Require(land.Mind.Storm!.Wins == (felt.Wins + felt.Losses >= 64 ? felt.Wins / 2 : felt.Wins) + 1, $"She has worked on the order: {Learned(land)}. {land}");
                }
                if (lent && !back && land.Mind.LastResult?.Kind == "assetReturned")
                {
                    back = true;
                    if (land.Mind.Storm is { Risky: "attic" } before)
                    {
                        lucky++;
                        land.To(land.Now + 1);
                        Require(land.Mind.Storm!.Wins == before.Wins + 1, $"She has brought it back: {Learned(land)}. {land}");
                    }
                }
                if (land.Mind is { Place: "cabin", Step: null } && (orders == 0 || land.Game.OrderStatus(new($"coat{orders}")).Status == "delivered") && (!lent || back))
                {
                    if (i > 300 && !lent) lent = land.Game.BorrowAsset(new("kit", "tool", "house", "house", Me, "guild", "lent", land.Now, "cabin", "good", land.Now + 1, [new AssetReturnSite("attic")], ["keeper"], Importance: 60));
                    else Require(land.Game.OpenOrder(new($"coat{++orders}", Me, $"cloth{orders}", 1, "torn", "mending", 1, "whole", "attic", "guild", land.Now + 40_000, Importance: 60)), "Setup: an order.");
                }
                land.To(land.Now + 1);
            }
            Require(orders >= 18 && back && steps > 0, $"Weather {seed}: {orders} orders in {land.Now} ticks, brought back: {back}. {Learned(land)}");
        }
        Require(lucky > 0, "None of these trips was risky.");
    }

    // The wind is different every time, and it's never calm for as long as the way takes. If she never tried again after the first few failures, she wouldn't eat until the storm is over.
    private static void NeverTheSame(string directory)
    {
        foreach (int seed in new[] { 1033, 1036 })
        {
            var random = new Random(seed);
            var wind = Enumerable.Range(0, 200).SelectMany(_ => new[] { (new[] { 30, 50, 60, 80, 100 }[random.Next(5)], random.Next(1, 4)), (new[] { 5, 10, 15 }[random.Next(3)], random.Next(1, 4)) }).ToArray();
            using var land = InTheWind(Path.Combine(directory, $"never-{seed}.sim"), 800, wind, seed == 1033 ? "cabin-home:2 home-barn:4" : "cabin-home:3 home-barn:3", seed == 1033 ? "host" : "sim");
            Require(Meals(land) >= 10, $"Weather {seed}: {Learned(land)}. {land}");
        }
    }

    // One more tick. If a trip has worked out in it, she has just done something at the place that was risky to get to, and not before she could have been there.
    private static void Tick(Land land)
    {
        var before = land.Mind.Storm;
        land.To(land.Now + 1);
        if (land.Mind is { Storm: { } now, LastResult: { } last } && now.Wins > (before?.Wins ?? 0))
            Require(before?.Risky == last.SiteId && last.Tick >= before.Arrives, $"That's no trip that worked out: {JsonSerializer.Serialize(last)} for {before?.Risky} at {before?.Arrives}. {land}");
    }

    // She has to earn something in the shop before she can buy bread at the market. That's one way after the other, with some work in between. Every trip that works out counts, whichever place she goes to first.
    private static void EarnsAndBuys(string directory)
    {
        foreach (int calm in new[] { 5, 8, 9 })
        {
            using var land = new Land(Path.Combine(directory, $"earns-{calm}.sim"), "home-shop:2 shop-market:3", pantries: "", decay: 1, more: "stall-shop counter-market");
            land.Change("shelter", "home"); land.Learn("shop", "market"); land.Game.AddNeed(new(Me, "coin", 2));
            land.Log.Clear();
            int revision = 0;
            for (int i = 0; i < 600; i++)
            {
                if (i % (calm + 4) is var at && (at == 0 || at == 4)) Gust(land, at == 0 ? 50 : 10, ref revision);
                if (land.Level("coin") == 0) land.Lose("coin", -2);
                Tick(land);
            }
            int meals = land.Log.Count(e => e.Kind == "act" && e.Step?.ActionId == "buy");
            Require(meals >= 10 && Walks(land) <= (calm == 5 ? 110 : 90) && (calm > 5 || land.Mind.Storm!.Wins > 0), $"Calms of {calm}: {meals} purchases, {Learned(land)}. {land}");
        }
    }

    // Something hot from the shop is needed at the market, and it cools down on the way. The shop is near enough, so it says nothing about the trip that they've been there. It's the same for somebody with a goal who eats at the barn and then goes on to the shrine.
    private static void OnlyTheLastPlace(string directory)
    {
        // The gusts take four ticks. In a calm of three it never works, and she learns that also if the gust comes just when she has got something hot. In six ticks it does, and she only gets something hot when she can really go on.
        // With a goal and calms of eight it's no problem at all, so hardly any trip fails.
        foreach (var (calm, execution, goal) in new[] { (3, "sim", false), (3, "host", false), (6, "sim", false), (8, "sim", true), (8, "host", true) })
        {
            using var land = new Land(Path.Combine(directory, $"hot-{calm}-{execution}-{goal}.sim"), "home-shop:2 shop-market:3", pantries: "", decay: 1, more: "leaf-shop counter-market", execution: execution);
            land.Danger = "nowhere";
            land.Game.DefineNeed(new("heat", 10, 1));
            land.Change("shelter", "home"); land.Learn("shop", "market");
            land.Game.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 10)], Cost: 50)); land.Game.DefineAction(new("dine", 1, "counter", 1, 1, [new("heat", -5), new("food", 60)]));
            land.Game.AddNeed(new(Me, "heat", 0)); land.Log.Clear();
            if (goal) Require(land.Game.SetAmbition(new(Me, "food", 1, land.Now + 5_000)), "Setup: a goal.");
            int revision = 0;
            for (int i = 0; i < 1_000; i++)
            {
                if (i % (4 + calm) is 0 or 4) Gust(land, i % (4 + calm) == 0 ? 80 : 10, ref revision);
                Tick(land);
            }
            int boils = land.Log.Count(e => e.Kind == "act" && e.Step?.ActionId == "boil"), dines = land.Log.Count(e => e.Kind == "act" && e.Step?.ActionId == "dine");
            Require(land.Mind.Storm is { } storm && (calm == 3 ? boils is > 0 and < 40 && storm is { Wins: 0, Losses: > 0 } && Walks(land) < 90 : calm == 6 ? dines >= 20 && storm.Wins >= 10 : dines >= 15 && boils < 170 && storm.Losses <= 2),
                $"Calms of {calm}, {execution}, a goal: {goal}. {boils} times something hot, eaten {dines} times. {Learned(land)}. {land}");
        }
        using (var land = new Land(Path.Combine(directory, "shrine.sim"), "cabin-home:2 home-barn:1 home-shrine:4", pantries: "barn", decay: 1, more: "altar-shrine"))
        {
            land.Change("shelter", "cabin"); land.Learn("barn", "shrine"); land.Game.AddNeed(new(Me, "faith", 100)); land.Log.Clear();
            Require(land.Game.SetAmbition(new(Me, "food", 1, land.Now + 8_000)), "Setup: a goal.");
            int revision = 0, walks = 0;
            for (int i = 0; i < 1_400; i++)
            {
                int at = i < 700 ? i % 12 : (i - 700) % 6;
                if (at == 0 || at == (i < 700 ? 2 : 4)) Gust(land, at == 0 ? i < 700 ? 60 : 45 : 10, ref revision);
                if (i == 700) { Require(land.Mind.Storm is not { Wins: > 6 }, $"The bread was near enough all the time: {Learned(land)}"); walks = Walks(land); }
                if (i % 3 == 0 && land.Level("faith") > 0) land.Lose("faith", 1);
                land.To(land.Now + 1);
            }
            Require(Walks(land) - walks < 130, $"Then the calms are too short: {Walks(land) - walks} walks. {Learned(land)}");
        }
    }

    // There's an order that she can't go on with, and she waits for it under her roof. When a gust comes, she goes back there to wait. That's the storm as well, so she learns from it like anybody else.
    private static void WaitsForAnOrder(string directory)
    {
        var walks = new List<int>();
        foreach (bool order in new[] { false, true })
        {
            using var land = new Land(Path.Combine(directory, $"waits-{order}.sim"), "cabin-home:2 home-barn:2", pantries: "barn", decay: 1, execution: "host");
            land.Change("shelter", "cabin"); land.Learn("barn", "cabin"); land.Danger = "nowhere";
            if (order)
            {
                land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2, "needle")])); land.Game.ReportFacility(new(Me, "barn", "guild", 1, land.Now, false, true, ["needle"]));
                Require(land.Game.OpenOrder(new("coat", Me, "coat", 1, "torn", "mending", 1, "whole", "barn", "guild", land.Now + 40_000, Importance: 95)), "Setup: an order.");
            }
            land.Log.Clear();
            int revision = 0;
            Blows(land, 700, tick => tick % 4 < 2 ? 38 : 10, ref revision);
            walks.Add(Walks(land));
            Require(land.Mind.Storm is { Losses: > 0 }, $"With an order: {order}, she knows the storm. {Learned(land)}. {land}");
        }
        Require(walks[1] <= walks[0] * 5 / 4, $"{walks[0]} walks without the order, {walks[1]} with it.");
    }

    // It rains the whole time, and that has never kept her from anything. A fire breaks out where she wanted to work on an order or bring something back, or the place closes. That isn't the rain's fault.
    private static void NotTheRain(string directory)
    {
        foreach (string what in new[] { "a fire, an order", "a fire, a loan", "closed, an order", "closed, a loan" }) foreach (string road in new[] { "home", "attic" })
        {
            using var land = new Land(Path.Combine(directory, $"{what.Replace(", ", "-").Replace(' ', '-')}-{road}.sim"), "cabin-home:2 home-attic:3", execution: "host");
            land.Change("shelter", "cabin"); land.Learn("attic"); land.Danger = "nowhere";
            int revision = 0;
            Gust(land, 10, ref revision); land.To(land.Now + 12);
            Require(land.Mind is { Place: "cabin", Step: null, Storm: null }, $"Setup: under her roof. {land}");
            land.Game.ReportFacility(new(Me, "attic", "guild", 1, land.Now, true, true, []));
            if (what.EndsWith("order"))
            {
                land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
                Require(land.Game.OpenOrder(new("coat", Me, "coat", 1, "torn", "mending", 1, "whole", "attic", "guild", land.Now + 4_000, Importance: 50)), "Setup: an order.");
            }
            else
            {
                land.Game.BindActor(new("house", "house", "institution")); land.Game.BindActor(new("keeper", "keeper", "person")); land.Game.AddNeed(new("keeper", "pay", 100)); land.Game.EnrollActor(new("keeper", "attic"));
                Require(land.Game.BorrowAsset(new("kit", "tool", "house", "house", Me, "guild", "lent", land.Now, "cabin", "good", land.Now + 1, [new AssetReturnSite("attic")], ["keeper"], Importance: 50)), "Setup: a loan.");
            }
            for (int i = 0; i < 80 && land.Mind.Step?.Destination != road; i++) land.To(land.Now + 1);
            Require(land.Mind.Step?.Destination == road, $"Setup, {what}: on the road. {land}");
            if (what.StartsWith("a fire")) Require(land.Game.ReportHazard(new("fire", "site", 90, "fire", land.Now, null, 1, "watch", ["attic"])), "Setup: a fire.");
            else land.Game.ReportFacility(new(Me, "attic", "guild", 2, land.Now, false, false, []));
            land.To(land.Now + 14);
            Require(land.Mind.Storm == null, $"{what}, on the road to {road}: {Learned(land)}. {land}");
        }
    }

    // She cooks under her roof, and that takes long. The way to the barn is short, so it only has to stay calm for that.
    private static void CooksFirst(string directory)
    {
        foreach (bool goal in new[] { false, true })
        {
            using var land = new Land(Path.Combine(directory, $"cooks-{goal}.sim"), "cabin-home:2 home-barn:1", pantries: "", decay: 1, more: "sofa-cabin counter-barn");
            land.Change("shelter", "cabin"); land.Learn("cabin", "barn");
            land.Game.DefineAction(new("cook", 1, "sofa", 1, 10, [new("tea", 10)], Cost: 50)); land.Game.DefineAction(new("dine", 1, "counter", 1, 1, [new("tea", -10), new("food", 60)]));
            land.Game.AddNeed(new(Me, "tea", 0));
            if (goal) Require(land.Game.SetAmbition(new(Me, "food", 1, land.Now + 5_000, Depth: 3, Budget: 200)), "Setup: a goal.");
            land.Log.Clear();
            int revision = 0;
            Blows(land, 800, tick => tick % 9 < 3 ? 60 : 10, ref revision);
            int cooks = land.Log.Count(e => e.Kind == "act" && e.Step?.ActionId == "cook"), eats = land.Log.Count(e => e.Kind == "act" && e.Step?.ActionId == "dine");
            Require(eats >= 16 && cooks <= 2 * eats + 2, $"With a goal: {goal}, she cooks {cooks} times and eats {eats} times. {Learned(land)}");
        }
    }

    // The bread is under a roof, and so is the altar, but the way from one to the other isn't. A gust on the road is still a gust, and no calm is long enough.
    private static void RoofAtTheEnd(string directory)
    {
        foreach (string execution in new[] { "sim", "host" })
        foreach (bool around in new[] { false, true })
        {
            using var land = new Land(Path.Combine(directory, $"roofs-{execution}-{around}.sim"), "cabin-home:3 home-barn:3" + (around ? " cabin-shed:4 shed-barn:3" : ""), pantries: "barn", decay: 1, retention: 5_000, execution: execution, more: "altar-cabin");
            land.Change("shelter", "cabin"); land.Change("shelter", "barn"); land.Learn("barn"); land.Learn("cabin");
            land.Game.AddNeed(new(Me, "faith", 100));
            if (around)
            {
                land.Learn("shed");
                Require(land.Game.ReportHazard(new("smoke", "site", 12, "smoke", land.Now, null, 1, "watch", ["home"])), "Setup: some smoke on the shorter way.");
            }
            land.Log.Clear();
            int revision = 0;
            for (int i = 0; i < 700; i++)
            {
                if (i % 8 is 0 or 4) Gust(land, i % 8 == 0 ? 80 : 10, ref revision);
                if (i % 2 == 0 && land.Level("faith") > 0) land.Lose("faith", 1);
                land.To(land.Now + 1);
            }
            // They know that it hardly works. And if there's smoke at the first place, they don't go through it just because the other way isn't calm for long enough.
            Require(land.Log.Count(e => e.Kind == "act" && e.Step?.ActionId == "pray") >= 25 && Walks(land) <= 45 && land.Mind.Storm is { Losses: > 0 }, $"Two roofs, {execution}{(around ? ", smoke" : "")}: {Learned(land)}. {land}");
            Require(!around || !land.Log.Any(e => e.Kind == "arrived" && e.SiteId == "home"), $"Through the smoke, {execution}: {Learned(land)}. {land}");
        }
    }

    // Two gusts of different strength right after each other. There's no calm in between, not even one of no ticks.
    private static void OneAfterTheOther(string directory)
    {
        foreach (var wind in new[] { new[] { (80, 1), (50, 1), (10, 5), (80, 1), (50, 1), (10, 3) }, [(80, 1), (50, 2), (10, 6), (60, 1), (80, 1), (10, 2)], [(50, 1), (80, 2), (10, 2), (50, 1), (80, 1), (10, 4)] })
        foreach (string execution in new[] { "sim", "host" })
        {
            using var land = InTheWind(Path.Combine(directory, $"after-{wind[2].Item2}-{execution}.sim"), 500, wind, execution: execution);
            Require(Meals(land) >= 10 && Walks(land) <= 60, $"Calms of {wind[2].Item2} and {wind[5].Item2}, {execution}: {Learned(land)}. {land}");
        }
    }

    // A ticket for a place that she knows no way to. But she knows how strong the storm is that she'd be out in, so she leaves the ticket for somebody else until it's calm for long enough.
    private static void NeverSeen(string directory)
    {
        using var land = InTheWind(Path.Combine(directory, "unseen.sim"), 60, [(50, 2), (15, 1)], "cabin-home:2 home-barn:1 shed-hall:1", "host");
        int revision = 100;
        for (int i = 0; i < 40 && land.Mind is not { Place: "cabin", Step: null, Waiting: false }; i++) Blows(land, 3, tick => tick < 2 ? 50 : 15, ref revision);
        land.Game.ReportNeedDelta(new("danger", "fed", Me, "food", 100 - land.Level("food"), land.Now, "guild", "fed"));
        land.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
        Require(land.Game.PostShortageOrder(new("ticket", "coat", "coat", 1, "torn", "mending", 1, "whole", "hall", "guild", land.Now + 4_000, Importance: 44)), "Setup: a ticket.");
        string said = "";
        for (int i = 0; i < 20; i++)
        {
            Blows(land, 2, _ => 50, ref revision); Blows(land, 1, _ => 15, ref revision);
            said += land.Game.ShortageStatus(new(Status: "claimed")).Tickets.Length;
        }
        Blows(land, 12, _ => 15, ref revision);
        Require(!said.Contains('1') && land.Game.ShortageStatus(new(Status: "claimed")).Tickets.Length == 1, $"She takes it: {said}. {Learned(land)}. {land}");
    }

    // There's a job to do, but the calms are too short for it. So she lies down, in a gust or in a calm, and doesn't get up again at once.
    private static void LiesDown(string directory)
    {
        using var land = InTheWind(Path.Combine(directory, "lies.sim"), 60, [(50, 1), (10, 1)]);
        land.Game.DefineSustainedActivity(new("nap", 1, "cabin", 1, 1, 4, [new("rest", 1)], Importance: 30, SafeToInterruptBeforeMin: true));
        int revision = 100, reports = 0, calm = 0;
        Gust(land, 50, ref revision);
        for (int i = 0; i < 40 && land.Mind is not { Place: "cabin", Step: null }; i++) land.To(land.Now + 1);
        land.Game.ReportNeedDelta(new("danger", "fed", Me, "food", 100 - land.Level("food"), land.Now, "guild", "fed"));
        land.Game.AddNeed(new(Me, "rest", 5)); land.Commit("job", 60, "barn");
        for (int i = 0; i < 80; i++)
        {
            Gust(land, i % 7 < 5 ? 50 : 10, ref revision);
            if (land.Game.SustainedActivityStatus(new(Me)).Active.SingleOrDefault() is { } nap)
            {
                string phase = nap.State switch { "entering" => "entered", "releasing" => "released", _ => "occupied" };
                var said = land.Game.ReportSustainedActivity(new("danger", $"nap{reports++}", Me, nap.OccurrenceId, nap.ActivityId, phase, land.Now, Elapsed: phase == "entered" ? 0 : (int)(land.Now - nap.StartedAt), SafeInterrupt: true));
                Require(phase != "entered" || said.Decision == "continue", $"She gets up again at once: {said.Reason}. {Learned(land)}");
                if (phase == "entered" && i % 7 >= 5) calm++;
            }
            land.To(land.Now + 1);
        }
        Require(calm > 0, $"She never lay down in a calm. {land}");
    }

    // The storm is only at one place now. Nobody has to listen for it any more.
    private static void OnlyThere(string directory)
    {
        using var land = InTheWind(Path.Combine(directory, "there.sim"), 60, [(50, 2), (10, 2)]);
        for (int i = 0; i < 20 && land.Mind.Storm == null; i++) land.To(land.Now + 1);
        Require(land.Mind.Storm != null, $"Setup: she knows the storm. {land}");
        Require(land.Game.ReportHazard(new("storm", "site", 50, "rain", land.Now, land.Now + 1_000, 5_000, "watch", ["barn"])), "Setup: only at the barn.");
        Require(land.Mind.Storm == null, $"It's only at the barn: {Learned(land)}. {land}");
    }
}
