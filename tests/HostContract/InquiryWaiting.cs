#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#443: what they've done and what they plan, while there's something else they could do.</summary>
internal static partial class InquiryContract
{
    private static readonly ActionRule Sleep = new("sleep", 1, "bed", 1, 3, [new("rest", 40)]);

    // They swept for another reason and nothing has come of it yet. Now they sweep because of the shelf. That's no reason to give up on the first time.
    private static void TheSameAgain(string directory)
    {
        foreach (bool elsewhere in new[] { false, true })
            foreach (int usual in new[] { 7, 8, 9 })
            {
                using var s = new Scene(directory, Alone("shelf", "broom"), [Eat, Sweep], [Shelf, Broom], food: 100);
                s.Run(20).Knowing(b =>
                {
                    var asks = Asks("meal", "shelf", "room", "sweep", "broom", 5_000, 15, aside: true, at: 20);
                    asks["trial"]!["seenAt"] = 13;
                    if (elsewhere) asks["trial"]!["elsewhere"] = true;
                    Has("questions", asks)(b);
                    Has("remedies", Helped("sweep", "short:meal", 4, 2, elsewhere, usual: usual))(b);
                }, x =>
                {
                    string what = $"They swept {(elsewhere ? "somewhere else" : "here")}, and it usually takes {usual} ticks";
                    RemedyFinding Before() => x.Book.Remedies.Single(r => r.Elsewhere == (elsewhere ? true : null));
                    Require(x.Run().About("short:meal") is { Trial: { ActionId: "sweep", DoneAt: null, Aside: null, ChosenAt: 21 } t } && t.ExpectedBps == (elsewhere ? 5_000 : 6_250), $"{what}: they must sweep now because of the shelf.");
                    Require(Before() is { Better: 4 } r && r.Same == (elsewhere && usual <= 8 ? 3 : 2), $"{what}: {Before()}.");
                    x.Run(30);
                    if (!elsewhere) Require(Before() is { Better: 4, Same: > 2 } && x.Book.Last is { ActionId: "sweep", Better: false }, $"{what}: their own try counts. {Before()}");
                }, JustSeen, food: 40);
            }
    }

    // They carried a crate and wait for it to show. Looking around meanwhile changes nothing about that, and they're back when it should have shown.
    private static void TheyWaitForTheirTry(string directory)
    {
        foreach (bool unseen in new[] { true, false })
            foreach (bool helps in new[] { true, false })
            {
                using var s = new Scene(directory, [At("home", ["room"], []), At("room", ["home", "yard"], ["shelf", "crates"]), At("yard", ["room"], ["heap"])], [Eat, Carry, Sleep], [Shelf, Crates, ("heap", "stone", 5)], food: 100, home: "home");
                s.Run(20).Knowing(Has("questions", Asks("meal", "shelf", "room", "carry", "crates", 5_000, 18, at: 20)), x =>
                {
                    x.Run(6);
                    string what = $"{(unseen ? "A" : "No")} new place, it {(helps ? "helps" : "doesn't help")}";
                    Require(x.Events.Any(e => e.Step is { Purpose: "explore", Destination: "yard" }) == unseen && x.Ann.Place == "room" && x.Events.All(e => e.Step?.Destination != "home"), $"{what}: they look around and come back, but they don't go home.");
                    Require(x.About("short:meal") is { Trial: { ActionId: "carry", DoneAt: 18 } }, $"{what}: they still wait.");
                    if (helps) x.Give("shelf", 1);
                    x.Until(y => y.Book.Last != null, "they must see how it went");
                    Require(x.Book.Last is { ActionId: "carry" } last && last.Better == helps && last.Tick == (helps ? 27 : 30), $"{what}: {x.Book.Last}.");
                }, mind =>
                {
                    mind["place"] = "room";
                    SawAt(20, At("home", ["room"], []), At("room", ["home", "yard"], ["shelf:meal:0", "crates:crate:1000"]))(mind);
                    if (!unseen) SawAt(20, At("yard", ["room"], ["heap:stone:5"]))(mind);
                    while (mind["sightings"]!.AsArray() is var all && all.Skip(1).Any(r => all.Count(o => (string)o!["siteId"]! == (string)r!["siteId"]!) > 1)) all.RemoveAt(all.Count - 1);
                }, food: 40);
            }
    }

