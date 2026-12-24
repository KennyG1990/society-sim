#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>
/// The order is worth more than the job and opens at a time they know. They only do the job if they'd start on it before they could go on with
/// the order, and if they get as far with the order afterwards as without the job. Otherwise they do exactly what they'd do without it (#477).
/// </summary>
internal static partial class InTimeForLaterContract
{
    /// <summary>Where the first step can be done, and from when on. Where the second one can be done, if there is one. It's handed in at To.</summary>
    private sealed record Workshop(string Roads, (string Place, int Opens)[] Cut, int Takes, string? Sew, string To, int Due)
    {
        private Dictionary<(string, string), int>? ways;

        internal int Way(string from, string to)
        {
            if (ways == null)
            {
                ways = [];
                foreach (string road in Roads.Split(' '))
                {
                    string[] parts = road.Split(':', '-');
                    ways[(parts[0], parts[1])] = ways[(parts[1], parts[0])] = int.Parse(parts[2]);
                }
                string[] places = [.. ways.Keys.Select(w => w.Item1).Distinct()];
                foreach (string p in places) ways[(p, p)] = 0;
                foreach (string by in places)
                    foreach (string a in places)
                        foreach (string b in places)
                            if (ways.TryGetValue((a, by), out int one) && ways.TryGetValue((by, b), out int two) && ways.GetValueOrDefault((a, b), 10_000) > one + two) ways[(a, b)] = one + two;
            }
            return ways[(from, to)];
        }

        /// <summary>2 if they'd finish the order from here, 1 if they could only do the first step, 0 if they can't go on.</summary>
        internal int GetsTo(string place, int at, bool waits)
        {
            int best = 0;
            foreach (var (where, opens) in Cut)
            {
                int start = at + Way(place, where);
                if (start < opens)
                {
                    if (!waits) continue;
                    start = opens;
                }
                int done = start + Takes;
                if (Sew != null)
                {
                    // One tick for the second step and one to hand it in.
                    if (done + 2 <= Due) best = Math.Max(best, 1);
                    done += Way(where, Sew) + 1;
                }
                if (done + Way(Sew ?? where, To) + 1 <= Due) best = 2;
            }
            return best;
        }

        internal bool TimeFor(string job, int from, int takes)
        {
            // There's only one way to the job from home, and these are the places on it.
            foreach (string stop in new[] { "home", "hall", "attic", "shed", "yard" }.Where(p => p != "home" && Roads.Contains(p) && Way("home", p) + Way(p, job) == Way("home", job)))
                if (GetsTo(stop, stop == job ? from : from - Way(stop, job), waits: false) > 0) return false;
            int now = GetsTo(job, from + takes, waits: false);
            return (now > 0 ? now : GetsTo(job, from + takes, waits: true)) >= GetsTo("home", 0, waits: true);
        }

        public override string ToString() => $"{Roads}, first step {string.Join(" or ", Cut.Select(c => $"{c.Place} from {c.Opens}"))} for {Takes}{(Sew == null ? "" : ", second step " + Sew)}, handed in {To} by {Due}";
    }

    private static void Give(Land land, Workshop shop)
    {
        long now = land.Now;
        string first = shop.Sew == null ? "done" : "half";
        land.Game.DefineProcedure(new("carve", 1, [.. shop.Cut.Select((c, i) => new Operation("cut" + i, "raw", first, shop.Takes, Tool: "knife" + i, Start: now + c.Opens)),
            .. shop.Sew == null ? Array.Empty<Operation>() : [new("sew", "half", "done", 1, Tool: "needle")]]));
        foreach (string place in shop.Cut.Select(c => c.Place).Append(shop.To).Append(shop.Sew ?? shop.To).Distinct())
            land.Game.ReportFacility(new(Me, place, "guild", 1, now, true, true,
                [.. shop.Cut.Select((c, i) => (c.Place, Tool: "knife" + i)).Where(c => c.Place == place).Select(c => c.Tool), .. shop.Sew == place ? new[] { "needle" } : []]));
        Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", shop.To, "guild", now + shop.Due, 90)), $"Setup: order. {shop}");
    }

