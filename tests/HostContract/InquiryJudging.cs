#nullable enable
using System;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#443: what they know in general, next to what they know about one target and what else they could do.</summary>
internal static partial class InquiryContract
{
    private static Action<JsonObject> Went(string action, params (string Target, int Wins, int Losses)[] with) => mind =>
        mind["experience"] = new JsonArray([.. with.Select(w => new JsonObject { ["actionId"] = action, ["version"] = 1, ["targetId"] = w.Target, ["wins"] = w.Wins, ["losses"] = w.Losses })]);

    // Two shelves side by side. The findings are about eating in general, but only one of the shelves has been any good.
    private static void OneShelfIsBetter(string directory)
    {
        foreach (bool mirrored in new[] { false, true })
        {
            var (bad, good) = mirrored ? ("y", "x") : ("x", "y");
            using var s = new Scene(directory, Alone("x", "y"), [Eat], [("x", "meal", 50), ("y", "meal", 50)]);
            void Takes(JsonObject finding, params (string, int, int)[] with) => s.Knowing(Has("failures", finding), a =>
                Require(a.Run().Ann.Step is { ActionId: "eat" } step && step.TargetId == good, $"They must take the good one, {good}."), Went("eat", with));
            // It worked 10 times, all with the good one.
            Takes(Failed("eat", "low:food", 1, 10, 0, 0), (bad, 0, 1), (good, 10, 0));
            // It never worked, but they have only tried the bad one.
            Takes(Failed("eat", "low:food", 2, 0, 0, 0), (bad, 0, 2));
            // It has worked with the good one. They have never tried the other one, and don't remember any more where it failed.
            Takes(Failed("eat", "low:food", 1, 10, 0, 0), (good, 10, 0));
            // Something else they did there failed, and so did eating before it was changed. That says nothing about eating now.
            foreach (int version in new[] { 1, 2 }) s.Game.DefineAction(new("taste", version, "meal", 1, 1, [new("food", 1)]));
            s.Game.DefineAction(Eat with { Version = 2 });
            foreach (var (action, version) in new[] { ("taste", 2), ("eat", 1) })
                s.Knowing(Has("failures", Failed("eat", "low:food", 1, 10, 0, 0)), a => Require(a.Run().Ann.Step is { ActionId: "eat" } step && step.TargetId == good, $"They must take the good one, {good}, although {action} {version} failed there."), mind =>
                {
                    Went(action, (good, 0, 9))(mind);
                    var now = new JsonObject();
                    Went("eat", (good, 10, 0))(now);
                    var row = now["experience"]![0]!.DeepClone();
                    row["version"] = 2;
                    mind["experience"]![0]!["version"] = version;
                    mind["experience"]!.AsArray().Add(row);
                });
        }
        // The same for crates that they carry because the shelf is empty.
        foreach (bool mirrored in new[] { false, true })
        {
            var (bad, good) = mirrored ? ("y", "x") : ("x", "y");
            using var s = new Scene(directory, Alone("shelf", "x", "y"), [Eat, Carry], [Shelf, ("x", "crate", 50), ("y", "crate", 50)]);
            s.Knowing(b => { Has("failures", Failed("carry", "low:food", 1, 10, 0, 0))(b); Has("remedies", Helped("carry", "short:meal", 8, 0))(b); },
                a => Require(a.Run().Ann.Step is { ActionId: "carry" } step && step.TargetId == good, "They must carry the good crates."), Went("carry", (bad, 0, 1), (good, 10, 0)));
        }
    }

    // What happened at a shelf only counts as far as it can have happened in the situation they'd find now. A nap is worth 1600.
    private static void OnlyWhatFitsTheSituation(string directory)
    {
        foreach (var (cold, wins, losses, eats, what) in new[]
        {
            (false, 0, 5, true, "It failed in the cold. Now it's warm, so that says nothing."),
            (true, 0, 5, false, "It failed in the cold, and it's still cold."),
            (true, 40, 5, true, "It worked often, and maybe also in the cold."),
        })
        {
            using var s = new Scene(directory, [cold ? At("room", [], ["shelf", "bed"], "cold") : At("room", [], ["shelf", "bed"])], [Eat, new("nap", 1, "bed", 1, 3, [new("rest", 100)])], [("shelf", "meal", 50), ("bed", "bed", 50)], rest: 60);
            s.Knowing(Has("failures", Failed("eat", "tag:cold", 5, 0, 0, 0)), a => Require(a.Run().Ann.Step?.ActionId == (eats ? "eat" : "nap"), what), Went("eat", ("shelf", wins, losses)));
        }
    }