    // New places have let them down before. That counts no matter what else there is to do.
    private static void NewPlacesLetThemDown(string directory)
    {
        ActionRule stew = Eat with { Effects = [new("rest", 40), new("food", 40)] };
        Site[] places = [At("room", ["attic", "yard"], ["shelf", "mattress", "tin"]), At("attic", ["room"], []), At("yard", ["room"], ["broom"])];
        foreach (var (what, actions, meals, beds, rest, goes) in new (string, ActionRule[], int, int, int, string)[]
        {
            // Sweeping is worth 1400 to them, and someone told them where. A meal is worth 3200.
            ("nothing yet", [Eat], 0, 0, 90, "food"), ("no meals anywhere", [Eat], 8, 0, 90, "yard"),
            ("no beds either", [Eat, Sleep], 8, 8, 40, "yard"), ("but maybe a bed", [Eat, Sleep], 8, 0, 40, "rest"), ("but maybe a meal", [Eat, Sleep], 0, 8, 40, "food"),
            // It would help with both.
            ("a stew", [stew], 0, 0, 40, "food"), ("no stew anywhere", [stew], 14, 0, 40, "yard"),
            // Biscuits are worth 2375. The best thing they lack counts, whichever comes first.
            ("biscuits, too", [Eat, new("snack", 1, "biscuit", 1, 1, [new("food", 25)])], 0, 0, 90, "food"), ("biscuits first", [Eat with { Effects = [new("food", 25)] }, new("snack", 1, "biscuit", 1, 1, [new("food", 40)])], 0, 0, 90, "food"),
        })
        {
            using var s = new Scene(directory, places, [.. actions, Sweep with { Effects = [new("food", -1)] }], [Shelf, Broom, ("mattress", "bed", 0), ("tin", "biscuit", 0)], rest: rest);
            s.Game.SetCommitment(new("ann", "job", "boss", 1, "sweep", 0, 400, 14, TargetId: "broom"));
            Require(s.Game.ReportDirection(new("ann", "job", 1, 1, 0, 400, "yard", "broom", "boss", "observed")), "Setup: they must be told.");
            s.Knowing(Has("remedies", [.. new[] { ("short:meal", meals), ("short:bed", beds) }.Where(r => r.Item2 > 0).Select(r => Helped(null, r.Item1, 0, r.Item2))]), x =>
            {
                var step = x.Run().Events[0].Step;
                string did = step is { Destination: "yard" } ? "yard" : step?.Attribution?.Causes.LastOrDefault(c => c.Kind == "need")?.ReferenceId ?? "nothing";
                Require(did == goes, $"{what}: {did}, not {goes}. {step}");
            });
        }
        // The same with a nap. They're so tired that it's worth more than a small chance, but less than an even one. Nor does it matter that they wait for something they did.
        foreach (int times in new[] { 0, 8 })
            foreach (bool waits in new[] { true, false })
            {
                using var s = new Scene(directory, [At("room", ["yard"], ["shelf", "crates"]), At("yard", ["room"], [])], [Eat, Carry], [Shelf, Crates], food: 100, rest: 100);
                s.Run(20).Knowing(b =>
                {
                    Has("questions", waits ? [Asks("meal", "shelf", "room", "carry", "crates", 5_000, 18, at: 20)] : [])(b);
                    Has("remedies", [Helped("carry", "short:meal", 0, 8), .. times == 0 ? Array.Empty<JsonObject>() : [Helped(null, "short:meal", 0, times)]])(b);
                }, x =>
                {
                    int before = x.Events.Count;
                    x.Game.DefineSustainedActivity(new("nap", 1, "room", 1, 1, 20, [new("rest", 12)], StopThreshold: 90));
                    x.Game.ReportNeedDelta(new("scene", "tired", "ann", "rest", -38, x.Tick, "host", "tired"));
                    string did = x.Run().Events.Skip(before).First(e => e.Kind is "explore" or "sustainedStart").Kind;
                    Require(did == (times == 0 ? "explore" : "sustainedStart"), $"New places let them down {times} times, waiting: {waits}. {did}.");
                }, JustSeen, food: 40);
            }
    }

    // On the way to a crate they're called away for a trip. What they had planned then says nothing any more.
    private static void CalledAway(string directory)
    {
        using var s = new Scene(directory, [At("room", ["store"], ["shelf"]), At("store", ["room"], ["crates"])], [Eat, Carry], [Shelf, Crates], modules: ["network"]);
        s.Game.DefineSettlement(new("s-a", 0, "alpha"));
        s.Game.DefineSettlement(new("s-b", 0, "beta"));
        s.Game.DefineRoute(new("rt", 0, "road", "alpha", "beta", 2, 4));
        s.Knowing(Has("questions", Asks("meal", "shelf", "room", "carry", "crates", 7_500)), x =>
        {
            x.Game.DispatchCaravan(new("off", 0, "caravan", "road", "alpha", "beta", "ann"));
            Require(x.Run().Ann.Choice is { Reason: "otherWork" }, "Setup: they must be on a trip.");
            Require(x.About("short:meal") is { Trial: null }, "What they planned is off.");
            x.Run(3);
            Require(x.Game.ArriveCaravan(new("back", x.Tick, "caravan")), "Setup: the trip must end.");
            x.Until(y => y.Ann.Choice is not { Reason: "otherWork" }, "they must come back");
            Require(x.About("short:meal") is { Trial: { ExpectedBps: 5_000 } t } && t.ChosenAt == x.Tick, $"They choose anew: {x.About("short:meal")?.Trial}.");
        }, Saw(At("room", ["store"], ["shelf:meal:0"]), At("store", ["room"], ["crates:crate:1000"])));
    }

