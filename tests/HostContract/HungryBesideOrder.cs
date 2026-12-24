#nullable enable
using System;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

// #503: a work order that can't go on doesn't keep them from looking for something they have nothing left of.
internal static partial class InTimeForLaterContract
{
    /// <summary>There is bread in the hall, but they don't know that.</summary>
    private static Land Hungry(string root, string order, int food, string danger = "none", string roads = "home-hall:1 home-attic:3", int within = 1_000, long from = 500, int importance = 50, bool allDesks = false, string learns = "")
    {
        var land = new Land(Path.Combine(root, $"beside-{Guid.NewGuid():N}.sim"), roads, execution: "host", twoDesks: "hall", bench: "bread", allDesks: allDesks);
        if (learns != "") land.Learn(learns);
        land.Game.AddNeed(new(Me, "food", food));
        if (order != "none") Give(land, order == "expired" ? "no tool" : order, importance, from, within: order == "expired" ? 1 : within);
        if (danger != "none") land.Game.ReportHazard(new("fire", "site", 1, "fire", land.Now, land.Now + 400, 1, "watch", [danger]));
        return land;
    }

    private static string Steps(Land land) => string.Join(" ", land.Log.Where(e => e.Step != null && e.Kind is not ("awaiting" or "return") || e.Kind.StartsWith("sustained")).Select(e => $"{e.Tick}:{e.Kind}>{e.Step?.Destination}"));

    private static void Loses(Land land, string need, int by) =>
        Require(land.Game.ReportNeedDelta(new(Manifest().World, "less-" + need, Me, need, -by, land.Now, "guild", "test")), $"Setup: less {need}.");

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
            foreach (string order in Blocked.Append("expired"))
            {
                using var land = Hungry(root, order, 0, danger, roads);
                land.To(100);
                Require(Ate(land) == Ate(free), $"{order}, danger {danger}: they eat at {Ate(land)}, without an order at {Ate(free)}. {land}");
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
        foreach (int importance in new[] { 50, 95 })
        {
            using var land = Hungry(root, "too early", 0, roads: "home-hall:5", within: 40, from: 3, importance: importance);
            land.To(80);
            long work = land.Log.First(e => e.Kind == "operate").Tick;
            Require(OrderDone(land) && Ate(land) is long ate && ate < work == (importance == 50), $"Worth {importance}: they eat at {Ate(land)} and work at {work}. {land}");
        }
    }

    // There's nothing to find. They look at each place once and then wait for the order, as before.
    private static void NothingToFind(string root)
    {
        using var land = new Land(Path.Combine(root, "nothing.sim"), "home-hut:1 hut-shed:1 home-attic:3", execution: "host");
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed", within: 300);
        land.To(100);
        Require(string.Join(" ", land.Log.Where(e => e.Kind == "explore").Select(e => e.Step!.Destination)) == "hut shed hut home attic", $"They look at each place once. {land}");
        Require(land.Log.All(e => e.Tick < 20 || e.Kind is "idle" or "awaiting"), $"Then they wait. {land}");
        land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
        land.To(120);
        Require(OrderDone(land), $"They go on with the order when it opens. {land}");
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
                Require(Steps(land) == free, $"{order}, job worth {importance}: {Steps(land)}\nWithout an order: {free}");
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
