#nullable enable
using SocietySim.Hosting;

// Where people wait for an order they can't go on with, and what makes them leave (#503).
internal static partial class InTimeForLaterContract
{
    private static Land Away(string root, string roads, string learns, string bread = "hall", int retention = 5_000, bool regions = false)
    {
        var land = new Land(Path.Combine(root, $"waits-{Guid.NewGuid():N}.sim"), roads, execution: "host", twoDesks: bread, bench: "bread", retention: retention, regions: regions);
        if (learns != "") land.Learn(learns.Split(' '));
        return land;
    }

    private static void Shop(Land land, string place, int revision, bool open) => land.Game.ReportFacility(new(Me, place, "guild", revision, land.Now, open, true, []));

    // They've come for the order, and it's closed. Only for something that's worth more, or for bread they know that works, do they leave at once.
    private static void LeavesForWhatTheyKnow(string root)
    {
        foreach (string why in new[] { "bread", "nap", "small nap" })
        {
            using var land = Away(root, "home-lane:3 lane-hall:4", "lane hall");
            land.Game.AddNeed(new(Me, "food", 100));
            land.Game.DefineNeed(new("rest", 100, 0));
            land.Game.AddNeed(new(Me, "rest", 100));
            land.Game.DefineSustainedActivity(new("nap", 1, "hall", 1, 1, 20, [new("rest", 5)], StopThreshold: 90, SafeToInterruptBeforeMin: true));
            Give(land, "open", why == "nap" ? 10 : 95, where: "lane", within: 5_000);
            long now = land.Now;
            land.To(now + 1);
            Require(land.Mind.Step is { Purpose: "seek", Destination: "lane" }, $"{why}: setup, they go for the order. {land}");
            Shop(land, "lane", 2, false);
            Loses(land, why == "bread" ? "food" : "rest", why == "small nap" ? 60 : 100);
            land.To(now + 4);
            Require(land.Mind.Step?.Destination == (why == "small nap" ? null : "hall") && land.Mind.Place == "lane", $"{why}: they leave at once only for that. {land}");
        }
    }

