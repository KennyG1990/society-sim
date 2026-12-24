#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#443: what they write down, rule by rule. Each table changes only one thing about the same small event.</summary>
internal static partial class InquiryContract
{
    private static string Remedies(Scene s) => string.Join(", ", s.Book.Remedies.Select(r => $"{r.ActionId}{(r.Elsewhere == true ? "@" : "")} {r.Condition[6..]} {r.Better}:{r.Same}").Order(StringComparer.Ordinal));
    private static string Failures(Scene s) => string.Join(", ", s.Book.Failures.Select(f => $"{f.ActionId} {f.Condition} {f.FailedWith}:{f.WorkedWith} {f.FailedWithout}:{f.WorkedWithout}"));

    // They carried a crate long ago to fill what was short in the room. Now they come by and compare.
    private static void WhatTheyCompare(string directory)
    {
        foreach (var (what, needed, seen, saw, real, notes, left) in new (string, int, int, string[], (string, string, int)[], string, int?)[]
        {
            ("nothing changed", 1, 0, ["shelf:meal:0"], [("shelf", "meal", 0)], "carry@ meal 0:1", 0),
            ("more of something else", 1, 0, ["shelf:meal:0", "bowl:nut:0"], [("shelf", "meal", 0), ("bowl", "nut", 5)], "carry@ meal 0:1", 0),
            ("a shelf they didn't know", 1, 0, ["shelf:meal:0"], [("shelf", "meal", 0), ("rack", "meal", 3)], "carry@ meal 1:0", null),
            ("more where there was enough", 1, 0, ["shelf:meal:0", "rack:meal:2"], [("shelf", "meal", 0), ("rack", "meal", 5)], "carry@ meal 0:1", 0),
            ("more, but not enough", 5, 1, ["shelf:meal:1"], [("shelf", "meal", 3)], "carry@ meal 1:0", null),
            ("one has less, another one more", 5, 2, ["shelf:meal:0", "rack:meal:2"], [("shelf", "meal", 1), ("rack", "meal", 0)], "carry@ meal 1:0", null),
            ("the most that isn't enough", 5, 2, ["shelf:meal:1", "rack:meal:2", "case:meal:9"], [("shelf", "meal", 1), ("rack", "meal", 2), ("case", "meal", 9)], "carry@ meal 0:1", 2),
            // There's nothing left that could tell them whether it helped.
            ("the shelf is gone", 1, 0, ["shelf:meal:0"], [("shelf", "meal", 0)], "", null),
        })
        {
            using var t = new Scene(directory, [At("yard", ["room"], ["crates"]), At("room", ["yard"], [.. real.Select(r => r.Item1), "broom"])],
                [Eat, Carry, Sweep, new("nibble", 1, "nut", 1, 1, [new("food", 1)])], [Broom, Crates, .. real], food: 100, home: "yard", start: 20);
            t.Job("sweep", "broom", 40, 60);
            var question = Asks("meal", "room", "carry", "crates", 5_000, 1, seen: seen);
            question["needed"] = needed;
            question["trial"]!["elsewhere"] = true;
            t.Knowing(Has("questions", question), x =>
            {
                if (what == "the shelf is gone") x.TakeAway("room", "shelf");
                x.Until(y => y.Ann.Place == "room", "they must come by");
                Require(Remedies(x) == notes && x.About("short:meal")?.Seen == left, $"{what}: they must note \"{notes}\" and see {left}, not \"{Remedies(x)}\" and {x.About("short:meal")?.Seen}.");
            }, Saw(At("yard", ["room"], ["crates:crate:1000"]), At("room", ["yard"], [.. saw, "broom:dirt:1000"])));
        }
    }

