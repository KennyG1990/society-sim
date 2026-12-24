#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using SocietySim.Hosting;

/// <summary>Nobody can stop the clock: not by being trapped (#391) or by being too tired to stop (#392). Waiting for work: see LeftVisits.</summary>
internal static class ClockKeepsMovingContract
{
    private static readonly string?[] Formats = [null, "br1", "br2"];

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
            foreach (string execution in new[] { "sim", "host" })
                Rescued(Path.Combine(directory, $"clock-rescue-{execution}.sim"), execution);
            foreach (string execution in new[] { "sim", "host" })
                foreach (bool expires in new[] { true, false })
                    foreach (int people in new[] { 1, 3 })
                        WayOut(Path.Combine(directory, $"clock-way-{execution}-{expires}-{people}.sim"), execution, expires, people);
            AnyPace(directory);
            // One call for everything, or one per tick.
            foreach (int pace in new[] { 20, 1 })
            {
                foreach (string reason in new[] { "need", "commitment", "hazard" })
                    foreach (int drop in new[] { 0, 45, 58 })
                        Exhausted(Path.Combine(directory, $"clock-tired-{reason}-{drop}-{pace}.sim"), reason, drop, pace);
                foreach (string reason in new[] { "later", "soon" })
                    foreach (int more in new[] { 0, 1 })
                        ExhaustedAtTheNextStop(Path.Combine(directory, $"clock-tired-{reason}-{more}-{pace}.sim"), reason == "soon", more == 0, pace);
                foreach (string reason in new[] { "need", "commitment", "hazard" })
                    foreach (int over in new[] { 1, 2 })
                        OverInTime(Path.Combine(directory, $"clock-over-{reason}-{over}-{pace}.sim"), reason, over, pace);
                foreach (bool payable in new[] { true, false })
                    TwoDuties(Path.Combine(directory, $"clock-duties-{payable}-{pace}.sim"), payable, pace);
                foreach (bool idle in new[] { false, true })
                    foreach (string gone in new[] { "right", "access", "both", "for good" })
                        foreach (var (until, period) in new[] { (2, 0), (5, 0), (11, 0), (5, 10), (11, 10), (14, 10) })
                            JobCountsAgain(Path.Combine(directory, $"clock-again-{gone}-{until}-{period}-{idle}-{pace}.sim"), gone, until, period, idle, pace);
            }
        });
        Require(checks.Wait(TimeSpan.FromMinutes(2)), "A call never returned.");
        Console.WriteLine("PASS: ClockKeepsMoving (#391, #392, #400) trapped and exhausted people never stop the clock, and jobs that count again start on time.");
    }

    private static HostManifest Manifest(string? encoding = null) =>
        new(1, "clock", ["actorIds", "opportunities", "actionOutcomes", "witnesses"], ["identity", "behavior", "social"]) { CheckpointEncoding = encoding };

    private static int Advance(EngineSession game, long until, int budget, ref long batch, string where, bool mixed = false) =>
        LeftVisitsContract.Advance(game, until, budget, ref batch, where, mixed ? game.ReadExecution(new()).SessionId : null);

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
        Require(most == 1, $"{where}: a trapped person must decide once, not {most} times in a tick.");
        var trapped = Enumerable.Range(0, people).Select(i => game.ReadAutonomy(new($"a{i}")).Actor!).ToArray();
        Require(trapped.All(a => a.Choice is { Reason: "shelterBlocked", Tick: 0 } && a.Turns == 1),
            $"{where}: everybody in the field must be trapped and wait, got {trapped[0].Choice} after {trapped[0].Turns} turns.");
        Require(Advance(game, 12, budget, ref batch, where) == 1, $"{where}: nobody may repeat a decision when the storm ends.");
        Require(Enumerable.Range(0, people).All(i => game.ReadAutonomy(new($"a{i}")).Actor! is { Shelter: null, Turns: 2 }), $"{where}: the end of the storm must be noticed once, got {game.ReadAutonomy(new("a0")).Actor}.");
        Require(game.HazardStatus().Hazards.Single() is { Effective: false }, $"{where}: the storm must have ended.");
    }

    /// <summary>What the host reports within a tick still reaches trapped people in that same tick.</summary>
    private static void Rescued(string slot, string execution)
    {
        using var game = EngineSession.Connect(Manifest(), slot);
        game.DefineNeed(new("rest", 100, 0));
        game.SetupAutonomy(new([new("field", ["cellar"], []), new("cellar", ["field"], []) { Sheltered = true }], Execution: execution));
        game.SetPassage(new("field", "cellar", false, 1));
        for (int i = 0; i < 3; i++) Settle(game, i, "field");
        game.ReportHazard(new("storm", "site", 80, "storm", 0, 50, 1, "sky", ["field"], true));
        long batch = 0;
        Advance(game, 3, 512, ref batch, "rescue");
        Require(Reason(game, "a0") == "shelterBlocked", $"Setup: a0 must be trapped, got {Reason(game, "a0")}.");

        game.SetPassage(new("field", "cellar", true, 2));
        Advance(game, 3, 512, ref batch, "rescue");
        Require(Enumerable.Range(0, 3).All(i => game.ReadAutonomy(new($"a{i}")).Actor!.Step is { Purpose: "shelter", Destination: "cellar" }),
            "An opened way out must be used in the same tick.");
        if (execution == "host")
        {
            Advance(game, 4, 512, ref batch, "rescue");
            for (int i = 0; i < 3; i++) game.RespondAutonomy(new($"a{i}", game.ReadAutonomy(new($"a{i}")).Actor!.Step!.Token, true));
        }
        Advance(game, 6, 512, ref batch, "rescue");
        game.ReportHazard(new("quake", "site", 60, "quake", 6, 50, 1, "ground", ["cellar"], true));
        Advance(game, 6, 512, ref batch, "rescue");
        Require(Enumerable.Range(0, 3).All(i => game.ReadAutonomy(new($"a{i}")).Actor!.Choice is { Tick: 6, GoalId: "quake" }),
            "A new hazard must be noticed in the same tick.");
        game.ReportHazard(new("fire", "site", 99, "fire", 6, 50, 1, "smoke", ["cellar"], true));
        Advance(game, 6, 512, ref batch, "rescue");
        Require(Enumerable.Range(0, 3).All(i => game.ReadAutonomy(new($"a{i}")).Actor!.Choice is { Tick: 6, GoalId: "fire" }),
            "A second hazard must be noticed even by people who already decided in this tick.");
        game.ReportHazard(new("fire", "site", 0, "fire", 6, 50, 2, "smoke", ["cellar"], false));
        game.ReportHazard(new("quake", "site", 0, "quake", 6, 50, 2, "ground", ["cellar"], false));
        Advance(game, 6, 512, ref batch, "rescue");
        Require(Enumerable.Range(0, 3).All(i => Reason(game, $"a{i}") != "shelterBlocked"), "The end of a hazard must be noticed in the same tick.");
    }

    /// <summary>A storm holds everybody in the field and a fire closes the cellar. They must leave in the tick the fire ends.</summary>
    private static void WayOut(string slot, string execution, bool expires, int people)
    {
        string where = $"{people} in a storm, {execution}, the fire {(expires ? "burns out" : "is put out")}";
        using var game = EngineSession.Connect(Manifest(), slot);
        game.DefineNeed(new("rest", 100, 0));
        game.SetupAutonomy(new([new("field", ["cellar"], []), new("cellar", ["field"], []) { Sheltered = true }], Execution: execution));
        for (int i = 0; i < people; i++) Settle(game, i, "field");
        long batch = 0;
        Advance(game, 1, 512, ref batch, where);
        game.ReportHazard(new("fire", "site", 90, "fire", 1, expires ? 3 : 50, 1, "smoke", ["cellar"], true));
        game.ReportHazard(new("storm", "site", 80, "storm", 1, 50, 1, "sky", ["field"], true));
        Advance(game, expires ? 2 : 3, 512, ref batch, where);
        Require(Enumerable.Range(0, people).All(i => Reason(game, $"a{i}") == "shelterBlocked"), $"{where}: everybody must be trapped first.");
        if (!expires)
        {
            // Everybody also decides in this very tick, before the fire is put out.
            game.ReportHazard(new("storm", "site", 85, "storm", 3, 50, 2, "sky", ["field"], true));
            Advance(game, 3, 512, ref batch, where);
            Require(Enumerable.Range(0, people).All(i => game.ReadAutonomy(new($"a{i}")).Actor!.Choice is { Reason: "shelterBlocked", Tick: 3 }), $"{where}: everybody must have noticed the stronger storm.");
            game.ReportHazard(new("fire", "site", 0, "fire", 3, 50, 2, "smoke", ["cellar"], false));
        }
        Advance(game, 3, 512, ref batch, where);
        var steps = Enumerable.Range(0, people).Select(i => game.ReadAutonomy(new($"a{i}")).Actor!.Step).ToArray();
        Require(steps.All(s => s is { Purpose: "shelter", Destination: "cellar", DueTick: 4 }), $"{where}: everybody must leave at tick 3, got {string.Join(", ", steps.Select(s => $"{s?.Purpose} {s?.DueTick}"))}.");
    }

    /// <summary>
    /// Trapped people talk to each other and somebody else is busy far away. Whether the host asks for 40 ticks at once or one by one,
    /// in which steps, or saves in between, nobody trapped may decide more often.
    /// </summary>
    private static void AnyPace(string directory)
    {
        foreach (string execution in new[] { "sim", "mixed" })
        {
            string? expected = null;
            foreach (var (pace, budget) in new[] { (40, 512), (40, 1), (7, 512), (1, 512), (1, 1) })
                foreach (string? encoding in pace == 7 ? Formats : [null])
                {
                    string where = $"{execution}, {pace} ticks per call, budget {budget}, {encoding ?? "plain"}";
                    string seen = Stormy(Path.Combine(directory, $"clock-pace-{execution}-{pace}-{budget}-{encoding ?? "plain"}.sim"), execution, pace, budget, encoding, where);
                    expected ??= seen;
                    Require(seen == expected, $"{where}: the pace must not matter, got\n{seen}\ninstead of\n{expected}");
                }
        }
    }

    private static string Stormy(string slot, string execution, int pace, int budget, string? encoding, string where)
    {
        var game = EngineSession.Connect(Manifest(encoding), slot);
        try
        {
            game.DefineNeed(new("rest", 100, 0));
            game.DefineNeed(new("food", 100, 7));
            game.DefineResource(new("bread", 1000));
            game.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 30)]));
            game.SupplyTarget(new("oven", "bread", 1000, 1));
            game.SetupAutonomy(new([new("field", [], []), new("bakery", [], ["oven"])], Execution: execution));
            for (int i = 0; i < 3; i++) Settle(game, i, "field");
            Settle(game, 3, "bakery");
            game.AddNeed(new("a3", "food", 60));
            game.ReportHazard(new("storm", "site", 80, "storm", 0, 37, 1, "sky", ["field"], true));
            long batch = 0;
            for (long tick = pace; ; tick += pace)
            {
                Advance(game, Math.Min(tick, 40), budget, ref batch, where, execution == "mixed");
                if (tick >= 40) break;
                if (pace != 7) continue;
                game.Save();
                game.Dispose();
                game = EngineSession.Connect(Manifest(encoding), slot);
            }
            var people = Enumerable.Range(0, 4).Select(i => game.ReadAutonomy(new($"a{i}")).Actor!).ToArray();
            Require(people[0].Turns is > 2 and < 8 && people[3].Turns > 8, $"{where}: a0 must rest while a3 is busy, got {people[0].Turns} and {people[3].Turns} turns.");
            return string.Join("\n", people.Select(a => JsonSerializer.Serialize(a)));
        }
        finally { game.Dispose(); }
    }

    /// <summary>
    /// Playing costs 3 rest per tick. After a drop of 58 the 4 ticks so far can't be paid any more.
    /// </summary>
    private static void Exhausted(string slot, string reason, int drop, int pace)
    {
        string where = $"{reason} after -{drop} rest, {pace} ticks per call";
        using var game = EngineSession.Connect(Manifest(), slot);
        Playground(game, reason == "need" ? 40 : 1, 0);
        long batch = 0;
        Advance(game, 4, 512, ref batch, where);
        Require(game.ReadAutonomy(new("a0")).Actor!.Step is { ActionId: "play", DueTick: 8 }, $"{where}: a0 must be playing until tick 8.");

        if (drop > 0) game.ReportNeedDelta(new("clock", "hit", "a0", "rest", -drop, 4, "host", "event", false));
        if (reason == "commitment") game.SetCommitment(new("a0", "watch", "guild", 1, "guard", 4, 20, 90, "gate"));
        if (reason == "hazard") game.ReportHazard(new("storm", "site", 90, "storm", 4, 9, 1, "sky", ["home"], true));
        Go(game, 7, pace, ref batch, where);
        Stopped(game, drop < 58 && (reason != "need" || drop > 0) ? 4 : null, where);
        Go(game, 20, pace, ref batch, where);
    }

    /// <summary>
    /// Rest also falls by itself here, so stopping gets more expensive every tick. The next stop is "soon" after the start (tick 1) or later (tick 5).
    /// What matters is whether it can be paid then, not now. The mist far away gives the clock another stop on the way.
    /// </summary>
    private static void ExhaustedAtTheNextStop(string slot, bool soon, bool payable, int pace)
    {
        long now = soon ? 0 : 4, stop = now + 1;
        string where = $"a stop at tick {stop} that is {(payable ? "just" : "not")} payable, {pace} ticks per call";
        using var game = EngineSession.Connect(Manifest(), slot);
        Playground(game, 1, 1);
        long batch = 0;
        Advance(game, now, 512, ref batch, where);
        Require(game.ReadAutonomy(new("a0")).Actor!.Step is { ActionId: "play", DueTick: 8 }, $"{where}: a0 must be playing until tick 8.");

        int left = 60 - (int)stop * 4;
        game.ReportNeedDelta(new("clock", "hit", "a0", "rest", -(payable ? left : left + 1), now, "host", "event", false));
        game.SetCommitment(new("a0", "watch", "guild", 1, "guard", soon ? 0 : stop, 20, 90, "gate"));
        game.ReportHazard(new("mist", "site", 10, "mist", now, 6, 1, "sky", ["moor"], true));
        Go(game, 7, pace, ref batch, where);
        Stopped(game, payable ? stop : null, where);
        Go(game, 20, pace, ref batch, where);
    }

    /// <summary>
    /// Something calls right when playing starts, but playing can stop at tick 1 at the earliest. What is over by then doesn't count.
    /// The mist far away gives the clock another stop on the way. A call that ends before it has not caught up.
    /// </summary>
    private static void OverInTime(string slot, string reason, int over, int pace)
    {
        string where = $"{reason} until tick {over}, {pace} ticks per call";
        using var game = EngineSession.Connect(Manifest(), slot);
        long batch = Playing(game, where);
        if (reason == "need") game.SetHelpPolicy(new("a0", 1, 0, over, "rest", 90, 9, "shared", []));
        if (reason == "commitment") game.SetCommitment(new("a0", "watch", "guild", 1, "guard", 0, over, 90, "gate"));
        if (reason == "hazard") game.ReportHazard(new("storm", "site", 90, "storm", 0, over, 1, "sky", ["home"], true));
        game.ReportHazard(new("mist", "site", 10, "mist", 0, 6, 1, "sky", ["moor"], true));
        Go(game, 7, pace, ref batch, where);
        Stopped(game, over > 1 ? 1 : null, where);
        Go(game, 20, pace, ref batch, where);
    }

    /// <summary>One duty begins at the first tick at which playing can stop, another one later. The first one counts, and by the second one a stop can't be paid any more.</summary>
    private static void TwoDuties(string slot, bool payable, int pace)
    {
        string where = $"two duties, the second one {(payable ? "" : "not ")}payable, {pace} ticks per call";
        using var game = EngineSession.Connect(Manifest(), slot);
        long batch = Playing(game, where);
        if (!payable) game.ReportNeedDelta(new("clock", "hit", "a0", "rest", -56, 0, "host", "event", false));
        foreach (int start in new[] { 1, 3 }) game.SetCommitment(new("a0", $"watch{start}", "guild", 1, "guard", start, 20, 90, "gate"));
        Go(game, 7, pace, ref batch, where);
        Stopped(game, 1, where);
    }

    /// <summary>
    /// A job from tick 3 to 20, or from 3 to 6 and every 10 ticks, rests on a right. The host takes the right back or reports that the place gives
    /// no access. The job counts again when the right would have ended or when the report is too old to trust. Nothing else happens then, so the
    /// clock itself must stop there, and not earlier.
    /// </summary>
    private static void JobCountsAgain(string slot, string gone, int until, int period, bool idle, int pace)
    {
        string where = $"a job {(period > 0 ? $"every {period} ticks " : "")}without its right ({gone}) until tick {until}, {(idle ? "idle" : "with free time")}, {pace} ticks per call";
        using var game = EngineSession.Connect(Manifest(), slot);
        Playground(game, 1, 0, idle, retention: gone is "access" or "both" ? until : 100);
        game.BindActor(new("bo", "bo", "person"));
        game.AddNeed(new("bo", "rest", 100));
        game.EnrollActor(new("bo", "moor"));
        foreach (string id in new[] { "key", "pass" }) game.ReportEntitlement(new("clock", id, "guild", 1, 0, 30, true, TargetId: "gate"));
        int rightEnds = gone switch { "access" => 18, "both" => 1, _ => until };
        game.SubmitOffer(new("job", 1, "a0", "bo", "guild", 5, [new OfferTerm("watch")
        {
            ValidUntil = 30, Duties = [new LinkedDuty("guard", "serve", 1, "gate", 3, period > 0 ? 6 : 20, Importance: 90, Period: period)],
            Rights = [new LinkedRight("enter", "key", 0, rightEnds, ActionId: "serve", Version: 1, TargetId: "gate"),
                new LinkedRight("stay", "pass", 0, 19, ActionId: "serve", Version: 1, TargetId: "gate")],
            Withdrawal = gone == "for good" ? new(TerminateOnEntitlementLoss: true) : null
        }]));
        var answer = game.ConsiderOffer(new("job", 1, "a0", "guild"));
        Require(answer.Token != null && game.AuthorizeOffer(new("job", 1, "a0", "guild", answer.TermId!, answer.Token, true)), $"Setup: a0 must take the job, got {answer.Decision} {answer.Reason}.");
        if (gone != "right" && gone != "for good") game.ReportFacility(new("a0", "home", "warden", 1, 0, false, true, []));
        if (gone != "access") Require(game.ReportEntitlement(new("clock", "key", "guild", 2, 0, 30, false, TargetId: "gate")), "Setup: the right must be lost.");

        var events = new List<LifeEvent>();
        long batch = 0;
        for (long now = 0; now <= 40; now += pace)
        {
            var result = game.AdvanceAutonomy(new(now, 512, ++batch));
            Require(result.CaughtUp, $"{where}: the clock stopped at tick {result.Tick}.");
            events.AddRange(result.Events.Where(e => e.ActorId == "a0"));
        }
        long? began = events.FirstOrDefault(e => e.Step?.ActionId == "serve")?.Tick;
        long? expected = gone == "for good" ? null : period > 0 && until == 11 ? 13 : Math.Max(3, until);
        Require(began == expected, $"{where}: the job must begin at tick {expected?.ToString() ?? "never"}, not {began?.ToString() ?? "never"}.");
        if (idle)
            Require(events.First(e => e.Tick > 0).Tick == (expected ?? 16), $"{where}: a0 must sleep until the job, not wake at tick {events.First(e => e.Tick > 0).Tick}.");
        else if (expected is null or > 8)
            Require(events[0] is { Tick: 0, Step.ActionId: "play" }, $"{where}: there is time to play first.");
    }

    // a0 starts to play at tick 0 and would be done at tick 8.
    private static long Playing(EngineSession game, string where)
    {
        Playground(game, 1, 0);
        long batch = 0;
        Advance(game, 0, 512, ref batch, where);
        Require(game.ReadAutonomy(new("a0")).Actor!.Step is { ActionId: "play", DueTick: 8 }, $"{where}: a0 must be playing until tick 8.");
        return batch;
    }

    private static void Go(EngineSession game, long until, int pace, ref long batch, string where)
    {
        for (long now = game.ReadAutonomy(new()).Tick; now < until;)
            Advance(game, now = Math.Min(until, now + pace), 512, ref batch, where);
    }

    private static void Stopped(EngineSession game, long? tick, string where)
    {
        var stopped = game.PollDeltas(new(0, 1024)).Entries.Where(d => d.Kind is "discretionaryPreempted" or "hazardInterrupted").ToArray();
        if (tick != null)
            Require(stopped.Length > 0 && stopped.All(d => d.Tick == tick), $"{where}: playing must stop at tick {tick}, got {string.Join(", ", stopped.Select(d => $"{d.Kind} {d.Tick}"))}.");
        else
            Require(stopped.Length == 0 && game.ReadAutonomy(new("a0")).Actor!.Step is { ActionId: "play" }, $"{where}: playing must go on.");
    }

    private static void Playground(EngineSession game, int threshold, int fatigue, bool idle = false, int retention = 100)
    {
        foreach (string need in new[] { "rest", "fun", "duty" }) game.DefineNeed(new(need, 100, need == "rest" ? fatigue : 0));
        foreach (string resource in new[] { "toy", "post" }) game.DefineResource(new(resource, 1000));
        game.DefineAction(new("play", 1, "toy", 8, 8, [new("fun", 16), new("rest", -24)]) { Discretionary = true, Divisible = true });
        game.DefineAction(new("guard", 1, "post", 1, 1, [new("duty", 1)]));
        game.DefineAction(new("serve", 1, "post", 1, 1, [new("duty", 1)]) { AgreementOnly = true });
        game.SupplyTarget(new("toys", "toy", 800, 1));
        game.SupplyTarget(new("gate", "post", 800, 1));
        game.SetupAutonomy(new([new("home", [], ["toys", "gate"]), new("moor", [], [])], Retention: retention));
        game.BindActor(new("ada", "a0", "person"));
        foreach (var (need, level) in new[] { ("rest", 60), ("fun", 50), ("duty", 50) }) game.AddNeed(new("a0", need, level));
        game.EnrollActor(new("a0", "home", Threshold: threshold)
        {
            Discretionary = idle ? null : new(true, Cooldown: 2, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 150)
        });
        game.BeginDeltaFeed(new(Capacity: 1024));
    }

    private static void Settle(EngineSession game, int i, string site, DiscretionaryPolicy? free = null)
    {
        game.BindActor(new($"h{i}", $"a{i}", "person", Tags: ["smith"], Capabilities: ["witness"]));
        game.AddNeed(new($"a{i}", "rest", 100));
        game.EnrollActor(new($"a{i}", site) { Discretionary = free });
    }
}
