#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>Preparing for a second step when it would already be worth it without danger (#644).</summary>
internal static class PrepareInDangerContract
{
    private const string Me = "w0";

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    private sealed class Scene : IDisposable
    {
        internal EngineSession Game { get; private set; }
        internal readonly List<LifeEvent> Log = [];
        private readonly HostManifest manifest;
        private readonly string slot;
        private readonly bool host;

        internal Scene(string slot, string roads, string[] shelters, string[] targets,
            (string Id, int Cap, int Decay, int Weight)[] needs,
            (string Id, string Res, int Dur, NeedEffect[] Eff, int Cost)[] actions,
            string execution = "sim", string? encoding = null, int retention = 5_000, string startPlace = "home", bool learnPlaces = true)
        {
            (this.slot, host) = (slot, execution == "host");
            manifest = new(1, "prepare644", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"])
            {
                CheckpointEncoding = encoding
            };
            var ways = roads.Split(' ').SelectMany(road =>
            {
                var p = road.Split(':', '-');
                int t = p.Length > 2 ? int.Parse(p[2]) : 1;
                return new[] { (From: p[0], To: p[1], Ticks: t), (From: p[1], To: p[0], Ticks: t) };
            }).ToArray();
            string[] places = [.. ways.SelectMany(w => new[] { w.From, w.To }).Distinct().Order(StringComparer.Ordinal)];
            Game = EngineSession.Connect(manifest, slot);
            try
            {
                foreach (var n in needs) Game.DefineNeed(new(n.Id, n.Cap, n.Decay, n.Weight));
                Game.DefineNeed(new("pay", 100, 0));
                foreach (var r in new HashSet<string>(actions.Select(a => a.Res).Append("sign")))
                    Game.DefineResource(new(r, 100_000));
                Game.DefineAction(new("look", 1, "sign", 1, 1, [new("pay", 1)]));
                foreach (var a in actions) Game.DefineAction(new(a.Id, 1, a.Res, 1, a.Dur, a.Eff, Cost: a.Cost));
                foreach (var pl in places) Game.SupplyTarget(new("see-" + pl, "sign", 90_000, 1));
                foreach (var t in targets)
                {
                    var name = t.Split('=')[0];
                    Game.SupplyTarget(new(name, name.Split('-')[0], 90_000, 1));
                }
                Game.SetupAutonomy(new([.. places.Select(p => new Site(p,
                    [.. ways.Where(w => w.From == p).Select(w => w.To)],
                    ["see-" + p, .. targets.Where(t => t.EndsWith("=" + p)).Select(t => t.Split('=')[0])]))],
                    Execution: execution, Retention: retention));
                int rev = 0;
                foreach (var w in ways.Where(w => w.Ticks > 1)) Require(Game.ReviseHabitat(new(++rev, "connect", w.From, w.To, w.Ticks)), $"Setup: {w.From}-{w.To}");
                foreach (var s in shelters) Require(Game.ReviseHabitat(new(++rev, "shelter", s)), $"Setup: shelter {s}");
                Game.BindActor(new(Me, Me, "person"));
                Game.AddNeed(new(Me, "pay", 100));
                foreach (var n in needs) Game.AddNeed(new(Me, n.Id, n.Cap));
                Game.EnrollActor(new(Me, startPlace));
                if (learnPlaces)
                {
                    foreach (var pl in places.Where(p => p != startPlace))
                    {
                        string id = $"see-{pl}";
                        long now = Now;
                        Require(Game.SetCommitment(new(Me, id, "guild", 1, "look", now, now + 5_000, 100, "see-" + pl)), $"Setup: commit {id}");
                        Require(Game.ReportDirection(new(Me, id, 1, 1, now, now + 5_500, pl, "see-" + pl, "guild", "observed")), $"Setup: dir {id}");
                        for (int i = 0; i < 600 && Mind.Goals!.Single(x => x.Rule.GoalId == id).Fulfilled == null; i++) To(Now + 1);
                        Require(Mind.Goals!.Single(x => x.Rule.GoalId == id).Fulfilled != null, $"Setup: never learned {pl}");
                    }
                    for (int i = 0; i < 300 && (Mind.Place != startPlace || Mind.Step != null); i++) To(Now + 1);
                    Require(Mind.Place == startPlace && Mind.Step == null, $"Setup: failed to return to {startPlace}");
                }
                Log.Clear();
            }
            catch
            {
                Game.Dispose();
                throw;
            }
        }

        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Mind => Game.ReadAutonomy(new(Me)).Actor!;
        internal int Level(string need) => Game.ReadAutonomyStatuses(new(ActorIds: [Me], IncludeNeedLevels: true)).Actors.Single().NeedLevels!.Single(l => l.NeedId == need).Level;
        internal void SetNeed(string id, int value)
        {
            int cur = Level(id);
            if (cur != value)
                Require(Game.ReportNeedDelta(new("prepare644", $"set-{id}-{Now}-{Guid.NewGuid():N}", Me, id, value - cur, Now, "host", "adjust")), $"Setup: set {id}={value}");
        }

        internal void Reopen()
        {
            Game.Save();
            Game.Dispose();
            Game = EngineSession.Connect(manifest, slot);
        }

        internal void To(long until, bool reopen = false, Action<string, long>? onAct = null)
        {
            while (Now < until)
            {
                long next = Math.Min(until, Now + 1);
                bool caughtUp;
                do
                {
                    var now = Game.AdvanceAutonomy(new(next, 512, Game.ReadAutonomy(new()).Batch + 1));
                    Log.AddRange(now.Events);
                    if (!host)
                        foreach (var e in now.Events)
                            if (e.Kind == "act" && e.Step?.ActionId is { } aid)
                                onAct?.Invoke(aid, e.Tick);
                    caughtUp = now.CaughtUp;
                    if (!host || Mind is not { Waiting: true, Step: { } step }) continue;
                    if (step.ActionId is { } hostAid) onAct?.Invoke(hostAid, Now);
                    Game.RespondAutonomy(new(Me, step.Token, true));
                } while (!caughtUp);
                if (reopen) Reopen();
            }
        }

        public void Dispose() => Game.Dispose();
    }

    private static (int Buys, int Earns, int EarnsFull, int FoodZero, int FoodEnd, int CoinEnd, string StormJson) RunEarnBuy(
        string slot, string mode, string execution, string? encoding = null, int reopenEvery = 0)
    {
        using var s = new Scene(slot, "home-shop:2 shop-market:3", ["home", "shop"], ["stall-shop=shop", "counter-market=market"],
            [("food", 100, 1, 4), ("coin", 10, 0, 4)],
            [("earn", "stall", 1, [new("coin", 4)], 100), ("buy", "counter", 1, [new("coin", -6), new("food", 60)], 0)],
            execution: execution, encoding: encoding);
        s.SetNeed("coin", 4);
        s.SetNeed("food", 75);
        int rev = 0, buys = 0, earns = 0, earnsFull = 0, foodZero = 0;
        if (mode == "steady10")
            Require(s.Game.ReportHazard(new("storm", "global", 10, "storm", s.Now, s.Now + 10_000, ++rev, "sky")), "steady10 hazard");
        for (int i = 0; i < 600; i++)
        {
            if (mode == "gust50_4of8" && (i % 8 == 0 || i % 8 == 4))
                Require(s.Game.ReportHazard(new("storm", "global", i % 8 == 0 ? 50 : 10, "storm", s.Now, s.Now + 10_000, ++rev, "sky")), "gust50/8");
            else if (mode == "gust50_4of7" && (i % 7 == 0 || i % 7 == 4))
                Require(s.Game.ReportHazard(new("storm", "global", i % 7 == 0 ? 50 : 10, "storm", s.Now, s.Now + 10_000, ++rev, "sky")), "gust50/7");
            int coinBefore = s.Level("coin");
            s.To(s.Now + 1, reopen: reopenEvery > 0 && (i + 1) % reopenEvery == 0, onAct: (aid, _) =>
            {
                if (aid == "earn") { earns++; if (coinBefore >= 6) earnsFull++; }
                else if (aid == "buy") buys++;
            });
            if (s.Level("food") == 0) foodZero++;
        }
        return (buys, earns, earnsFull, foodZero, s.Level("food"), s.Level("coin"), JsonSerializer.Serialize(s.Mind.Storm));
    }

    private static void SteadyAndGustsEarnBuy(string directory)
    {
        foreach (string execution in new[] { "sim", "host" })
        {
            var steady = RunEarnBuy(Path.Combine(directory, $"steady10-{execution}.sim"), "steady10", execution);
            Require(steady.Buys >= 10 && steady.EarnsFull == 0 && steady.FoodZero == 0,
                $"Steady storm 10 ({execution}): expected buys>=10, earnsFull=0, foodZero=0; got {steady}.");

            foreach (string mode in new[] { "gust50_4of8", "gust50_4of7" })
            {
                var g = RunEarnBuy(Path.Combine(directory, $"{mode}-{execution}.sim"), mode, execution);
                Require(g.Buys >= 10 && g.EarnsFull == 0 && g.FoodZero == 0,
                    $"Gusts {mode} ({execution}): expected buys>=10, earnsFull=0, foodZero=0; got {g}.");
            }
        }
    }

    private static void TeaWithoutEnd(string directory)
    {
        using var s = new Scene(Path.Combine(directory, "tea-goal.sim"), "home-shop:2 shop-market:3", ["home"],
            ["leaf-shop=shop", "counter-market=market"],
            [("food", 100, 1, 1), ("heat", 10, 1, 1)],
            [("boil", "leaf", 1, [new("heat", 10)], 50), ("dine", "counter", 1, [new("heat", -5), new("food", 60)], 0)]);
        s.SetNeed("heat", 0);
        s.SetNeed("food", 100);
        Require(s.Game.SetAmbition(new(Me, "food", 1, s.Now + 5_000)), "Setup tea goal.");
        int rev = 0, boils = 0, boilsAtHeat10 = 0, dines = 0, foodZero = 0;
        for (int i = 0; i < 1_000; i++)
        {
            if (i % 7 is 0 or 4)
                Require(s.Game.ReportHazard(new("storm", "global", i % 7 == 0 ? 80 : 10, "storm", s.Now, s.Now + 10_000, ++rev, "sky")), "tea storm");
            int heatBefore = s.Level("heat");
            s.To(s.Now + 1, onAct: (aid, _) =>
            {
                if (aid == "boil") { boils++; if (heatBefore == 10) boilsAtHeat10++; }
                else if (aid == "dine") dines++;
            });
            if (s.Level("food") == 0) foodZero++;
        }
        Require(dines >= 12 && boilsAtHeat10 == 0 && foodZero == 0 && boils < 130,
            $"Tea without end: expected dines>=12, boilsAtHeat10==0, foodZero==0, boils<130; got dines={dines}, boils={boils}, boilsAtHeat10={boilsAtHeat10}, foodZero={foodZero}.");
    }

    private static void StaysZeroWalkedControl(string directory)
    {
        // Dedicated control catching M4-DropWalkedInStays when Depth=4 explores boil -> dine -> boil -> boil at shop -> market -> shop.
        using var s = new Scene(Path.Combine(directory, "stays-walked.sim"), "home-shop:2 shop-market:3", ["home"],
            ["leaf-shop=shop", "counter-market=market"],
            [("food", 100, 1, 1), ("heat", 10, 1, 1)],
            [("boil", "leaf", 1, [new("heat", 10)], 50), ("dine", "counter", 1, [new("heat", -5), new("food", 60)], 0)]);
        Require(s.Game.SetAmbition(new(Me, "food", 1, s.Now + 5_000)), "Setup stays goal.");
        int rev = 0, boils = 0, dines = 0, boilsAtHeat10 = 0;
        for (int i = 0; i < 650; i++)
        {
            if (i % 7 is 0 or 4)
                Require(s.Game.ReportHazard(new("storm", "global", i % 7 == 0 ? 80 : 10, "storm", s.Now, s.Now + 10_000, ++rev, "sky")), "stays storm");
            int heatBefore = s.Level("heat");
            s.To(s.Now + 1, onAct: (aid, _) =>
            {
                if (aid == "boil") { boils++; if (heatBefore == 10) boilsAtHeat10++; }
                else if (aid == "dine") dines++;
            });
        }
        Require(dines >= 5 && boils >= 5 && boilsAtHeat10 == 0,
            $"StaysZeroWalkedControl: expected dines>=5, boils>=5, boilsAtHeat10==0; got dines={dines}, boils={boils}, boilsAtHeat10={boilsAtHeat10}.");
    }

    private static void SiteHazardAndPositiveControls(string directory)
    {
        // (a) Permanent site fire 65 (13,000) at market blocks buy (Score 8,157 < 13,000), while earn has Wins>=6 so M1's Both (~14,295 > 13,000) would earn at Coins=8.
        using (var s = new Scene(Path.Combine(directory, "site-fire.sim"), "home-shop:2 shop-market:3", ["home", "shop"],
            ["stall-shop=shop", "counter-market=market"],
            [("food", 100, 1, 1), ("coin", 10, 0, 4)],
            [("earn", "stall", 1, [new("coin", 4)], 100), ("buy", "counter", 1, [new("coin", -6), new("food", 60)], 0)],
            startPlace: "shop"))
        {
            for (int w = 0; w < 6; w++)
            {
                s.SetNeed("food", 100);
                s.SetNeed("coin", 0);
                s.To(s.Now + 2);
            }
            Require(s.Mind.Experience.Any(e => e.ActionId == "earn" && e.Wins >= 6) &&
                    !s.Mind.Experience.Any(e => e.ActionId == "buy"),
                $"Setup site-fire: expected earn Wins >= 6 and buy untouched; got {JsonSerializer.Serialize(s.Mind.Experience)}.");

            s.SetNeed("coin", 8);
            s.SetNeed("food", 0);
            Require(s.Game.ReportHazard(new("fire", "site", 65, "fire", s.Now, null, 1, "watch", ["market"])), "site fire 65");
            int earns = 0, buys = 0;
            for (int i = 0; i < 60; i++)
                s.To(s.Now + 1, onAct: (aid, _) => { if (aid == "earn") earns++; else if (aid == "buy") buys++; });
            Require(earns == 0 && buys == 0, $"Site hazard control: earned {earns}, bought {buys} times with Coins=8 >= 6 behind market fire 65.");
        }

        // (b) Positive preparation control in danger: Coins = 4 < 6 (coin weight 1 so earn alone < 0) in steady storm 10 -> earns once (4->8) then buys.
        using (var s = new Scene(Path.Combine(directory, "positive-prep.sim"), "home-shop:2 shop-market:3", ["home", "shop"],
            ["stall-shop=shop", "counter-market=market"],
            [("food", 100, 1, 4), ("coin", 10, 0, 1)],
            [("earn", "stall", 1, [new("coin", 4)], 100), ("buy", "counter", 1, [new("coin", -6), new("food", 60)], 0)]))
        {
            s.SetNeed("coin", 4);
            s.SetNeed("food", 50);
            Require(s.Game.ReportHazard(new("storm", "global", 10, "storm", s.Now, s.Now + 10_000, 1, "sky")), "positive storm 10");
            int earns = 0, earnsFull = 0, buys = 0;
            for (int i = 0; i < 40; i++)
            {
                int coinBefore = s.Level("coin");
                s.To(s.Now + 1, onAct: (aid, _) =>
                {
                    if (aid == "earn") { earns++; if (coinBefore >= 6) earnsFull++; }
                    else if (aid == "buy") buys++;
                });
            }
            Require(earns == 2 && earnsFull == 0 && buys == 2,
                $"Positive prep in danger: expected earns=2, earnsFull=0, buys=2 (4->8->2->6->0); got earns={earns}, earnsFull={earnsFull}, buys={buys}.");
        }
    }

    private static void NotWithThisCupInStorm(string directory)
    {
        // Weak storm 5 (score 1,000) under a roof: drink alone loses too much cup utility (Score <= 0), so fresh cup must still be fetched (catches M2).
        using var s = new Scene(Path.Combine(directory, "cup-in-storm.sim"), "camp-a camp-b:5 b-c:2 camp-d", ["camp"],
            ["shelf-camp=camp", "pot-camp=camp"],
            [("warmth", 100, 3, 2), ("cup", 100, 10, 1)],
            [("fetch", "shelf", 3, [new("cup", 40)], 0), ("drink", "pot", 1, [new("warmth", 70), new("cup", -40)], 0)],
            startPlace: "camp", learnPlaces: false);
        s.SetNeed("warmth", 60);
        s.SetNeed("cup", 70);
        Require(s.Game.ReportHazard(new("storm", "global", 5, "storm", s.Now, s.Now + 10_000, 1, "sky")), "weak storm 5");
        int drinks = 0, cold = 0;
        for (int i = 0; i < 300; i++)
        {
            s.To(s.Now + 1, onAct: (aid, _) => { if (aid == "drink") drinks++; });
            if (s.Level("warmth") == 0) cold++;
        }
        Require(drinks > 10 && cold == 0, $"NotWithThisCup in storm 5: drinks={drinks}, cold={cold}.");
    }

    private static void MultiRouteCheckDanger(string directory)
    {
        // The short way leads through a fire that nothing is worth. With the cup they have they could drink there, but on the safe way it wears out too much. So they fetch another one right away, and don't wait until this one wouldn't even do for the short way.
        using var s = new Scene(Path.Combine(directory, "multi-route-danger.sim"), "camp-gorge:1 gorge-inn:1 camp-inn:5", ["camp", "inn"],
            ["shelf-camp=camp", "pot-inn=inn"],
            [("warmth", 100, 0, 2), ("cup", 100, 10, 1)],
            [("fetch", "shelf", 1, [new("cup", 100)], 3_000), ("drink", "pot", 1, [new("warmth", 80), new("cup", -20)], 0)],
            startPlace: "camp");
        s.SetNeed("warmth", 10);
        s.SetNeed("cup", 60);
        Require(s.Game.ReportHazard(new("fire", "site", 100, "fire", s.Now, null, 1, "watch", ["gorge"])), "gorge fire 100");

        int fetchesTick1 = 0, fetchesTotal = 0, drinksTotal = 0;
        s.To(s.Now + 1, onAct: (aid, _) => { if (aid == "fetch") { fetchesTick1++; fetchesTotal++; } else if (aid == "drink") drinksTotal++; });
        Require(fetchesTick1 == 1,
            $"MultiRouteCheckDanger tick 1 (cup started at 60): expected another cup right away, got fetchesTick1={fetchesTick1}, step={JsonSerializer.Serialize(s.Mind.Step)}.");

        for (int i = 0; i < 7; i++)
            s.To(s.Now + 1, onAct: (aid, _) => { if (aid == "fetch") fetchesTotal++; else if (aid == "drink") drinksTotal++; });
        Require(fetchesTotal >= 1 && drinksTotal >= 1,
            $"MultiRouteCheckDanger tick 2+: expected fetch and drink via safe camp-inn:5, got fetches={fetchesTotal}, drinks={drinksTotal}.");
    }

    // Two errands out in a storm that doesn't stop. Neither of them is worth it alone, but both together are, and the cup and the drink are each good for something by themselves.
    private static void TwoErrands(string directory)
    {
        using var s = new Scene(Path.Combine(directory, "two-errands.sim"), "home-yard:2 yard-inn:2", ["home"], ["shelf-yard=yard", "pot-inn=inn"], [("warmth", 100, 1, 2), ("cup", 100, 0, 1)],
            [("fetch", "shelf", 1, [new("cup", 40)], 0), ("drink", "pot", 1, [new("warmth", 70), new("cup", -40)], 0)]);
        s.SetNeed("warmth", 5);
        s.SetNeed("cup", 45);
        Require(s.Game.ReportHazard(new("storm", "global", 65, "storm", s.Now, s.Now + 2_000, 1, "sky")), "steady storm 65");
        int cold = 0, fetches = 0, drinks = 0;
        for (int i = 0; i < 400; i++)
        {
            s.To(s.Now + 1, onAct: (aid, _) => { if (aid == "fetch") fetches++; else if (aid == "drink") drinks++; });
            if (s.Level("warmth") == 0) cold++;
        }
        Require(cold < 40 && drinks > 3 && fetches <= drinks + 1, $"TwoErrands: cold for {cold} of 400 ticks, {fetches} cups and {drinks} drinks.");
    }

    private static void EatingWithoutEndControl(string directory)
    {
        // Covers Claude's #644 Eating-without-end report in Deliberation under gusty storm when an affordable-looking detour chain returns through a starting site.
        using var s = new Scene(Path.Combine(directory, "eating-without-end.sim"), "cabin-home:2 home-shrine:3", ["cabin"],
            ["bread-home=home", "altar-shrine=shrine"],
            [("food", 100, 1, 1), ("faith", 100, 0, 1)],
            [("eat", "bread", 1, [new("food", 60)], 5), ("pray", "altar", 1, [new("faith", 60)], 0)]);
        s.SetNeed("food", 99);
        s.SetNeed("faith", 0);
        Require(s.Game.SetAmbition(new(Me, "faith", 1, s.Now + 5_000)), "Setup eating goal.");

        int rev = 0, prays = 0, eats = 0, eatsHigh = 0;
        for (int i = 0; i < 250; i++)
        {
            if (i % 6 is 0 or 4)
                Require(s.Game.ReportHazard(new("storm", "global", i % 6 == 0 ? 80 : 10, "storm", s.Now, s.Now + 10_000, ++rev, "sky")), "eating storm");
            int foodBefore = s.Level("food");
            s.To(s.Now + 1, onAct: (aid, _) =>
            {
                if (aid == "pray") prays++;
                else if (aid == "eat") { eats++; if (foodBefore >= 90) eatsHigh++; }
            });
        }
        Require(prays >= 1 && eats >= 1 && eatsHigh == 0,
            $"EatingWithoutEndControl: expected prays>=1, eats>=1, eatsHigh==0; got prays={prays}, eats={eats}, eatsHigh={eatsHigh}.");
    }

    private static void SaveReopenParity(string directory)
    {
        foreach (string execution in new[] { "sim", "host" })
        {
            var plain = RunEarnBuy(Path.Combine(directory, $"parity-{execution}-plain.sim"), "gust50_4of7", execution);
            var reopened = RunEarnBuy(Path.Combine(directory, $"parity-{execution}-reopen.sim"), "gust50_4of7", execution,
                encoding: execution == "host" ? "br2" : null, reopenEvery: execution == "host" ? 15 : 10);
            Require(plain == reopened && plain.Buys >= 10 && plain.EarnsFull == 0,
                $"Parity mismatch ({execution}): plain={plain}, reopened={reopened}.");
        }
    }

    public static void Check(string directory)
    {
        string root = Path.Combine(directory, $"prepare-danger-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            SteadyAndGustsEarnBuy(root);
            TeaWithoutEnd(root);
            StaysZeroWalkedControl(root);
            SiteHazardAndPositiveControls(root);
            NotWithThisCupInStorm(root);
            MultiRouteCheckDanger(root);
            TwoErrands(root);
            EatingWithoutEndControl(root);
            SaveReopenParity(root);
            Console.WriteLine("PASS: #644 nobody prepares again in danger when the second step already works without danger");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