    // The shelf is empty and there's a yard they've never seen. They also have a bed.
    private static void NewPlacesAreWorthWhatTheyKnow(string directory)
    {
        foreach (var (meal, rest, letDown, looks) in new[]
        {
            (40, 72, 0, true), (40, 72, 60, false), // A nap is worth 784, a meal 3200.
            (8, 68, 0, false), (8, 68, 60, false), // A nap is worth 1024, a small meal 896.
        })
        {
            using var s = new Scene(directory, [At("room", ["yard"], ["shelf", "bed"]), At("yard", ["room"], [])], [Eat with { Effects = [new("food", meal)] }, new("nap", 1, "bed", 1, 3, [new("rest", 100)])], [Shelf, ("bed", "bed", 50)], rest: rest);
            s.Knowing(Has("remedies", letDown == 0 ? [Helped("nap", "short:meal", 0, 60)] : [Helped("nap", "short:meal", 0, 60), Helped(null, "short:meal", 0, letDown)]), a =>
            {
                a.Run();
                bool went = a.Events.Any(e => e.Kind == "explore") || a.Ann.Step?.Purpose == "explore";
                Require(went == looks && (went || a.Ann.Step is { ActionId: "nap" }), $"New places let them down {letDown} times, a meal gives {meal}, rest is at {rest}: they {(looks ? "look around" : "take a nap")}.");
            });
        }
        // A meal would also make them a little less tired. If a bed could help with that, they still look for one, although new places never had any meals.
        // Otherwise they eat some nuts, which are worth 575.
        foreach (bool beds in new[] { true, false })
        {
            using var s = new Scene(directory, [At("room", ["yard"], ["shelf", "bowl"]), At("yard", ["room"], [])],
                [Eat with { Effects = [new("food", 40), new("rest", 1)] }, new("nibble", 1, "nut", 1, 3, [new("food", 5)]), .. beds ? new ActionRule[] { new("nap", 1, "bed", 1, 3, [new("rest", 100)]) } : []], beds ? [Shelf, ("bowl", "nut", 50), ("bed", "bed", 50)] : [Shelf, ("bowl", "nut", 50)], rest: 10);
            s.Knowing(Has("remedies", Helped(null, "short:meal", 0, 64), Helped("nibble", "short:meal", 0, 64)), a =>
            {
                a.Run();
                Require((a.Events.Any(e => e.Kind == "explore") || a.Ann.Step?.Purpose == "explore") == beds, beds ? "They must look for a bed." : "There's nothing else to look for.");
            });
        }
    }

    // What they expect from a new place is only about what they could find there.
    private static void OnlyWhatTheyCouldFind(string directory)
    {
        Site[] places = [At("room", ["yard"], ["shelf", "bowl", "table"]), At("yard", ["room"], [])];
        ActionRule nibble = new("nibble", 1, "nut", 1, 3, [new("food", 9)]);
        // They aren't allowed to take the meals. Nuts are worth 999, half a meal 1600, but another place changes nothing about that.
        using (var s = new Scene(directory, places, [Eat with { RequiredTag = "guest" }, nibble], [("shelf", "meal", 50), ("bowl", "nut", 50), ("table", "feast", 0)]))
            s.Knowing(Has("remedies", Helped("nibble", "without:guest", 0, 64)), a => Require(a.Run().Events[0].Step is { ActionId: "nibble" }, $"Nobody becomes a guest by walking around. {a.Events[0]}"));
        // A feast costs more than it's worth to them. There may still be a meal somewhere, and that's worth more than a nap.
        using (var s = new Scene(directory, places, [Eat, new("feast", 1, "feast", 1, 3, [new("food", 60)], Cost: 9_000), new("nap", 1, "bed", 1, 3, [new("rest", 100)])], [("shelf", "bed", 50), ("bowl", "nut", 0), ("table", "feast", 0)]))
            Require(s.Run().Events[0].Kind == "explore", $"They must look for a meal. {s.Events[0]}");
        // Both would help, and the biscuits against tiredness as well. There's nothing else against it, so it's enough to look for the best of them.
        foreach (string first in new[] { "bowl", "zinc" })
        {
            using var s = new Scene(directory, [At("room", ["yard"], ["shelf", first, "broom"]), At("yard", ["room"], [])],
                [Eat, new("snack", 1, "biscuit", 1, 3, [new("food", 30), new("rest", 30)]), Sweep with { Effects = [new("rest", -1), new("food", 7)] }], [Shelf, (first, "biscuit", 0), Broom], rest: 60);
            s.Knowing(Has("remedies", Helped(null, "short:meal", 0, 64), Helped(null, "short:biscuit", 0, 64), Helped("sweep", "short:meal", 0, 64), Helped("sweep", "short:biscuit", 0, 64)), a => Require(a.Run().Ann.Step is { ActionId: "sweep" }, "New places never had any biscuits, so they sweep."));
        }
    }

