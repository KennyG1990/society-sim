#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using SocietySim.Hosting;

internal static partial class InquiryContract
{
    /// <summary>
    /// They have nothing left to eat, and only a crate would help. There are none, and maybe a harvest brings some. Carrying takes almost as much out of them as a meal gives.
    /// So a harvest is worth next to nothing, down to 1. But there's no better idea, and they're starving: they try it as long as it's worth anything at all.
    /// </summary>
    private static void HardlyWorthIt(string directory)
    {
        var tried = new List<int>();
        for (int cost = 7_780; cost <= 7_840; cost++)
        {
            using var s = new Scene(directory, [At("room", [], ["shelf", "crates", "field"])], [Eat, Carry with { Cost = cost }, new("harvest", 1, "grain", 1, 1, [new("rest", 1)])],
                [Shelf, ("crates", "crate", 0), ("field", "grain", 1_000)], food: 0, rest: 100, hunger: 2);
            s.Knowing(x => { Has("remedies", Helped("carry", "short:meal", 16, 0), Helped("harvest", "short:meal", 0, 16))(x); Has("waits", Watched("short:meal", 4, 10))(x); }, x =>
            {
                if (x.Run().Events.Any(e => e.Step?.ActionId == "harvest")) tried.Add(cost);
            });
        }
        Require(tried.Count is > 1 and < 60 && tried.SequenceEqual(Enumerable.Range(7_780, tried.Count)), $"They must try it up to some cost, not at {string.Join(" ", tried)}.");
    }
}
