#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

// #503: a work order that can't go on doesn't keep them from looking for something they have nothing left of.
internal static partial class InTimeForLaterContract
{
    /// <summary>There is bread in the hall, but they don't know that.</summary>
    private static Land Hungry(string root, string order, int food, string danger = "none", string roads = "home-hall:1 home-attic:3", int within = 1_000, long from = 500, int importance = 50, bool allDesks = false, string learns = "", string? slot = null, string? encoding = null)
    {
        var land = new Land(slot ?? Path.Combine(root, $"beside-{Guid.NewGuid():N}.sim"), roads, execution: "host", twoDesks: "hall", bench: "bread", allDesks: allDesks, encoding: encoding);
        if (learns != "") land.Learn(learns.Split(' '));
        land.Game.AddNeed(new(Me, "food", food));
        if (order != "none") Give(land, order == "expired" ? "no tool" : order, importance, from, within: order == "expired" ? 1 : within);
        if (danger != "none") land.Game.ReportHazard(new("fire", "site", 1, "fire", land.Now, land.Now + 400, 1, "watch", [danger]));
        return land;
    }

    private static string Steps(Land land) => string.Join(" ", land.Log.Where(e => e.Step != null && e.Kind is not ("awaiting" or "return") || e.Kind.StartsWith("sustained")).Select(e => $"{e.Tick}:{e.Kind}>{e.Step?.Destination}"));

    private static void Loses(Land land, string need, int by) =>
        Require(land.Game.ReportNeedDelta(new(Manifest().World, $"less-{need}-{land.Now}", Me, need, -by, land.Now, "guild", "test")), $"Setup: less {need}.");

    private static long? Ate(Land land) => land.Log.FirstOrDefault(e => e.Step?.ActionId == "eat")?.Tick;

    private static void HungryBesideOrder(string root)
    {
        // With nothing left they look for food as soon as they would without the order.
        foreach (string danger in new[] { "none", "attic", "isle" })
        {
            string roads = "home-hall:1 home-attic:3" + (danger == "isle" ? " isle-rock:1" : "");
            using var free = Hungry(root, "none", 0, danger, roads);
            free.To(100);
            Require(Ate(free) != null, $"Setup: without an order they find the bread. {free}");
            // Only somebody with an order needs to know where they wait for it.
            Require(free.Notes.SetEquals([null]), $"danger {danger}: a note without an order. {free}");
            foreach (string order in Blocked.Append("expired"))
            {
                using var land = Hungry(root, order, 0, danger, roads);
                land.To(100);
                Require(Ate(land) == Ate(free), $"{order}, danger {danger}: they eat at {Ate(land)}, without an order at {Ate(free)}. {land}");
                Require(land.Mind.WaitsAt == null && land.Notes.Contains("home") == (order != "handed in") && (order == "handed in" || land.Mind.Place == "home"), $"{order}, danger {danger}: they come back to wait at home. {land}");
            }
            // With only a little left they wait beside the order, unless it's handed in.
            foreach (string order in Blocked)
            {
                using var land = Hungry(root, order, 1, danger, roads);
                land.To(100);
                Require((Ate(land) == null) == (order != "handed in"), $"{order}, danger {danger}, a little food: they eat at {Ate(land)}. {land}");
                Require(order == "handed in" || land.Log.All(e => e.Kind is "idle" or "awaiting"), $"{order}, danger {danger}, a little food: they stay. {land}");
            }
        }
    }

    // It opens while they're on their way to the hall. Whatever is worth more comes first, and then the other. A meal is worth 84.
    private static void OrderOpensWhileTheyLook(string root)
    {
        foreach (int importance in new[] { 1, 50, 95 })
        {
            using var land = Hungry(root, "too early", 0, roads: "home-hall:5", within: 40, from: 3, importance: importance);
            land.To(80);
            long work = land.Log.First(e => e.Kind == "operate").Tick;
            Require(OrderDone(land) && Ate(land) is long ate && ate < work == (importance < 95), $"Worth {importance}: they eat at {Ate(land)} and work at {work}. {land}");
        }
    }

    // The workshop is open for some ticks and closed for some, again and again, and the bread is two roads away. They don't walk to and fro for good, but do
    // both, whether or not they know where the bread is, and also if the order is worth more than anything else.
    private static void WorkshopOpensAndCloses(string root)
    {
        var shifts = from near in new[] { 1, 2, 3, 6 } from far in new[] { 1, 2, 3, 12 } from open in new[] { 2, 3, 8 } from shut in new[] { 2, 5, 12 } from phase in new[] { 0, 1, 3 } from kind in new[] { (Knows: false, Worth: 50), (Knows: true, Worth: 50), (Knows: false, Worth: 100) } select (near, far, open, shut, phase, kind.Knows, kind.Worth);
        Parallel.ForEach(shifts, new ParallelOptions { MaxDegreeOfParallelism = 4 }, s =>
        {
            using var land = Hungry(root, "none", 0, roads: $"home-lane:{s.near} lane-hall:{s.far}", learns: s.Knows ? "lane hall" : "");
            bool Open(long tick) => (tick + s.phase) % (s.open + s.shut) >= s.shut;
            bool said = Open(land.Now);
            Give(land, said ? "open" : "closed", s.Worth);
            for (int i = 1, revision = 1; i <= 200; i++)
            {
                land.To(i);
                // Nobody closes it while they're at work.
                if (Open(i) == said || land.Mind.Step?.Work != null) continue;
                said = !said;
                land.Game.ReportFacility(new(Me, "home", "guild", ++revision, land.Now, said, true, []));
            }
            Require(OrderDone(land) && Ate(land) != null, $"{s}: they eat at {Ate(land)}. {land}");
        });
    }