    // On the way back for the order they get too weak for it. Waiting doesn't help, so they look for food at once.
    private static void TooWeakForTheOrder(string root)
    {
        using var land = Away(root, "home-lane:6 lane-hall:1", "lane");
        land.Game.AddNeed(new(Me, "food", 0));
        land.Game.DefineNeed(new("rest", 100, 0));
        land.Game.AddNeed(new(Me, "rest", 50));
        long now = land.Now;
        land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2, Effects: [new("rest", -30)])]));
        Shop(land, "home", 1, false);
        Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", now + 1_000, 50)), "Setup: an order.");
        land.To(now + 1);
        Shop(land, "home", 2, true);
        land.To(now + 7);
        Require(land.Mind.Step is { Purpose: "seek", Destination: "home" }, $"Setup: they turn around. {land}");
        Loses(land, "rest", 40);
        land.To(now + 40);
        Require(Ate(land) == now + 19, $"They look for food at once. {land}");
    }

    // The host doesn't let them pass on the way to the workshop. They haven't got there, so they look for food instead of waiting.
    private static void NotLetThrough(string root)
    {
        using var land = Away(root, "home-lane:2 lane-shop:2 lane-hut:1", "lane shop", "hut");
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "open", 50, where: "shop", within: 5_000);
        land.To(land.Now + 60, refuse: ("lane", "shop"));
        Require(Ate(land) != null && !OrderDone(land), $"They find the bread in the hut. {land}");
        land.To(land.Now + 60);
        Require(OrderDone(land), $"Later they get through. {land}");
    }

    // They've done the first piece in the shop when it closes, and the only place they haven't seen is behind a fire. They stay in the shop.
    private static void StaysInTheShop(string root)
    {
        using var land = Away(root, "home-shop:2 shop-hall:4 hall-attic:1", "shop hall", "attic");
        land.Game.AddNeed(new(Me, "food", 100));
        land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "half", 2), new("sew", "half", "done", 2)]));
        Shop(land, "shop", 1, true);
        Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "shop", "guild", land.Now + 5_000, 50)), "Setup: an order.");
        for (int i = 0; i < 20 && land.Mind.Step?.Work == null; i++) land.To(land.Now + 1);
        while (land.Mind.Step?.Work != null) land.To(land.Now + 1);
        land.Game.ReportHazard(new("fire", "site", 100, "fire", land.Now, land.Now + 300, 1, "watch", ["hall"]));
        Shop(land, "shop", 2, false);
        Loses(land, "food", 100);
        long now = land.Now;
        land.To(now + 1);
        for (int i = 0; i < 9 && land.Mind.Step != null; i++) land.To(land.Now + 1);
        now = land.Now;
        land.To(now + 100);
        Require(land.Mind.Place == "shop" && !land.Log.Any(e => e.Tick > now && e.Kind != "idle") && !OrderDone(land), $"They stay in the shop. {land}");
    }

    // While they're away the shop opens, and closes again before they get there. From then on they wait in the shop, and come back to it, not to where they waited before.
    private static void WaitsWhereTheyWaitedLast(string root)
    {
        using var land = Away(root, "home-lane:2 lane-shop:2 lane-hut:6", "lane shop", "nowhere", retention: 40);
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed", where: "shop", within: 5_000);
        long now = land.Now;
        land.To(now + 1);
        Require(land.Mind is { WaitsAt.SiteId: "home", Step.Destination: "lane" }, $"Setup: they've left to look around. {land}");
        Shop(land, "shop", 2, true);
        land.To(now + 3);
        Require(land.Mind is { WaitsAt.SiteId: "shop", Step.Destination: "shop" }, $"Setup: they go to the shop. {land}");
        Shop(land, "shop", 3, false);
        land.To(now + 4 + 20 + 1);
        Require(land.Mind is { WaitsAt.SiteId: "shop", Step.Destination: "lane" }, $"They've waited long enough, and look around. {land}");
        land.To(now + 55);
        Require(land.Mind.Place == "shop", $"They come back to the shop, not home. They're at {land.Mind.Place}. {land}");
    }

    // The way to the shop is behind a border, or another road is closed that they don't need. Only for the first one do they wait where they'd see it open.
    private static void BorderOnTheWay(string root)
    {
        foreach (bool matters in new[] { true, false })
        {
            using var land = Away(root, "home-lane:2 lane-shop:3 lane-hut:4", "lane shop", "hut", regions: true);
            land.Game.DefineRegion(new("fort", land.Now, "fort", SiteIds: ["shop"], AllowedAffiliations: ["guild"]));
            land.Game.SetRegionPolicy(new("closed", land.Now, "fort", GateTransit: true, AllowNeutralAccess: false));
            land.Game.AddNeed(new(Me, "food", 0));
            Give(land, matters ? "open" : "closed", where: matters ? "shop" : "home", within: 5_000);
            long now = land.Now;
            land.To(now + 60);
            Require(land.Mind.Place == (matters ? "lane" : "home") && Ate(land) != null, $"The border matters {matters}: they wait there. They're at {land.Mind.Place}. {land}");
            land.Game.SetRegionPolicy(new("open", land.Now, "fort", GateTransit: false, AllowNeutralAccess: true));
            land.To(now + 80);
            Require(OrderDone(land) == matters, $"The border matters {matters}: they see that it's open. {land}");
        }
    }

    // After the meal they don't go back through a fire, and not if they'd miss a job here. A nap here comes first, too.
    private static void ComesBackInTime(string root)
    {
        foreach (string what in new[] { "fire", "job", "nap" })
        {
            using var land = Away(root, "home-lane:3 lane-hall:4", "lane hall");
            land.Game.AddNeed(new(Me, "food", 0));
            land.Game.DefineNeed(new("rest", 100, 0));
            land.Game.AddNeed(new(Me, "rest", what == "nap" ? 60 : 100));
            land.Game.DefineSustainedActivity(new("nap", 1, "hall", 1, 1, 20, [new("rest", 5)], StopThreshold: 90, SafeToInterruptBeforeMin: true));
            Give(land, "closed", within: 5_000);
            long now = land.Now;
            land.To(now + 5);
            if (what == "fire") land.Game.ReportHazard(new("fire", "site", 1, "fire", land.Now, now + 40, 1, "watch", ["lane"]));
            if (what == "job") land.Commit("job", now + 18, now + 20, 90, "hall", action: "look");
            land.To(now + 12);
            Require(land.Mind.Place == "hall" && Ate(land) == now + 7, $"{what}: setup, they've eaten. {land}");
            land.To(now + 30);
            if (what == "nap") Require(land.Log.Any(e => e.Kind == "sustainedStart"), $"They take a nap first. {land}");
            else Require(land.Mind.Place == (what == "fire" ? "hall" : "home") && (what == "fire" || land.Done("job") != null), $"{what}: they wait for it. They're at {land.Mind.Place}. {land}");
            if (what == "fire") land.To(now + 60);
            Require(what == "nap" || land.Mind is { Place: "home", WaitsAt: null }, $"{what}: then they come back. They're at {land.Mind.Place}. {land}");
        }
    }

    // By the time they get to the shop they've forgotten that it was open. They go all the same, and wait there for news.
    private static void NewsRunsOutOnTheWay(string root)
    {
        using var land = Away(root, "home-shop:12", "", "nowhere", retention: 10);
        Give(land, "open", where: "shop", within: 5_000);
        land.To(1);
        Require(land.Mind.Step is { Purpose: "seek", Destination: "shop" }, $"They go to the shop. {land}");
        land.To(20);
        Shop(land, "shop", 2, true);
        land.To(40);
        Require(OrderDone(land), $"With the next news they go on. {land}");
    }

    // They wait in the shop and leave for a job in the hall. Afterwards they stay in the hall, and don't walk about. When the shop opens they go on with the order.
    private static void AfterAJob(string root)
    {
        using var land = new Land(Path.Combine(root, "job.sim"), "home-lane:3 lane-hall:4 lane-shop:1", execution: "host", allDesks: false);
        land.Learn("lane", "shop", "hall");
        Give(land, "open", 60, where: "shop", within: 5_000);
        long now = land.Now;
        land.To(now + 1);
        Shop(land, "shop", 2, false);
        land.To(now + 10);
        string waits = land.Mind.Place;
        land.Commit("job", now + 30, now + 32, 90, "hall", action: "look");
        land.To(now + 70);
        Require(land.Done("job") != null && waits != "home" && land.Mind is { WaitsAt: null, Step: null, Place: "hall" }, $"They waited at {waits}, and are at {land.Mind.Place}. {land}");
        Shop(land, "shop", 3, true);
        land.To(now + 90);
        Require(OrderDone(land), $"When it opens they go on. {land}");
    }

    // They've eaten and set off for the shop, because it has opened. While they're on the way it closes again. They go on and wait there, not at home where they
    // waited before. Otherwise a shop that opens and closes would have them walk back and forth for good.
    private static void ClosesOnTheWay(string root)
    {
        using var land = new Land(Path.Combine(root, "closes.sim"), "home-lane:3 lane-hall:4 lane-yard:3 yard-shop:3", execution: "host", twoDesks: "hall", bench: "bread");
        land.Learn("lane", "yard", "shop", "hall");
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed", 50, where: "shop", within: 5_000);
        while (Ate(land) == null) land.To(land.Now + 1);
        Require(land.Mind.WaitsAt is { SiteId: "home", OrderId: "coat-order" }, $"Setup: they've left home. {land}");
        Shop(land, "shop", 2, true);
        land.To(land.Now + 3);
        Require(land.Mind.WaitsAt is { SiteId: "shop" } && land.Mind.Step?.Destination == "lane", $"They've set off for the shop. {land}");
        Shop(land, "shop", 3, false);
        land.To(land.Now + 20);
        Require(land.Mind is { Place: "shop", WaitsAt: null, Step: null }, $"They're at {land.Mind.Place}. {land}");
        Shop(land, "shop", 4, true);
        land.To(land.Now + 5);
        Require(OrderDone(land), $"{land}");
    }

    // Little food is left and they're tired. They look around because of that, although food isn't used up yet. They don't turn back for the order at each next place.
    private static void LooksOnWhileTired(string root)
    {
        foreach (string bed in new[] { "home", "side" })
            foreach (int near in new[] { 1, 4 })
            {
                using var land = Away(root, $"home-aa:{near} aa-bb:2 bb-hall:2 home-side:{near + 1}", bed == "home" ? "" : "side");
                land.Game.DefineNeed(new("rest", 100, 0));
                land.Game.AddNeed(new(Me, "rest", 10));
                land.Game.AddNeed(new(Me, "food", 5));
                land.Game.DefineSustainedActivity(new("nap", 1, bed, 1, 1, 20, [new("rest", 5)], StopThreshold: 90, SafeToInterruptBeforeMin: true));
                Give(land, "closed", 50, within: 5_000);
                land.To(land.Now + 400);
                int walks = land.Log.Count(e => e.Kind is "seek" or "explore" or "return");
                Require(walks <= 20, $"Bed at {bed}, roads of {near}: they walk {walks} times. {land}");
            }
    }

    // There's nothing to eat anywhere, and far away there are more places than they can remember. When the workshop opens, they still know the way back.
    private static void OpensWhileFarAway(string root)
    {
        foreach (int links in new[] { 1, 3 })
            foreach (int leaves in new[] { 3, 7 })
            {
                var roads = Enumerable.Range(0, links).Select(i => $"{(i == 0 ? "home" : "z" + (i - 1))}-z{i}:20").Concat(Enumerable.Range(0, leaves).Select(i => $"z{links - 1}-p{i}:20"));
                using var land = Away(root, string.Join(' ', roads), "", bread: "nowhere", retention: 60);
                land.Game.AddNeed(new(Me, "food", 0));
                Give(land, "closed", 50, within: 9_000);
                for (int t = 1; t <= 60 && !OrderDone(land); t++)
                {
                    land.To(t * 20);
                    if (land.Mind.Step?.Work == null && !OrderDone(land)) Shop(land, "home", t + 1, t >= 10);
                }
                Require(OrderDone(land), $"{links} roads away, {leaves} places there: {land}");
                Require(land.Mind.WaitsAt == null, "Then they no longer wait for it.");
            }
    }

    // One-way roads lead around in a circle, with bread on the way. After the meal they know no way back, so they look for one.
    private static void OneWayBack(string root)
    {
        foreach (int retention in new[] { 100, 5_000 })
        {
            using var land = Away(root, "home>pa:2 pa>pb:2 pb>pc:2 pc>home:2", "", bread: "pa", retention: retention);
            land.Game.AddNeed(new(Me, "food", 0));
            Give(land, "closed", 50, within: 5_000);
            land.To(40);
            Require(Ate(land) != null && land.Mind is { Place: "home", WaitsAt: null }, $"They're at {land.Mind.Place}. {land}");
            Shop(land, "home", 2, true);
            land.To(60);
            Require(OrderDone(land), $"{land}");
        }
        // They've promised something where they are. It comes first, and they only look for a way back if there's time for it.
        foreach (int importance in new[] { 30, 90 })
        {
            using var busy = Away(root, "home>pa:2 pa>pb:9 pb>home:9", "", bread: "pa");
            busy.Game.AddNeed(new(Me, "food", 0));
            Give(busy, "closed", 50, within: 5_000);
            while (Ate(busy) == null) busy.To(busy.Now + 1);
            long now = busy.Now;
            busy.Commit("job", now + 3, now + 5, importance, "pa", action: "look");
            busy.To(now + 60);
            Require(busy.Done("job") == now + 3 && busy.Mind is { Place: "home", WaitsAt: null }, $"Worth {importance}: the job first, then home. They're at {busy.Mind.Place}. {busy}");
        }
    }

    // While they eat, the road back is closed, and the workshop is closed as well. If they find another way, they take it. If there's none, they wait where they'd
    // see the road open again, whether they remember a lot or not.
    private static void RoadBackIsClosed(string root)
    {
        foreach (int retention in new[] { 50, 100, 5_000 })
        {
            using var land = Away(root, "home-lane:1 lane-hall:1 lane-side:1", "lane hall", retention: retention);
            land.Game.AddNeed(new(Me, "food", 0));
            Give(land, "closed", 50, within: 5_000);
            while (Ate(land) == null) land.To(land.Now + 1);
            land.Game.ReviseHabitat(new(1, "disconnect", "lane", "home"));
            land.To(land.Now + 20);
            int looked = land.Log.Count(e => e.Step?.Destination == "side");
            Require(land.Mind is { Place: "lane", Step: null } && looked is 1 or 2, $"{retention}: they've looked at the side road and wait in the lane. They're at {land.Mind.Place}. {land}");
            land.To(land.Now + 20);
            Require(land.Log.Count(e => e.Step?.Destination == "side") == looked, $"{retention}: they don't walk to and fro. {land}");
            land.To(land.Now + 180);
            Shop(land, "home", 2, true);
            land.Game.ReviseHabitat(new(2, "connect", "lane", "home"));
            land.To(land.Now + 20);
            Require(OrderDone(land), $"{retention}: when both are open they go on. They're at {land.Mind.Place}. {land}");
        }
        // The side road leads home. They see that on the way to the food, or after it.
        foreach (int retention in new[] { 50, 100, 5_000 }) foreach (int closes in new[] { 1, 6 })
        {
            using var land = Away(root, "home-lane:2 lane-hall:3 lane-side:2 side>home:2", "lane hall", retention: retention);
            land.Game.AddNeed(new(Me, "food", 0));
            Give(land, "closed", 50, within: 5_000);
            while (land.Now < closes || land.Mind.Place == "home") land.To(land.Now + 1);
            land.Game.ReviseHabitat(new(8, "disconnect", "lane", "home"));
            land.To(land.Now + 60);
            Require(Ate(land) != null && land.Mind is { Place: "home", WaitsAt: null }, $"{retention}, closes at {closes}: they're home again. They're at {land.Mind.Place}. {land}");
            Shop(land, "home", 2, true);
            land.To(land.Now + 20);
            Require(OrderDone(land), $"{retention}, closes at {closes}: the order. {land}");
        }
    }

    // The gate to the way home is closed behind them. They saw that when they passed it, and they've eaten a few places further on.
    private static void ToTheClosedRoad(string root)
    {
        foreach (string what in new[] { "nothing", "attic", "fire", "job", "forgets" })
        {
            string roads = what == "forgets" ? "home-yard:20 yard-gate:15 gate-aside:1 gate-lane:1 lane-hall:1" : "home-gate:2 gate-lane:1 lane-hall:1" + (what == "attic" ? " hall-attic:1 attic>home:1" : "");
            using var land = Away(root, roads, what == "forgets" ? "" : "gate lane hall", retention: what == "forgets" ? 18 : 5_000);
            land.Game.AddNeed(new(Me, "food", 0));
            Give(land, "closed", 50, within: 5_000);
            while (what == "forgets" ? land.Mind.Place != "aside" : land.Mind.Step?.Destination != "gate")
            {
                land.To(land.Now + 1);
                Require(land.Now < 200, $"{what}: setup, they leave. {land}");
            }
            string next = what == "forgets" ? "yard" : "home";
            int revision = what == "forgets" ? 5 : 3;
            land.Game.ReviseHabitat(new(revision, "disconnect", "gate", next));
            while (Ate(land) == null && land.Now < 400) land.To(land.Now + 1);
            Require(Ate(land) != null, $"{what}: setup, they eat. {land}");
            long ate = land.Now;
            if (what == "fire") land.Game.ReportHazard(new("fire", "site", 1, "fire", ate, ate + 40, 1, "watch", ["lane"]));
            if (what == "job") land.Commit("job", ate + 3, ate + 5, 90, "hall", action: "look");
            string? Way(long until) { land.To(until); return string.Join(" ", land.Log.Where(e => e.Kind == "awaiting" && e.Tick > ate && e.Step!.Destination != e.SiteId).Select(e => $"{e.Tick - ate}>{e.Step!.Destination}")); }
            string? way = Way(ate + 20);
            Require(what switch { "attic" => way == "2>attic 3>home", "fire" => way == "", "job" => land.Done("job") == ate + 3 && way == "5>lane 6>gate", _ => way!.StartsWith("2>lane 3>gate") && (what == "forgets" || way.EndsWith("3>gate")) }, $"{what}: they've eaten at {ate}. {way}. {land}");
            if (what == "fire") Require(Way(ate + 60)!.EndsWith(">gate"), $"After the fire: {land}");
            if (what == "attic") continue;
            land.Game.ReviseHabitat(new(revision + 1, "connect", "gate", next, what == "forgets" ? 15 : 2));
            // They've forgotten the yard by the time they've eaten, but not which way they came. What they hear about the workshop now they'd forget on the long way.
            if (what == "forgets") land.To(land.Now + 60);
            Shop(land, "home", 2, true);
            land.To(land.Now + 40);
            Require(OrderDone(land), $"{what}: when both are open they go on. {land}");
        }
    }

    // They can't go on with the order, and there's bread right here that they've promised for lunch, which is soon (#579). So they neither leave for food nor eat before.
    private static void LunchBesideTheOrder(string root)
    {
        using var land = new Land(Path.Combine(root, "lunch.sim"), "home-lane:1 lane-side:1", execution: "host", twoDesks: "home", bench: "bread", meal: 20);
        land.Game.AddNeed(new(Me, "food", 100));
        Give(land, "closed", 50, within: 5_000);
        land.To(30);
        Require(land.Mind.Place == "home" && land.Game.SetCommitment(new(Me, "lunch", "guild", 1, "eat", 42, 62, 60)), "Setup: they wait for the order.");
        Loses(land, "food", 100);
        land.To(65);
        Require(Ate(land) == 42 && land.Done("lunch") == 42 && !land.Log.Any(e => e.Tick > 30 && e.Step?.Destination is "lane" or "side"), $"They stay, and have their lunch. {land}");
        Shop(land, "home", 2, true);
        land.To(90);
        Require(OrderDone(land), $"Then they go on with the order. {land}");
    }

    // Four long roads lead to the bread, and by the time they've eaten they've forgotten the first ones. They find their way back all the same.
    private static void LongWayBack(string root)
    {
        foreach (int road in new[] { 20, 35 })
        {
            string slot = Path.Combine(root, $"long-{road}.sim");
            using var land = new Land(slot, $"home-aa:{road} aa-bb:{road} bb-cc:{road} cc-dd:{road}", execution: "host", twoDesks: "dd", bench: "bread", retention: 50);
            land.Game.AddNeed(new(Me, "food", 0));
            Give(land, "closed", within: 5_000);
            bool kept = false;
            for (long back = 8 * road + 20; land.Now < back; )
            {
                land.To(land.Now + 5);
                if (land.Mind.WaitsAt?.Roads is not { Length: > 1 } || kept) continue;
                kept = true;
                // What the host reads is its own.
                string Now() => string.Join(' ', land.Mind.WaitsAt!.Roads!.Select(r => $"{r.SiteId}>{string.Join(',', r.Exits)}/{string.Join(',', (r.Costs ?? []).Select(c => c.Ticks))}"));
                string before = Now();
                var read = land.Mind.WaitsAt!.Roads!;
                read[0].Exits[0] = "nowhere";
                if (read[1].Costs is { Length: > 0 } costs) costs[0] = costs[0] with { Ticks = 9 };
                read[1] = read[0];
                Require(Now() == before, $"The host can't change what they know: {before}, then {Now()}.");
                land.Game.Save();
                land.Dispose();
                static System.Text.Json.Nodes.JsonNode Road(System.Text.Json.Nodes.JsonObject save) => save["behavior"]!["autonomy"]!["minds"]![0]!["waitsAt"]!["roads"]!;
                const string wrong = "Invalid roads on the way back to an order.";
                SaveEdits.Refuse(Manifest(), slot, wrong, save => Road(save).AsArray().Add(Road(save)[0]!.DeepClone()));
                SaveEdits.Refuse(Manifest(), slot, wrong, save => Road(save)[0]!["sheltered"] = false);
                land.Open(Manifest(), slot);
            }
            Require(kept && Ate(land) != null && land.Mind is { Place: "home", WaitsAt: null }, $"Roads of {road}: they're at {land.Mind.Place}. {land}");
        }
    }

    // There are side roads as well. On the way back they don't look into them, because they remember which way they came.
    private static void StraightBack(string root)
    {
        using var land = Away(root, "home-aa:20 aa-bb:20 bb-cc:20 cc-hall:20 aa-ka:1 bb-kb:1 cc-kc:1", "", retention: 50);
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed", within: 5_000);
        while (Ate(land) == null && land.Now < 500) land.To(land.Now + 1);
        long ate = Ate(land) ?? throw new Exception($"Setup: they find the bread. {land}");
        land.To(ate + 100);
        string way = string.Join(" ", land.Log.Where(e => e.Kind is "seek" or "explore" or "return" && e.Tick > ate).Select(e => e.Step!.Destination));
        Require(way == "cc bb aa home" && land.Mind is { Place: "home", WaitsAt: null }, $"They go back by {way}. {land}");
    }

    // While they were far away, a border came up in the middle of the way home, and the workshop at home has opened. When the border opens they get home, no matter
    // how much of the way they'd have forgotten by then.
    private static void BorderOnTheLongWay(string root)
    {
        foreach (int retention in new[] { 50, 100, 5_000 })
        foreach (int late in new[] { 0, 35 })
        {
            using var land = Away(root, "home-aa:20 aa-bb:20 bb-cc:20 cc-hall:20", "", retention: retention, regions: true);
            land.Game.DefineRegion(new("fort", land.Now, "fort", SiteIds: ["aa"], AllowedAffiliations: ["guild"]));
            land.Game.AddNeed(new(Me, "food", 0));
            Give(land, "closed", within: 5_000);
            while (Ate(land) == null) land.To(land.Now + 1);
            land.To(land.Now + late);
            land.Game.SetRegionPolicy(new("closed", land.Now, "fort", GateTransit: true, AllowNeutralAccess: false));
            for (int i = 2; i < 12; i++) { Shop(land, "home", i, true); land.To(land.Now + 20); }
            Require(land.Mind.Place is not ("home" or "aa") && !OrderDone(land), $"{retention}, {late}: setup, they can't get through. {land}");
            land.Game.SetRegionPolicy(new("open", land.Now, "fort", GateTransit: false, AllowNeutralAccess: true));
            for (int i = 12; i < 24 && !OrderDone(land); i++) { if (land.Mind.Step?.Work == null) Shop(land, "home", i, true); land.To(land.Now + 20); }
            Require(OrderDone(land), $"{retention}, {late}: then they go on home. They're at {land.Mind.Place}. {land}");
        }
    }

    // The shop opens in a while, and they know when. It's close to where they've eaten. If they went home first to wait there, they'd come too late.
    private static void OpensNearTheMeal(string root)
    {
        using var land = Away(root, "home-lane:3 lane-hall:4 hall-shop:3", "lane hall shop");
        land.Game.AddNeed(new(Me, "food", 0));
        long now = land.Now;
        Give(land, "too early", from: now + 20, where: "shop", within: 5_000);
        land.To(now + 24);
        Require(Ate(land) == now + 7 && OrderDone(land), $"They're at {land.Mind.Place}. {land}");
        Require(!land.Log.Any(e => e.Tick > now + 7 && e.Step?.Destination == "lane" && e.Tick < now + 23), $"They stay in the hall until it's time to go. {land}");
    }

    // The workshop is where they've gone to eat, and it opens. As soon as they work there, they no longer wait at home.
    private static void OpensWhereTheyEat(string root)
    {
        using var land = Away(root, "home-lane:3 lane-hall:4", "lane hall");
        land.Game.AddNeed(new(Me, "food", 0));
        long now = land.Now;
        Give(land, "closed", where: "hall", within: 5_000);
        land.To(now + 7);
        Require(land.Mind is { Place: "hall", WaitsAt.SiteId: "home" }, $"Setup: they've gone to eat. {land}");
        Shop(land, "hall", 2, true);
        while (land.Mind.Step?.Work == null && land.Now < now + 20) land.To(land.Now + 1);
        Require(land.Mind is { WaitsAt: null, Step.Work: not null }, $"{land.Mind.WaitsAt} {land}");
    }

    // They've borrowed something that's due where they've just eaten. They give it back before they go home to wait for the order.
    private static void LoanBeforeGoingBack(string root)
    {
        using var land = Away(root, "home-hut:6", "hut", "hut");
        long now = land.Now;
        land.Game.AddNeed(new(Me, "food", 0));
        land.Game.BindActor(new("house", "house", "institution"));
        land.Game.BindActor(new("keeper", "keeper", "person"));
        land.Game.AddNeed(new("keeper", "pay", 100));
        land.Game.EnrollActor(new("keeper", "hut"));
        Give(land, "no tool", within: 5_000);
        land.Game.ReportFacility(new(Me, "hut", "guild", 1, now, true, true, []));
        Require(land.Game.BorrowAsset(new("kit", "tool", "house", "house", Me, "guild", "lent", now, "home", "good", now + 8, [new("hut")], ["keeper"], Importance: 40)), "Setup: a loan.");
        // Giving it back takes another receipt than the one that Land sends.
        try { land.To(now + 40); }
        catch (ArgumentException e) when (e.Message.StartsWith("Asset receipt", StringComparison.Ordinal)) { }
        // They get to the hut at 6 and have eaten at 7. It's due at 8.
        Require(land.Mind is { Place: "hut", Step.Purpose: "returnAsset" } && land.Now <= now + 9, $"At {land.Now - now} they're at {land.Mind.Place}. {land}");
    }

    // The host takes the order back while they're away and gives them another one. They don't go to where they waited for the first.
    private static void AnotherOrder(string root)
    {
        using var land = Away(root, "home-lane:3 lane-hall:4", "lane hall");
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed", within: 5_000);
        long now = land.Now;
        land.To(now + 8);
        Require(land.Mind is { WaitsAt.SiteId: "home", Place: "hall", Step: null } || land.Mind.WaitsAt?.SiteId == "home", $"Setup: they've eaten. {land}");
        for (int i = 0; i < 9 && land.Mind.Step != null; i++) land.To(land.Now + 1);
        string at = land.Mind.Place;
        Require(land.Game.ReturnOrder(new("coat-order", Me, "guild", 0, at, "coat", 1, "raw")), "Setup: they give it back.");
        land.Game.ReportFacility(new(Me, at, "guild", 1, land.Now, false, true, []));
        Require(land.Game.OpenOrder(new("hat-order", Me, "hat", 1, "raw", "carve", 1, "done", at, "guild", land.Now + 5_000, 50)), "Setup: another order.");
        land.To(land.Now + 40);
        Require(land.Mind.Place == at, $"They wait at {land.Mind.Place}, not at {at}. {land}");
    }

    // Somebody who's gone for good waits nowhere.
    private static void GoneWhileAway(string root)
    {
        using var land = Away(root, "home-lane:3 lane-hall:4", "lane");
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed", within: 5_000);
        for (int i = 0; i < 20 && land.Mind is not { Place: "hall", Step: null }; i++) land.To(land.Now + 1);
        Require(land.Mind is { WaitsAt.SiteId: "home", Place: "hall" }, $"Setup: they're away. {land}");
        for (int i = 0; i < 9 && land.Mind.Step != null; i++) land.To(land.Now + 1);
        Require(land.Game.ReturnOrder(new("coat-order", Me, "guild", 0, land.Mind.Place, "coat", 1, "raw")), "Setup: they give it back.");
        Require(land.Game.RetireActor(new(Manifest().World, "gone", Me, 1, 0, land.Now, "left")), "Setup: they leave for good.");
        Require(land.Mind.WaitsAt == null, $"They wait at {land.Mind.WaitsAt?.SiteId}.");
    }
}
