#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#443: small lives over a long time, next to the same life without the setting. They must never be worse off with it.</summary>
internal static partial class InquiryContract
{
    /// <summary>One person, or several at the same place, whose needs fall by themselves. Only the game knows what fills the shelf.</summary>
    private sealed class Life : IDisposable
    {
        internal readonly EngineSession Game;
        internal readonly Dictionary<string, int> Done = [];
        internal Action<Life, string>? After;
        internal Func<PendingStep, bool> Works = _ => true;
        internal long Tick;
        private readonly Dictionary<string, (string Resource, long Supplied, long Counted)> stock = [];
        private readonly string name;
        private readonly string[] names;
        private long batch, hungry, seen;

        internal Life(InquiryRule? rule, Site[] sites, NeedRule[] needs, ActionRule[] actions, (string Target, string Resource, int Units)[] targets, string name = "ann", bool host = false, int people = 1)
        {
            this.name = name;
            names = [name, .. Enumerable.Range(1, people - 1).Select(i => name + i)];
            Game = EngineSession.Connect(new(1, "life", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
            if (rule != null) Game.SetInquiry(rule);
            foreach (var n in needs) Game.DefineNeed(n);
            foreach (string r in targets.Select(t => t.Resource).Distinct()) Game.DefineResource(new(r, 1_000_000));
            foreach (var a in actions) Game.DefineAction(a);
            foreach (var (target, resource, units) in targets)
            {
                stock[target] = (resource, 0, 0);
                Give(target, Math.Max(units, 1));
                if (units == 0) Leave(target, 0);
            }
            Game.SetupAutonomy(new(sites, Execution: host ? "host" : "sim", Retention: 100_000));
            foreach (string who in names)
            {
                Game.BindActor(new(who, who, "person"));
                foreach (var n in needs) Game.AddNeed(new(who, n.NeedId, n.NeedId == "food" ? 60 : 90));
                Game.EnrollActor(new(who, sites[0].SiteId));
            }
        }

        internal void Give(string target, int units)
        {
            var s = stock[target];
            stock[target] = s with { Supplied = s.Supplied + 1 };
            Game.SupplyTarget(new(target, s.Resource, units, s.Supplied + 1));
        }

        internal void Leave(string target, int units)
        {
            var s = stock[target];
            stock[target] = s with { Counted = s.Counted + 1 };
            Game.ReconcileTarget(new("life", target, units, s.Counted + 1, Tick, "host", "count"));
        }

        internal InquiryState Book => Game.ReadAutonomy(new(name)).Actor!.Inquiry!;

        /// <summary>How much of the time their food is at 0, in percent. For several people, all of them count.</summary>
        internal double Hungry(long until)
        {
            for (hungry = seen = 0; Tick < until;)
            {
                Tick++;
                for (bool more = true; more;)
                {
                    var now = Game.AdvanceAutonomy(new(Tick, 512, ++batch));
                    foreach (var e in now.Events) Note(e);
                    more = !now.CaughtUp;
                    while (Game.ReadAutonomy(new(name)).Actor is { Waiting: true, Step: { } step }) Note(Game.RespondAutonomy(new(name, step.Token, step.ActionId == null || Works(step))));
                }
                seen += names.Length;
                hungry += names.Count(who => Game.ReadBehavior(new(who)).Levels!.Single(l => l.NeedId == "food").Level == 0);
            }
            return 100.0 * hungry / seen;
        }

        private void Note(LifeEvent e)
        {
            if (e.Kind != "completed" || e.Step?.ActionId is not { } done) return;
            Done[done] = Done.GetValueOrDefault(done) + 1;
            After?.Invoke(this, done);
        }

        public void Dispose() => Game.Dispose();
    }

    private static readonly ActionRule Supper = new("eat", 1, "meal", 1, 1, [new("food", 40)]), Night = new("sleep", 1, "bed", 1, 6, [new("rest", 60)]), Haul = new("carry", 1, "crate", 1, 1, [new("rest", -1)]);

    // A bed at home, and an inn far down the road. Every place on the way is a disappointment, and every nap is a reason to turn back.
    private static void TheyGoOnLooking()
    {
        foreach (var (tiring, far) in new[] { (1, 8), (1, 16), (2, 12), (3, 5), (3, 8) })
            foreach (var rule in new InquiryRule?[] { null, new(1, 32, 12) })
            {
                var road = Enumerable.Range(0, far + 1).Select(i => new Site($"s{i}", [.. new[] { i - 1, i + 1 }.Where(k => k >= 0 && k <= far).Select(k => $"s{k}")], i == 0 ? ["shelf", "bed"] : i == far ? ["inn"] : [])).ToArray();
                using var life = new Life(rule, road, [new("food", 100, 1), new("rest", 100, tiring)], [Supper, Night], [("shelf", "meal", 0), ("bed", "bed", 1_000_000), ("inn", "meal", 1_000_000)]);
                life.Hungry(1_000);
                Require(life.Hungry(3_000) == 0, $"They must find the inn {far} places away, although rest falls by {tiring} ({(rule == null ? "without" : "with")} the setting): {string.Join(" ", life.Done)}.");
            }
    }

    // One counter turns everybody away, the other one is always fine, but sold out for a while. It's always cold.
    private static void TheGoodCounterStaysGood()
    {
        foreach (int cold in new[] { 2, 6, 8 })
            foreach (var rule in new InquiryRule?[] { null, new(1, 32, 12), new(1, 1, 12) })
            {
                using var life = new Life(rule, [new("shop", [], ["a", "b", "hearth"])], [new("food", 100, 1), new("warmth", 100, cold)], [Supper, new("warm", 1, "fire", 1, 2, [new("warmth", 10)])],
                    [("a", "meal", 1_000), ("b", "meal", 1_000), ("hearth", "fire", 1_000_000)], host: true) { Works = s => s.TargetId != "a" };
                life.Hungry(500);
                Require(life.Done["eat"] > 5, "Setup: the good counter must have worked often.");
                life.Leave("b", 0);
                life.Hungry(550);
                life.Leave("b", 1_000);
                life.Hungry(600);
                Require(life.Hungry(4_000) == 0, $"They must go on eating at the good counter when it's cold ({cold}, {rule}).");
            }
    }

    // Carrying one crate fills one shelf. It doesn't matter how many others stay empty.
    private static void OneActCountsOnce()
    {
        foreach (int shelves in new[] { 1, 2, 5, 9 })
            foreach (string filled in new[] { "shelf0", $"shelf{shelves - 1}" })
            {
                string[] all = [.. Enumerable.Range(0, shelves).Select(i => $"shelf{i}")];
                using var life = new Life(new(1, 32, 4), [new("room", [], [.. all, "crates", "bed"])], [new("food", 100, 1), new("rest", 100, 1)], [Supper, Night, Haul],
                    [.. all.Select(s => (s, "meal", 0)), ("crates", "crate", 1_000), ("bed", "bed", 1_000)]) { After = (l, what) => { if (what == "carry") l.Give(filled, 5); } };
                life.Hungry(1_500);
                var found = life.Book.Remedies.Single(r => r.ActionId == "carry");
                Require(found.Same == 0 && found.Better == life.Done["carry"] && found.Better > 5, $"Carrying helped each time, whichever of {shelves} shelves it filled: {found}.");
            }
    }

    // The same act can help at another place than the one where they looked first.
    private static void WhereverItHelps(string directory)
    {
        foreach (var (what, first, second, better, same) in new[] { ("only here", true, false, 1, 0), ("only there", false, true, 1, 0), ("at both", true, true, 1, 0), ("nowhere", false, false, 0, 1) })
        {
            // They carried a crate in the yard at tick 1. Now they go and look in the room, and later they have to work in the hall.
            using var t = new Scene(directory, [At("yard", ["room"], ["crates"]), At("room", ["yard", "hall"], ["shelf"]), At("hall", ["room"], ["rack", "broom"])], [Eat, Carry, Sweep], [Shelf, ("rack", "meal", 0), ("crates", "crate", 0), Broom], home: "yard", start: 20);
            t.Job("sweep", "broom", 40, 60);
            JsonObject Both(string site, bool aside)
            {
                var q = Asks("meal", site, "carry", "crates", 5_000, 1, aside: aside);
                q["trial"]!["elsewhere"] = true;
                return q;
            }
            t.Knowing(Has("questions", Both("room", false), Both("hall", true)), x =>
            {
                if (first) x.Give("shelf", 1);
                if (second) x.Give("rack", 1);
                x.Until(y => y.About("short:meal", "room")?.Trial == null, "they must look at the shelf");
                var early = x.Book.Remedies.Single(r => r.ActionId == "carry");
                Require((early.Better, early.Same) == (first ? (1, 0) : (0, 1)), $"{what}: after the first place it must be {(first ? "1:0" : "0:1")}, not {early}.");
                Require(x.About("short:meal", "hall")?.Trial is not { DoneAt: 1 } waiting || waiting.Helped == first, $"{what}: they must know at the second place that it's counted.");
                x.Until(y => y.About("short:meal", "hall")?.Trial == null, "they must look at the rack");
                var late = x.Book.Remedies.Single(r => r.ActionId == "carry");
                Require((late.Better, late.Same) == (better, same), $"{what}: in the end it must be {better}:{same}, not {late}.");
            }, Saw(At("room", ["yard", "hall"], ["shelf:meal:0"]), At("hall", ["room"], ["rack:meal:0", "broom:dirt:1000"])));
        }
    }

    // There are more useless things to try than they can remember. They pick at random, so they get to the right one in the end,
    // also if it costs more than all the others, if it's further away, or if they need two things one after the other.
    private static void TheyDontGoRoundInCircles()
    {
        foreach (var (what, max, count, cost, way, chain) in new[]
        {
            ("all the same", 8, 20, 0, 0, false),
            ("it costs most", 8, 20, 1, 0, false),
            ("it costs far more", 16, 20, 5, 0, false),
            ("it's further away", 8, 20, 0, 2, false),
            ("two steps", 32, 22, 1, 0, true),
            ("as much as a host can allow", 64, 60, 1, 0, true),
        })
            foreach (string name in new[] { "ann", "bob" })
            {
                var useless = Enumerable.Range(0, count).Select(i => new ActionRule($"work{i}", 1, $"stuff{i}", 1, 1, [new("rest", -1)], Cost: i * cost)).ToArray();
                string[] here = ["shelf", "bed", "field", .. useless.Select(a => a.ResourceId + "-place"), .. way == 0 ? ["crates"] : Array.Empty<string>()];
                Site[] sites = [new("s0", way == 0 ? [] : ["s1"], here), .. Enumerable.Range(1, way).Select(i => new Site($"s{i}", [.. new[] { i - 1, i + 1 }.Where(k => k <= way).Select(k => $"s{k}")], i == way ? ["crates"] : []))];
                using var life = new Life(new(1, max, 4), sites, [new("food", 100, 1), new("rest", 100, 1)],
                    [Supper, Night, Haul with { Cost = count * cost }, .. chain ? [new ActionRule("harvest", 1, "corn", 1, 1, [new("rest", -1)], Cost: count * cost)] : Array.Empty<ActionRule>(), .. useless],
                    [("shelf", "meal", 0), ("crates", "crate", chain ? 0 : 1_000_000), ("field", "corn", 1_000_000), ("bed", "bed", 1_000_000), .. useless.Select(a => (a.ResourceId + "-place", a.ResourceId, 1_000_000))], name)
                    { After = (l, did) => { if (did == "carry") l.Give("shelf", 5); if (did == "harvest") l.Give("crates", 2); } };
                life.Hungry(5_000);
                Require(life.Hungry(9_000) == 0, $"{what}: {name} must find the crates: {string.Join(" ", life.Done)}.");
            }
    }

    // Their list is full, and they don't remember trying either of two things. The one that's worth three times as much is picked three times as often.
    // As long as there's room on the list, they know that they never tried them, and take the better one. A place more to do the same thing doesn't matter.
    // They don't pick something that's worth less than what they could do instead.
    private static void HowOftenTheyPick(string directory)
    {
        foreach (var (max, places, nap, least, most) in new[] { (1, 1, 5, 65, 85), (1, 3, 5, 65, 85), (2, 1, 5, 100, 100), (1, 1, 15, 100, 100) })
        {
            int better = 0, tries = 200;
            for (int i = 0; i < tries; i++)
            {
                string[] piles = [.. Enumerable.Range(0, places).Select(k => $"pile{k}")];
                using var s = new Scene(directory, [At("room", [], ["shelf", "heap", "bed", .. piles])], [Eat, new($"good{i}", 1, "sand", 1, 1, [new("rest", -1)]), new($"poor{i}", 1, "clay", 1, 1, [new("rest", -1)], Cost: 1_053), new("nap", 1, "bed", 1, 3, [new("rest", nap)])],
                    [Shelf, ("heap", "sand", 50), ("bed", "bed", 50), .. piles.Select(p => (p, "clay", 50))], rest: nap == 5 ? 90 : 60, rule: new(1, max, 12));
                s.Knowing(Has("remedies", Helped("nap", "short:meal", 0, 16)), x =>
                {
                    var step = x.Run().Events[0].Step!;
                    if (step.ActionId!.StartsWith("good")) better++;
                    Require(x.Ann.Choice?.Value == (step.ActionId.StartsWith("good") ? nap == 5 ? 1_579 : 1_519 : 526), $"One must be worth three times as much as the other: {step.ActionId} {x.Ann.Choice}.");
                });
            }
            Require(100 * better / tries >= least && 100 * better / tries <= most, $"Room for {max}, {places} places, a nap gives {nap}: the better one {better} times out of {tries}.");
        }
        // Whoever has tried something goes to look whether it helped, instead of picking something for another problem.
        for (int i = 0; i < 40; i++)
        {
            using var s = new Scene(directory, [At("yard", ["room"], ["heap", "bed"]), At("room", ["yard"], ["shelf"])], [Eat, new($"good{i}", 1, "sand", 1, 1, [new("rest", -1)]), new("nap", 1, "bed", 1, 3, [new("rest", 40)])],
                [Shelf, ("heap", "sand", 50), ("bed", "bed", 0)], rest: 60, rule: new(1, 1, 12), home: "yard", start: 5);
            s.Knowing(book => { Has("remedies", Helped("nap", "short:meal", 0, 16))(book); Has("questions", Asks("meal", "room", $"good{i}", "heap", 5_000, 1))(book); }, x =>
                Require(x.Run().Events[0].Step is { Destination: "room", TargetId: "shelf" }, $"They must go and look first, not {x.Events[0].Step}."), Saw(At("room", ["yard"], ["shelf:meal:0"])));
        }
    }

    // How likely it is to work: how often it works at this target, times how much better or worse it is in this situation than usual.
    private static void HowLikelyItWorks(string directory)
    {
        foreach (var (what, cold, wins, losses, finding, odds) in new[]
        {
            ("it has always been cold", true, 10, 0, Failed("eat", "tag:cold", 20, 10, 0, 0), 9_166),
            ("it has always been warm", false, 10, 0, Failed("eat", "tag:cold", 0, 0, 20, 10), 9_166),
            ("a new shelf in the cold", true, 0, 0, Failed("eat", "tag:cold", 8, 0, 0, 8), 5_000 * 1_000 / 5_000),
            ("a new shelf in the warmth", false, 0, 0, Failed("eat", "tag:cold", 8, 0, 0, 8), 5_000 * 9_000 / 5_000),
            ("a shelf they know, in the cold", true, 8, 8, Failed("eat", "tag:cold", 8, 0, 0, 8), 5_000 * 1_000 / 5_000),
            ("a bad shelf in the warmth", false, 0, 8, Failed("eat", "tag:cold", 8, 0, 2, 8), 1_000 * 7_500 / 4_500),
            ("never more than certain", false, 10, 0, Failed("eat", "tag:cold", 8, 0, 0, 8), 10_000),
        })
        {
            // A nap that's worth one more comes first, and one that's worth one less doesn't.
            int worth = 3_200 * 2 * odds / 10_000;
            foreach (int other in new[] { worth + 1, worth - 1 })
            {
                using var s = new Scene(directory, [At("room", [], ["shelf", "bed"], cold ? ["cold"] : [])], [Eat, new("nap", 1, "bed", 1, 3, [new("rest", 100)], Cost: 10_000 - other)], [("shelf", "meal", 50), ("bed", "bed", 50)], rest: 0);
                // Neither does anything about the cold, and they know that.
                s.Knowing(book => { Has("failures", finding)(book); Has("remedies", Helped("nap", "tag:cold", 0, 16), Helped("eat", "tag:cold", 0, 16))(book); }, x => Require(x.Run().Ann.Step?.ActionId == (other > worth ? "nap" : "eat"), $"{what}: it must be worth {worth}, next to {other}."), wins + losses == 0 ? null : Went("eat", ("shelf", wins, losses)));
            }
        }
        // Something that helps is worth less if it probably fails. As long as that's as likely as not, they don't doubt it.
        foreach (var (cold, failed, worked, part) in new[] { (false, 1, 0, 10_000), (true, 1, 1, 2 * (5_000 * 5_000 / 8_333)), (true, 6, 1, 2 * (5_000 * 2_222 / 5_882)) })
        {
            using var s = new Scene(directory, [At("room", [], ["shelf", "crates"], cold ? ["cold"] : [])], [Eat, Carry with { Effects = [new("rest", -10)] }], [Shelf, Crates]);
            s.Knowing(book => { Has("remedies", Helped("carry", "short:meal", 8, 0))(book); Has("failures", Failed("carry", "tag:cold", failed, worked, 0, 8))(book); }, x =>
                Require(x.Run().Ann.Choice is { Reason: "remedy", Value: var worth } && worth == (3_200L * 9_000 / 10_000 - 300) * part / 10_000,
                    $"Carrying failed {failed} times and worked {worked} times in the cold, now it's {(cold ? "cold" : "warm")}: it must be worth {(3_200L * 9_000 / 10_000 - 300) * part / 10_000}, not {x.Ann.Choice}."));
        }
    }

    // They notice what's there also while everything works. So once something fails, they know what's different.
    private static void TheyKnowWhatIsDifferent(string directory)
    {
        ActionRule bite = Eat with { Effects = [new("food", 5)] };
        string Rows(Scene s) => string.Join(", ", s.Book.Failures.Select(f => $"{f.ActionId} {f.Condition} {f.FailedWith}:{f.WorkedWith} {f.FailedWithout}:{f.WorkedWithout}"));
        foreach (var (max, before, after) in new[]
        {
            (8, "eat low:food 0:3 0:0", "eat low:food 1:4 0:0, eat tag:cold 1:0 0:4"),
            // They can only remember one thing, the last they noticed. So they don't know how it was before.
            (1, "eat low:food 0:3 0:0", "eat low:food 1:0 0:0"),
        })
        {
            using var s = new Scene(directory, Alone("shelf"), [bite], [("shelf", "meal", 50)], rule: new(1, max, 12), host: true);
            s.Until(x => x.Times("eat") == 3, "they must eat");
            Require(Rows(s) == before, $"It worked three times while they were hungry, not {Rows(s)}.");
            s.Mark("room", "cold");
            s.Until(x => x.Times("eat") == 4, "they must eat once more, before they see that it's cold");
            s.Works = _ => false;
            s.Until(x => x.Events.Any(e => e.Kind == "declined"), "it must fail");
            Require(Rows(s) == after, $"It failed once it was cold: {after}, not {Rows(s)}.");
        }
        using (var s = new Scene(directory, [At("room", [], ["shelf"], "cold")], [bite], [("shelf", "meal", 50)], rule: new(1, 2, 12)))
        {
            // What never went wrong goes first, however often they saw it. What works doesn't push anything out.
            var (fine, rare) = (Failed("sweep", "low:food", 0, 60, 0, 0), Failed("sweep", "low:rest", 1, 0, 0, 0));
            s.Game.DefineResource(new("dirt", 100));
            s.Game.DefineAction(Sweep);
            s.Knowing(Has("failures", fine, rare), x => Require(Rows(x.Until(y => y.Times("eat") == 1, "they must eat")) == "sweep low:food 0:60 0:0, sweep low:rest 1:0 0:0", $"There's no room for something that works: {Rows(x)}."));
            s.Knowing(Has("failures", rare, fine), x => Require(x.Game.SetInquiry(new(2, 1, 12)) && Rows(x) == "sweep low:rest 1:0 0:0", $"What went wrong stays: {Rows(x)}."));
            // They count up to 64 cases.
            s.Knowing(Has("failures", Failed("eat", "low:food", 3, 60, 0, 0)), x => Require(Rows(x.Until(y => y.Times("eat") == 1, "they must eat")).StartsWith("eat low:food 3:61 0:0"), $"There's room for one more: {Rows(x)}."));
            s.Knowing(Has("failures", Failed("eat", "low:food", 3, 61, 0, 0)), x => Require(Rows(x.Until(y => y.Times("eat") == 1, "they must eat")) == "eat low:food 1:31 0:0, eat tag:cold 0:1 1:30", $"Old cases count half: {Rows(x)}."));
        }
    }

    // As long as they have something to eat, a small chance is worth little. Once their food is at 0, their best idea always counts as if it were as likely as not.
    private static void TheBestIdeaCounts(string directory)
    {
        ActionRule nap = new("nap", 1, "bed", 1, 3, [new("rest", 40)]);
        // Food at 0: a meal is worth 100² - 60² = 6400. At 1 it's 6320. A nap is worth 40² = 1600, the effort 41² - 40² = 81.
        foreach (var (what, food, place, nut, remedies, does, worth) in new (string, int, bool, int?, JsonObject[], string, long)[]
        {
            ("two ideas", 0, false, null, [Helped("carry", "short:meal", 0, 16), Helped("nap", "short:meal", 0, 8)], "nap", 640 * 5),
            ("one idea", 0, false, null, [Helped("carry", "short:meal", 0, 8), Helped("nap", "short:meal", 0, 16)], "carry", (640 - 81) * 5),
            ("still something left", 1, false, null, [Helped("carry", "short:meal", 0, 8), Helped("nap", "short:meal", 0, 16)], "nap", 0),
            ("a nut that costs too much", 0, false, 10_000, [Helped("carry", "short:meal", 0, 8), Helped("nap", "short:meal", 0, 16), Helped("nibble", "short:meal", 0, 16)], "carry", (640 - 81) * 5),
            ("a nut helps", 0, false, 0, [Helped("carry", "short:meal", 0, 8), Helped("nap", "short:meal", 0, 16), Helped("nibble", "short:meal", 0, 16)], "nap", 0),
            ("a new place", 0, true, null, [Helped("carry", "short:meal", 0, 14), Helped(null, "short:meal", 0, 8), Helped("nap", "short:meal", 0, 16)], "yard", 0),
            ("a new place, still something left", 1, true, null, [Helped("carry", "short:meal", 0, 14), Helped(null, "short:meal", 0, 8), Helped("nap", "short:meal", 0, 16)], "nap", 0),
            ("a new place that's less likely", 0, true, null, [Helped("carry", "short:meal", 0, 8), Helped(null, "short:meal", 0, 14), Helped("nap", "short:meal", 0, 16)], "carry", (640 - 81) * 5),
            ("no new place", 0, false, null, [Helped("carry", "short:meal", 0, 8), Helped(null, "short:meal", 0, 3), Helped("nap", "short:meal", 0, 16)], "carry", (640 - 81) * 5),
            ("a good idea", 0, false, null, [Helped("carry", "short:meal", 8, 0), Helped("nap", "short:meal", 0, 16)], "carry", 5_760 - 81),
        })
        {
            using var s = new Scene(directory, place ? [At("room", ["yard"], ["shelf", "crates", "bed"]), At("yard", ["room"], [])] : [At("room", [], ["shelf", "crates", "bed", .. nut != null ? new[] { "bowl" } : []])],
                [Eat, Carry, nap, .. nut is { } cost ? new ActionRule[] { new("nibble", 1, "nut", 1, 3, [new("food", 1)], Cost: cost) } : []], [Shelf, Crates, ("bed", "bed", 50), .. nut != null ? new[] { ("bowl", "nut", 50) } : []], food: food, rest: 60);
            s.Knowing(Has("remedies", remedies), x =>
            {
                var step = x.Run().Events[0].Step!;
                string did = step.ActionId ?? step.Destination!;
                Require(did == does && (worth == 0 || x.Ann.Choice?.Value == worth), $"{what}: they must do this: {does} for {worth}, not {did} for {x.Ann.Choice?.Value}.");
            });
        }
    }

    // Six things to try, two of them needed one after the other, and room for seven findings. They keep what helped.
    private static void WhatHelpedStays()
    {
        foreach (int seed in new[] { 1, 2, 3, 4, 5, 6 })
        {
            using var town = new Town(seed, 8, new(1, 7, 12));
            town.Run(1_500);
            Require(town.Starving(700) == 0, $"Town {seed} must feed itself with few findings: {string.Join(", ", town.Book()!.Remedies.Select(r => $"{r.ActionId} {r.Condition} {r.Better}:{r.Same}"))}.");
        }
    }

    private static void LivesScenes(string directory)
    {
        HowLikelyItWorks(directory);
        TheyKnowWhatIsDifferent(directory);
        TheBestIdeaCounts(directory);
        TheyGoOnLooking();
        TheGoodCounterStaysGood();
        OneActCountsOnce();
        WhereverItHelps(directory);
        TheyDontGoRoundInCircles();
        HowOftenTheyPick(directory);
        AgainScenes(directory);
        WhatHelpedStays();
        NoteScenes(directory);
    }
}