    // They pass the yard, the room and the hall one after the other. What they did counts once for everything it could have helped with.
    private static void WhatCountsOnce(string directory)
    {
        JsonObject About(string resource, string site, long done = 1)
        {
            var q = Asks(resource, site, "carry", "crates", 5_000, done);
            if (site != "yard") q["trial"]!["elsewhere"] = true;
            return q;
        }
        foreach (var (what, questions, good, bad) in new (string, JsonObject[], string, string)[]
        {
            ("the same act", [About("meal", "room"), About("meal", "hall")], "carry@ meal 1:0", "carry@ meal 0:1"),
            ("once more later", [About("meal", "room"), About("meal", "hall", 2)], "carry@ meal 2:0", "carry@ meal 0:2"),
            ("something else they lack", [About("meal", "room"), About("nut", "hall")], "carry@ meal 1:0, carry@ nut 1:0", "carry@ meal 0:1, carry@ nut 0:1"),
            // Whether it helps where they do it is another question than whether it helps somewhere else.
            ("here and there", [About("meal", "yard"), About("meal", "room")], "carry meal 1:0, carry@ meal 1:0", "carry meal 0:1, carry@ meal 0:1"),
        })
            foreach (bool helped in new[] { true, false })
            {
                string[] Targets(string place) => [$"meals-{place}", $"nuts-{place}"];
                var stock = new[] { "yard", "room", "hall" }.SelectMany(p => new[] { ($"meals-{p}", "meal", 0), ($"nuts-{p}", "nut", 0) }).ToArray();
                using var t = new Scene(directory, [At("yard", ["room"], [.. Targets("yard"), "crates"]), At("room", ["yard", "hall"], Targets("room")), At("hall", ["room"], [.. Targets("hall"), "broom"])],
                    [Eat, Carry, Sweep, new("nibble", 1, "nut", 1, 1, [new("food", 1)])], [.. stock, Crates, Broom], food: 100, home: "yard", start: 20);
                t.Job("sweep", "broom", 40, 60);
                string[] Seen(string place) => [$"meals-{place}:meal:0", $"nuts-{place}:nut:0"];
                t.Knowing(Has("questions", questions), x =>
                {
                    if (helped)
                        foreach (var (target, _, _) in stock) x.Give(target, 1);
                    x.Until(y => y.Ann.Place == "hall", "they must come by");
                    Require(Remedies(x) == (helped ? good : bad), $"{what}: they must note {(helped ? good : bad)}, not {Remedies(x)}.");
                }, Saw(At("yard", ["room"], [.. Seen("yard"), "crates:crate:1000"]), At("room", ["yard", "hall"], Seen("room")), At("hall", ["room"], [.. Seen("hall"), "broom:dirt:1000"])));
            }
    }

    // Something new they notice starts with everything that happened before, but only with what happened to this action.
    private static void WhatTheyKnewBefore(string directory)
    {
        using var s = new Scene(directory, [At("room", [], ["shelf"], "cold")], [Eat, Sweep], [("shelf", "meal", 50), Broom]);
        s.Knowing(Has("failures", Failed("sweep", "low:food", 7, 8, 9, 10), Failed("eat", "low:food", 1, 2, 3, 4)), x =>
        {
            x.Until(y => y.Times("eat") == 1, "they must eat");
            Require(Failures(x) == "sweep low:food 7:8 9:10, eat low:food 1:3 3:4, eat tag:cold 0:1 4:6", $"Until now it failed 4 times and worked 6 times, and it wasn't cold: {Failures(x)}.");
        });
    }

    private static void WhatGoesFirst(string directory)
    {
        using (var s = new Scene(directory, Alone("shelf"), [Eat, Carry, Sweep], [Shelf, Crates, Broom], food: 100))
        {
            var (often, once) = (Failed("sweep", "low:food", 0, 9, 1, 0), Failed("eat", "low:food", 1, 0, 0, 0));
            s.Knowing(Has("failures", often, once), x => Require(x.Game.SetInquiry(new(2, 1, 12)) && Failures(x) == "sweep low:food 0:9 1:0", $"It also counts when it went wrong without it: {Failures(x)}."));
            // Of what never helped, they rather keep what they tried often. They'd only try it again.
            s.Knowing(Has("remedies", Helped("carry", "short:meal", 0, 16), Helped("sweep", "short:meal", 0, 3)), x => Require(x.Game.SetInquiry(new(2, 1, 12)) && Remedies(x) == "carry meal 0:16", $"What they tried more often stays: {Remedies(x)}."));
            s.Knowing(Has("remedies", Helped("carry", "short:meal", 0, 16), Helped("sweep", "short:meal", 1, 0)), x => Require(x.Game.SetInquiry(new(2, 1, 12)) && Remedies(x) == "sweep meal 1:0", $"What helped once stays: {Remedies(x)}."));
        }
        using var full = new Scene(directory, Alone("shelf"), [Eat, Sweep], [("shelf", "meal", 50), Broom], rule: new(1, 2, 12), host: true) { Works = _ => false };
        full.Knowing(Has("failures", Failed("sweep", "low:rest", 0, 60, 0, 0), Failed("sweep", "low:food", 1, 0, 0, 0)), x =>
        {
            x.Until(y => y.Events.Any(e => e.Kind == "declined"), "it must fail");
            Require(Failures(x) == "sweep low:food 1:0 0:0, eat low:food 1:0 0:0", $"What always worked makes room for what failed: {Failures(x)}.");
        });
    }

