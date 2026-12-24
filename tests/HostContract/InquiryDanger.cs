#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static partial class InquiryContract
{
    // Two ways from the room to the yard: through the lane, or past the well and the mill.
    private static Site Room(params string[] targets) => At("room", ["lane", "well"], targets);
    private static Site Yard(params string[] targets) => At("yard", ["lane", "mill"], targets);
    private static readonly Site Lane = At("lane", ["room", "yard"], []), Well = At("well", ["room", "mill"], []), Mill = At("mill", ["well", "yard"], []);

    /// <summary>They know every place. There's a fire in the lane, and maybe the way around doesn't exist.</summary>
    private static void WithFire(string directory, int severity, bool around, string helps, string shelf, Action<Scene> then, long jobBy = 0, string home = "room")
    {
        Site Cut(Site site) => around ? site : site with { Neighbors = [.. site.Neighbors.Where(n => n is not ("well" or "mill"))] };
        Site room = Room([.. shelf == "room" ? new[] { "shelf" } : [], .. helps == "room" ? new[] { "crates" } : [], .. jobBy > 0 ? new[] { "broom" } : []]);
        Site yard = Yard([.. shelf == "yard" ? new[] { "shelf" } : [], .. helps == "yard" ? new[] { "crates" } : []]);
        using var s = new Scene(directory, [Cut(room), Lane, Cut(yard), .. around ? new[] { Well, Mill } : []], [Eat, Carry, Sweep], [Shelf, Crates, Broom], home: home);
        if (severity > 0) s.Game.ReportHazard(new("fire", "site", severity, "fire", 0, 500, 1, "sky", ["lane"], true));
        if (jobBy > 0) s.Job("sweep", "broom", jobBy, jobBy + 3);
        static Site Seen(Site site) => site with { Targets = [.. site.Targets.Select(t => t switch { "shelf" => "shelf:meal:0", "crates" => "crates:crate:1000", _ => "broom:dirt:1000" })] };
        Site[] others = [.. new[] { Cut(room), Lane, Cut(yard) }.Concat(around ? [Well, Mill] : []).Where(p => p.SiteId != home).Select(Seen)];
        // They know that carrying helps, and that sweeping doesn't. So nothing is just tried out.
        s.Knowing(Has("remedies", Helped("carry", "short:meal", 8, 0, elsewhere: helps != shelf), Helped("sweep", "short:meal", 0, 64, elsewhere: shelf != "room"), Helped(null, "short:meal", 0, 64)), then, Saw(others));
    }

    private static string[] Way(Scene s) => [.. s.Events.Where(e => e.Kind == "arrived").Select(e => e.SiteId)];

    // What helps is behind a fire. It's worth about 2,700, a severity of 5 is worth 1,000 and one of 50 is worth 10,000.
    private static void WhatHelpsIsBehindADanger(string directory)
    {
        foreach (var (severity, around, way) in new[]
        {
            (0, false, "lane yard"), (5, false, "lane yard"), (50, false, ""),
            // The way around takes one tick longer. Nobody walks through a fire for that.
            (0, true, "lane yard"), (5, true, "well mill yard"), (50, true, "well mill yard"),
        })
            WithFire(directory, severity, around, "yard", "room", s =>
            {
                if (way.Length == 0) s.Run(12);
                else s.Until(x => x.Did("carry"), "they must carry a crate");
                Require(string.Join(' ', Way(s)) == way && s.Times("carry") == (way.Length > 0 ? 1 : 0), $"Severity {severity}, way around {around}: they went {string.Join(' ', Way(s))}.");
                if (way.Length == 0)
                {
                    Require(s.Ann.Place == "room" && s.Book.Questions.All(q => q.Trial == null), "They stay where they are and don't expect anything from it.");
                    return;
                }
                // Then they go and see whether it helped, the same way back.
                s.Until(x => x.Ann.Place == "room", "they must come back");
                Require(string.Join(' ', Way(s).Skip(way.Split(' ').Length)) == string.Join(' ', way.Split(' ').SkipLast(1).Reverse().Append("room")), $"Severity {severity}, way around {around}: they came back by {string.Join(' ', Way(s))}.");
            });
    }

    // The shelf is behind the fire, and the crates are here. If they couldn't get to the shelf anyway, there's no point in filling it.
    private static void WhatTheyLackIsBehindADanger(string directory)
    {
        foreach (var (severity, around, does) in new[] { (0, false, true), (5, false, true), (50, false, false), (50, true, true) })
            WithFire(directory, severity, around, "room", "yard", s =>
                Require(s.Run(5).Did("carry") == does, $"Severity {severity}, way around {around}: they must {(does ? "" : "not ")}fill the shelf."));
    }

    // The way around is safer, but it takes too long before the job. Through the lane they're back in time, going back is worth it as well.
    private static void OnlyTheFastWayIsInTime(string directory)
    {
        foreach (var (severity, jobBy, way) in new[] { (5, 0, "well"), (5, 30, "well"), (5, 7, "lane"), (50, 7, ""), (5, 5, "") })
            WithFire(directory, severity, true, "yard", "room", s =>
            {
                s.Run(3);
                Require((Way(s).FirstOrDefault() ?? "") == way, $"Severity {severity}, job at {jobBy}: they went {string.Join(' ', Way(s))}.");
                if (jobBy > 0) Require(s.Run(jobBy + 4 - s.Tick).Did("sweep"), $"Severity {severity}, job at {jobBy}: they must be there in time.");
            }, jobBy);
    }

    private static void InDanger(string directory)
    {
        WhatHelpsIsBehindADanger(directory);
        WhatTheyLackIsBehindADanger(directory);
        OnlyTheFastWayIsInTime(directory);
    }
}
