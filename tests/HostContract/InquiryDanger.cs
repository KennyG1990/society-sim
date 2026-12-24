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
    // With sacks in the room, the way around has one more place, the dam between the mill and the yard.
    private static Site Longer(Site site) => site.SiteId switch { "mill" => site with { Neighbors = ["well", "dam"] }, "yard" => site with { Neighbors = ["lane", "dam"] }, _ => site };
    private static readonly Site Dam = At("dam", ["mill", "yard"], []);

    /// <summary>They know every place. There's a fire in the lane, and maybe the way around doesn't exist.</summary>
    private static void WithFire(string directory, int severity, bool around, string helps, string shelf, Action<Scene> then, long jobBy = 0, int smoke = 0, bool second = false)
    {
        Site Cut(Site site) => around ? site : site with { Neighbors = [.. site.Neighbors.Where(n => n is not ("well" or "mill"))] };
        Site room = Room([.. shelf == "room" ? new[] { "shelf" } : [], .. helps == "room" ? new[] { "crates" } : [], .. jobBy > 0 ? new[] { "broom" } : [], .. second ? new[] { "sacks" } : []]);
        Site yard = Yard([.. shelf == "yard" ? new[] { "shelf" } : [], .. helps == "yard" ? new[] { "crates" } : []]);
        Site[] sites = [Cut(room), Lane, Cut(yard), .. around ? new[] { Well, Mill } : []];
        if (second) sites = [.. sites.Select(Longer), Dam];
        using var s = new Scene(directory, sites, second ? [Eat, Carry, Sweep, Bring] : [Eat, Carry, Sweep], [Shelf, Crates, Broom, .. second ? new[] { ("sacks", "sack", 1_000) } : []]);
        if (severity > 0) s.Game.ReportHazard(new("fire", "site", severity, "fire", 0, 500, 1, "sky", ["lane"], true));
        if (smoke > 0) s.Game.ReportHazard(new("smoke", "site", smoke, "smoke", 0, 500, 1, "sky", ["well", "mill"], true));
        if (jobBy > 0) s.Job("sweep", "broom", jobBy, jobBy + 3);
        static Site Seen(Site site) => site with { Targets = [.. site.Targets.Select(t => t switch { "shelf" => "shelf:meal:0", "crates" => "crates:crate:1000", _ => "broom:dirt:1000" })] };
        Site[] others = [.. sites.Where(p => p.SiteId != "room").Select(Seen)];
        // They know that carrying helps, and that sweeping doesn't. So nothing is just tried out.
        JsonObject[] known = [Helped("carry", "short:meal", 8, 0, elsewhere: helps != shelf), Helped("sweep", "short:meal", 0, 16, elsewhere: shelf != "room"), Helped(null, "short:meal", 0, 16), .. second ? new[] { Helped("bring", "short:meal", 8, 0) } : []];
        s.Knowing(Has("remedies", known), then, Saw(others));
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

    // The lane is what they'd like best, because it has the least danger altogether. But its worst place is too dangerous for them, and there's only smoke on the other way.
    private static void TheWorstPlaceCounts(string directory)
    {
        foreach (var (helps, shelf) in new[] { ("yard", "room"), ("room", "yard") })
            WithFire(directory, 20, true, helps, shelf, s =>
            {
                s.Until(x => x.Did("carry"), "they must carry a crate");
                Require(string.Join(' ', Way(s)) == (helps == "yard" ? "well mill yard" : ""), $"They must go through the smoke, not {string.Join(' ', Way(s))}.");
            }, smoke: 11);
    }

    private static readonly ActionRule Bring = new("bring", 1, "sack", 1, 3, [new("rest", -1)], Cost: 3);

    // The way counts in what it's worth. Around the fire they'd be late, so they'd go through it: that's two steps.
    // Bringing sacks costs as much as three steps. That's more than the lane and less than the way around with the dam.
    private static void WhatTheWayCosts(string directory)
    {
        var values = new List<long?>(); // after the first step
        foreach (var (severity, jobBy) in new[] { (0, 7), (5, 7), (5, 0) })
            WithFire(directory, severity, true, "yard", "room", s => values.Add(s.Run().Ann.Choice is { Reason: "remedy", Value: var worth } ? worth : null), jobBy);
        Require(values is [{ } lane, { } hurry, { } around] && lane == hurry && around == lane - 1, $"One more step is worth one less, not {string.Join(", ", values)}.");
        WithFire(directory, 5, true, "yard", "room", s => Require(s.Run() is { Ann: { Place: "lane", Step.TargetId: "crates" } }, "Going through the lane is better than bringing sacks."), 7, second: true);
        WithFire(directory, 50, true, "yard", "room", s => Require(s.Run() is { Ann.Step.ActionId: "bring" }, "Bringing sacks is all they have time for."), 7, second: true);
    }

    private static void InDanger(string directory)
    {
        TheWorstPlaceCounts(directory);
        WhatTheWayCosts(directory);
        WhatHelpsIsBehindADanger(directory);
        WhatTheyLackIsBehindADanger(directory);
        OnlyTheFastWayIsInTime(directory);
        OnTheWayWithAnOrder(directory);
        AGuessOnTheWay(directory);
        LookOnTheWay(directory);
    }
}
