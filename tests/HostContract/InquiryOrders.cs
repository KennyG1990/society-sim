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
}
