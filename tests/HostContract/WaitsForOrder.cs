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
        Require(land.Mind is { WaitsAt: null, Step.Destination: "shop" }, $"Setup: they go to the shop. {land}");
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

    // They wait in the shop and leave for a job in the hall. Afterwards they come back to the shop, and don't stay in the hall or go home.
    private static void BackFromAJob(string root)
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
        Require(land.Done("job") != null && waits != "home" && land.Mind is { WaitsAt: null, Step: null } && land.Mind.Place == waits, $"They waited at {waits}, and are at {land.Mind.Place}. {land}");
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