    /// <summary>The same with and without the job. If they don't do the job, it must make no difference.</summary>
    private static void WithAndWithout(string file, Func<string, Land> setUp, Action<Land> job, bool does, string what)
    {
        using var alone = setUp(file + "-alone.sim");
        long now = alone.Now;
        alone.To(now + 60);
        using var land = setUp(file + ".sim");
        Require(land.Now == now, "Setup: both start at the same time.");
        job(land);
        land.To(now + 60);
        string at = $"{what}. With the job: {land}. Without: {alone}";
        Require(land.Done("job") != null == does, $"{(does ? "There's time for the job" : "There's no time for the job")}: {at}");
        Require(OrderDone(land) == OrderDone(alone), $"The job makes no difference for the order: {at}");
        Require(does || land.ToString() == alone.ToString(), $"They don't set off for nothing: {at}");
    }

    // The way to the second step and to where it's handed in counts, every workshop counts, and so does every place on the way.
    private static void EveryStepOfTheOrder(string root)
    {
        var all = new List<(Workshop Shop, string Job, int From)>();
        foreach (int opens in new[] { 11, 12, 13, 15, 18 })
            foreach (int slack in new[] { 1, 3, 4, 7, 10, 40 })
            {
                foreach (string roads in new[] { "home-attic:5 attic-shed:1", "home-attic:4 attic-shed:1 home-shed:6" })
                    foreach (string to in new[] { "home", "shed" })
                        all.Add((new(roads, [("home", opens), ("shed", opens)], 2, null, to, opens + slack), "attic", 10));
                foreach (string? sew in new[] { null, "yard" })
                    foreach (string to in new[] { "home", "yard" })
                        if (sew != null || to != "home") all.Add((new("home-attic:3 home-yard:3", [("home", opens + 3)], 2, sew, to, opens + 6 + slack), "attic", 10));
            }
        // In the hall they could go back to the workshop at home, which is open by then. From the job in the attic it would be too late for that, but not for the other workshop.
        foreach (int due in new[] { 30, 34, 37, 38, 60 }) all.Add((new("home-hall:4 hall-attic:4", [("home", 14), ("attic", 25)], 2, null, "attic", due), "attic", 20));
        // After the job they'd get to the workshop in the hall just when it has opened. That would be too late for all of the order. Only waiting in the attic would do.
        foreach (int due in new[] { 27, 30, 31, 32, 33, 60 }) all.Add((new("home-hall:2 hall-attic:3", [("hall", 24), ("attic", 23)], 1, "attic", "hall", due), "attic", 20));

        int does = 0;
        System.Threading.Tasks.Parallel.ForEach(all.Select((x, i) => (x.Shop, x.Job, x.From, Name: $"every-{i}")), new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, x =>
        {
            bool time = x.Shop.TimeFor(x.Job, x.From, 2);
            if (time) System.Threading.Interlocked.Increment(ref does);
            WithAndWithout(Path.Combine(root, x.Name), file =>
            {
                var land = new Land(file, x.Shop.Roads, execution: "host");
                land.Learn([.. new[] { "hall", "attic", "shed", "yard" }.Where(p => x.Shop.Roads.Contains(p))]);
                Give(land, x.Shop);
                return land;
            }, land => land.Commit("job", land.Now + x.From, land.Now + x.From + 2, 20, x.Job), time, $"{x.Shop}, job {x.Job} from {x.From}");
        });
        Require(does > 20 && does < all.Count - 20, $"There has to be some of both: {does} of {all.Count}.");
    }

