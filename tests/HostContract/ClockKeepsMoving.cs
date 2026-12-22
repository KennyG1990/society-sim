#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SocietySim.Hosting;

/// <summary>Nobody can stop the clock: not by being trapped (#391), by waiting for work (#391) or by being too tired to stop (#392).</summary>
internal static class ClockKeepsMovingContract
{
    private const int MaxCalls = 300;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    internal static void Check(string directory)
    {
        // A hang must fail the test, not the whole run.
        var checks = Task.Run(() =>
        {
            foreach (string execution in new[] { "sim", "host" })
                foreach (var (people, budget) in new[] { (1, 1), (2, 1), (2, 512), (3, 3), (3, 512), (40, 7), (40, 512) })
                    Trapped(Path.Combine(directory, $"clock-storm-{execution}-{people}-{budget}.sim"), execution, people, budget);
            Rescued(Path.Combine(directory, "clock-rescue.sim"));
            foreach (var (kind, blocker) in new[] { ("order", "observation"), ("order", "access"), ("order", "awaitDeparture"), ("shortage", "awaitDeparture") })
                foreach (int people in new[] { 1, 2, 12 })
                    Waiting(Path.Combine(directory, $"clock-work-{kind}-{blocker}-{people}.sim"), kind, blocker, people);
            foreach (string reason in new[] { "need", "commitment", "hazard" })
                foreach (int drop in new[] { 0, 45, 58 })
                    Exhausted(Path.Combine(directory, $"clock-tired-{reason}-{drop}.sim"), reason, drop);
            Exhausted(Path.Combine(directory, "clock-tired-later-36.sim"), "later", 36);
            Exhausted(Path.Combine(directory, "clock-tired-later-37.sim"), "later", 37);
        });
        Require(checks.Wait(TimeSpan.FromMinutes(2)), "A call never returned.");
        Console.WriteLine("PASS: ClockKeepsMoving (#391, #392) trapped, waiting and exhausted people never stop the clock.");
    }

    private static HostManifest Manifest() =>
        new(1, "clock", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);

    /// <summary>Advances until the engine has caught up. Counts how often anybody decided within one tick.</summary>
    private static int Advance(EngineSession game, long until, int budget, ref long batch, string where)
    {
        var decided = new System.Collections.Generic.Dictionary<(string, long), int>();
        for (int calls = 1; calls <= MaxCalls; calls++)
        {
            var result = game.AdvanceAutonomy(new(until, budget, ++batch));
            foreach (var e in result.Events.Where(e => e.Step == null))
                decided[(e.ActorId, e.Tick)] = decided.GetValueOrDefault((e.ActorId, e.Tick)) + 1;
            if (!result.CaughtUp) continue;
            Require(result.Tick == until, $"{where}: caught up at tick {result.Tick} instead of {until}.");
            return decided.Count == 0 ? 0 : decided.Values.Max();
        }
        throw new Exception($"{where}: the clock stopped at tick {game.ReadAutonomy(new("a0")).Tick}.");
    }

    private static string? Reason(EngineSession game, string who) => game.ReadAutonomy(new(who)).Actor!.Choice?.Reason;

    private static void Trapped(string slot, string execution, int people, int budget)
    {
        string where = $"{people} trapped, {execution}, budget {budget}";
        using var game = EngineSession.Connect(Manifest(), slot);
        game.DefineNeed(new("rest", 100, 0));
        game.SetupAutonomy(new([new("field", [], []), new("hut", [], [])], Execution: execution));
        for (int i = 0; i <= people; i++) Settle(game, i, i == people ? "hut" : "field");
        Require(game.ReportHazard(new("storm", "site", 80, "storm", 0, 5, 1, "sky", ["field"], true)), "Setup: the storm must be new.");

        long batch = 0;
        int most = Advance(game, 4, budget, ref batch, where);
        Require(most == 1, $"{where}: a trapped person must decide once per tick, not {most} times.");
        Require(Enumerable.Range(0, people).All(i => Reason(game, $"a{i}") == "shelterBlocked"), $"{where}: everybody in the field must be trapped.");
        Require(Advance(game, 20, budget, ref batch, where) == 1, $"{where}: nobody may repeat a decision when the storm ends.");
        Require(game.HazardStatus().Hazards.Single() is { Effective: false }, $"{where}: the storm must have ended.");
    }