    // A pot in the kitchen has too little for a whole meal. But what they take there can fill the shelf in the room.
    private static void TheSameThingFromElsewhere(string directory)
    {
        using var s = new Scene(directory, [At("room", ["kitchen"], ["shelf"]), At("kitchen", ["room"], ["pot"])], [Eat with { Units = 4 }, new("serve", 1, "meal", 1, 3, [new("rest", -1)])], [Shelf, ("pot", "meal", 3)]);
        s.Knowing(Has("remedies", Helped("serve", "short:meal", 8, 0, elsewhere: true)), x =>
            Require(x.Run().Ann.Step?.Destination == "kitchen" && x.About("short:meal")?.Trial is { ActionId: "serve", Elsewhere: true }, "They must get it from the kitchen."),
            Saw(At("kitchen", ["room"], ["pot:meal:3"])));
    }

    // The same thing is short at two places. These are two questions.
    private static void EveryPlaceIsAQuestion(string directory)
    {
        foreach (bool fire in new[] { false, true })
        {
            using var s = new Scene(directory, [At("room", ["hall"], ["shelf", "crates"]), At("hall", ["room"], ["rack"])], [Eat, Carry], [Shelf, ("rack", "meal", 0), Crates], start: 20);
            // They wouldn't go to the hall now. But they still want to know whether it helped there.
            if (fire) s.Game.ReportHazard(new("fire", "site", 100, "fire", 20, null, 1, "watch", ["hall"]));
            var there = Asks("meal", "hall", "carry", "crates", 5_000, 19);
            there["trial"]!["elsewhere"] = true;
            s.Knowing(fire ? Has("questions", there) : _ => { }, x =>
            {
                x.Run();
                string[] about = [.. x.Book.Questions.Select(q => q.SiteId!).Order(StringComparer.Ordinal)];
                Require(about is ["hall", "room"], $"They must wonder about both places, not only about {string.Join(" ", about)}{(fire ? ", with a fire in the hall" : "")}.");
            }, Saw(At("hall", ["room"], ["rack:meal:0"])));
        }
    }

    // Ann is hungry, and there's a nap to be had that's worth as much as the table says.
    private static void WhatTheyWouldDoInstead(string directory)
    {
        const int All = 10_000;
        ActionRule Nap(long worth) => new("nap", 1, "bed", 1, 3, [new("rest", 100)], Cost: (int)(All - worth));
        void Weigh(string what, long worth, string does, Site[] sites, ActionRule[] actions, (string, string, int)[] targets, int food, Action<JsonObject> knows, Action<JsonObject>? saw = null, string home = "room", long start = 0)
        {
            foreach (long nap in new[] { worth - 1, worth + 1 })
            {
                using var s = new Scene(directory, sites, [Nap(nap), .. actions], [("bed", "bed", 50), .. targets], food: food, rest: 0, home: home, start: start);
                s.Knowing(knows, x =>
                {
                    var step = x.Run().Events[0].Step;
                    string did = step?.ActionId ?? step?.Destination ?? (x.Events[0].Kind == "explore" ? "yard" : "nothing");
                    Require(did == (nap < worth ? does : "nap"), $"{what}: it's worth {worth}, so with a nap worth {nap} they must {(nap < worth ? does : "nap")}, not {did} for {x.Ann.Choice?.Value}.");
                }, saw);
            }
        }
        JsonObject Useless(string? action, string resource = "meal") => Helped(action, "short:" + resource, 0, 16);
        // The yard is one tick away.
        Site[] house = [At("room", ["yard"], ["shelf", "bowl", "bed"]), At("yard", ["room"], [])];
        ActionRule nibble = new("nibble", 1, "nut", 1, 3, [new("food", 10)]);
        // Looking somewhere new helped in none of 14 cases, so it has a chance of 1 in 16. A meal is worth 100² - 60² = 6400, or 6320 with 1 left.
        Weigh("a new place is an idea like any other", 6_400 * 625 / All * (All / 2 / 625) - 1, "yard", house, [Eat], [Shelf, ("bowl", "nut", 0)], 0, Has("remedies", Helped(null, "short:meal", 0, 14), Useless("nap")));
        Weigh("only while there's no food left", 6_320 * 1_000 / All - 1, "yard", house, [Eat], [Shelf, ("bowl", "nut", 0)], 1, Has("remedies", Helped(null, "short:meal", 0, 8), Useless("nap")));
        // At 40 a meal is worth 60² - 20² = 3200, and a nut 60² - 50² = 1100. Nobody has ever looked for nuts somewhere else.
        Weigh("what counts is worth times chance", 1_100 * 5_000 / All - 1, "yard", house, [Eat, nibble], [Shelf, ("bowl", "nut", 0)], 40, Has("remedies", Helped(null, "short:meal", 0, 14), Useless("nap"), Useless("nap", "nut")));
        // The same table the other way round.
        Weigh("whichever comes first", 1_100 * 5_000 / All - 1, "yard", [house[0] with { Targets = ["bowl", "shelf", "bed"] }, house[1]], [nibble, Eat], [("bowl", "nut", 0), Shelf], 40,
            Has("remedies", Helped(null, "short:meal", 0, 14), Useless("nap"), Useless("nap", "nut")));
    }

