#nullable enable
using System;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static partial class InquiryContract
{
    // On the way to a job in the yard they come through the lane, and there they could do something about the empty shelf. If they have nothing left
    // to eat by then and know that it helps, it doesn't wait. With a little left, or if it's only a guess, they'd be late, so they go on. An order in the room that they could go on with changes nothing about that.
    internal static void OnTheWayWithAnOrder(string directory)
    {
        foreach (var (left, knows) in new[] { (0, true), (0, false), (1, true) })
            foreach (string order in new[] { "none", "stuck", "opens" })
            {
                using var s = new Scene(directory, [At("room", ["lane"], ["shelf"]), At("lane", ["room", "yard"], ["crates"]), At("yard", ["lane"], ["broom"])], [Eat, Carry, Sweep], [Shelf, Crates, Broom], food: 2, host: true);
                s.Job("sweep", "broom", 3, 6);
                JsonObject[] known = knows ? [Helped("carry", "short:meal", 16, 0, elsewhere: true)] : [];
                s.Knowing(Has("remedies", known), x =>
                {
                    if (order != "none")
                    {
                        x.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2)]));
                        x.Game.ReportFacility(new("ann", "room", "guild", 1, x.Tick, false, true, []));
                        Require(x.Game.OpenOrder(new("coat-order", "ann", "coat", 1, "raw", "carve", 1, "done", "room", "guild", 1_000, 50)), "Setup: the order.");
                    }
                    for (int i = 0; i < 4; i++)
                    {
                        x.Run();
                        if (x.Tick == 1) x.Game.ReportNeedDelta(new("scene", "less", "ann", "food", left - 2, 1, "host", "test", Wake: false));
                        if (order == "opens" && x.Tick == 1) x.Game.ReportFacility(new("ann", "room", "guild", 2, x.Tick, true, true, []));
                    }
                    Require(x.Events.Last(e => e.Step?.ActionId != null).Step!.ActionId == (left == 0 && knows ? "carry" : "sweep"), $"Food {left}, they know what helps: {knows}, order {order}: {x.Events.Last()}.");
                }, Saw(At("lane", ["room", "yard"], ["crates:crate:1000"]), At("yard", ["lane"], ["broom:dirt:1000"])));
            }
    }

    // The job is farther away, and there's just enough time for the crates on the way. But then they'd go back to the order, because it's worth more than a mere guess,
    // and miss the job. If they know that carrying helps, their need is worth that. A guess isn't, unless they need it anyway.
    internal static void AGuessOnTheWay(string directory)
    {
        foreach (var (left, knows, order, end, first, tired) in new[]
        {
            (0, true, true, 10, "carry", false), (0, false, true, 10, "sweep", false), (0, false, true, 11, "sweep", false), (1, true, true, 10, "sweep", false), (1, false, true, 10, "sweep", false), (0, false, false, 10, "carry", false),
            (0, false, true, 10, "carry", true)
        })
        {
            using var s = new Scene(directory, [At("room", ["lane"], ["shelf"]), At("lane", ["room", "a"], ["crates"]), At("a", ["b", "lane"], []), At("b", ["a", "yard"], []), At("yard", ["b"], ["broom"])],
                [Eat, Carry with { Duration = 1, Effects = [new("rest", tired ? 1 : -1)] }, tired ? Sweep with { Effects = [new("food", 1)] } : Sweep], [Shelf, Crates, Broom], food: 90, host: true);
            s.Job("sweep", "broom", 6, end);
            s.Knowing(Has("remedies", knows ? [Helped("carry", "short:meal", 16, 0, elsewhere: true)] : []), x =>
            {
                if (order)
                {
                    x.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2)]));
                    x.Game.ReportFacility(new("ann", "room", "guild", 1, x.Tick, false, true, []));
                    Require(x.Game.OpenOrder(new("coat-order", "ann", "coat", 1, "raw", "carve", 1, "done", "room", "guild", 1_000, 50)), "Setup: the order.");
                }
                while (x.Tick < 12 && !x.Events.Any(e => e.Step?.ActionId != null || e.Step?.Work != null))
                {
                    x.Run();
                    if (x.Tick != 2) continue;
                    x.Game.ReportNeedDelta(new("scene", "less", "ann", "food", left - 90, 2, "host", "test", Wake: false));
                    if (tired) x.Game.ReportNeedDelta(new("scene", "tired", "ann", "rest", -90, 2, "host", "test", Wake: false));
                    if (order) x.Game.ReportFacility(new("ann", "room", "guild", 2, x.Tick, true, true, []));
                }
                Require(x.Events.LastOrDefault()?.Step?.ActionId == first, $"Food {left}, they know what helps: {knows}, order: {order}, until {end}, carrying helps against another need at 0: {tired}: they must {first} first: {x.Events.LastOrDefault()}.");
            }, Saw(At("lane", ["room", "a"], ["crates:crate:1000"]), At("a", ["b", "lane"], []), At("b", ["a", "yard"], []), At("yard", ["b"], ["broom:dirt:1000"])));
        }
    }

    // On the way to the yard they could turn off to the pantry and see whether what they did about its empty shelf has helped. They also have an order they could go on with.
    // If they have nothing left to eat and it helps more often than not, it doesn't wait.
    internal static void LookOnTheWay(string directory)
    {
        foreach (var (left, expected) in new[] { (0, 9_000), (0, 5_000), (1, 9_000) })
        {
            using var s = new Scene(directory, [At("room", ["lane"], []), At("lane", ["room", "pantry", "a"], []), At("pantry", ["lane"], ["shelf"]), At("a", ["b", "lane"], []), At("b", ["a", "yard"], []), At("yard", ["b"], ["broom"])],
                [Eat, Sweep], [Shelf, Broom], food: 90, host: true, start: 4);
            s.Job("sweep", "broom", 10, 14);
            s.Knowing(book => book["questions"] = new JsonArray(new JsonObject
            {
                ["condition"] = "short:meal", ["needed"] = 1, ["seen"] = 0, ["seenAt"] = 1, ["since"] = 1, ["siteId"] = "pantry",
                ["trial"] = new JsonObject { ["actionId"] = "sweep", ["targetId"] = "broom", ["expectedBps"] = expected, ["chosenAt"] = 1, ["elsewhere"] = true, ["doneAt"] = 3, ["seenAt"] = 1 }
            }), x =>
            {
                x.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2)]));
                x.Game.ReportFacility(new("ann", "room", "guild", 1, x.Tick, false, true, []));
                Require(x.Game.OpenOrder(new("coat-order", "ann", "coat", 1, "raw", "carve", 1, "done", "room", "guild", 1_000, 50)), "Setup: the order.");
                while (x.Tick < 14 && x.Ann.Place != "pantry" && !x.Events.Any(e => e.Step?.ActionId != null || e.Step?.Work != null))
                {
                    x.Run();
                    if (x.Tick != 6) continue;
                    x.Game.ReportNeedDelta(new("scene", "less", "ann", "food", left - 90, 6, "host", "test", Wake: false));
                    x.Game.ReportFacility(new("ann", "room", "guild", 2, 6, true, true, []));
                }
                Require(x.Ann.Place == "pantry" == (left == 0 && expected > 5_000), $"Food {left}, they expect it to have helped with {expected}: {x.Now}.");
            }, SawAt(1, At("lane", ["room", "pantry", "a"], []), At("pantry", ["lane"], ["shelf:meal:0"]), At("a", ["b", "lane"], []), At("b", ["a", "yard"], []), At("yard", ["b"], ["broom:dirt:1000"])));
        }
    }
}