    /// <summary>What the host reports within a tick still reaches trapped people in that same tick.</summary>
    private static void Rescued(string slot)
    {
        using var game = EngineSession.Connect(Manifest(), slot);
        game.DefineNeed(new("rest", 100, 0));
        game.SetupAutonomy(new([new("field", ["cellar"], []), new("cellar", ["field"], []) { Sheltered = true }]));
        game.SetPassage(new("field", "cellar", false, 1));
        for (int i = 0; i < 3; i++) Settle(game, i, "field");
        game.ReportHazard(new("storm", "site", 80, "storm", 0, 50, 1, "sky", ["field"], true));
        long batch = 0;
        Advance(game, 3, 512, ref batch, "rescue");
        Require(Reason(game, "a0") == "shelterBlocked", $"Setup: a0 must be trapped, got {Reason(game, "a0")}.");

        game.SetPassage(new("field", "cellar", true, 2));
        game.AdvanceAutonomy(new(3, 512, ++batch));
        Require(Enumerable.Range(0, 3).All(i => game.ReadAutonomy(new($"a{i}")).Actor!.Step is { Purpose: "shelter", Destination: "cellar" }),
            "An opened way out must be used in the same tick.");
        Advance(game, 6, 512, ref batch, "rescue");
        game.ReportHazard(new("quake", "site", 60, "quake", 6, 50, 1, "ground", ["cellar"], true));
        game.AdvanceAutonomy(new(6, 512, ++batch));
        Require(Enumerable.Range(0, 3).All(i => game.ReadAutonomy(new($"a{i}")).Actor!.Choice is { Tick: 6, GoalId: "quake" }),
            "A new hazard must be noticed in the same tick.");
        game.ReportHazard(new("fire", "site", 99, "fire", 6, 50, 1, "smoke", ["cellar"], true));
        game.AdvanceAutonomy(new(6, 512, ++batch));
        Require(Enumerable.Range(0, 3).All(i => game.ReadAutonomy(new($"a{i}")).Actor!.Choice is { Tick: 6, GoalId: "fire" }),
            "A second hazard must be noticed even by people who already decided in this tick.");
        game.ReportHazard(new("fire", "site", 0, "fire", 6, 50, 2, "smoke", ["cellar"], false));
        game.ReportHazard(new("quake", "site", 0, "quake", 6, 50, 2, "ground", ["cellar"], false));
        game.AdvanceAutonomy(new(6, 512, ++batch));
        Require(Enumerable.Range(0, 3).All(i => Reason(game, $"a{i}") != "shelterBlocked"), "The end of a hazard must be noticed in the same tick.");
    }

