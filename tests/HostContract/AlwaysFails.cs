#nullable enable
using System.Text.Json.Nodes;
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
        WorksByNow();
        ExactlyThen(100);
        ExactlyThen(101);
        TestedOnly();
        WorkedOnceIsEnough();
        OnlyWhatTheyTried();
        TestsAreNoFailures();
        TestsElsewhere();
        OnlyForAWhile();
        NothingElseAnywhere();
        TwoSteps();
        AnotherPot();
        FetchedOnlyOnce();
        TooFarWithTheCup();
        WithACupInHand();
        CupWearsOff();
        PromisedTea();
        AcrossSaves(directory);
        Console.WriteLine("PASS: #501 somebody whose only source never works looks for another one, with and without a retry delay, and goes on trying when there's nothing else.");
    }

    private const string Who = "ann";

    /// <summary>Everybody starts at the camp, next to a dry well. The spring is behind the hill.</summary>
    private static EngineSession World(int delay = 0, int road = 10, int thirst = 1, bool spring = true, int level = 50, string? slot = null, TrialLaw[]? trials = null, int cost = 0, string? well = null)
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
        if (well != null) s.SupplyTarget(new(well, "water", 900_000, 1));
        foreach (string post in new[] { "door", "stone", "gate" }) s.SupplyTarget(new(post, "post", 900_000, 1));
        s.SetupAutonomy(new([new("camp", ["hill"], well == null ? ["dry", "door"] : ["dry", "door", well]), new("hill", ["camp", "far"], ["stone"]), new("far", ["hill"], spring ? ["spring", "gate"] : ["gate"])], trials, "host", Retention: 100_000));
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
        // Three failures without a success, and they'd give it less than even odds. Then they look somewhere else, unless that's so far away that
        // another try is worth more. They miss 50, so looking there is worth 50² less the way. A drink leaves 10 of it, so another try is worth
        // (50² - 10²) x 2 / (failures + 2): 2,400, 1,600, 1,200, 960, 800.
        foreach (var (road, leaves) in new[] { (10, 3), (1_500, 3), (1_600, 4) })
        {
            using var s = World(road: road, thirst: 0);
            var tries = Live(s, 4_000, OnlyTheSpring);
            Require(tries.TakeWhile(t => t.Target == "dry").Count() == leaves && tries.Any(t => t.Worked), $"With {road} to walk they leave too early or too late: {Story(tries)}");
        }
    }

    private static void WorksByNow()
    {
        // Six places in a ring, and the only well refuses the first few tries. They forget places faster than they can look at all of them, so there's
        // always something new to see. All the same they try the well again when they come by.
        foreach (int refuses in new[] { 1, 3, 4 })
        {
            using var s = EngineSession.Connect(new(1, "ring", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
            s.DefineNeed(new("water", 100, 1));
            s.DefineResource(new("water", 1_000_000));
            s.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 60)]));
            s.SupplyTarget(new("well", "water", 900_000, 1));
            s.SetupAutonomy(new([.. Enumerable.Range(0, 6).Select(i => new Site("s" + i, ["s" + (i + 1) % 6, "s" + (i + 5) % 6], i == 0 ? ["well"] : []))], Execution: "host"));
            int revision = 0;
            for (int i = 0; i < 6; i++) foreach (int j in new[] { (i + 1) % 6, (i + 5) % 6 }) s.ReviseHabitat(new(++revision, "connect", "s" + i, "s" + j, 20));
            s.BindActor(new("host-" + Who, Who, "person"));
            s.AddNeed(new(Who, "water", 60));
            s.EnrollActor(new(Who, "s0"));
            var tries = Live(s, 1_000, (_, nth) => nth >= refuses);
            long[] failed = [.. tries.TakeWhile(t => !t.Worked).Select(t => t.Tick)];
            // The fourth try comes once the third failure is as old as what they remember of places.
            Require(failed.Length == refuses && (refuses < 4 || failed[3] - failed[2] is > 100 and < 200) && tries.Count(t => t.Worked) > 20, $"The well refuses {refuses} times, and then they walk past it for good: {Story(tries)}");
        }
    }

    private static void ExactlyThen(int remembers)
    {
        // Once around the ring takes 100 ticks. The cave behind the well is so far that they leave it for last. On the way there they come past the well.
        // Whoever remembers for 100 ticks tries it again. Whoever remembers for one tick more goes on to the cave first, and that's 90 there and 1 back.
        using var s = EngineSession.Connect(new(1, "ring", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        s.DefineNeed(new("water", 100, 1));
        s.DefineResource(new("water", 1_000_000));
        s.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 60)]));
        s.SupplyTarget(new("well", "water", 900_000, 1));
        string[] next = ["s1", "s2", "s3", "s4", "s0"];
        s.SetupAutonomy(new([.. next.Select((to, i) => new Site("s" + i, i == 0 ? [to, "cave"] : [to], i == 0 ? ["well"] : [])), new Site("cave", ["s0"], [])], Execution: "host", Retention: remembers));
        int revision = 0;
        for (int i = 0; i < 5; i++) s.ReviseHabitat(new(++revision, "connect", "s" + i, next[i], 20));
        s.ReviseHabitat(new(++revision, "connect", "s0", "cave", 90));
        s.BindActor(new("host-" + Who, Who, "person"));
        s.AddNeed(new(Who, "water", 60));
        s.EnrollActor(new(Who, "s0"));
        long[] failed = [.. Live(s, 400, (_, _) => false).Select(t => t.Tick)];
        Require(failed.Length > 3 && failed[2] < 100 && (remembers == 100 ? failed[3] == failed[2] + 101 : failed[3] > failed[2] + 180), $"Back after 100 ticks, they remember for {remembers}: {string.Join(", ", failed)}.");
    }

    private static void TestedOnly()
    {
        // Two wells next to each other. They find out how it's done by testing at both, and only the second one gives them water. Then it runs dry.
        // The tests at the first one told them something. They weren't failures.
        using var s = World(trials: [new("water", 60, 1)], well: "a");
        var tries = Live(s, 40, (_, _) => true);
        var tested = s.ReadAutonomy(new(Who)).Actor!.Experience.Single(e => e.Wins == 0);
        Require(tested is { Losses: > 2, FailedAt: null }, $"Setup: one of the wells was only tested. {Story(tries)}");
        string drank = tested.TargetId == "dry" ? "a" : "dry";
        s.ReconcileTarget(new("wells", drank, 0, 1, s.ReadBehavior(new()).Tick, "town", "it ran out"));
        long now = s.ReadAutonomy(new()).Tick;
        var after = Live(s, now + 100, (_, _) => true);
        Require(after.Count > 1 && after.All(t => t.Target == tested.TargetId) && Place(s) == "camp", $"They leave a well they know how to use: {Story(after)}");
    }

    private static void WorkedOnceIsEnough()
    {
        // It works every fourth time. That's worth less than a sure thing, but it's no reason to walk off into the blue.
        using var s = World();
        var tries = Live(s, 400, (target, nth) => nth % 4 == 0);
        Require(tries.Count > 4 && tries.All(t => t.Target == "dry") && Place(s) == "camp", "They give up a well that works now and then: " + Story(tries));
    }

    private static void OnlyWhatTheyTried()
    {
        // There's a second well at the camp. Only the first one is dry.
        foreach (string well in new[] { "a", "z" })
        {
            using var two = World(well: well);
            var tries = Live(two, 200, (target, _) => target == well);
            Require(tries.Count(t => t.Worked) > 3 && tries.All(t => t.Target != "spring") && Place(two) == "camp", $"One dry well drives them away from the other, {well}: {Story(tries)}");
        }
        // Drinking from the hand always works, only the cup is too big for this well. A cup would be more.
        using var hand = World();
        hand.DefineAction(new("sip", 1, "water", 1, 1, [new("water", 12)]));
        var cups = Live(hand, 200, (_, _) => false);
        Require(cups.Count > 2 && cups.All(t => t.Target == "dry") && hand.ReadAutonomy(new(Who)).Actor!.Experience.Any(e => e is { ActionId: "sip", Wins: > 3 }) && Place(hand) == "camp", "What doesn't work in one way counts as if it didn't work in any: " + Story(cups));
        // The rules of the game change after the third failure. That's a new thing to try.
        using var changed = World();
        var before = Live(changed, 3, OnlyTheSpring);
        Require(before.Count == 3 && before.All(t => t.Target == "dry") && Place(changed) == "camp", "Setup: three tries. " + Story(before));
        changed.DefineAction(new("drink", 2, "water", 1, 1, [new("water", 40)]));
        var after = Live(changed, 200, OnlyTheSpring);
        Require(after.TakeWhile(t => t.Target == "dry").Count() == 3 && after.Any(t => t.Worked), "They don't try it in the new way before they leave, or too often: " + Story(after));
    }

    private static void TestsElsewhere()
    {
        // They've found out at the first well how a pump works. It runs out, and the other one never works. That they know how it's done makes no difference.
        using var s = World(trials: [new("water", 60, 1)], well: "a");
        s.ReconcileTarget(new("wells", "dry", 0, 1, 0, "town", "nobody knows it yet"));
        var learned = Live(s, 40, (_, _) => true);
        Require(learned.All(t => t.Target == "a") && s.ReadAutonomy(new(Who)).Actor!.Techniques.Single() is { VerifiedAt: not null, Tests: > 1 }, "Setup: they find out at the first well. " + Story(learned));
        s.ReconcileTarget(new("wells", "a", 0, 1, s.ReadBehavior(new()).Tick, "town", "it ran out"));
        s.ReconcileTarget(new("wells", "dry", 100_000, 2, s.ReadBehavior(new()).Tick, "town", "it's there, but it never works"));
        var tries = Live(s, 300, OnlyTheSpring);
        Require(tries.Count(t => t.Target == "dry") == 3 && tries.Any(t => t.Worked), "Whoever knows how a pump works stays at one that never does: " + Story(tries));
        // Two tests work, and from then on the pump doesn't move any more.
        using var half = World(trials: [new("water", 60, 1)]);
        tries = Live(half, 1_000, (target, nth) => target == "spring" || nth < 2);
        Require(tries.TakeWhile(t => t.Target == "dry").Count() is 3 && tries.Any(t => t.Target == "spring"), "Someone whose tests stop working stays for good: " + Story(tries));
    }

    private static void TestsAreNoFailures()
    {
        // They find out how the pump works, one setting after the other. The host carries out every test.
        using var s = World(trials: [new("water", 60, 1)]);
        var tries = Live(s, 60, (_, _) => true);
        Require(tries.Count >= 4 && tries.All(t => t.Target == "dry") && s.ReadAutonomy(new(Who)).Actor!.Techniques.Single().VerifiedAt != null, "They walk away in the middle of finding out: " + Story(tries));
        // The first time somebody else is at the pump. After that they can test. A test that is carried out is a step forward, whatever happened before.
        using var busy = World(trials: [new("water", 60, 1)]);
        tries = Live(busy, 60, (_, nth) => nth > 0);
        Require(tries.Count >= 5 && !tries[0].Worked && tries.All(t => t.Target == "dry") && busy.ReadAutonomy(new(Who)).Actor!.Techniques.Single().VerifiedAt != null, "One refusal before the tests drives them away in the middle of finding out: " + Story(tries));
        // If the pump doesn't even let them test, that's a failure like any other.
        using var stuck = World(trials: [new("water", 60, 1)]);
        Require(Live(stuck, 1_000, OnlyTheSpring).Any(t => t.Worked), "Someone who can't even test stays for good.");
    }

    private static void OnlyForAWhile()
    {
        // The host says that it's only for now. That doesn't count against the well.
        using var s = World();
        var tries = Live(s, 100, (_, nth) => nth >= 5, "transient");
        Require(tries.Count(t => !t.Worked) == 5 && tries.All(t => t.Target == "dry"), "Refusals that are only for now drive them away: " + Story(tries));
    }

    private static void NothingElseAnywhere()
    {
        using var s = World(spring: false);
        var tries = Live(s, 2_000, (_, _) => false);
        Require(tries.Count > 20 && tries[^1].Tick > 1_900 && Place(s) == "camp", "After they've seen everything they don't try the well any more: " + Story(tries));
    }

    /// <summary>They have to fetch a cup before they can drink tea, and it doesn't last. There's a full pot at the inn.</summary>
    private static EngineSession Inn(int lasts = 50, params string[] pots)
    {
        var s = EngineSession.Connect(new(1, "tea", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        s.DefineNeed(new("warmth", 100, 0, 10));
        s.DefineNeed(new("cup", 100, 10));
        s.DefineResource(new("tea", 1_000_000));
        s.DefineResource(new("shelf", 1_000_000));
        s.DefineAction(new("drink", 1, "tea", 1, 1, [new("warmth", 20), new("cup", -30)]));
        s.DefineAction(new("fetch", 1, "shelf", 1, 1, [new("cup", lasts)]));
        foreach (string pot in pots) s.SupplyTarget(new(pot, "tea", 900_000, 1));
        s.SupplyTarget(new("full", "tea", 900_000, 1));
        s.SupplyTarget(new("shelf", "shelf", 900_000, 1));
        s.SetupAutonomy(new([new("camp", ["inn"], [.. pots, "shelf"]), new("inn", ["camp"], ["full"])], Execution: "host", Retention: 100_000));
        s.BindActor(new("host-" + Who, Who, "person"));
        s.AddNeed(new(Who, "warmth", 20));
        s.AddNeed(new(Who, "cup", 0));
        s.EnrollActor(new(Who, "camp"));
        return s;
    }

    private static void TwoSteps()
    {
        // The cup is fine, but there's never any tea.
        using var s = Inn(50, "empty");
        var tries = Live(s, 200, (target, _) => target == "full");
        Require(tries.Any(t => t.Target == "empty") && tries.Any(t => t.Worked), "What needs a first step counts as help although it never works: " + Story(tries));
    }

    private static int Cups(EngineSession s) => s.ReadAutonomy(new(Who)).Actor!.Experience.Where(e => e.ActionId == "fetch").Sum(e => e.Wins);

    private static void FetchedOnlyOnce()
    {
        // Two cups last for three tries. After the third they'd need another one, but they leave without fetching it for the empty pot.
        using var s = Inn(40, "empty");
        while (Place(s) == "camp" && s.ReadAutonomy(new()).Tick < 50) Live(s, s.ReadAutonomy(new()).Tick + 1, (target, _) => target == "full");
        Require(Cups(s) == 2 && Place(s) == "inn", $"They fetch {Cups(s)} cups for a pot that's always empty.");
    }

    private static void AnotherPot()
    {
        // One of two pots is always empty. While they try it for the third time, the other one gets filled, and their cup breaks. Either can be the
        // first on the list.
        foreach (string full in new[] { "a", "z" })
        {
            using var s = Inn(50, "empty", full);
            s.ReconcileTarget(new("tea", full, 0, 1, 0, "town", "not yet"));
            var tries = Live(s, 30, (target, nth) =>
            {
                if (target == full || nth != 2) return target == full;
                long now = s.ReadBehavior(new()).Tick;
                s.ReconcileTarget(new("tea", full, 100, 2, now, "town", "fresh tea"));
                s.ReportNeedDelta(new("tea", "crack", Who, "cup", -100, now, "town", "it broke"));
                return false;
            });
            Require(tries is [{ Target: "empty" }, { Target: "empty" }, { Target: "empty" }, { Worked: true }, ..] && s.ReadAutonomy(new(Who)).Actor!.Sightings.Length == 1, $"One empty pot drives them away from the other, {full}: {Story(tries)}");
        }
    }

    private static void TooFarWithTheCup()
    {
        // The pot at the camp is always empty, and a cup only lasts for one try. They know a full pot in the barn, but the cup would never last that far. So it's no help, and they look around and find the inn, which has cups as well.
        using var s = EngineSession.Connect(new(1, "tea", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        s.DefineNeed(new("warmth", 100, 0, 10)); s.DefineNeed(new("cup", 50, 20));
        foreach (string goods in new[] { "tea", "shelf" }) s.DefineResource(new(goods, 1_000_000));
        s.DefineAction(new("drink", 1, "tea", 1, 1, [new("warmth", 20), new("cup", -30)]));
        s.DefineAction(new("fetch", 1, "shelf", 1, 1, [new("cup", 50)]));
        foreach (string pot in new[] { "empty", "barrel", "full" }) s.SupplyTarget(new(pot, "tea", 900_000, 1));
        foreach (string shelf in new[] { "shelf", "rack" }) s.SupplyTarget(new(shelf, "shelf", 900_000, 1));
        s.SetupAutonomy(new([new("barn", ["camp"], ["barrel"]), new("camp", ["barn", "inn"], ["empty", "shelf"]), new("inn", ["camp"], ["full", "rack"])], Execution: "host", Retention: 100_000));
        Require(s.ReviseHabitat(new(1, "connect", "barn", "camp", 8)) && s.ReviseHabitat(new(2, "connect", "camp", "barn", 8)), "Setup: a longer road.");
        s.BindActor(new("host-" + Who, Who, "person"));
        s.AddNeed(new(Who, "warmth", 20)); s.AddNeed(new(Who, "cup", 0)); s.EnrollActor(new(Who, "barn"));
        var tries = Live(s, 100, (target, _) => target != "empty");
        Require(tries.Count(t => t.Target == "empty") is > 2 and < 6 && tries.FirstOrDefault(t => t.Worked)?.Target == "full", $"They find the inn: {Story(tries)}");
    }

    private static void WithACupInHand()
    {
        // The pot is full and the cup would do. Fetching another one first would always look a little better, because a cup is worth something as well. But then they'd never drink (#612).
        foreach (int lasts in new[] { 40, 50, 90 })
        {
            using var s = Inn(lasts, "pot");
            var tries = Live(s, 40, (_, _) => true);
            Require(tries.Count >= 4 && tries[3].Tick < 12 && s.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == "warmth").Level == 100, $"A cup that gives {lasts}: {Cups(s)} cups for {Story(tries)}");
        }
    }

    private static void CupWearsOff()
    {
        // The cup in their hand would do right here, but the pot is two ticks away, and by then it has worn off. There are cups there as well. So they leave at once.
        using var s = EngineSession.Connect(new(1, "tea", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        s.DefineNeed(new("warmth", 100, 0, 10)); s.DefineNeed(new("cup", 50, 10));
        foreach (string goods in new[] { "tea", "shelf" }) s.DefineResource(new(goods, 1_000_000));
        s.DefineAction(new("drink", 1, "tea", 1, 1, [new("warmth", 20), new("cup", -30)])); s.DefineAction(new("fetch", 1, "shelf", 1, 1, [new("cup", 50)]));
        s.SupplyTarget(new("full", "tea", 900_000, 1)); s.SupplyTarget(new("rack", "shelf", 900_000, 1));
        s.SetupAutonomy(new([new("camp", ["inn"], []), new("inn", ["camp"], ["full", "rack"])], Execution: "host", Retention: 100_000));
        Require(s.ReviseHabitat(new(1, "connect", "camp", "inn", 2)), "Setup: a longer road.");
        s.BindActor(new("host-" + Who, Who, "person"));
        s.AddNeed(new(Who, "warmth", 20)); s.AddNeed(new(Who, "cup", 0)); s.EnrollActor(new(Who, "camp"));
        Live(s, 40, (_, _) => true);
        Require(Place(s) == "camp" && s.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == "warmth").Level == 80, "Setup: warm again, and back home.");
        Require(s.ReportNeedDelta(new("tea", "frost", Who, "warmth", -60, 40, "guild", "a cold night")) && s.ReportNeedDelta(new("tea", "gift", Who, "cup", 50, 40, "guild", "a cup")), "Setup: cold, with a cup.");
        var tries = Live(s, 60, (_, _) => true);
        Require(tries[0].Tick == 44, $"Two ticks to the inn, then a new cup, then tea: {Story(tries)}");
    }

    private static void PromisedTea()
    {
        // They've promised to drink this tea. What they need for that isn't a reason to look for tea somewhere else.
        using var s = Inn(50, "pot");
        s.SetCommitment(new(Who, "toast", "town", 1, "drink", 0, 40, 100, "pot", 0));
        var tries = Live(s, 10, (_, _) => true);
        Require(tries.Count > 0 && Place(s) == "camp", $"They leave although they've promised to drink the tea here: {Story(tries)}");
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
        // When something failed last is saved, and it has to be possible.
        string kept = Path.Combine(directory, "failed.sim");
        using (var s = World(slot: kept)) { Live(s, 5, OnlyTheSpring); s.Save(); }
        var manifest = new HostManifest(1, "wells", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        JsonObject Dry(JsonObject save) => save["behavior"]!["autonomy"]!["minds"]![0]!["experience"]!.AsArray().Single(e => e!["targetId"]!.GetValue<string>() == "dry")!.AsObject();
        Require(Dry(SaveEdits.Read(kept))["failedAt"]!.GetValue<long>() == 3, "Setup: the third try failed at tick 3.");
        SaveEdits.Open(manifest, kept, x => Dry(x)["failedAt"] = 0);
        // Saves from before this was written down.
        SaveEdits.Open(manifest, kept, x => Dry(x).Remove("failedAt"), s => Require(Live(s, 1_000, OnlyTheSpring).Any(t => t.Worked), "Someone from an older save stays at the dry well for good."));
        SaveEdits.Refuse(manifest, kept, "Invalid saved experience", x => Dry(x)["failedAt"] = -1);
        SaveEdits.Refuse(manifest, kept, "Invalid saved experience", x => Dry(x)["failedAt"] = 4_000);
        SaveEdits.Refuse(manifest, kept, "Invalid saved experience", x => Dry(x)["wins"] = 1);
    }
}