    // They lack a meal and find a shop with crates. That's worth something if they know that crates from somewhere else have helped.
    private static void FindingWhatHelpsCounts(string directory)
    {
        foreach (var (known, units, stock, counts, what) in new[]
        {
            (Helped("carry", "short:meal", 1, 5, elsewhere: true), 3, 3, true, "Crates have helped before."),
            (Helped("carry", "short:meal", 1, 5, elsewhere: true), 3, 2, false, "There aren't enough crates."),
            (Helped("carry", "short:meal", 0, 5, elsewhere: true), 3, 3, false, "Crates have never helped."),
            (Helped("carry", "short:meal", 5, 0), 3, 3, false, "Only crates from the same place have helped."),
            (Helped("carry", "short:dirt", 5, 0, elsewhere: true), 3, 3, false, "Crates have helped with something else."),
            (Helped("sweep", "short:meal", 5, 0, elsewhere: true), 3, 3, false, "Sweeping has helped, but there's nothing to sweep."),
        })
        {
            using var s = new Scene(directory, [At("room", ["shop"], ["shelf"]), At("shop", ["room"], ["crates"])], [Eat, Carry with { Units = units }, Sweep], [Shelf, ("crates", "crate", stock), Broom]);
            s.Knowing(Has("remedies", known), a =>
            {
                a.Until(x => x.Ann.Place == "shop", "they must look around");
                var found = a.Book.Remedies.SingleOrDefault(r => r.ActionId == null);
                Require(found is { Condition: "short:meal" } && (found.Better, found.Same) == (counts ? (1, 0) : (0, 1)), $"{what} They think: {found}.");
            });
        }
    }

    // A job is worth 3579 and a meal 3200. Carrying helps, but it failed once in the cold. It's warm now, and still not worth more than the meal.
    private static void NeverWorthMoreThanWhatItsFor(string directory)
    {
        foreach (int failed in new[] { 0, 1 })
            foreach (bool job in new[] { true, false })
            {
                using var s = new Scene(directory, Alone("shelf", "crates", "broom"), [Eat, Carry, Sweep], [Shelf, Crates, Broom]);
                if (job) s.Game.SetCommitment(new("ann", "job", "boss", 1, "sweep", 0, 400, 36, TargetId: "broom"));
                s.Knowing(b =>
                {
                    Has("remedies", Helped("carry", "short:meal", 8, 0))(b);
                    if (failed > 0) Has("failures", Failed("carry", "tag:cold", failed, 0, 0, 8))(b);
                }, a => Require(a.Run().Ann is { Step.ActionId: var did, Choice.Value: var worth } && did == (job ? "sweep" : "carry") && (job || worth < 3_200), $"The meal is worth less than the job {job}, more than carrying."));
            }
    }

    private static void JudgingScenes(string directory)
    {
        OneShelfIsBetter(directory);
        OnlyWhatFitsTheSituation(directory);
        NewPlacesAreWorthWhatTheyKnow(directory);
        FindingWhatHelpsCounts(directory);
        OnlyWhatTheyCouldFind(directory);
        NeverWorthMoreThanWhatItsFor(directory);
    }
}