    // The guild says every few ticks that there's wood, but there isn't enough of it.
    private static void ToldAboutWoodAgain(string root)
    {
        foreach (int every in new[] { 1, 2, 3, 5 })
        {
            using var land = Hungry(root, "none", 0, roads: "home-lane:1 lane-hall:1");
            land.Game.DefineResource(new("wood", 100));
            land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2, Resource: "wood", Units: 5)]));
            for (int i = 0; i <= 60; i++)
            {
                land.To(i);
                if (i % every == 0) land.Game.ReportFacility(new(Me, "home", "guild", i / every + 1, land.Now, true, true, [], ["wood"]));
                if (i == 0) Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", 1_000, 50)), "Setup: an order.");
            }
            // They come back for it and see that it isn't enough. Then they wait at home. If the news doesn't reach them in the lane, they've eaten by then.
            Require(land.Mind.Place == "home" && land.Log.Count(e => e.Kind is "explore" or "seek") <= 8 && (Ate(land) != null || every == 1), $"Every {every} ticks: they don't walk to and fro. {land}");
        }
    }

    // They don't need much tea, and it's further away than it's worth. Without the order they'd still go, because they have nothing else to do.
    private static void WorthLessThanTheWay(string root)
    {
        foreach (int far in new[] { 99, 100, 150 })
            foreach (string order in Blocked.Prepend("none"))
            {
                using var land = Hungry(root, order, 100, roads: $"home-hall:{far}", from: 900);
                land.Game.AddNeed(new(Me, "tea", 0));
                land.To(300);
                Require(land.Log.FirstOrDefault(e => e.Step?.ActionId == "brew")?.Tick == far, $"{order}, {far} away: they drink. {land}");
            }
    }

    // A meal has to wait for a job, and there's no joy left. They could go on with the order, but the meal is worth more, so they don't. Then the order doesn't keep them from
    // looking for some joy either.
    private static void OrderGivesWay(string root)
    {
        foreach (string order in new[] { "none", "closed", "open" })
        {
            using var land = new Land(Path.Combine(root, $"gives-way-{order}.sim"), "home-hut:1 home-lane:1 home-shop:5 home-yard:3", execution: "host", twoDesks: "shop");
            land.Game.DefineNeed(new("joy", 100, 0));
            land.Game.DefineAction(new("dine", 1, "shift", 1, 1, [new("food", 60)]));
            land.Game.DefineAction(new("dance", 1, "bread", 1, 1, [new("joy", 60)]));
            land.Learn("shop", "yard");
            long now = land.Now;
            if (order != "none") Give(land, order, 5);
            land.Game.AddNeed(new(Me, "food", 60));
            land.Game.AddNeed(new(Me, "joy", 0));
            for (int k = 0; k < 3; k++) land.Commit("big" + k, now + 8 + 8 * k, now + 10 + 8 * k, 90, "yard", action: "look");
            land.To(now + 80);
            Require(land.Log.First(e => e.Kind == "explore").Tick == now, $"{order}: they look for joy at once. {land}");
            Require(order != "open" || OrderDone(land), $"They do the order later. {land}");
        }
    }

    // They walk to a job, and their last food goes on the way. The order at home opens at the same time or stays closed. They turn off to look for food, as they would without it.
    private static void RunsOutOnTheWay(string root)
    {
        long? free = null;
        foreach (string order in new[] { "none", "closed", "too early" })
        {
            using var land = Hungry(root, "none", 100, roads: "home-lane:2 lane-yard:2 yard-attic:2 lane-hall:1", allDesks: true, learns: "lane yard attic");
            Require(land.Mind.Sightings.All(s => s.SiteId != "hall"), $"Setup: they don't know the hall. {land}");
            long now = land.Now;
            land.Commit("job", now + 20, now + 23, 95, "attic");
            if (order != "none") Give(land, order, from: now + 15);
            land.To(now + 15);
            Require(land.Mind.Step?.Destination == "lane", $"Setup, {order}: they've left for the job. {land}");
            Loses(land, "food", 100);
            land.To(now + 120);
            free ??= Ate(land) - now;
            Require(free == 17 && Ate(land) - now == free, $"{order}: they eat at {Ate(land) - now}, without an order at {free}. {land}");
        }
    }

    // There's nothing to find. They look at each place once and then wait for the order where they are.
    private static void NothingToFind(string root)
    {
        using var land = new Land(Path.Combine(root, "nothing.sim"), "home-hut:1 hut-shed:1 home-attic:3", execution: "host");
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed", within: 300);
        land.To(100);
        Require(string.Join(" ", land.Log.Where(e => e.Kind == "explore").Select(e => e.Step!.Destination)) == "hut shed hut home attic", $"They look at each place once. {land}");
        Require(land.Mind.Place == "home" && land.Log.All(e => e.Tick < 20 || e.Kind is "idle" or "awaiting"), $"Then they wait at home. {land}");
        land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
        land.To(120);
        Require(OrderDone(land), $"They go on with the order when it opens. {land}");
    }

    // They have nothing left and set off for the hall. The workshop opens while they're on the first road. If they know that there's bread in the hall, they only turn back
    // in the lane if there isn't enough time for both. If they don't know what's there, the order comes first.
    private static void TimeForBoth(string root)
    {
        foreach (bool knows in new[] { false, true })
            for (int within = 8; within <= 24; within++)
            {
                using var land = Hungry(root, "none", 0, roads: "home-lane:3 lane-hall:4", learns: knows ? "lane hall" : "lane");
                long now = land.Now;
                Give(land, "closed", 100, within: within);
                land.To(now + 1);
                Require(land.Mind.Step?.Destination == "lane", $"Setup: they've set off. {land}");
                land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
                land.To(now + 80);
                long? work = land.Log.FirstOrDefault(e => e.Kind == "operate")?.Tick - now, hall = land.Log.FirstOrDefault(e => e.Step?.Destination == "hall")?.Tick - now;
                // The way back from the lane, two ticks of work and one for handing in. With the meal, that's 7 and 1 and 7 ticks before the work. If they don't know what's in
                // the hall, they turn back at once.
                bool hopeless = within < 9, both = knows && within >= 18;
                string got = $"off to the hall at {hall}, work at {work}, order done {OrderDone(land)}";
                Require(got == (hopeless ? "off to the hall at 3, work at , order done False" : both ? "off to the hall at 3, work at 15, order done True" : "off to the hall at 12, work at 6, order done True"),
                    $"They know the hall {knows}, due in {within}: {got}. {land}");
            }
    }

    // The order opens at home when they're on their way to a place they haven't seen. There's nothing there, and the bread is one place further. They go back after the first
    // place, whatever the order is worth, and then look on.
    private static void TwoPlacesToLookAt(string root)
    {
        foreach (int importance in new[] { 50, 100 })
        {
            using var land = Hungry(root, "closed", 0, roads: "home-lane:3 lane-hall:4", importance: importance);
            land.To(1);
            land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
            land.To(80);
            long? work = land.Log.FirstOrDefault(e => e.Kind == "operate")?.Tick;
            Require(OrderDone(land) && (Ate(land), work) == (16, 6), $"Worth {importance}: they eat at {Ate(land)} and work at {work}. {land}");
        }
    }

    // The workshop is in the lane, on their way to the bread. If it opens before they get there, they do the order right away. Only bread they know can come first, if it's worth more.
    private static void WorkshopOnTheWay(string root)
    {
        foreach (bool knows in new[] { false, true })
            foreach (int importance in new[] { 50, 100 })
            {
                using var land = Hungry(root, "none", 0, roads: "home-lane:3 lane-hall:4", learns: knows ? "lane hall" : "lane");
                long now = land.Now;
                Give(land, "closed", importance, where: "lane");
                land.To(now + 1);
                land.Game.ReportFacility(new(Me, "lane", "guild", 2, land.Now, true, true, []));
                land.To(now + 80);
                long? work = land.Log.FirstOrDefault(e => e.Kind == "operate")?.Tick;
                Require(OrderDone(land) && work == (knows && importance == 50 ? work > Ate(land) ? work : null : now + 3), $"They know the bread {knows}, worth {importance}: they eat at {Ate(land)} and work at {work}. {land}");
            }
    }

    // There's no time left for the second step, whatever they do. So they don't turn back for the first one before they've eaten.
    private static void TooLateForAllOfIt(string root)
    {
        using var land = Hungry(root, "none", 0, roads: "home-lane:3 lane-hall:4", learns: "lane hall");
        long now = land.Now;
        land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "half", 2), new("sew", "half", "done", 1, Start: now + 1, End: now + 4)]));
        land.Game.ReportFacility(new(Me, "home", "guild", 1, now, false, true, []));
        Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", now + 1_000, 100)), "Setup: an order.");
        land.To(now + 1);
        land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
        land.To(now + 60);
        Require(Ate(land) == now + 7 && land.Log.FirstOrDefault(e => e.Kind == "operate")?.Tick == now + 15, $"They eat at {Ate(land)}. {land}");
    }

    // They've looked in the lane, and the only other place is on fire. They'd never go there, so they go home and go on with the order when they can.
    private static void NobodyLooksInTheFire(string root)
    {
        foreach (bool opens in new[] { true, false })
        {
            using var land = Hungry(root, "closed", 0, roads: "home-lane:3 lane-hall:4");
            land.To(1);
            if (opens) land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
            land.Game.ReportHazard(new("fire", "site", 100, "fire", land.Now, 400, 1, "watch", ["hall"]));
            land.To(80);
            Require(Ate(land) == null && OrderDone(land) == opens && land.Mind.Place == "home", $"The workshop opens {opens}: they {(opens ? "work" : "wait at home")} and don't go into the fire. {land}");
        }
    }

    // The only place they haven't seen is behind the fire. They come back to where they waited, and stay there.
    private static void UnseenPlaceBehindTheFire(string root)
    {
        using var land = new Land(Path.Combine(root, "behind.sim"), "home-lane:3 lane-hall:4 hall-attic:1", execution: "host");
        land.Learn("lane", "hall");
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed");
        long now = land.Now;
        land.To(now + 1);
        Require(land.Mind.Step is { Purpose: "explore", Destination: "lane" }, $"Setup: they're off to the attic. {land}");
        land.Game.ReportHazard(new("fire", "site", 100, "fire", land.Now, now + 400, 1, "watch", ["hall"]));
        land.To(now + 80);
        Require(land.Mind.Place == "home" && !land.Log.Any(e => e.Tick > now + 6 && e.Kind != "idle"), $"They wait at home. {land}");
    }

    // The way to the workshop is closed when they pass it. There's bread in the hut, or nothing. Afterwards they wait where they'd see it open again, also if they've been to the
    // hut several times by then.
    private static void RoadClosedOnTheWay(string root)
    {
        foreach (string bread in new[] { "hut", "none" })
            foreach (bool knows in new[] { false, true })
                foreach (int opens in new[] { 8, 60, 200 })
                {
                    using var land = new Land(Path.Combine(root, $"closed-{Guid.NewGuid():N}.sim"), "home-lane:2 lane-shop:3 lane-hut:4", execution: "host", twoDesks: bread == "none" ? null : bread, bench: "bread");
                    land.Learn(knows ? ["lane", "shop", "hut"] : ["lane", "shop"]);
                    land.Game.AddNeed(new(Me, "food", 0));
                    long now = land.Now;
                    land.Game.SetPassage(new("lane", "shop", false, 1));
                    Give(land, "open", where: "shop", within: 5_000);
                    string what = $"bread in {bread}, they know the hut {knows}, open after {opens}";
                    for (int i = 0; i < 300 && !OrderDone(land); i++)
                    {
                        if (i == opens) land.Game.SetPassage(new("lane", "shop", true, 2));
                        if (i is 50 or 100 or 150 && bread != "none") Loses(land, "food", 100);
                        land.To(land.Now + 1);
                    }
                    Require(OrderDone(land) && land.Log.Last(e => e.Kind == "operate").Tick - now <= Math.Max(opens, 8) + 16, $"{what}: they see it in time and do the order. {land}");
                    land.To(land.Now + 40);
                    Require(Ate(land) != null || bread == "none", $"{what}: they eat. {land}");
                }
    }

    // The bread in the hall never works, and the workshop at home opens and closes. They try it, but they don't walk to and fro for good. It makes no difference whether they knew it.
    private static void BreadNeverWorks(string root)
    {
        foreach (bool knows in new[] { false, true })
            foreach (int retention in new[] { 100, 5_000 })
                foreach (int importance in new[] { 20, 100 })
                    foreach (var (open, shut) in new[] { (2, 12), (3, 5), (8, 8) })
                        for (int phase = 0; phase < open + shut; phase += 3)
                        {
                            using var land = new Land(Path.Combine(root, $"never-{Guid.NewGuid():N}.sim"), "home-lane:1 lane-hall:1", execution: "host", twoDesks: "hall", bench: "bread", retention: retention) { Refuses = "eat" };
                            land.Learn(knows ? ["lane", "hall"] : ["lane"]);
                            land.Game.AddNeed(new(Me, "food", 0));
                            Shifts(land, importance, open, shut, phase, 300);
                            Require(OrderDone(land), $"They know it {knows}, retention {retention}, worth {importance}, open for {open} and closed for {shut} from {phase} on: they do the order. {land}");
                        }
    }

    private static void Shifts(Land land, int importance, int open, int shut, int phase, int ticks)
    {
        bool Open(long tick) => (tick + phase) % (open + shut) >= shut;
        bool said = Open(land.Now);
        int revision = 1;
        Give(land, said ? "open" : "closed", importance);
        for (long end = land.Now + ticks; land.Now < end && !OrderDone(land);)
        {
            land.To(land.Now + 1);
            // Nobody closes it while they're at work.
            if (Open(land.Now) == said || land.Mind.Step?.Work != null) continue;
            said = !said;
            land.Game.ReportFacility(new(Me, "home", "guild", ++revision, land.Now, said, true, []));
        }
    }

    // Four long roads lead away from home, and they've forgotten the first place before they've seen them all. There's no food anywhere, and the workshop has been open since they
    // left. They don't look around forever, but come back for the order.
    private static void ForgetsPlacesFast(string root)
    {
        foreach (int importance in new[] { 5, 50, 95 })
        {
            using var land = new Land(Path.Combine(root, $"fast-{importance}.sim"), "home-aa:30 home-bb:30 home-cc:30 home-dd:30", execution: "host", retention: 100);
            land.Game.AddNeed(new(Me, "food", 0));
            Give(land, "closed", importance, within: 5_000);
            land.To(1);
            for (int revision = 2; land.Now < 200; land.To(land.Now + 20))
                if (land.Mind.Step?.Work == null) land.Game.ReportFacility(new(Me, "home", "guild", revision++, land.Now, true, true, []));
            Require(land.Log.FirstOrDefault(e => e.Kind == "operate")?.Tick == 60, $"Worth {importance}: they come back after the first place. {land}");
        }
    }

    // They've come back for the order, and the workshop is closed again. They wait for it there half as long as they remember a place, and only then look on.
    private static void WaitsButNotForever(string root)
    {
        foreach (int retention in new[] { 30, 100 })
            foreach (bool again in new[] { false, true })
            {
                using var land = new Land(Path.Combine(root, $"waits-{retention}-{again}.sim"), "home-lane:3 lane-hall:4", execution: "host", twoDesks: "hall", bench: "bread", retention: retention);
                land.Game.AddNeed(new(Me, "food", 0));
                Give(land, "closed", within: 5_000);
                land.To(1);
                land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
                land.To(4);
                Require(land.Mind.Step is { Purpose: "seek", Destination: "home" }, $"Setup: they turn around in the lane. {land}");
                land.Game.ReportFacility(new(Me, "home", "guild", 3, land.Now, false, true, []));
                if (again)
                {
                    land.To(6 + retention / 2 - 2);
                    land.Game.ReportFacility(new(Me, "home", "guild", 4, land.Now, true, true, []));
                }
                land.To(6 + retention / 2 + 60);
                long left = land.Log.First(e => e.Kind == "explore" && e.Tick > 6).Tick;
                Require(again ? OrderDone(land) && land.Log.First(e => e.Kind == "operate").Tick == 6 + retention / 2 - 2 : left == 6 + retention / 2 && Ate(land) == left + 7, $"Retention {retention}, it opens again {again}: they leave at {left}. {land}");
            }
    }

    // Whoever leaves an order they can't go on with comes back to where they waited, also from a meal they knew, time and again. If the order is over meanwhile, they go home like
    // anybody else.
    private static void ComesBackFromAnywhere(string root)
    {
        foreach (bool ends in new[] { false, true })
        {
            using var land = Hungry(root, "none", 100, roads: "home-lane:3 lane-hall:4 lane-shop:1", learns: "lane shop hall");
            Give(land, "open", 60, where: "shop", within: 5_000, takes: 9);
            for (int i = 0; i < 20 && land.Mind.Place != "lane"; i++) land.To(land.Now + 1);
            land.Game.ReportFacility(new(Me, "shop", "guild", 2, land.Now, false, true, []));
            land.To(land.Now + 20);
            string waits = land.Mind.Place;
            Require(waits is "lane" or "shop" && land.Mind is { Step: null, WaitsAt: null }, $"Setup: they wait on the way. {land}");
            for (int meal = 0; meal < 2; meal++)
            {
                Loses(land, "food", 100);
                for (int i = 0; i < 40 && land.Mind.Place != "hall"; i++) land.To(land.Now + 1);
                Require(land.Mind.Place == "hall" && land.Mind.WaitsAt?.SiteId == waits, $"Setup: they've left. At {land.Mind.Place}, they wait at {land.Mind.WaitsAt?.SiteId}. {land}");
                if (ends)
                {
                    for (int i = 0; i < 9 && land.Mind.Step != null; i++) land.To(land.Now + 1);
                    Require(land.Game.ReturnOrder(new("coat-order", Me, "guild", 0, land.Mind.Place, "coat", 1, "raw")), "Setup: they give it back.");
                }
                land.To(land.Now + 60);
                Require(land.Mind.WaitsAt == null && land.Mind.Place == (ends ? "home" : waits), $"The order ends {ends}, time {meal}: they come back. They're at {land.Mind.Place}. {land}");
                if (ends) break;
            }
        }
    }

    // They could take a nap two roads away, which is worth less than the order. Whoever has come back for the order doesn't leave again for that, so they get both.
    private static void NapFarAway(string root)
    {
        foreach (var (open, shut) in new[] { (2, 2), (2, 9), (4, 6) })
            for (int phase = 0; phase < open + shut; phase++)
            {
                using var land = Hungry(root, "none", 100, roads: "home-lane:1 lane-hall:1", learns: "lane hall");
                land.Game.DefineNeed(new("rest", 100, 0));
                land.Game.AddNeed(new(Me, "rest", 20));
                land.Game.DefineSustainedActivity(new("nap", 1, "hall", 1, 1, 20, [new("rest", 5)], StopThreshold: 90, SafeToInterruptBeforeMin: true));
                bool Open(long tick) => (tick + phase) % (open + shut) >= shut;
                bool said = Open(land.Now), napped = false;
                int revision = 1;
                Give(land, said ? "open" : "closed", 100);
                long asleep = 0;
                for (long end = land.Now + 200; land.Now < end;)
                {
                    land.To(land.Now + 1);
                    if (Open(land.Now) != said && land.Mind.Step?.Work == null)
                    {
                        said = !said;
                        if (!OrderDone(land)) land.Game.ReportFacility(new(Me, "home", "guild", ++revision, land.Now, said, true, []));
                    }
                    if (land.Game.SustainedActivityStatus(new(Me)).Active.SingleOrDefault() is not { } nap) continue;
                    string? now = nap.State switch { "entering" => "entered", "occupied" => "occupied", "releasing" => "released", _ => null };
                    if (now == "entered") (asleep, napped) = (land.Now, true);
                    if (now != null) land.Game.ReportSustainedActivity(new(Manifest().World, $"{now}-{land.Now}", Me, nap.OccurrenceId, "nap", now, land.Now, now == "entered" ? 0 : (int)(land.Now - asleep), SafeInterrupt: true));
                }
                Require(OrderDone(land) && napped, $"Open for {open} and closed for {shut} from {phase} on: the order is done {OrderDone(land)}, they've had a nap {napped}. {land}");
            }
    }

    // The host says once that the workshop is open, and people only remember that for a while. The order is worth more than the bread. Only if the news is still good after the
    // meal do they eat first.
    private static void EatsIfThereIsTime(string root)
    {
        foreach (int retention in new[] { 10, 12, 13, 28 })
        {
            // They'd have eaten at 6, be back at 11, and hand it in at 13. The news is from 1.
            using var land = new Land(Path.Combine(root, $"news-{retention}.sim"), "home-lane:1 lane-hall:4", execution: "host", twoDesks: "hall", bench: "bread", retention: retention);
            land.Learn("lane", "hall");
            land.Game.AddNeed(new(Me, "food", 0));
            Give(land, "closed", 100);
            land.To(land.Now + 1);
            land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
            land.To(land.Now + 80);
            Require(OrderDone(land) && Ate(land) < land.Log.First(e => e.Kind == "operate").Tick == (retention > 12), $"They remember it for {retention} ticks: they eat at {Ate(land)}. {land}");
        }
        // They work in the lane and hand it in at home. Both open while they're on the way to the bread, one of them at 1 and the other at 4. If they ate first, they'd
        // get to the lane at 18, and home with it at 20.
        foreach (var (first, second, enough) in new[] { ("lane", "home", 18), ("home", "lane", 20) })
            foreach (int retention in new[] { enough - 1, enough })
            {
                using var land = new Land(Path.Combine(root, $"{first}-first-{retention}.sim"), "home-mid:5 mid-hall:3 home-lane:1", execution: "host", twoDesks: "hall", bench: "bread", retention: retention);
                land.Learn("mid", "hall", "lane");
                land.Game.AddNeed(new(Me, "food", 0));
                long now = land.Now;
                land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 1, Tool: "knife")]));
                foreach (string place in new[] { "lane", "home" }) land.Game.ReportFacility(new(Me, place, "guild", 1, now, false, false, []));
                Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", now + 1_000, 100)), "Setup: an order.");
                land.To(now + 1);
                Require(land.Mind.Step?.Destination == "mid", $"Setup: on the way to the bread. {land}");
                land.Game.ReportFacility(new(Me, first, "guild", 2, land.Now, true, true, first == "lane" ? ["knife"] : []));
                land.To(now + 4);
                land.Game.ReportFacility(new(Me, second, "guild", 2, land.Now, true, true, second == "lane" ? ["knife"] : []));
                Require(land.Mind.Sightings.Any(s => s.SiteId == "hall" && now + 5 - s.Tick < retention), $"Setup: they still know where the bread is. {land}");
                land.To(now + 80);
                Require(OrderDone(land) && Ate(land) < land.Log.First(e => e.Kind == "operate").Tick == (retention == enough), $"News from the {first} first, remembered for {retention} ticks: they eat at {Ate(land) - now}. {land}");
            }
    }

    // It's saved and opened again in every tick while they're away, and it goes on the same way. A save can't name a place that isn't there.
    private static void SavedWhileAway(string root)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            string slot = Path.Combine(root, $"away-{encoding}.sim");
            var manifest = Manifest() with { CheckpointEncoding = encoding };
            using var once = Hungry(root, "closed", 0, roads: "home-lane:3 lane-hall:4");
            once.To(40);
            Land land = Hungry(root, "closed", 0, roads: "home-lane:3 lane-hall:4", slot: slot, encoding: encoding);
            bool broken = false;
            for (int i = 1; i <= 40; i++)
            {
                land.To(i);
                bool away = land.Mind.WaitsAt != null;
                land.Game.Save();
                land.Dispose();
                if (!away || broken)
                {
                    land.Open(manifest, slot);
                    continue;
                }
                broken = true;
                static JsonNode Me0(JsonObject save) => save["behavior"]!["autonomy"]!["minds"]![0]!;
                foreach (string? nowhere in new[] { "", "nowhere", null }) SaveEdits.Refuse(manifest, slot, nowhere == null ? "null" : "Unknown place to wait for an order.", save => Me0(save)["waitsAt"]!["siteId"] = nowhere);
                SaveEdits.Refuse(manifest, slot, "orderId", save => Me0(save)["waitsAt"]!["orderId"] = " ");
                SaveEdits.Refuse(manifest, slot, "Invalid roads on the way back to an order.", save => Me0(save)["waitsAt"]!["roads"] = new JsonArray());
                SaveEdits.Refuse(manifest, slot, "Invalid roads on the way back to an order.", save => Me0(save)["waitsAt"]!["roads"] = new JsonArray(new JsonObject { ["siteId"] = "lane", ["exits"] = new JsonArray("nowhere") }));
                SaveEdits.Open(manifest, slot, save => Me0(save)["waitsAt"] = null);
                land.Open(manifest, slot);
            }
            Require(broken && land.ToString() == once.ToString(), $"{encoding ?? "plain"}: opened again {land}\nnever {once}");
            Require(land.Mind.Place == "home" && !SaveEdits.Read(slot).ToJsonString().Contains("waitsAt", StringComparison.Ordinal), $"{encoding ?? "plain"}: back at home, nothing of it is left. {land}");
            land.Dispose();
        }
    }

    // They walk to something else that's worth more than looking for food. That isn't looking, so an order that's worth more makes them turn back.
    private static void OffToSomethingElse(string root)
    {
        using var land = new Land(Path.Combine(root, "something-else.sim"), "home-lane:3 lane-shop:4 shop-hall:1", execution: "host", twoDesks: "shop");
        land.Game.DefineNeed(new("joy", 100, 0, 9));
        land.Game.DefineAction(new("dance", 1, "shift", 1, 1, [new("joy", 60)]));
        land.Learn("lane", "shop");
        land.Game.AddNeed(new(Me, "joy", 30));
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed");
        long now = land.Now;
        land.To(now + 1);
        Require(land.Mind.Step is { Purpose: "seek", Destination: "lane" } && land.Mind.Choice?.Reason != "explore", $"They're off to dance, not to look around: {land.Mind.Choice}. {land}");
    }

    // The second step of the order has its own hours. They only eat first if they're back in time for them.
    private static void SecondStepHasItsHours(string root)
    {
        foreach (var (opens, ends, first) in new[] { (8, 12, "order"), (8, 14, "order"), (9, 16, "order"), (10, 17, "order"), (8, 1_000, "meal") })
        {
            using var land = Hungry(root, "none", 20, roads: "home-lane:2 lane-hall:6", learns: "lane hall");
            long now = land.Now;
            land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "half", 2), new("sew", "half", "done", 1, Start: now + opens, End: now + ends)]));
            land.Game.ReportFacility(new(Me, "home", "guild", 1, now, false, true, []));
            Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", now + 1_000, 95)), "Setup: an order.");
            land.To(now + 1);
            land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
            land.To(now + 100);
            Require(OrderDone(land) && Ate(land) is long ate && ate < land.Log.First(e => e.Kind == "operate").Tick == (first == "meal"), $"From {opens} to {ends}: the {first} comes first. {land}");
        }
    }

    // The meal takes so much out of them that they couldn't do the order any more.
    private static void MealCostsTheirRest(string root)
    {
        foreach (int costs in new[] { 10, 40 })
        {
            using var land = new Land(Path.Combine(root, $"costs-{costs}.sim"), "home-lane:2 lane-hall:2", execution: "host", twoDesks: "hall");
            land.Learn("lane", "hall");
            long now = land.Now;
            land.Game.AddNeed(new(Me, "food", 0));
            land.Game.DefineNeed(new("rest", 100, 0));
            land.Game.AddNeed(new(Me, "rest", 50));
            land.Game.DefineAction(new("feast", 1, "shift", 1, 1, [new("food", 100), new("rest", -costs)]));
            land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2, Effects: [new("rest", -30)])]));
            land.Game.ReportFacility(new(Me, "home", "guild", 1, now, false, true, []));
            Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", now + 1_000, 100)), "Setup: an order.");
            land.To(now + 1);
            Require(land.Mind.Step is { Destination: "lane", NextAction: "feast" }, $"Setup: they've set off. {land}");
            land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
            land.To(now + 60);
            long? feast = land.Log.FirstOrDefault(e => e.Step?.ActionId == "feast")?.Tick, work = land.Log.FirstOrDefault(e => e.Kind == "operate")?.Tick;
            Require(OrderDone(land) && (feast < work) == (costs == 10), $"It costs {costs}: they eat at {feast} and work at {work}. {land}");
        }
    }

    // They've been told where there's a job. Whether they go there or look for food first is the same as without the order. Only afterwards they don't go home.
    private static void ToldWithOrder(string root)
    {
        foreach (int importance in new[] { 10, 60, 99 })
        {
            string? free = null;
            foreach (string order in Blocked.Prepend("none"))
            {
                using var land = Hungry(root, order, 0, roads: "home-hall:4 home-attic:3");
                land.Commit("job", land.Now, 60, importance, "attic", lead: true);
                land.To(40);
                free ??= Steps(land);
                // Afterwards they come back to where they waited for the order.
                string all = Steps(land), then = order is "none" or "handed in" ? "" : " 12:seek>home";
                Require(all == free + then, $"{order}, job worth {importance}: {all}\nWithout an order: {free}");
            }
        }
        // With a little food left they don't look for more, so that's no reason to stay either.
        foreach (string order in Blocked.Where(o => o != "handed in"))
        {
            using var land = Hungry(root, order, 1, roads: "home-hall:4 home-attic:3", allDesks: true);
            land.Commit("job", land.Now, 60, 10, "attic", lead: true);
            land.To(40);
            Require(Steps(land).StartsWith("0:seek>attic 3:act>attic"), $"{order}: they do the job. {Steps(land)}");
        }
    }

    // They could work at home for a little pay, but that would make them late for the job in the attic. Someone with nothing left to eat waits for neither, and
    // someone with a little left and an order they can't go on with does the job.
    private static void SmallWorkWaits(string root)
    {
        foreach (int food in new[] { 0, 1 })
        {
            string? free = null;
            foreach (string order in Blocked.Prepend("none"))
            {
                using var land = Hungry(root, order, food, allDesks: true, learns: "attic");
                long now = land.Now;
                Loses(land, "pay", 90);
                land.Commit("job", now + 3, now + 5, 95, "attic");
                land.To(now + 30);
                free ??= Steps(land);
                Require(food == 0 ? Steps(land) == free : order == "none" || Steps(land).StartsWith($"{now}:seek>attic {now + 3}:act>attic"), $"{order}, food {food}: {Steps(land)}\nWithout an order: {free}");
            }
        }
    }

    // They lie down with some food left, and it's gone while they sleep. Only then do they get up to look for some.
    private static void HungryInBed(string root)
    {
        foreach (int food in new[] { 0, 1 })
            foreach (bool ghost in new[] { false, true })
                foreach (string order in Blocked.Prepend("none").Where(o => o != "closed"))
                {
                    using var land = Hungry(root, order, 100);
                    land.Game.DefineNeed(new("rest", 100, 0));
                    land.Game.AddNeed(new(Me, "rest", 20));
                    land.Game.DefineSustainedActivity(new("nap", 1, "home", 1, 1, 60, [new("rest", 1)], StopThreshold: 90, SafeToInterruptBeforeMin: true));
                    if (ghost) land.Commit("ghost", 10, 60, 95, null);
                    long asleep = 0;
                    for (int i = 1; i <= 90; i++)
                    {
                        land.To(i);
                        if (i == 10) Loses(land, "food", 100 - food);
                        var nap = land.Game.SustainedActivityStatus(new(Me)).Active.SingleOrDefault();
                        void Say(string phase, bool now = false) => land.Game.ReportSustainedActivity(new(Manifest().World, $"{phase}-{i}", Me, nap!.OccurrenceId, "nap", phase, land.Now, now ? 0 : (int)(land.Now - asleep), SafeInterrupt: true));
                        if (nap?.State == "entering") { asleep = land.Now; Say("entered", true); }
                        else if (nap?.State == "occupied") Say("occupied");
                        else if (nap?.State == "releasing") Say("released");
                    }
                    // Something they promised to do but know no place for is a reason to get up and look around.
                    bool gets = food == 0 || order is "none" or "handed in";
                    string start = $"0:sustainedStart> {(ghost ? 11 : 62)}:explore>hall {(ghost ? 12 : 63)}:";
                    Require(gets ? Steps(land).StartsWith(start) && Ate(land) != null : Steps(land) == "0:sustainedStart>", $"{order}, food {food}, something promised {ghost}: {Steps(land)}");
                }
    }
}