    // A feast would give them rest as well, but they aren't tired.
    private static void WhatElseCountsThen(string directory)
    {
        // They aren't really hungry, only tired, and a stool doesn't help much. A meal would do more for them, so a new place is worth a look.
        foreach (int food in new[] { 80, 99 })
        {
            ActionRule sit = new("sit", 1, "stool", 1, 1, [new("rest", 2)]);
            using var s = new Scene(directory, [At("room", ["yard"], ["shelf", "chair"]), At("yard", ["room"], [])], [Eat, sit], [Shelf, ("chair", "stool", 50)], food: food, rest: 70);
            // They know that sitting doesn't fill the shelf.
            s.Knowing(Has("remedies", Helped("sit", "short:meal", 0, 6)), x =>
            {
                var step = x.Run().Events[0].Step;
                Require(food == 80 ? step is { Purpose: "explore" } : step is { ActionId: "sit" }, $"With {food} food and a stool: {step}");
            });
        }
        // They've had no food for so long that only a meal would do. Nuts still keep them going, so they don't miss their job for a new place. Without the nuts it doesn't wait.
        foreach (bool nuts in new[] { true, false })
        {
            using var s = new Scene(directory, [At("room", ["yard"], ["shelf", "bowl", "broom"]), At("yard", ["room"], [])], [Eat, new("nibble", 1, "nut", 1, 1, [new("food", 1)]), Sweep], [Shelf, ("bowl", "nut", nuts ? 50 : 0), Broom], food: 0);
            s.Game.ReviseHabitat(new(1, "connect", "room", "yard", 20));
            s.Job("sweep", "broom", 10, 14);
            s.Knowing(Has("remedies", Helped("nibble", "short:meal", 0, 6), Helped("sweep", "short:meal", 0, 6)), x =>
            {
                var step = x.Run().Events[0].Step;
                Require(nuts ? step is { ActionId: "nibble" } : step is { Purpose: "explore" }, $"No food at all, nuts: {nuts}. {step}");
            });
        }
        // The cold is what's in the way, not something they lack. Nobody knows whether it's warm in the yard.
        using var cold = new Scene(directory, [At("room", ["yard"], ["shelf"], "cold"), At("yard", ["room"], [])], [Eat], [("shelf", "meal", 5)], host: true) { Works = what => what != "eat" };
        cold.Knowing(Has("failures", ColdIsBad), x => Require(x.Run(3).Events.All(e => e.Step?.Purpose != "explore"), $"It's cold: {x.Now}"));
    }

    // Nothing they need is missing here, so finding out why changes nothing. There's no time for a long rest before their job. While that waits, they look for food, even though the rest is worth more and there's a stool.
    private static void WaitingForAJob(string directory)
    {
        foreach (bool off in new[] { true, false })
            foreach (bool stool in new[] { true, false })
            {
                using var s = new Scene(directory, [At("room", ["yard"], ["broom", "chair", "sofa"]), At("yard", ["room"], [])], [Eat, new("doze", 1, "sofa", 1, 30, [new("rest", 30)]), new("tidy", 1, "dirt", 1, 3, [new("rest", 1)]), new("sit", 1, "stool", 1, 1, [new("rest", 1)])],
                    [Broom, ("chair", "stool", stool ? 50 : 0), ("sofa", "sofa", 50)], food: 60, rest: 40, off: off);
                s.Job("tidy", "broom", 20, 24);
                var step = s.Run().Events.FirstOrDefault(e => e.Step != null)?.Step;
                Require(step is { Purpose: "explore" }, $"Waiting for a job, a stool: {stool}, inquiry off: {off}. {step}");
            }
    }

    private static void WhatTheyNeedMost(string directory)
    {
        foreach (var (rest, need) in new[] { (100, "food"), (90, "food"), (20, "rest") })
            foreach (bool restFirst in new[] { true, false })
            {
                NeedEffect[] effects = [new("rest", 40), new("food", 40)];
                using var s = new Scene(directory, [At("room", ["yard"], ["shelf", "bowl"]), At("yard", ["room"], [])],
                    [Eat with { Effects = restFirst ? effects : [.. effects.Reverse()] }, new("nibble", 1, "nut", 1, 3, [new("food", 1)])], [Shelf, ("bowl", "nut", 5)], rest: rest);
                // They know that nuts don't fill the shelf.
                s.Knowing(Has("remedies", Helped("nibble", "short:meal", 0, 6)), x =>
                    Require(x.Run().Events[0].Step is { Purpose: "explore", Attribution: { } why } && why.Causes.Last(c => c.Kind == "need").ReferenceId == need, $"With {rest} rest they look for {need}: {x.Events[0].Step}."));
            }
    }

    internal static void WaitingScenes(string directory)
    {
        TheSameAgain(directory);
        TheyWaitForTheirTry(directory);
        NewPlacesLetThemDown(directory);
        CalledAway(directory);
        WhatTheyNeedMost(directory);
        WhatElseCountsThen(directory);
        WaitingForAJob(directory);
    }
}
