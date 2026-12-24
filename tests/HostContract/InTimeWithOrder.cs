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
    private static void Give(Land land, string order, int importance = 50, long from = 500, int takes = 2, string where = "home")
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
        Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", where, "guild", now + 1_000, importance)), $"Setup: order. {order}");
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
                    Require(land.Log.Count(e => e.Kind == "seek" && e.Step!.Destination == "hall") == 1 && land.Log.All(e => e.Kind != "return" || e.Tick > now + 10), $"They go once. {at}");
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
