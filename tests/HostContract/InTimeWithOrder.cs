#nullable enable
using System;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

// #464 and #477: a work order that can't go on, or a goal they are still thinking about, doesn't keep them from being on time.
internal static partial class InTimeForLaterContract
{
    private const string Lane = "home-hall:1 hall-lane:1 lane-attic:1";
    private static readonly string[] Blocked = ["no tool", "closed", "no room", "too early", "handed in"];

    /// <summary>They have an order for the desk at home, and something keeps them from it. "too early" opens at <paramref name="from"/>.</summary>
    private static void Give(Land land, string order, int importance = 50, long from = 500, int takes = 2, string where = "home", int within = 1_000)
    {
        long now = land.Now;
        land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", takes, Tool: order == "no tool" ? "saw" : null, Start: order == "too early" ? from : 0)
            { Capacity = order == "no room" ? new("rack") : null }]));
        land.Game.ReportFacility(new(Me, where, "guild", 1, now, order != "closed", true, []));
        if (order == "no room")
        {
            // Bob has the only one.
            land.Game.BindActor(new("bob", "bob", "person"));
            land.Game.ReportCapacity(new(where, "rack", "guild", 1, now, 1, false));
        }
        Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", where, "guild", now + within, importance)), $"Setup: order. {order}");
        if (order == "handed in") land.Game.DepositOrder(new("coat-order", Me, "coat", 1, "raw", where, "guild", 0, 1, now, now + 400, 1));
    }

    private static bool OrderDone(Land land) => land.Game.OrderStatus(new("coat-order")).Status is "delivered" or "completed" or "done" or "settled";

    // It's three ticks to the attic. With two ticks for two ticks of work, they have to be there when it opens.
    private static void BlockedOrder(string root)
    {
        foreach (string order in Blocked.Prepend("none"))
            foreach (int length in new[] { 2, 10 })
                foreach (bool each in new[] { false, true })
                {
                    using var land = new Land(Path.Combine(root, $"blocked-{order}-{length}-{each}.sim"), Lane, execution: "host");
                    land.Learn("attic");
                    long now = land.Now;
                    if (order != "none") Give(land, order);
                    land.Commit("job", now + 10, now + 10 + length, 90, "attic");
                    if (each) for (long t = now + 1; t <= now + 30; t++) land.To(t);
                    land.To(now + 30);
                    string at = $"{order}, open for {length}: {land} {land.Mind.Choice}";
                    Require(land.Done("job") == now + 10, $"They are on time. {at}");
                    Require(land.Log.First(e => e.Step != null).Tick == now + (length == 2 ? 7 : 10), $"They leave when they have to, as they would without the order. {at}");
                    Require(land.Log.Count(e => e.Kind == "seek" && e.Step!.Destination == "hall" && e.Tick <= now + 10) == 1 && land.Log.All(e => e.Kind != "return" || e.Tick > now + 10), $"They go once. {at}");
                }
    }

    private static void OrderComesFirst(string root)
    {
        // They can start on the order a while before they'd have to leave at 7, and it takes six ticks. Orders don't give way to a later commitment.
        // It's the same if they can start on it just when they'd have to leave. They haven't left before then, also not if the job has the same name as the order.
        foreach (int from in new[] { 5, 7 })
            foreach (int importance in new[] { 5, 95 })
                foreach (string job in new[] { "job", "coat-order" })
                {
                    using var land = new Land(Path.Combine(root, $"first-{from}-{importance}-{job}.sim"), Lane, execution: "host");
                    land.Learn("attic");
                    long now = land.Now;
                    Give(land, "too early", importance, now + from, 6);
                    land.Commit(job, now + 10, now + 12, 90, "attic");
                    land.To(now + 30);
                    Require(OrderDone(land) && land.Done(job) == null, $"The order comes first, from {from}, {job}: {land}");
                }
        // They have left for the small job when they get another one there that's worth more than the order. So they don't turn back for the order.
        using (var land = new Land(Path.Combine(root, "two.sim"), Lane, execution: "host"))
        {
            land.Learn("attic");
            long now = land.Now;
            Give(land, "too early", 50, now + 9);
            land.Commit("small", now + 10, now + 12, 20, "attic", action: "look");
            land.To(now + 7);
            land.Commit("big", now + 10, now + 12, 90, "attic");
            land.To(now + 40);
            Require(land.Done("big") == now + 10 && OrderDone(land), $"They do the big job, and the order after that: {land}");
        }
        // They left at 7, and from 8 or 9 on they could work on the order at home. They only go back if it's worth more.
        foreach (int from in new[] { 8, 9 })
            foreach (int importance in new[] { 20, 95 })
            {
                using var land = new Land(Path.Combine(root, $"back-{from}-{importance}.sim"), Lane, execution: "host");
                land.Learn("attic");
                long now = land.Now;
                Give(land, "too early", importance, now + from);
                land.Commit("job", now + 10, now + 12, 60, "attic");
                land.To(now + 40);
                string at = $"From {from}, worth {importance}: {land}";
                Require(land.Done("job") == (importance == 20 ? now + 10 : null), $"The job. {at}");
                Require(OrderDone(land), $"In the end the order is done. {at}");
                Require(importance != 95 || land.Log.All(e => e.Step?.Destination != "attic"), $"They turn back at once. {at}");
                Require(importance != 20 || land.Log.Count(e => e.Kind is "seek" or "return" && e.Step!.Destination == "hall" && e.Tick < now + 12) == 1, $"They don't turn around. {at}");
            }
    }

    private const string Early = "too early";

    // They are hungry, and nothing they know of helps. With an order in hand they don't look around for food, also not when it's time to leave for a job.
    private static void HungryWithOrder(string root)
    {
        foreach (string order in new[] { "closed", Early })
            foreach (int food in new[] { 60, 0 })
                foreach (var (far, importance) in new[] { (1, 10), (1, 95), (20, 10), (20, 95) })
                {
                    using var land = new Land(Path.Combine(root, $"hungry-{order}-{food}-{far}-{importance}.sim"), $"home-attic:3 home-hut:{far}", execution: "host");
                    land.Learn("attic");
                    long now = land.Now;
                    land.Game.AddNeed(new(Me, "food", food));
                    Give(land, order, 90, now + 9, within: 30);
                    land.Commit("job", now + 10, now + 12, importance, "attic");
                    land.To(now + 9);
                    if (order == "closed") land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
                    land.To(now + 60);
                    string at = $"Food {food}, hut {far} away, job worth {importance}, order {order}: {land}";
                    if (food == 0)
                    {
                        // They have nothing left, so they look around at once, even if they come too late for everything else (#503).
                        Require(land.Log.First(e => e.Step != null) is { Kind: "explore" } first && first.Tick == now, $"They don't wait. {at}");
                        Require(land.Done("job") == (importance == 95 && far == 1 ? now + 10 : null) && OrderDone(land) == (far == 1), $"They can only do the rest if it's not far. {at}");
                        continue;
                    }
                    // If they know that they can go on with the order before they could start on a smaller job, they don't leave at all.
                    Require(land.Log.FirstOrDefault(e => e.Kind == "seek")?.Tick == (order == Early && importance == 10 ? null : now + 7), $"They leave for the job in time. {at}");
                    Require(land.Done("job") == (importance == 95 ? now + 10 : null), $"The job only if it's worth more than the order. {at}");
                    Require(OrderDone(land), $"The order is due in 30. {at}");
                    Require(land.Log.Where(e => e.Kind == "explore").All(e => e.Tick >= now + 12) && land.Log.Any(e => e.Kind == "explore"), $"They only look around once the order is done. {at}");
                }
    }

    // The order opens at a time they know, and it's worth more than the job. The job is three ticks away and takes two.
    // They'd turn back for the order as soon as they could start on it once they are home again.
    private static void SmallJobFirst(string root)
    {
        // Someone who knows that it won't be possible to go on with the order at that time does the job. It's too dangerous there, or too late by then.
        foreach (string what in new[] { "fire", "late", "just in time", "nothing" })
        {
            using var land = new Land(Path.Combine(root, $"small-{what}.sim"), "home-shop:1 home-attic:3", execution: "host");
            land.Learn("shop", "attic");
            long now = land.Now;
            if (what == "fire") land.Game.ReportHazard(new("fire", "site", 90, "fire", now, now + 500, 1, "guild", ["shop"]));
            Give(land, Early, 80, now + 12, where: "shop", within: what == "late" ? 14 : what == "just in time" ? 15 : 100);
            land.Commit("job", now + 10, now + 12, 20, "attic");
            land.To(now + 40);
            bool can = what is "just in time" or "nothing";
            Require(land.Done("job") == (can ? null : now + 10) && OrderDone(land) == can, $"{what}: {land}");
        }
        foreach (string where in new[] { "home", "lane" })
            foreach (int from in new[] { 5, 11, 12, 13, 14, 15, 16, 30 })
            {
                using var land = new Land(Path.Combine(root, $"small-{where}-{from}.sim"), Lane, execution: "host");
                land.Learn("lane", "attic");
                long now = land.Now;
                Give(land, Early, 90, now + from, where: where);
                land.Commit("job", now + 10, now + 12, 20, "attic");
                land.To(now + 60);
                // From the attic it's three ticks to the order at home, and one to the lane. From 5 on in the lane, they are done with the order in time for the job.
                int back = where == "home" ? 3 : 1;
                bool time = from > 10 + back || from == 5 && where == "lane";
                string at = $"Order in the {where} from {from}: {land}";
                Require(land.Done("job") == (time ? now + 10 : null), $"They do the job if there's time before the order. {at}");
                Require(land.Log.First(e => e.Step?.Work != null).Tick <= now + Math.Max(from, from > 10 + back ? 12 + back : from), $"They are back as soon as they can. {at}");
                Require(time || land.Log.All(e => e.Step?.Destination != "attic"), $"They don't set off for nothing. {at}");
            }
    }

    // What counts is what the job is worth at that moment. If it's just as much as the order, they leave for it, and don't turn back either.
    private static void JustAsMuch(string root)
    {
        foreach (bool under in new[] { false, true })
        {
            long worth = 0;
            foreach (int less in new[] { -1, 0, 1 })
            {
                using var land = new Land(Path.Combine(root, $"same-{under}-{less}.sim"), Lane, execution: "host");
                land.Learn("attic");
                long now = land.Now;
                // They have to leave at 7. The order at home opens at 9, or once they are in the hall at 8.
                Give(land, under ? "closed" : Early, 50, now + 9);
                Require(land.Game.SetCommitment(new(Me, "job", "guild", 1, "work", now + 10, now + 12, 60, "desk-attic", EstimatedCost: less < 0 ? 0 : (int)(worth - 5_000 + less))), "Setup: job.");
                land.To(now + (under && less < 0 ? 9 : 7));
                if (less < 0)
                {
                    Require(land.Mind.Choice is { Reason: "investigate" } c && c.Tick == now + (under ? 8 : 7), $"Setup: they are on their way. {land.Mind.Choice} {land}");
                    worth = land.Mind.Choice!.Value!.Value;
                    continue;
                }
                if (under) land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
                land.To(now + 40);
                Require(land.Done("job") == (less == 0 ? now + 10 : null) && OrderDone(land), $"Worth {less} less than the order, {(under ? "on the way" : "at home")}: {land}");
                Require(less == 0 || land.Log.All(e => e.Step?.Destination != "lane") && land.Log.Any(e => e.Step?.Destination == "hall") == under, $"They go no further than the hall. {land}");
            }
        }
    }

    // They have left for the small job in the attic. The one that's worth more comes much later, so it's no reason to turn back now.
    private static void SmallJobThenBigOne(string root)
    {
        foreach (string order in Blocked.Prepend("none"))
            foreach (string where in new[] { "home", "attic" })
            {
                using var land = new Land(Path.Combine(root, $"then-{order}-{where}.sim"), Lane, execution: "host");
                land.Learn("attic");
                long now = land.Now;
                if (order != "none") Give(land, order, 20);
                land.Commit("small", now + 10, now + 12, 60, "attic");
                land.Commit("big", now + 40, now + 42, 90, where);
                land.To(now + 50);
                Require(land.Done("small") == now + 10 && land.Done("big") == now + 40, $"{order}, the big one at the {where}: they do both. {land}");
            }
    }

    // Every road takes them a bit longer than planned. So they come too late for the job, and the next time isn't until much later. They go back to the order until then.
    private static void TooLateThisTime(string root)
    {
        foreach (int late in new[] { 0, 1, 3 })
            foreach (int period in new[] { 0, 100 })
                foreach (int opens in new[] { 8, 20 })
                {
                    using var land = new Land(Path.Combine(root, $"late-{late}-{period}-{opens}.sim"), "home-attic:3", execution: "host");
                    land.Learn("attic");
                    long now = land.Now;
                    Give(land, "closed", within: 60);
                    land.Commit("job", now + 10, now + 12, 60, "attic", period: period);
                    land.To(now + 7);
                    land.Late = late;
                    land.To(now + opens);
                    land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
                    land.To(now + 50);
                    string at = $"{late} late, every {period}, open again at {opens}: {land}";
                    Require(land.Done("job") == (late == 0 ? now + 10 : null) && OrderDone(land), $"They only miss the job. {at}");
                    land.Late = 0;
                    land.To(now + 130);
                    Require(period == 0 || land.Done("job") == now + 110, $"Next time they are on time. {at}");
                }
    }

    // In the hall, on their way to the big job, they get an order they can do right there. There's also a small job, which can be worth more than the order. With enough time they do the order first, but never the small job.
    private static void OrderOnTheWay(string root)
    {
        foreach (int small in new[] { 0, 5, 49, 60 })
            foreach (int spare in new[] { 0, 2, 3, 4, 12 })
                foreach (int within in new[] { 10, 60 })
                {
                    using var land = new Land(Path.Combine(root, $"way-{small}-{spare}-{within}.sim"), "home-hall:3 hall-attic:1 hall-lane:3", execution: "host");
                    land.Learn("hall", "attic", "lane");
                    long now = land.Now;
                    land.Commit("first", now + 10, now + 12, 90, "attic");
                    // They are in the hall at 13 and in the lane at 16. The order takes three ticks and the job two.
                    land.Commit("big", now + 16, now + 18 + spare, 70, "lane");
                    if (small > 0) land.Commit("small", now + 13, now + 60, small, "hall");
                    land.To(now + 13);
                    Require(land.Mind is { Place: "hall" } && land.Done("first") != null, $"Setup: they are in the hall. {land}");
                    Give(land, "", within: within, where: "hall");
                    land.To(now + 60);
                    string at = $"Small job {small}, {spare} ticks to spare, order due in {within}: {land}";
                    Require(land.Done("big") == now + 16, $"They do the big job. {at}");
                    Require(OrderDone(land) || (spare < 3 || small > 50) && within == 10, $"They do the order, if it isn't due before they are back. {at}");
                    Require(small == 0 || land.Done("small") != null, $"They do the small job in the end. {at}");
                    string first = land.Log.First(e => e.Tick >= now + 13 && e.Kind != "awaiting" && e.Step != null).Step is { Work: not null } ? "order" : "road";
                    Require(first == (spare >= 3 ? "order" : "road"), $"What comes first? {at}");
                }
    }

    // It has to be handed in somewhere else, or that's all there is left to do. Both count when they work out whether there's time for the order.
    private static void HandingItInOnTheWay(string root)
    {
        foreach (string what in new[] { "attic", "hall", "ready" })
            for (int spare = 0; spare <= 5; spare++)
            {
                using var land = new Land(Path.Combine(root, $"hand-{what}-{spare}.sim"), "home-hall:3 hall-attic:1 hall-lane:3", execution: "host");
                land.Learn("hall", "attic", "lane");
                long now = land.Now;
                land.Commit("first", now + 10, now + 12, 90, "attic");
                land.Commit("big", now + 16, now + 18 + spare, 70, "lane");
                land.To(now + 13);
                Require(land.Mind is { Place: "hall" } && land.Done("first") != null, $"Setup: they are in the hall. {land}");
                land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 1)]));
                foreach (string place in new[] { "hall", "attic" }) land.Game.ReportFacility(new(Me, place, "guild", 1, land.Now, true, true, []));
                Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, what == "ready" ? "done" : "raw", "carve", 1, "done", what == "attic" ? "attic" : "hall", "guild", land.Now + 60, 50)), "Setup: order.");
                land.To(now + 60);
                // One tick of work, one to the attic, one to hand it in there, and one back to the hall.
                int needs = what == "attic" ? 4 : what == "hall" ? 2 : 1;
                string at = $"{what}, {spare} ticks to spare: {land}";
                Require(land.Done("big") == now + 16 && OrderDone(land), $"They do both. {at}");
                string first = land.Log.First(e => e.Tick >= now + 13 && e.Kind != "awaiting" && e.Step != null).Step is { Work: not null } ? "order" : "road";
                Require(first == (spare >= needs ? "order" : "road"), $"What comes first? {at}");
            }
    }

    // They have left for the job in the attic, which is far away. The other one is worth more and ends at the same time, but it's too early for that.
    // If they went there first, they'd be too late for the attic.
    private static void BothEndTogether(string root)
    {
        foreach (string order in Blocked)
        {
            using var land = new Land(Path.Combine(root, $"together-{order}.sim"), "home-hall:1 hall-attic:8 hall-lane:4 attic-lane:4", execution: "host");
            land.Learn("attic", "lane");
            long now = land.Now;
            Give(land, order, 20);
            land.Commit("far", now + 10, now + 20, 60, "attic");
            land.Commit("near", now + 14, now + 20, 90, "lane");
            land.To(now + 40);
            Require(land.Done("far") == now + 10 && land.Done("near") == now + 14, $"{order}: they do both. {land}");
        }
    }

    // It takes them longer than planned. They'd still be in time for the job, but not back in time for the order at home, which is worth more and opens at a time they know.
    private static void TakesThemLonger(string root)
    {
        foreach (int opens in new[] { 14, 15 })
        {
            using var land = new Land(Path.Combine(root, $"longer-{opens}.sim"), "home-hall:1 hall-attic:2", execution: "host");
            land.Learn("attic");
            long now = land.Now;
            Give(land, Early, 90, now + opens);
            land.Commit("job", now + 10, now + 14, 20, "attic");
            land.Late = 1;
            land.To(now + 9);
            Require(land.Mind.Place == "hall", $"Setup: they left, and it takes them longer. {land}");
            land.Late = 0;
            land.To(now + 40);
            Require(land.Log.Any(e => e.Tick == now + 9 && e.Step?.Destination == "attic") == (opens == 15), $"They only go on if there's time. The order opens at {opens}: {land}");
            // They'd start on the job at 11, and be back at 14 if they turned around right away.
            Require(land.Done("job") == (opens == 15 ? now + 10 : null) && OrderDone(land), $"The order opens at {opens}: {land}");
        }
    }

    // In the hall, on their way to the big job, they get an order they can do right there, but there's no time for it. There's also something to eat, and time for that.
    // They only stop for it if it's worth more than the job, or if they have nothing left. Otherwise they'd do the order after it, and come too late.
    private static void MealOnTheWay(string root)
    {
        foreach (var (food, big, stops) in new[] { (0, 90, true), (1, 90, false), (1, 80, true), (50, 70, false) })
        {
            using var land = new Land(Path.Combine(root, $"meal-{food}-{big}.sim"), "home-hall:3 hall-attic:1 hall-lane:3", execution: "host", twoDesks: "hall", bench: "bread", allDesks: true);
            // There's nothing to eat until they are in the hall for the second time.
            Require(land.Game.ReconcileTarget(new(Manifest().World, "bench", 0, 1, land.Now, "guild", "empty")), "Setup: no bread.");
            land.Game.AddNeed(new(Me, "food", food));
            land.Learn("hall", "attic", "lane");
            long now = land.Now;
            land.Commit("first", now + 10, now + 12, 95, "attic");
            land.Commit("big", now + 16, now + 20, big, "lane");
            land.To(now + 13);
            Require(land.Mind is { Place: "hall" } && land.Done("first") != null, $"Setup: they are in the hall. {land}");
            land.Game.SupplyTarget(new("bench", "bread", 100, 2));
            Give(land, "", within: 60, where: "hall");
            land.To(now + 60);
            string at = $"Food {food}, big job worth {big}: {land}";
            var first = land.Log.First(e => e.Tick >= now + 13 && e.Kind != "awaiting" && e.Step != null).Step!;
            Require(stops ? first.ActionId == "eat" : first.Destination == "lane", $"What comes first? {at}");
            Require(stops || land.Done("big") == now + 16, $"They do the big job. {at}");
            Require(OrderDone(land), $"They do the order in the end. {at}");
        }
    }

    // They can work on the order at home or in the shed, and it's worth more than the job. From the job it's too far to get home in time, but the shed is close.
    private static void TwoWorkshops(string root)
    {
        foreach (int opens in new[] { 11, 12, 14, 16 })
        {
            using var land = new Land(Path.Combine(root, $"two-workshops-{opens}.sim"), "home-attic:5 attic-shed:1", execution: "host");
            land.Learn("attic", "shed");
            long now = land.Now;
            Give(land, Early, 90, now + opens, where: "shed", within: opens + 6);
            land.Game.ReportFacility(new(Me, "home", "guild", 1, now, true, true, []));
            land.Commit("job", now + 10, now + 12, 20, "attic");
            land.To(now + 40);
            // The job takes them until 12, and at 13 they are in the shed.
            Require(land.Done("job") == (opens >= 12 ? now + 10 : null) && OrderDone(land), $"The order opens at {opens}: {land}");
        }
    }

    // The order opens at 14 and is worth more than the job. The job is three ticks away and opens at 10. They have to be back in time for the order, not just start in time.
    private static void JobTakesLong(string root)
    {
        foreach (int takes in new[] { 1, 2, 8 })
            foreach (int slack in new[] { 0, 1, 2, 6, 7, 8 })
            {
                using var land = new Land(Path.Combine(root, $"long-{takes}-{slack}.sim"), "home-attic:3", execution: "host", twoDesks: "attic");
                land.Game.DefineAction(new("serve", 1, "shift", 1, takes, [new("pay", 1)]));
                land.Learn("attic");
                long now = land.Now;
                // The order takes two ticks and one more to hand it in.
                Give(land, Early, 90, now + 14, within: 17 + slack);
                land.Commit("job", now + 10, now + 10 + takes, 20, "attic", action: "serve");
                land.To(now + 90);
                string at = $"Job takes {takes}, slack {slack}: {land}";
                Require(OrderDone(land), $"The order is worth more. {at}");
                Require(land.Done("job") == (10 + takes + 3 <= 14 + slack ? now + 10 : null), $"They do the job if they are back in time. {at}");
                Require(land.Done("job") != null || land.Log.All(e => e.Step?.Destination != "attic"), $"They don't set off for nothing. {at}");
            }
    }

    // The order opens at 9 and is worth more than the job. They'd have to leave at 7. If something else will still keep them from the order at 9, that's no reason to stay.
    private static void OpeningWithoutUse(string root)
    {
        (string What, Operation Carve, bool Useful)[] all =
        [
            ("nothing else", Cut(), true),
            ("material that's there", Cut("sign", 5), true), ("material that isn't there", Cut("bread", 5), false),
            ("two materials", Cut() with { Inputs = [new("shift", 5), new("sign", 3)] }, true), ("one of two materials", Cut() with { Inputs = [new("bread", 3), new("sign", 5)] }, false),
            ("enough strength", Cut() with { Effects = [new("tea", -3)] }, true), ("too little strength", Cut() with { Effects = [new("tea", -4)] }, false),
            // They have 20 now, but it goes down by one each tick. When they are done at 11, it's 9.
            ("enough left by then", Cut() with { Effects = [new("grit", -9)] }, true), ("too little left by then", Cut() with { Effects = [new("grit", -10)] }, false)
        ];
        foreach (var (what, carve, useful) in all)
            foreach (bool worthMore in new[] { true, false })
            {
                using var land = new Land(Path.Combine(root, $"no-use-{what.Replace("'", "")}-{worthMore}.sim"), "home-attic:3", execution: "host");
                land.Learn("attic");
                long now = land.Now;
                land.Game.AddNeed(new(Me, "tea", 3));
                land.Game.DefineNeed(new("grit", 100, 1));
                land.Game.AddNeed(new(Me, "grit", 20));
                land.Game.DefineProcedure(new("carve", 1, [carve with { Start = now + 9 }]));
                land.Game.ReportFacility(new(Me, "home", "guild", 1, now, true, true, []));
                Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", now + 100, worthMore ? 90 : 10)), $"Setup: {what}.");
                land.Commit("job", now + 10, now + 12, 20, "attic");
                land.To(now + 40);
                string at = $"{what}, the order is worth more: {worthMore}. {land}";
                Require(land.Done("job") == (useful && worthMore ? null : now + 10), $"They only stay for an order they can go on with. {at}");
                // After the job there wouldn't be enough left.
                Require(OrderDone(land) == (useful && (worthMore || what != "enough left by then")), $"The order. {at}");
            }
        static Operation Cut(string? resource = null, int units = 0) => new("cut", "raw", "done", 2, Resource: resource, Units: units);
    }

    // The order is worth more than the job in the attic. Through the bog they'd be back from there in two ticks, around it in six. They do the job if they can finish it
    // before it's time to go back by any way they'd take, and if they are back in time for the order by the fastest one they'd take. If there's no way around the bog, they may not get back at all.
    private static void WayBackInDanger(string root)
    {
        foreach (bool around in new[] { true, false })
        foreach (int severity in new[] { 0, 5, 44, 45, 80 })
            foreach (var (opens, slack) in new[] { (12, 9), (13, 9), (16, 9), (17, 9), (17, 0), (17, 1) })
            {
                using var land = new Land(Path.Combine(root, $"bog-{around}-{severity}-{opens}-{slack}.sim"), "home-bog:1 bog-attic:1 " + (around ? "home-hall:3 hall-attic:3" : "home>attic:3"), execution: "host");
                land.Learn([.. new[] { "bog", "attic" }, .. around ? new[] { "hall" } : []]);
                long now = land.Now;
                if (severity > 0) land.Game.ReportHazard(new("mud", "site", severity, "mud", now, now + 500, 1, "guild", ["bog"]));
                Give(land, Early, 90, now + opens, within: opens + 3 + slack);
                land.Commit("job", now + 10, now + 12, 20, "attic");
                land.To(now + 40);
                // The order is worth 9,000, and so is keeping away from a danger of 45.
                bool time = around ? opens > 10 + (severity == 0 ? 2 : 6) && 12 + (severity < 45 ? 2 : 6) <= opens + slack : severity < 45 && opens > 12 && 12 + 2 <= opens + slack;
                string at = $"Danger {severity} in the bog, a way around {around}, the order opens at {opens}, slack {slack}: {land}";
                Require(land.Done("job") == (time ? now + 10 : null) && OrderDone(land), $"They do the job if they are back in time. {at}");
                Require(time || land.Log.All(e => e.Kind != "seek"), $"They don't set off for nothing. {at}");
            }
    }

    // They wait at the workshop. The way to the job leads through their home, and on the way the order can go on. That's no reason to turn back there.
    private static void HomeOnTheWay(string root)
    {
        foreach (string map in new[] { "home-shop:3 home-attic:7", "hall-shop:3 hall-attic:7 home-hall:1", "home-shop:3 home-hall:3 hall-attic:4" })
            foreach (bool closed in new[] { false, true })
                foreach (int length in new[] { 2, 60 })
                {
                    using var land = new Land(Path.Combine(root, $"through-{map.Length}-{closed}-{length}.sim"), map, execution: "host");
                    land.Learn("attic", "shop");
                    long now = land.Now;
                    int roads = map.StartsWith("hall", StringComparison.Ordinal) ? 1 : 0;
                    land.Commit("first", now, now + 8, 100, "shop");
                    land.To(now + 5 + roads);
                    Require(land.Mind.Place == "shop" && land.Done("first") != null, $"Setup: they are at the shop. {land}");
                    Give(land, closed ? "closed" : Early, 20, now + 12, 6, where: "shop");
                    land.Commit("job", now + 20, now + 20 + length, 90, "attic");
                    land.To(now + 11);
                    if (closed) land.Game.ReportFacility(new(Me, "shop", "guild", 2, land.Now, true, true, []));
                    land.To(now + 90);
                    string at = $"{map}, {(closed ? "closed" : "too early")}, open for {length}: {land}";
                    Require(land.Done("job") == now + 20 && OrderDone(land), $"They do both. {at}");
                    // With little time they left for the job before the order could go on. With a lot they never had to leave for it.
                    long left = land.Log.First(e => e.Kind == "seek" && e.Tick > now + 5).Tick - now;
                    Require(length == 2 ? left == 10 : land.Log.First(e => e.Step?.Work != null).Tick < now + left, $"What comes first? {at}");
                    Require(length == 60 || land.Log.Count(e => e.Kind is "seek" or "return" && e.Tick >= now + 10 && e.Tick < now + 20) == map.Count(c => c == ':') - roads, $"They go straight there. {at}");
                }
    }

    // They have left for the job, and then the way gets shorter: the fire goes out, or there's a new road. Now there would be time to wait, and the order at home can go on.
    private static void WayGetsShorter(string root)
    {
        foreach (var (what, takes) in new[] { ("road", 6), ("road", 1), ("fire", 6), ("nothing", 6) })
            foreach (int order in new[] { 20, 95 })
            {
                using var land = new Land(Path.Combine(root, $"shorter-{what}-{takes}-{order}.sim"), what == "fire" ? "home-hall:1 hall-lane:1 lane-attic:1 hall-yard:3 yard-attic:3" : "home-hall:1 hall-attic:6", execution: "host");
                if (what == "fire") land.Learn("lane", "attic", "yard");
                else land.Learn("attic");
                long now = land.Now;
                if (what == "fire") Require(land.Game.ReportHazard(new("fire", "site", 60, "fire", now, now + 6, 1, "watch", ["lane"])), "Setup: fire.");
                Give(land, Early, order, now + 6, takes);
                land.Commit("job", now + 12, now + 14, 90, "attic");
                land.To(now + 5);
                if (what == "road") Require(land.Game.ReviseHabitat(new(3, "connect", "hall", "attic", 2)), "Setup: a shorter road.");
                land.To(now + 60);
                string at = $"{what}, order worth {order}, takes {takes}: {land}";
                Require(land.Done("job") == (order == 20 ? now + 12 : null) && OrderDone(land), $"They only turn back for an order that's worth more. {at}");
                Require(order == 95 || land.Log.Count(e => e.Kind is "seek" or "return" && e.Step!.Destination == "hall" && e.Tick < now + 14) == 1, $"They don't turn around. {at}");
            }
    }

    // The workshop is three ticks from home, and the order there opens in a while. The job in the attic is open for long, so they wait at the workshop as they would at home.
    private static void WaitsAtTheWorkshop(string root)
    {
        foreach (int from in new[] { 8, 12, 16 })
            foreach (int importance in new[] { 0, 10, 90 })
            {
                using var land = new Land(Path.Combine(root, $"shop-{from}-{importance}.sim"), "home-shop:3 home-attic:7", execution: "host");
                land.Learn("attic", "shop");
                long now = land.Now;
                land.Commit("first", now, now + 6, 90, "shop");
                land.To(now + 5);
                Give(land, Early, 50, now + from, where: "shop");
                if (importance > 0) land.Commit("job", now + 17, now + 60, importance, "attic");
                land.To(now + 80);
                string at = $"The order opens in {from}, the job is worth {importance}: {land}";
                Require(land.Log.First(e => e.Step?.Work != null).Tick == now + from && land.Log.All(e => e.Kind is not ("return" or "seek") || e.Tick < now + 3 || e.Tick > now + from), $"They wait where they are. {at}");
                Require(OrderDone(land) && (importance == 0 || land.Done("job") != null), $"They do both. {at}");
            }
    }

    // Nobody can get away from a danger that's everywhere. If it's too bad for the order, it doesn't matter whether they have one. If not, they see at once that they can go on.
    private static void TrappedWithOrder(string root)
    {
        foreach (int severity in new[] { 100, 25, 5 })
            foreach (string order in Blocked)
            {
                using var land = new Land(Path.Combine(root, $"trapped-{severity}-{order}.sim"), "home-attic:3", execution: "host");
                land.Learn("attic");
                long now = land.Now;
                Give(land, order, from: now + 30);
                land.Game.ReportHazard(new("fire", "global", severity, "fire", now, now + 500, 1, "guild", null));
                long before = land.Mind.Turns;
                land.To(now + 64);
                long decided = land.Mind.Turns - before;
                if (severity >= 25 || order == "handed in") Require(decided <= 6, $"{order}, {severity}: they decide {decided} times in 64 ticks. {land}");
                if (order != Early) continue;
                Require(land.Log.FirstOrDefault(e => e.Step?.Work != null)?.Tick == (severity == 5 ? now + 30 : null), $"{severity}: they work on it as soon as they can, if it's worth the danger. {land}");
            }
    }

    // Ann is on her way to a job when something is needed at home. Bob can do it as well, but he's busy for three more ticks. She must not take it along.
    // Whatever else she has to do much later is no reason to leave it to him.
    private static void TicketOnTheWay(string root)
    {
        foreach (var (importance, job, later) in new[] { (50, 90, 0), (95, 90, 0), (50, 90, 95), (50, 40, 95), (50, 0, 95), (50, 0, 0) })
            foreach (int due in new[] { 8, 100 })
            {
                using var land = new Land(Path.Combine(root, $"ticket-{importance}-{job}-{later}-{due}.sim"), Lane, execution: "host");
                var game = land.Game;
                land.Learn("attic");
                game.BindActor(new("bob", "bob", "person"));
                game.AddNeed(new("bob", "pay", 100));
                game.DefineAction(new("mend", 1, "shift", 1, 3, [new("pay", 1)]));
                game.EnrollActor(new("bob", "home"));
                land.To(land.Now + 1);
                long now = land.Now;
                if (job > 0) land.Commit("job", now + 10, now + 12, job, "attic");
                if (later > 0) land.Commit("later", now + 30, now + 32, later, "home");
                game.SetCommitment(new("bob", "busy", "guild", 1, "mend", now + 7, now + 10, 100, "desk-home"));
                game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 1)]));
                string who = "";
                long at = 0;
                for (long t = now + 1; t <= now + 40; t++)
                {
                    for (bool done = false; !done;)
                    {
                        done = game.AdvanceAutonomy(new(t, 512, game.ReadAutonomy(new()).Batch + 1)).CaughtUp;
                        foreach (string person in new[] { Me, "bob" })
                        {
                            if (game.ReadAutonomy(new(person)).Actor is not { Waiting: true, Step: { } s } m) continue;
                            if (s.Work != null) (who, at) = (person, t);
                            game.RespondAutonomy(new(person, s.Token, true) { Work = s.Work is { } w ? new(w.OrderId, w.SubjectId, w.Quantity, w.Output, m.Place, "guild") : null });
                        }
                    }
                    if (t != now + 7) continue;
                    foreach (string person in new[] { Me, "bob" }) game.ReportFacility(new(person, "home", "guild", 1, t, true, true, []));
                    Require(game.PostShortageOrder(new("ticket", "shirt-order", "shirt", 1, "torn", "mending", 1, "whole", "home", "guild", t + due, Importance: importance)), "Setup: a ticket.");
                }
                bool hers = importance > job;
                string told = $"Worth {importance}, job {job}, later {later}, due in {due}: done by '{who}' at {at - now}, {game.ShortageStatus(new(Status: null)).Tickets.Single().Status}.";
                Require(who == (hers ? Me : "bob") && at <= now + 13, $"She only turns back for it if it's worth more than the job. {told}");
                Require(job == 0 || (land.Done("job") == now + 10) != hers, $"The job. {told}");
                Require(later == 0 || land.Done("later") == now + 30, $"What comes later. {told}");
            }
    }

    // Whether they can go on with an order doesn't depend on what's dangerous somewhere else.
    private static void StuckOrderInDanger(string root)
    {
        foreach (int from in new[] { 3, 5, 12 })
            foreach (string danger in new[] { "", "attic", "home hall lane attic" })
            {
                using var land = new Land(Path.Combine(root, $"danger-{from}-{danger.Length}.sim"), Lane, execution: "host");
                land.Learn("attic");
                long now = land.Now;
                if (danger != "") land.Game.ReportHazard(new("fire", "site", 5, "fire", now, now + 500, 1, "guild", danger.Split(' ')));
                Give(land, "too early", from: now + from);
                land.To(now + 30);
                Require(land.Log.First(e => e.Step?.Work != null).Tick == now + from, $"They start as soon as they can, at {from}, danger at '{danger}': {land}");
            }
        // Nobody can get to the isle. So a danger there changes nothing, wherever they are and whatever keeps them from the order.
        foreach (string order in Blocked.Where(o => o != "handed in"))
            foreach (int jobs in new[] { 1, 2 })
            {
                string? calm = null;
                foreach (bool danger in new[] { false, true })
                {
                    using var land = new Land(Path.Combine(root, $"isle-{order}-{jobs}-{danger}.sim"), Lane + " isle-rock:1", execution: "host");
                    land.Learn("attic");
                    long now = land.Now;
                    if (danger) land.Game.ReportHazard(new("fire", "site", 5, "fire", now, now + 500, 1, "guild", ["isle"]));
                    land.Commit("job", now, now + 12, 90, "attic");
                    land.To(now + 1);
                    Give(land, order, from: now + 30);
                    if (jobs == 2) land.Commit("next", now + 20, now + 22, 90, "lane");
                    land.To(now + 60);
                    string life = string.Join(" ", land.Log.Select(e => $"{e.Tick} {e.Kind} {e.SiteId} {e.Step?.ActionId} {e.Step?.Destination}"));
                    Require(life == (calm ??= life), $"{order}, {jobs}: a danger on the isle changes something.\n{calm}\n{life}");
                }
            }
    }

    // They are hungry and tired, and there is something they promised to do but know no place for. A nap helps against one, looking around against the other.
    // An order they can't go on with is a reason to stay, and it doesn't matter whether that's because it's closed or because it's too dangerous there.
    private static void NapWithOrder(string root)
    {
        string Life(string order, string where, string danger, int severity)
        {
            using var land = new Land(Path.Combine(root, $"nap-{order}-{where}-{danger}.sim"), "home-hut:1 home-attic:3 isle-rock:1", execution: "host");
            land.Learn("attic");
            land.Game.DefineNeed(new("rest", 100, 0));
            land.Game.AddNeed(new(Me, "rest", 20));
            land.Game.AddNeed(new(Me, "food", 0));
            land.Game.DefineSustainedActivity(new("nap", 1, "home", 1, 1, 20, [new("rest", 12)], StopThreshold: 90));
            long now = land.Now;
            Give(land, order, 50, where: where);
            land.Commit("ghost", now, now + 60, 95, null);
            if (danger != "") Require(land.Game.ReportHazard(new("fire", "site", severity, "fire", now, now + 500, 1, "watch", [danger])), "Setup: danger.");
            land.To(now + 3);
            return $"{land.Mind.Choice?.Reason} {string.Join(" ", land.Log.Select(e => $"{e.Tick - now} {e.Kind} {e.SiteId} {e.Step?.Destination}"))}";
        }
        foreach (string order in Blocked)
        {
            string calm = Life(order, "home", "", 0), isle = Life(order, "home", "isle", 5), here = Life(order, "home", "home", 1);
            // Nobody can lie down at home while it's closed.
            Require(calm.EndsWith("sustainedStart home ") == (order != "closed"), $"{order}: {calm}");
            Require(isle == calm, $"{order}: a danger on the isle changes something.\n{calm}\n{isle}");
            Require(here.Contains("0 explore home hut"), $"{order}: they don't stay in danger. {here}");
        }
        string closed = Life("closed", "attic", "", 0), burns = Life("free", "attic", "attic", 100);
        Require(closed == burns && closed.EndsWith("sustainedStart home "), $"Too dangerous is like closed.\n{closed}\n{burns}");
        Require(Life("free", "attic", "", 0).StartsWith("order 0 seek home attic"), "They work on it if they can.");
    }

    // They want to get their food up, and nothing they know of gives them any. With so few steps for each tick they never stop thinking about it.
    private static void StillThinking(string root)
    {
        foreach (string map in new[] { "home-attic:3", Lane })
            for (int budget = 1; budget <= 9; budget++)
            {
                using var land = new Land(Path.Combine(root, $"thinking-{map.Length}-{budget}.sim"), map, ponders: true);
                land.Learn("attic");
                long now = land.Now;
                land.Game.AddNeed(new(Me, "food", 80));
                Require(land.Game.SetAmbition(new(Me, "food", 1, now + 4_000, Depth: 3, Budget: budget) { Rivals = [new("fame", now + 4_000)] }), "Setup: a goal.");
                land.Commit("job", now + 10, now + 12, 90, "attic");
                for (long t = now + 1; t <= now + 40; t++)
                {
                    land.To(t);
                    Require(land.Mind.Step?.Purpose != "return" || land.Mind.Search?.Cursor == null, $"Budget {budget}: they finish thinking before they go home. {land}");
                }
                Require(land.Done("job") == now + 10, $"Budget {budget}: they are on time. {land}");
            }
    }

    // The meal at home takes six ticks, and it's all their goal needs. The job in the attic opens in 5, three ticks away.
    private static void GoalOrJob(string root)
    {
        foreach (int budget in new[] { 1, 3, 60 })
            foreach (int importance in new[] { 1, 90 })
            {
                using var land = new Land(Path.Combine(root, $"goal-{budget}-{importance}.sim"), Lane, ponders: true, twoDesks: "home", bench: "bread");
                land.Game.DefineAction(new("dine", 1, "bread", 1, 6, [new("fame", 20)]));
                land.Learn("attic");
                long now = land.Now;
                Require(land.Game.SetAmbition(new(Me, "fame", 1, now + 4_000, Depth: 3, Budget: budget) { Rivals = [new("pay", now + 4_000)] }), "Setup: a goal.");
                land.Commit("job", now + 5, now + 6, importance, "attic", action: "look");
                land.To(now + 40);
                string at = $"Budget {budget}, job worth {importance}: {land}";
                Require(land.Done("job") == (importance == 90 ? now + 5 : null), $"The job only if it's worth more. {at}");
                Require(land.Log.Count(e => e.Kind == "completed" && e.Step?.ActionId == "dine") == 1, $"They reach their goal. {at}");
                Require(land.Log.Count(e => e.Kind == "arrived" && e.SiteId == "hall") == (importance == 90 ? 2 : 0), $"They don't turn around. {at}");
            }
    }
}