    // The alley is a tick shorter than the way past the mill, but they had trouble there. What counts for turning back is the way they'd take.
    // If that's too slow for all of the order, they hurry. It's handed in at home or in the shop.
    private static void FavoriteWayBack(string root)
    {
        foreach (bool likes in new[] { true, false })
            foreach (int opens in new[] { 14, 15, 16, 17, 18 })
                foreach (int slack in new[] { 0, 1, 2, 10 })
                    foreach (int takes in new[] { 2, 4 })
                        foreach (string to in new[] { "home", "shop" })
                {
                    Land SetUp(string file)
                    {
                        var land = new Land(file, "home-alley:1 alley-yard:4 home-mill:1 mill-yard:5 home-shop:3", execution: "host", learnsRoutes: true, twoDesks: "yard");
                        land.Learn("alley", "mill", "shop");
                        land.Game.DefineAction(new("serve", 1, "shift", 1, takes, [new("pay", 1)]));
                        foreach (var road in new[] { ("alley", "yard"), ("yard", "alley") })
                        {
                            string look = "look-" + road.Item1;
                            land.Commit(look, land.Now, land.Now + 200, 100, "yard", lead: road.Item1 == "alley", action: "look");
                            if (road.Item1 == "yard") for (int i = 0; i < 80 && land.Done(look) == null; i++) land.To(land.Now + 1);
                            if (likes) land.To(land.Now + 12, refuse: road);
                            for (int i = 0; i < 80 && (land.Done(look) == null || land.Mind is not { Place: "home", Step: null }); i++) land.To(land.Now + 1);
                        }
                        land.Log.Clear();
                        Give(land, new Workshop("home-shop:3", [("home", opens)], 2, null, to, opens + (to == "home" ? 3 : 6) + slack));
                        return land;
                    }
                    int back = likes ? 6 : 5;
                    WithAndWithout(Path.Combine(root, $"favorite-{likes}-{opens}-{slack}-{takes}-{to}"), SetUp, land => land.Commit("job", land.Now + 10, land.Now + 10 + takes, 20, "yard", action: "serve"),
                        opens > 10 + back && 10 + takes + 5 <= opens + slack, $"They like the mill: {likes}, the order opens at {opens}, slack {slack}, handed in {to}, the job takes {takes}");
                }
    }

