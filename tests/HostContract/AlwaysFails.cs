#nullable enable
using SocietySim.Hosting;

/// <summary>
/// What never works for somebody doesn't keep them from looking for something else (#501). Nobody tells them that a place is bad. They notice it themselves.
/// </summary>
internal static class AlwaysFailsContract
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Check(string directory)
    {
        foreach (int delay in new[] { 0, 5 })
        {
            FindsTheOther(delay, known: false);
            FindsTheOther(delay, known: true);
        }
        KeepsTryingWhileItPays();
        WorkedOnceIsEnough();
        TestsAreNoFailures();
        OnlyForAWhile();
        NothingElseAnywhere();
        TwoSteps();
        AcrossSaves(directory);
        Console.WriteLine("PASS: #501 somebody whose only source never works looks for another one, with and without a retry delay, and goes on trying when there's nothing else.");
    }

    private const string Who = "ann";

    /// <summary>Everybody starts at the camp, next to a dry well. The spring is behind the hill.</summary>
    private static EngineSession World(int delay = 0, int road = 10, int thirst = 1, bool spring = true, int level = 50, string? slot = null, TrialLaw[]? trials = null, int cost = 0)
    {
        var s = EngineSession.Connect(new(1, "wells", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), slot);
        if (s.ReadBehavior(new()).Actors > 0) return s;
        s.DefineNeed(new("water", 100, thirst));
        s.DefineNeed(new("duty", 100, 0));
        s.DefineResource(new("water", 1_000_000));
        s.DefineResource(new("post", 1_000_000));
        s.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 40)], Cost: cost, RetryDelay: delay));
        s.DefineAction(new("guard", 1, "post", 1, 1, [new("duty", 1)]));
        s.SupplyTarget(new("dry", "water", 900_000, 1));
        s.SupplyTarget(new("spring", "water", 900_000, 1));
        foreach (string post in new[] { "door", "stone", "gate" }) s.SupplyTarget(new(post, "post", 900_000, 1));
        s.SetupAutonomy(new([new("camp", ["hill"], ["dry", "door"]), new("hill", ["camp", "far"], ["stone"]), new("far", ["hill"], spring ? ["spring", "gate"] : ["gate"])], trials, "host", Retention: 100_000));
        int revision = 0;
        foreach (var (a, b) in new[] { ("camp", "hill"), ("hill", "far") })
            Require(s.ReviseHabitat(new(++revision, "connect", a, b, road)) && s.ReviseHabitat(new(++revision, "connect", b, a, road)), "Setup: a longer road.");
        s.BindActor(new("host-" + Who, Who, "person"));
        s.AddNeed(new(Who, "water", level));
        s.AddNeed(new(Who, "duty", 100));
        s.EnrollActor(new(Who, "camp"));
        return s;
    }

    private sealed record Try(long Tick, string Target, bool Worked);

    /// <summary>Until that tick the host carries out what they do. A drink works where <paramref name="works"/> says so.</summary>
    private static List<Try> Live(EngineSession s, long until, Func<string, int, bool> works, string? disposition = null)
    {
        var tries = new List<Try>();
        for (int guard = 0; guard < 200_000; guard++)
        {
            var now = s.ReadAutonomy(new(Who));
            if (now.Actor!.Waiting)
            {
                var step = now.Actor.Step!;
                bool drinks = step.ActionId == "drink";
                bool worked = !drinks || works(step.TargetId!, tries.Count(t => t.Target == step.TargetId));
                if (drinks) tries.Add(new(now.Tick, step.TargetId!, worked));
                s.RespondAutonomy(new(Who, step.Token, worked) { Disposition = worked ? null : disposition });
                continue;
            }
            if (now.Tick >= until) return tries;
            s.AdvanceAutonomy(new(Math.Min(until, Math.Max(now.Tick, now.NextTick ?? until)), 64, now.Batch + 1));
        }
        throw new Exception("They never got that far.");
    }

    private static string Place(EngineSession s) => s.ReadAutonomy(new(Who)).Actor!.Place;
    private static string Story(IEnumerable<Try> tries) => string.Join(" ", tries.Take(40).Select(t => $"{t.Tick}:{t.Target}{(t.Worked ? "+" : "-")}")) + $" ({tries.Count()})";
    private static bool OnlyTheSpring(string target, int nth) => target == "spring";

    /// <summary>They have to stand guard somewhere and are told where that is.</summary>
    private static void Guard(EngineSession s, string site, string post, long until)
    {
        long now = s.ReadAutonomy(new()).Tick;
        s.SetCommitment(new(Who, "guard-" + post, "town", 1, "guard", now, until, 100, post, 0));
        Require(s.ReportDirection(new(Who, "guard-" + post, 1, 1, now, until, site, post, "town", "observed")), "Setup: directions.");
        Live(s, until, OnlyTheSpring);
        Require(Place(s) == site, $"Setup: they don't get to {site}, they're at {Place(s)}.");
    }

    private static void FindsTheOther(int delay, bool known)
    {
        string what = $"retry delay {delay}, the spring {(known ? "known" : "unknown")}";
        using var s = World(delay, level: known ? 100 : 50, thirst: 1);
        if (known)
        {
            // They see the spring before they are thirsty, and are back at the camp when they are.
            Guard(s, "hill", "stone", 11);
            Guard(s, "far", "gate", 22);
            Guard(s, "camp", "door", 43);
        }
        var tries = Live(s, 1_000, OnlyTheSpring);
        int dry = tries.Count(t => t.Target == "dry");
        Require(dry > 0, $"Setup: they never try the dry well with {what}: {Story(tries)}");
        Require(tries.Any(t => t.Worked), $"They never get to the spring with {what}: {Story(tries)}");
        Require(dry <= 20 && tries.TakeLast(5).All(t => t.Worked), $"They keep going back to the dry well with {what}: {Story(tries)}");
    }

    private static void KeepsTryingWhileItPays()
    {
        // The next place is so far away that looking there is worth less than another try. With every failure it's worth less.
        using var s = World(road: 1_100, thirst: 0);
        var tries = Live(s, 2_000, OnlyTheSpring);
        // They miss 50, so looking there is worth 50² - 1,100 = 1,400. A drink leaves 10 of it, so another try is worth (50² - 10²) x 2 / (failures + 2): 2,400, then 1,600, then 1,200.
        Require(tries.TakeWhile(t => t.Target == "dry").Count() == 2, "They leave too early or too late: " + Story(tries));
    }

    private static void WorkedOnceIsEnough()
    {
        // It works every fourth time. That's worth less than a sure thing, but it's no reason to walk off into the blue.
        using var s = World();
        var tries = Live(s, 400, (target, nth) => nth % 4 == 0);
        Require(tries.Count > 4 && tries.All(t => t.Target == "dry") && Place(s) == "camp", "They give up a well that works now and then: " + Story(tries));
    }

    private static void TestsAreNoFailures()
    {
        // They find out how the pump works, one setting after the other. The host carries out every test.
        using var s = World(trials: [new("water", 60, 1)]);
        var tries = Live(s, 60, (_, _) => true);
        Require(tries.Count >= 4 && tries.All(t => t.Target == "dry") && s.ReadAutonomy(new(Who)).Actor!.Techniques.Single().VerifiedAt != null, "They walk away in the middle of finding out: " + Story(tries));
        // If the pump doesn't even let them test, that's a failure like any other.
        using var stuck = World(trials: [new("water", 60, 1)]);
        Require(Live(stuck, 1_000, OnlyTheSpring).Any(t => t.Worked), "Someone who can't even test stays for good.");
    }

    private static void OnlyForAWhile()
    {
        // The host says that it's only for now. That doesn't count against the well.
        using var s = World();
        var tries = Live(s, 100, (_, nth) => nth >= 1, "transient");
        Require(tries.Count(t => !t.Worked) == 1 && tries.All(t => t.Target == "dry"), "One refusal that is only for now drives them away: " + Story(tries));
    }

    private static void NothingElseAnywhere()
    {
        using var s = World(spring: false);
        var tries = Live(s, 2_000, (_, _) => false);
        Require(tries.Count > 20 && tries[^1].Tick > 1_900 && Place(s) == "camp", "After they've seen everything they don't try the well any more: " + Story(tries));
    }

    private static void TwoSteps()
    {
        // They have to fetch a cup first, and it doesn't last. The cup is fine, but there's never any tea.
        using var s = EngineSession.Connect(new(1, "tea", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        s.DefineNeed(new("warmth", 100, 0, 10));
        s.DefineNeed(new("cup", 100, 10));
        s.DefineResource(new("tea", 1_000_000));
        s.DefineResource(new("shelf", 1_000_000));
        s.DefineAction(new("drink", 1, "tea", 1, 1, [new("warmth", 40), new("cup", -30)]));
        s.DefineAction(new("fetch", 1, "shelf", 1, 1, [new("cup", 50)]));
        s.SupplyTarget(new("empty", "tea", 900_000, 1));
        s.SupplyTarget(new("full", "tea", 900_000, 1));
        s.SupplyTarget(new("shelf", "shelf", 900_000, 1));
        s.SetupAutonomy(new([new("camp", ["inn"], ["empty", "shelf"]), new("inn", ["camp"], ["full"])], Execution: "host", Retention: 100_000));
        s.BindActor(new("host-" + Who, Who, "person"));
        s.AddNeed(new(Who, "warmth", 20));
        s.AddNeed(new(Who, "cup", 0));
        s.EnrollActor(new(Who, "camp"));
        var tries = Live(s, 200, (target, _) => target == "full");
        Require(tries.Any(t => t.Target == "empty") && tries.Any(t => t.Worked), "What needs a first step counts as help although it never works: " + Story(tries));
    }

    private static void AcrossSaves(string directory)
    {
        string slot = Path.Combine(directory, "wells.sim");
        using var steady = World();
        var one = Live(steady, 300, OnlyTheSpring);
        Require(one.Any(t => t.Worked), "Setup: they find the spring in time.");
        var many = new List<Try>();
        for (long at = 3; at <= 300; at += 3)
        {
            using var s = World(slot: slot);
            many.AddRange(Live(s, at, OnlyTheSpring));
            s.Save();
        }
        Require(Story(one) == Story(many), $"Saving changes what they do: {Story(one)} / {Story(many)}");
    }
}