    /// <summary>People at a gathering get work that can't start yet. The visit ends once, and everybody waits in peace.</summary>
    private static void Waiting(string slot, string kind, string blocker, int people)
    {
        string where = $"{people} waiting with {kind} ({blocker})";
        using var game = EngineSession.Connect(Manifest(), slot);
        game.DefineNeed(new("rest", 100, 0));
        game.DefineNeed(new("duty", 100, 0));
        game.DefineResource(new("post", 1000));
        game.DefineAction(new("guard", 1, "post", 1, 2, [new("duty", 40)]));
        game.SupplyTarget(new("gate", "post", 900, 1));
        game.SetupAutonomy(new([new("square", ["wall"], []) { Tags = ["plaza"] }, new("wall", ["square"], ["gate"])], Execution: "host"));
        game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 6)]));
        for (int i = 0; i < people; i++)
        {
            Settle(game, i, "square", new(true, Cooldown: 2, DwellTicks: 20, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"]));
            game.AddNeed(new($"a{i}", "duty", 90));
        }
        game.BeginDeltaFeed(new(Capacity: 1024));
        long batch = 0;
        Advance(game, 1, 512, ref batch, where);
        Require(game.DiscretionaryStatus().Actors.All(a => a.Active is { Kind: "gathering", DwellUntil: > 5 }), $"{where}: everybody must be at the gathering.");

        for (int i = 0; i < people; i++)
        {
            string who = $"a{i}";
            if (blocker != "observation") game.ReportFacility(new(who, "square", "guild", 1, 1, blocker != "access", true, []));
            if (blocker == "awaitDeparture")
            {
                game.SetCommitment(new(who, "watch", "guild", 1, "guard", 5, 9, 95, "gate"));
                Require(game.ReportDirection(new(who, "watch", 1, 1, 1, 9, "wall", "gate", "guild", "reported")), $"{where}: the lead must be new.");
            }
            Require(kind == "order"
                ? game.OpenOrder(new($"o{i}", who, $"coat{i}", 1, "torn", "mending", 1, "whole", "square", "guild", 90, Importance: 20))
                : game.PostShortageOrder(new($"t{i}", $"o{i}", $"coat{i}", 1, "torn", "mending", 1, "whole", "square", "guild", 90, Importance: 20)),
                $"{where}: the work must be new.");
        }
        int most = Advance(game, 3, 512, ref batch, where);
        var waiting = Enumerable.Range(0, people).Select(i => game.ReadAutonomy(new($"a{i}")).Actor!).ToArray();
        Require(waiting.All(m => m.Choice?.Reason == blocker), $"{where}: got {string.Join(", ", waiting.Select(m => m.Choice?.Reason).Distinct())}.");
        Require(most == 1, $"{where}: everybody must decide once per tick, not {most} times.");
        var ended = game.PollDeltas(new(0, 1024)).Entries.Where(d => d.Kind == "discretionaryPreempted").ToArray();
        Require(ended.Length == people && ended.All(d => d.ReferenceId == kind && d.Tick == 1) &&
            game.DiscretionaryStatus().Actors.All(a => a.Active == null && a.LastPreemptReason == kind),
            $"{where}: every visit must end once because of the {kind}, got {ended.Length} ({string.Join(", ", ended.Select(d => d.ReferenceId).Distinct())}).");
        Advance(game, 4, 512, ref batch, where);
    }

    /// <summary>
    /// Playing costs 3 rest per tick. After a drop of 58 the 4 ticks so far can't be paid any more.
    /// "later" is a commitment from tick 6. Rest also falls by itself then, so a drop of 37 is payable at tick 5 but not at 6.
    /// </summary>
    private static void Exhausted(string slot, string reason, int drop)
    {
        string where = $"{reason} after -{drop} rest";
        using var game = EngineSession.Connect(Manifest(), slot);
        bool later = reason == "later";
        foreach (string need in new[] { "rest", "fun", "duty" }) game.DefineNeed(new(need, 100, need == "rest" && later ? 1 : 0));
        foreach (string resource in new[] { "toy", "post" }) game.DefineResource(new(resource, 1000));
        game.DefineAction(new("play", 1, "toy", 8, 8, [new("fun", 16), new("rest", -24)]) { Discretionary = true, Divisible = true });
        game.DefineAction(new("guard", 1, "post", 1, 1, [new("duty", 1)]));
        game.SupplyTarget(new("toys", "toy", 800, 1));
        game.SupplyTarget(new("gate", "post", 800, 1));
        game.SetupAutonomy(new([new("home", [], ["toys", "gate"])]));
        game.BindActor(new("ada", "a0", "person"));
        foreach (var (need, level) in new[] { ("rest", 60), ("fun", 50), ("duty", 50) }) game.AddNeed(new("a0", need, level));
        game.EnrollActor(new("a0", "home", Threshold: reason == "need" ? 40 : 1)
        {
            Discretionary = new(true, Cooldown: 2, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 150)
        });
        game.BeginDeltaFeed(new(Capacity: 1024));
        long batch = 0;
        Advance(game, 4, 512, ref batch, where);
        Require(game.ReadAutonomy(new("a0")).Actor!.Step is { ActionId: "play", DueTick: 8 }, $"{where}: a0 must be playing until tick 8.");

        if (drop > 0) game.ReportNeedDelta(new("clock", "hit", "a0", "rest", -drop, 4, "host", "event", false));
        if (later || reason == "commitment") game.SetCommitment(new("a0", "watch", "guild", 1, "guard", later ? 6 : 4, 20, 90, "gate"));
        if (reason == "hazard") game.ReportHazard(new("storm", "site", 90, "storm", 4, 9, 1, "sky", ["home"], true));
        Advance(game, 7, 512, ref batch, where);
        var stopped = game.PollDeltas(new(0, 1024)).Entries.Where(d => d.Kind is "discretionaryPreempted" or "hazardInterrupted").ToArray();
        bool payable = drop < (later ? 37 : 58), wanted = reason != "need" || drop > 0;
        int when = later ? 6 : 4;
        if (payable && wanted)
            Require(stopped.Length > 0 && stopped.All(d => d.Tick == when), $"{where}: playing must stop at tick {when}, got {string.Join(", ", stopped.Select(d => $"{d.Kind} {d.Tick}"))}.");
        else
            Require(stopped.Length == 0 && game.ReadAutonomy(new("a0")).Actor!.Step is { ActionId: "play" }, $"{where}: playing must go on.");
        Advance(game, 20, 512, ref batch, where);
    }

    private static void Settle(EngineSession game, int i, string site, DiscretionaryPolicy? free = null)
    {
        game.BindActor(new($"h{i}", $"a{i}", "person", Tags: ["smith"]));
        game.AddNeed(new($"a{i}", "rest", 100));
        game.EnrollActor(new($"a{i}", site) { Discretionary = free });
    }
}