    // The order needs five from the desk in the attic, and the job takes one from there, or from the bench next to it.
    private static void JobTakesTheMaterial(string root)
    {
        foreach (int spare in new[] { -1, 0, 1 })
            foreach (bool several in new[] { false, true })
                foreach (bool reported in new[] { false, true })
                    foreach (string takes in new[] { "desk", "bench", "sign", "any", "any, likes the desk" })
                        WithAndWithout(Path.Combine(root, $"material-{spare}-{several}-{reported}-{takes.Replace(", ", "-").Replace(' ', '-')}"), file =>
                        {
                            var land = new Land(file, "home-attic:2", execution: "host", twoDesks: "attic");
                            Require(land.Game.ReconcileTarget(new(Manifest().World, "bench", 3, 1, land.Now, "guild", "count")), "Setup: the bench.");
                            land.Learn("attic");
                            if (takes.EndsWith("likes the desk", StringComparison.Ordinal)) land.Work("attic", 2);
                            Require(land.Game.ReconcileTarget(new(Manifest().World, "desk-attic", 5 + spare, 1, land.Now, "guild", "count")), "Setup: the desk.");
                            land.Commit("again", land.Now, land.Now + 20, 100, "attic", action: "look");
                            land.To(land.Now + 20);
                            Require(land.Done("again") != null && land.Mind is { Place: "home", Step: null }, $"Setup: they have seen it. {land}");
                            land.Log.Clear();
                            Operation cut = new("cut", "raw", "done", 2, Start: land.Now + 14);
                            land.Game.DefineProcedure(new("carve", 1, [several ? cut with { Inputs = [new("shift", 5), new("sign", 2)] } : cut with { Resource = "shift", Units = 5 }]));
                            land.Game.ReportFacility(new(Me, "attic", "guild", 1, land.Now, true, true, [], reported ? ["shift", "sign"] : null));
                            Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "attic", "guild", land.Now + 40, 90)), "Setup: order.");
                            return land;
                        }, land => Require(land.Game.SetCommitment(new(Me, "job", "guild", 1, takes == "sign" ? "look" : "work", land.Now + 6, land.Now + 8, 20,
                            takes switch { "desk" => "desk-attic", "bench" => "bench", "sign" => "see-attic", _ => null })), "Setup: job."),
                        // If there isn't enough on the desk anyway, only the report counts, or the order is no reason to stay.
                        spare != 0 || takes is not ("desk" or "any, likes the desk"), $"{spare} to spare, several materials: {several}, reported: {reported}, the job takes one from: {takes}");
    }

    // The order needs ten grit at the end. They lose one each tick, and the job can take some, too.
    private static void TooWeakAfterTheJob(string root)
    {
        foreach (int takes in new[] { 1, 2, 4 })
            foreach (int costs in new[] { 0, 5 })
                foreach (int spare in new[] { -1, 0 })
                {
                    // Three ticks back from the attic.
                    int start = Math.Max(14, 10 + takes + 3), needed = 10 + start + 2 + costs;
                    WithAndWithout(Path.Combine(root, $"weak-{takes}-{costs}-{spare}"), file =>
                    {
                        var land = new Land(file, "home-attic:3", execution: "host", twoDesks: "attic");
                        land.Game.DefineNeed(new("grit", 100, 1));
                        land.Game.DefineAction(new("serve", 1, "shift", 1, takes, costs == 0 ? [new("pay", 1)] : [new("pay", 1), new("grit", -costs)]));
                        land.Learn("attic");
                        land.Game.AddNeed(new(Me, "grit", needed + spare));
                        land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2, Start: land.Now + 14, Effects: [new("grit", -10)])]));
                        land.Game.ReportFacility(new(Me, "home", "guild", 1, land.Now, true, true, []));
                        Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", land.Now + 40, 90)), "Setup: order.");
                        return land;
                    }, land => land.Commit("job", land.Now + 10, land.Now + 10 + takes, 20, "attic", action: "serve"),
                    // With less than the order alone needs, it's no reason to stay.
                    spare == 0 || needed + spare < 10 + 14 + 2, $"The job takes {takes} and costs {costs}, {needed + spare} grit, {needed} needed");
                }
    }

    // They're hungry, and that's worth more than the order. But the food is far away, so it has to wait for the big job, and until then the order would, too. They can do the small job in the meantime.
    private static void SmallJobWhileTheyWait(string root)
    {
        foreach (int food in new[] { 20, 60 })
        {
            using var land = new Land(Path.Combine(root, $"meantime-{food}.sim"), "home-hall:2 hall-attic:1 home-shop:30", execution: "host", twoDesks: "shop", bench: "bread", allDesks: true);
            land.Learn("hall", "attic", "shop");
            land.Game.AddNeed(new(Me, "food", food));
            long now = land.Now;
            Give(land, Early, 50, now + 5, where: "hall");
            land.Commit("small", now + 6, now + 8, 20, "attic");
            land.Commit("big", now + 40, now + 42, 90, "home");
            land.To(now + 6);
            // With 60 the food is worth 1,600 and doesn't come first.
            bool hungry = food == 20;
            land.To(now + 150);
            Require(land.Done("small") == (hungry ? now + 6 : null) && land.Done("big") == now + 40 && OrderDone(land), $"Food {food}: {land}");
        }
    }

    // It's worth going through the danger in the hall for the job. If they get there too late for it, they don't walk on for the next time. They look for shelter and come back.
    private static void LateInDanger(string root)
    {
        foreach (int late in new[] { 0, 2 })
            foreach (bool order in new[] { false, true })
            {
                using var land = new Land(Path.Combine(root, $"late-in-danger-{late}-{order}.sim"), "home-hall:2 hall-attic:3 hall-cellar:1", execution: "host");
                land.Learn("hall", "attic", "cellar");
                long now = land.Now;
                if (order) Give(land, "closed", 20);
                land.Game.ReportHazard(new("fire", "site", 20, "fire", now, now + 500, 1, "guild", ["hall"]));
                land.Commit("job", now + 10, now + 12, 90, "attic", period: 100);
                land.To(now + 5);
                land.Late = late;
                land.To(now + 9);
                land.Late = 0;
                land.To(now + 12);
                string at = $"{late} late, order: {order}. {land} {land.Mind.Choice}";
                Require(land.Done("job") == (late == 0 ? now + 10 : null), $"They're too late with a delay. {at}");
                Require(land.Log.Any(e => e.Kind == "shelter" && e.SiteId == "hall") == (late > 0), $"They look for shelter if they're too late. {at}");
                land.To(now + 115);
                Require(land.Done("job") == now + 110, $"Next time they are there. {land}");
            }
    }

    // They only have directions to the job. That isn't compared with the order yet (#500), so they go, and do the order when they are back.
    private static void OnlyDirections(string root)
    {
        foreach (int opens in new[] { 14, 30 })
        {
            using var land = new Land(Path.Combine(root, $"only-directions-{opens}.sim"), "home-attic:3", execution: "host");
            long now = land.Now;
            Give(land, Early, 90, now + opens, within: 100);
            land.Commit("job", now + 10, now + 20, 20, "attic", lead: true);
            land.To(now + 100);
            Require(land.Done("job") != null && OrderDone(land), $"The order opens at {opens}: {land}");
        }
    }

    // Two-step order: step 1 opens before step 2. Doing a quick job first still lets them finish step 1, wait for step 2, and deliver.
    private static void TwoStepDelayedSecondStep(string root)
    {
        // cut opens at 8, sew opens at 14 (due 18). Job (3..8, takes 3) at attic completes at 6 -> cut (9..11), sew (14..16), deliver (17 <= 18).
        WithAndWithout(Path.Combine(root, "delayed-second-ok"), file =>
        {
            var land = new Land(file, "home-attic:3", execution: "host");
            land.Learn("attic");
            land.Game.DefineAction(new("serve3", 1, "shift", 1, 3, [new("pay", 1)]));
            long now = land.Now;
            land.Game.DefineProcedure(new("carve", 1, [
                new("cut", "raw", "half", 2, Tool: "knife", Start: now + 8),
                new("sew", "half", "done", 2, Tool: "needle", Start: now + 14)
            ]));
            land.Game.ReportFacility(new(Me, "home", "guild", 1, now, true, true, ["knife", "needle"]));
            Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", now + 18, 90)), "Setup: order.");
            return land;
        }, land => land.Commit("job", land.Now + 3, land.Now + 8, 20, "attic", action: "serve3"), true, "Delayed second step still finishes after job");
    }

    // When Ahead takes the faster dangerous road instead of a careful safe detour, InTimeForOrder must follow the same road.
    private static void RoadChangesOnDangerWay(string root)
    {
        WithAndWithout(Path.Combine(root, "danger-route"), file =>
        {
            var land = new Land(file, "home-bog:1 bog-lane:1 lane-attic:1 home-hall:2 hall-attic:2 attic>bog:1", execution: "host");
            land.Learn("bog", "lane", "hall", "attic");
            long now = land.Now;
            land.Game.ReportHazard(new("fire", "site", 10, "fire", now, now + 500, 1, "guild", ["bog", "lane"]));
            Give(land, "too early", 90, now + 6, takes: 1, where: "bog", within: 50);
            return land;
        }, land => land.Commit("job", land.Now + 3, land.Now + 5, 35, "attic"), true, "Takes dangerous fast lane via bog/lane without false turning-back");
    }

    // When only hand-in remains and the fastest route makes the deadline while a preferred route misses, FindWork quick retry must set times.Done.
    private static void FastestReturnToDeliver(string root)
    {
        // Note: home->alley->shop is distance 4 (1+3), home->mill->shop is distance 5 (1+4), home->attic is 3, home->bakery is 22.
        using var land = new Land(Path.Combine(root, "fastest-deliver.sim"), "home-alley:1 alley-shop:3 home-mill:1 mill-shop:4 home-attic:3 home-bakery:22",
            execution: "host", learnsRoutes: true, twoDesks: "bakery", bench: "bread", allDesks: true);
        land.Learn("alley", "mill", "shop", "attic", "bakery");
        land.Game.AddNeed(new(Me, "food", 100));
        land.Game.DefineAction(new("serve5", 1, "shift", 1, 5, [new("pay", 1)]));
        // Penalize alley->shop so home-mill-shop (distance 5) becomes preferred over home-alley-shop (distance 4).
        land.Commit("pref", land.Now, land.Now + 200, 100, "shop", action: "look");
        land.To(land.Now + 20, refuse: ("alley", "shop"));
        for (int i = 0; i < 80 && (land.Done("pref") == null || land.Mind is not { Place: "home", Step: null }); i++) land.To(land.Now + 1);
        Require(land.Log.Any(e => e.Kind == "seek" && e.Step?.Destination == "mill"), $"Setup: must learn preferred mill route. {land}");
        long now = land.Now;
        land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 1, Start: now, Effects: [new("food", -80)])]));
        land.Game.ReportFacility(new(Me, "home", "guild", 1, now, true, true, []));
        land.Game.ReportFacility(new(Me, "shop", "guild", 1, now, true, true, []));
        // Finish cut at tick now+1 (t0) -> holding finished "done" (Deposit == null), food drops to 20 (waiting = 6400 > orderWorth = 5000).
        Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "shop", "guild", now + 17, 50)), "Setup: order.");
        land.To(now + 1);
        Require(land.Game.OrderStatus(new("coat-order")).Condition == "done" && land.Mind.Place == "home", $"Setup: holding final item. {land}");
        long t0 = land.Now;
        // big at t0+30 prevents walking 22 ticks to bakery for bread (keeping waiting = 6400), while job (takes 5 at attic) finishes at t0+8:
        // via preferred mill: 8 + (3 + 5 + 1) = 17 > 16; via fastest alley: 8 + (3 + 4 + 1) = 16 <= 16.
        land.Commit("big", t0 + 30, t0 + 32, 90, "home");
        land.Commit("job", t0 + 3, t0 + 8, 20, "attic", action: "serve5");
        land.To(t0 + 25);
        Require(land.Done("job") == t0 + 3, $"Fastest retry during final-step InTimeForOrder must set times.Done and allow job: {land}");
    }

    // Far-future step 2 (> int.MaxValue ticks ahead) must not overflow when checking underWay.
    private static void LongFutureWindowNoOverflow(string root)
    {
        using var land = new Land(Path.Combine(root, "future-overflow.sim"), "home-hall:1 hall-attic:1", execution: "host");
        land.Learn("hall", "attic");
        long now = land.Now;
        land.Game.DefineProcedure(new("carve", 1, [
            new("cut", "raw", "half", 1, Start: now),
            new("sew", "half", "done", 1, Start: now + 3_000_000_000L)
        ]));
        // Workshop starts closed so they set off for job first, then reopens as they pass through hall.
        land.Game.ReportFacility(new(Me, "hall", "guild", 1, now, false, true, []));
        Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "hall", "guild", now + 4_000_000_000L, 50)), "Setup: order.");
        land.Commit("job", now + 2, now + 4, 90, "attic");
        land.To(now + 1);
        Require(land.Mind.Place == "hall" && land.Mind.Choice?.Reason == "investigate", $"Setup: walking through hall toward job. {land} {land.Mind.Choice}");
        land.Game.ReportFacility(new(Me, "hall", "guild", 2, land.Now, true, true, []));
        land.To(now + 20);
        Require(land.Done("job") == now + 2, $"Multi-billion-tick future step must not overflow underWay and stall job: {land}");
    }
}