    private static void HowUnlikelyIdeasCount(string directory)
    {
        ActionRule nap = new("nap", 1, "bed", 1, 3, [new("rest", 40)]);
        void Expect(string what, Scene s, string does, long worth, Action<JsonObject> knows, Action<JsonObject>? saw = null)
        {
            using (s)
                s.Knowing(knows, x =>
                {
                    var step = x.Run().Events[0].Step;
                    Require((step?.ActionId ?? step?.Destination) == does && x.Ann.Choice?.Value == worth, $"{what}: they must {does} for {worth}, not {step?.ActionId ?? step?.Destination} for {x.Ann.Choice?.Value}.");
                }, saw);
        }
        // Carrying fails in the cold (1 in 5 of what they'd expect), and it didn't help the one time they tried, so 1 in 3. Together that's 666 in 10,000, and the best idea counts like one half.
        long value = (6_400 * 3_333 / 10_000 - 81) * 2 * 1_000 / 10_000;
        Expect("it probably doesn't even work", new Scene(directory, [At("room", [], ["shelf", "crates", "bed"], "cold")], [Eat, Carry, nap], [Shelf, Crates, ("bed", "bed", 50)], food: 0, rest: 60), "carry", value * (10_000 * 5_000 / 666) / 10_000,
            book => { Has("remedies", Helped("carry", "short:meal", 0, 1), Helped("nap", "short:meal", 0, 16))(book); Has("failures", Failed("carry", "tag:cold", 8, 0, 0, 8))(book); });
        // Carrying nearly always helps, but there's nothing to carry. Harvesting helped in none of 8 cases.
        long crate = 6_400 * 9_000 / 10_000 - 81, chance = 1_000 * crate / 6_400;
        Expect("one step before", new Scene(directory, Alone("shelf", "crates", "field", "bed"), [Eat, Carry, nap, new("harvest", 1, "corn", 1, 3, [new("rest", -1)])], [Shelf, ("crates", "crate", 0), ("field", "corn", 50), ("bed", "bed", 50)], food: 0, rest: 60),
            "harvest", (crate * 1_000 / 10_000 - 81) * (10_000 * 5_000 / chance) / 10_000,
            Has("remedies", Helped("carry", "short:meal", 8, 0), Helped("harvest", "short:crate", 0, 8), Helped("harvest", "short:meal", 0, 16), Helped("nap", "short:meal", 0, 16), Helped("nap", "short:crate", 0, 16)));
        // They want to see whether it helped, although they don't expect much.
        var there = Asks("meal", "room", "carry", "crates", 1_000, 19);
        there["trial"]!["elsewhere"] = true;
        long meal = 6_400 - 1;
        Expect("going to see", new Scene(directory, [At("yard", ["room"], ["crates", "bed"]), At("room", ["yard"], ["shelf"])], [Eat, Carry, nap], [Shelf, Crates, ("bed", "bed", 50)], food: 0, rest: 60, home: "yard", start: 20),
            "room", (meal * 1_000 / 10_000 - 1) * 5, Has("questions", there), Saw(At("room", ["yard"], ["shelf:meal:0"])));
    }

    // The shelf nearly always fills by itself, so carrying helps only a little more. There's nothing to carry, and harvesting never helped.
    // That's less than 1 in 10,000. Because the need counts a hundred times, it's still worth it.
    private static void LessThanOneInTenThousand(string directory)
    {
        using var s = new Scene(directory, Alone("shelf", "crates", "field"), [Eat, Carry, new("harvest", 1, "corn", 1, 1, [new("rest", -1)])], [Shelf, ("crates", "crate", 0), ("field", "corn", 50)], food: 0, hunger: 100, start: 20);
        s.Knowing(book =>
        {
            Has("remedies", Helped("carry", "short:meal", 8, 0), Helped("harvest", "short:crate", 0, 16), Helped("harvest", "short:meal", 0, 16))(book);
            Has("waits", Watched("short:meal", 62, 68))(book);
        }, x => Require(x.Run().Events[0].Step?.ActionId == "harvest", "They must try it."));
    }

    // Nothing they do ever helps, four steps deep, and the need counts a hundred times. They go on trying.
    private static void HoweverUnlikely()
    {
        // Luck is soon at 100, so none of this is good for anything by itself.
        ActionRule Step(string name, string of) => new(name, 1, of, 1, 1, [new("luck", 1)]);
        using var life = new Life(new(1, 64, 2), [new("room", [], ["shelf", "crates", "field", "bag", "altar"])], [new("food", 100, 1, 100), new("luck", 100, 0)],
            [Supper, Step("carry", "crate"), Step("harvest", "corn"), Step("plant", "seed"), Step("pray", "altar")],
            [("shelf", "meal", 0), ("crates", "crate", 0), ("field", "corn", 0), ("bag", "seed", 1_000_000), ("altar", "altar", 1_000_000)]);
        life.Hungry(2_000);
        var before = life.Done.ToDictionary();
        life.Hungry(3_000);
        Require(new[] { "plant", "pray" }.All(what => life.Done[what] > before[what] + 20), $"They must go on trying: {string.Join(" ", before)}, then {string.Join(" ", life.Done)}.");
    }

    // Five heaps of crates look the same. Each result about what they lack makes them pick anew, and nothing else does.
    private static void TheyPickAnew(string directory)
    {
        string[] heaps = ["a", "b", "c", "d", "e"];
        using var s = new Scene(directory, Alone(["shelf", .. heaps]), [Eat, Carry, Sweep], [Shelf, .. heaps.Select(h => (h, "crate", 50)), Broom], start: 20);
        int Different(Func<int, JsonObject[]> rows)
        {
            var picked = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < 16; i++)
                s.Knowing(Has("remedies", rows(i)), x => picked.Add(x.Run().Ann.Step is { ActionId: "carry", TargetId: { } target } ? target : throw new InvalidOperationException("They must carry a crate.")));
            return picked.Count;
        }
        JsonObject At(JsonObject row, int tick) { row["tick"] = tick; return row; }
        Require(Different(i => [At(Helped("carry", "short:meal", 0, 1), i)]) >= 3, "They must pick anew after each result.");
        Require(Different(i => [Helped("sweep", "short:meal", 0, 1), At(Helped("carry", "short:meal", 0, 1), i)]) >= 3, "The newest result counts, not the first.");
        Require(Different(i => [Helped("carry", "short:meal", 0, 1), At(Helped("carry", "short:crate", 0, 1), i)]) == 1, "What they learn about something else doesn't change their mind.");
    }

    private static void NoteScenes(string directory)
    {
        WhatTheyCompare(directory);
        WhatCountsOnce(directory);
        WhatTheyKnewBefore(directory);
        WhatGoesFirst(directory);
        TheSameThingFromElsewhere(directory);
        EveryPlaceIsAQuestion(directory);
        WhatTheyWouldDoInstead(directory);
        HowUnlikelyIdeasCount(directory);
        LessThanOneInTenThousand(directory);
        HoweverUnlikely();
        TheyPickAnew(directory);
    }
}
