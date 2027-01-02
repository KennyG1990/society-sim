#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Whoever learns only knows what they can do. What it does for them, they have to find out (docs/finding-out.md).</summary>
internal static class FindingOutContract
{
    internal static void Check(string directory)
    {
        Parallel.Invoke(new ParallelOptions { MaxDegreeOfParallelism = 2 }, TriesAndRemembers, NeverGivesUp, GoesByLooks, Likings, GoesByKind, LikingWhatTheyKnow, TooWeakForIt, NearlyFull, PartOfIt, TheRestOfIt, TiredAndHungry, NothingToNotice, FullOfItDoesntCount, ABrownBedAndABrownThorn, TheLesserEvil, WhatTheyKnowItCosts, StrongEnoughOnArrival, WhatItTakesToEat, WhatItTakesToRest, TheBetterHope, ThereIsNothingElse, AnyMeadow, OnlyForWhatBothers, WatchedDeficitMakesHope, FireWhileTheyreWeak, AShareBeforeAPromise, WhatTheyPromise, WhatTheyreOffered, WhatAnOrderTakes, RedWasGood, OnlyACopy, TooWeakAndInterrupted, LikingWhatALookPromises, DoesNothing, TooTiredToDance, NothingHelps, ThirtyAlike, NobodyTells, InFreeTime, NewVersion, Forgets, WrongCalls,
            () => SameLife(directory), () => WithoutIt(directory), () => BrokenSaves(directory));
        Console.WriteLine("PASS: #770 whoever learns finds out what things do for them");
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    private sealed record Thing(string Id, string[]? Looks, params NeedEffect[] Does)
    {
        internal int Units { get; init; } = 900_000;
        internal int Takes { get; init; } = 1;
        internal bool Parts { get; init; }
        internal bool Fun { get; init; }
        internal string? Family { get; init; }
    }

    private static NeedEffect Food(int points) => new("food", points);
    private static HostManifest World(string name = "meadow", string? encoding = null) => new(1, name, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };

    /// <summary>Everything is right where they are. Food falls by 1 a tick, strength doesn't change by itself.</summary>
    private static EngineSession Meadow(Thing[] things, string who = "wing", int food = 40, int threshold = 75, bool? learns = true, (string What, int How)[]? likes = null, HostManifest? world = null, string? slot = null, string execution = "sim", DiscretionaryPolicy? free = null, bool joy = false)
    {
        var game = EngineSession.Connect(world ?? World(), slot); game.DefineNeed(new("food", 100, 1)); game.DefineNeed(new("strength", 100, 0)); if (joy) game.DefineNeed(new("joy", 100, 0));
        foreach (var t in things)
        {
            game.DefineResource(new(t.Id, 1_000_000) { Looks = t.Looks }); if (t.Units > 0) game.SupplyTarget(new("t-" + t.Id, t.Id, t.Units, 1));
            game.DefineAction(new(t.Id, 1, t.Id, t.Parts ? t.Takes : 1, t.Takes, t.Does) { Divisible = t.Parts ? true : null, Discretionary = t.Fun ? true : null, Family = t.Family });
        }
        game.SetupAutonomy(new([new("here", [], [.. things.Select(t => "t-" + t.Id)])], Execution: execution, Retention: 5_000)); Join(game, who, food, threshold, learns, likes, free); if (joy) game.AddNeed(new(who, "joy", 100));
        return game;
    }

    private static void Join(EngineSession game, string who, int food = 40, int threshold = 75, bool? learns = true, (string What, int How)[]? likes = null, DiscretionaryPolicy? free = null)
    {
        game.BindActor(new(who, who, "creature")); game.AddNeed(new(who, "food", food)); game.AddNeed(new(who, "strength", 100));
        game.EnrollActor(new(who, "here", threshold) { Learns = learns, Discretionary = free }); foreach (var (what, how) in likes ?? []) Like(game, who, what, how);
    }

    private static void Like(EngineSession game, string who, string what, int how, int revision = 1) => Require(game.SetInclination(new(who, what, how, revision, game.ReadAutonomy(new()).Tick, "game")), "Setup: a liking.");

    private static List<LifeEvent> Play(EngineSession game, long until, int step = 1, int budget = 256)
    {
        var all = new List<LifeEvent>(); long batch = game.ReadAutonomy(new()).Batch, now = game.ReadAutonomy(new()).Tick;
        while (now < until) { now = Math.Min(until, now + step); bool caught; do { var r = game.AdvanceAutonomy(new(now, budget, ++batch)); all.AddRange(r.Events); caught = r.CaughtUp; } while (!caught); }
        return all;
    }

    private static string[] Did(IEnumerable<LifeEvent> log, string who = "wing") => [.. log.Where(e => e.ActorId == who && e.Kind == "completed").Select(e => e.Step!.ActionId!)];
    private static FoundOut? Knows(EngineSession game, string action, string who = "wing") => game.ReadAutonomy(new(who)).Actor!.Findings?.SingleOrDefault(f => f.ActionId == action);
    private static string Text(FoundOut? f) => f == null ? "nothing" : $"{f.Times}: " + string.Join(" ", f.Effects.Select(e => $"{e.NeedId} {e.Delta}"));
    private static int Level(EngineSession game, string need, string who = "wing") => game.ReadBehavior(new(who)).Levels!.Single(l => l.NeedId == need).Level;

    // They try what's there until something helps. From then on they stay with that. What did nothing or hurt, they never do twice.
    private static void TriesAndRemembers()
    {
        var firsts = new HashSet<string>(); int tries = 0;
        for (int i = 0; i < 30; i++)
        {
            using var game = Meadow([new("stone", null), new("leaf", null), new("flower", null, Food(40)), new("thorn", null, Food(-15))], who: "wing" + i); string[] did = Did(Play(game, 300), "wing" + i);
            int found = Array.IndexOf(did, "flower"); firsts.Add(did[0]); tries += found;
            Require(found is >= 0 and <= 3 && did[found..].All(d => d == "flower") && did[..found].Distinct().Count() == found && did.Length > found + 4, $"Creature {i}: {string.Join(" ", did)}");
            Require(Text(Knows(game, "flower", "wing" + i)) == $"{did.Length - found}: food 40", Text(Knows(game, "flower", "wing" + i)));
            foreach (string other in did[..found]) Require(Text(Knows(game, other, "wing" + i)) == (other == "thorn" ? "1: food -15" : "1: "), $"{other}: {Text(Knows(game, other, "wing" + i))}");
        }
        Require(firsts.Count == 4 && tries is > 20 and < 70, $"They begin with {string.Join(", ", firsts)}, and try {tries} wrong things in all.");
    }

    // After something red did them good, they try the other red thing next. After something green hurt, the other green one comes last.
    private static void GoesByLooks()
    {
        int good = 0, bad = 0;
        for (int i = 0; i < 80; i++)
        {
            string me = "wing" + i;
            using (var game = Meadow([new("poppy", ["red", "cup"], Food(30)) { Units = 1 }, new("rose", ["red", "ball"]), new("bell", ["blue", "flat"])], who: me))
                if (Did(Play(game, 60), me) is ["poppy", var next, ..]) { good++; Require(next == "rose", $"Creature {i} takes {next} after the poppy."); }
            using (var game = Meadow([new("nettle", ["green", "cup"], Food(-10)) { Units = 1 }, new("fern", ["green", "ball"]), new("moss", ["grey", "flat"])], who: me))
                if (Did(Play(game, 60), me) is ["nettle", var next, ..]) { bad++; Require(next == "moss", $"Creature {i} takes {next} after the nettle."); }
        }
        Require(good > 10 && bad > 10, $"Too few began there: {good}, {bad}.");
        // One look can speak for it and the other against it.
        using var both = Meadow([new("a", ["red"], Food(30)) { Units = 1 }, new("b", ["cup"], Food(-20)) { Units = 1 }, new("red-cup", ["red", "cup"]), new("red-ball", ["red", "ball"]), new("blue-cup", ["blue", "cup"])]);
        string[] did = Did(Play(both, 80)); int[] at = [.. new[] { "a", "b", "red-ball", "red-cup", "blue-cup" }.Select(d => Array.IndexOf(did, d))];
        Require(at[2] >= 0 && (at[0] > at[2] || at[1] > at[2] || (at[3] < 0 || at[3] > at[2]) && (at[4] < 0 || at[4] > at[2])), string.Join(" ", did));
    }

    // What one does with a thing counts as much as what it looks like. Something else that one picks hurt, so they'd sooner lick than pick.
    private static void GoesByKind()
    {
        int seen = 0;
        for (int i = 0; i < 80; i++)
        {
            string me = "wing" + i; using var game = Meadow([new("dew", null, Food(30)) { Units = 1, Family = "drink" }, new("nettle", null, Food(-20)) { Units = 1, Family = "pick" }, new("fern", null) { Family = "pick" }, new("salt", null) { Family = "lick" }], who: me);
            string[] did = Did(Play(game, 80), me); int[] at = [.. new[] { "dew", "nettle", "fern", "salt" }.Select(d => Array.IndexOf(did, d))]; if (at[0] < 0 || at[1] < 0 || at.Skip(2).Any(a => a >= 0 && a < Math.Max(at[0], at[1]))) continue;
            seen++; Require(at[3] > 0 && (at[2] < 0 || at[3] < at[2]), $"Creature {i}: {string.Join(" ", did)}");
        }
        Require(seen > 8, $"Only {seen} of 80 know the dew and the nettle first.");
    }

    // Everything they've tried did nothing or hurt. They become careful, but with nothing left they try what they don't know. Nobody starves next to something good only because they once had bad luck.
    private static void NeverGivesUp()
    {
        int late = 0;
        for (int i = 0; i < 40; i++)
        {
            string me = "wing" + i; using var game = Meadow([new("thorn", null, Food(-15)), new("nettle", null, Food(-10)), new("sting", null, Food(-12)), new("stone", null), new("flower", null, Food(40))], who: me); var log = Play(game, 100); string[] did = Did(log, me);
            Require(did[^1] == "flower" && did.Distinct().Count(d => d != "flower") == did.Count(d => d != "flower"), $"Creature {i}: {string.Join(" ", did)}"); late += log.First(e => e.Step?.ActionId == "flower").Tick > 10 ? 1 : 0;
        }
        Require(late > 5, $"Only {late} of 40 become careful.");
    }

    // What the game says they like is where they begin. What they find out counts more and more. It's the same for a look and for a kind of activity.
    private static void Likings()
    {
        int second = 0;
        foreach (bool look in new[] { true, false })
            for (int i = 0; i < 30; i++)
            {
                Thing Of(string id, string what, params NeedEffect[] does) => new(id, look ? [what] : null, does) { Family = look ? null : what };
                string me = "wing" + i; using var game = Meadow([Of("lily", "yellow"), Of("sun", "yellow"), Of("bark", "brown", Food(30)), Of("coal", "black", Food(50)), Of("rock", "grey")], who: me, likes: [("yellow", 60), ("black", -60)]); string[] did = Did(Play(game, 200), me);
                Require(did[0] is "lily" or "sun" && !did.Contains("coal") && did[^1] == "bark", $"Creature {i}, look: {look}: {string.Join(" ", did)}"); second += did[1] is "lily" or "sun" ? 1 : 0;
            }
        Require(second == 60, $"One yellow thing that does nothing isn't enough to give up on the color: {second} of 60.");
        // It counts in full, whatever else the thing looks like.
        for (int i = 0; i < 30; i++)
        {
            string me = "wing" + i; using var game = Meadow([new("rose", ["yellow", "round", "soft"]), new("bark", ["brown"])], who: me, food: 30, likes: [("yellow", 60), ("brown", 30)]); string[] did = Did(Play(game, 10), me);
            Require(did is ["rose", ..], $"Creature {i}: {string.Join(" ", did)}");
        }
        // If it's the only thing there is, they get over it, but not before they have to.
        using var lonely = Meadow([new("coal", ["black"], Food(50))], likes: [("black", -100)]); var log = Play(lonely, 60); Require(log.First(e => e.Step?.ActionId == "coal").Tick >= 39 && Did(log) is ["coal", ..], "Only with nothing left.");
    }

    // Whoever knows what things do has likings, too. Of two things that feed them alike they take the one that they like, until they like something else.
    private static void LikingWhatTheyKnow()
    {
        Thing[] things = [new("lemon", ["yellow", "round"], Food(30)), new("plum", ["blue", "round"], Food(30))]; string[] who = [.. Enumerable.Range(0, 20).Select(i => "eater" + i)];
        foreach (bool likes in new[] { false, true })
        {
            using var game = Meadow(things, learns: null); foreach (string w in who) Join(game, w, learns: null, likes: likes ? [("yellow", 60), ("blue", -60)] : null); var log = Play(game, 100); int lemons = who.Count(w => Did(log, w)[0] == "lemon");
            Require(likes ? lemons == 20 : lemons is > 2 and < 18, $"Likes yellow: {likes}. {lemons} of 20 take the lemon."); if (!likes) continue;
            foreach (string w in who) { Like(game, w, "yellow", -100, 2); Like(game, w, "blue", 100, 2); }
            log = Play(game, 200); Require(who.All(w => Did(log, w).Skip(1).All(d => d == "plum")), "They've changed their minds.");
        }
        // It never matters more than eating: somebody who hates yellow eats a lemon if there's nothing else.
        using var hungry = Meadow([things[0]], learns: null, likes: [("yellow", -100), ("round", -100)]); Require(Did(Play(hungry, 60)).Length > 0, "They eat what there is.");
    }

    // Nobody warns them. If they're too weak for what it does to them, they have nothing left. They only feel as much as they had, and learn the rest the next time.
    private static void TooWeakForIt()
    {
        foreach (string by in new[] { "sim", "host" })
        {
            using var game = Meadow([new("dig", null, Food(50), new("strength", -30))], food: 20, execution: by); game.ReportNeedDelta(new("meadow", "tired", "wing", "strength", -90, 0, "game", "a long day"));
            void To(long until)
            {
                if (by == "sim") { Play(game, until); return; }
                for (long t = game.ReadAutonomy(new()).Tick + 1; t <= until; t++)
                {
                    Play(game, t); if (game.ReadAutonomy(new("wing")).Actor is { Waiting: true, Step: { } step }) game.RespondAutonomy(new("wing", step.Token, true));
                }
            }
            To(4); Require(Level(game, "strength") == 0 && Text(Knows(game, "dig")) == "1: food 50 strength -10", $"By {by}: {Level(game, "strength")} left, {Text(Knows(game, "dig"))}");
            game.ReportNeedDelta(new("meadow", "slept", "wing", "strength", 90, 4, "game", "a good night")); To(60);
            Require(Level(game, "strength") is 0 or 30 or 60 && Text(Knows(game, "dig")).EndsWith("strength -30", StringComparison.Ordinal), $"By {by}: {Level(game, "strength")} left, {Text(Knows(game, "dig"))}");
        }
        // They know what it costs them. Something else tires them out while they're at it, so this time they only feel what was left. That doesn't make them forget.
        using (var game = Meadow([new("dig", null, Food(50), new("strength", -30)) { Takes = 10 }], food: 20))
        {
            Play(game, 11); Require(Text(Knows(game, "dig")) == "1: food 50 strength -30", $"Setup: {Text(Knows(game, "dig"))}"); long now = 11;
            while (game.ReadAutonomy(new("wing")).Actor!.Step?.ActionId != "dig") Play(game, ++now);
            game.ReportNeedDelta(new("meadow", "noise", "wing", "strength", -55, now, "game", "a fright")); Play(game, now + 12);
            Require(Level(game, "strength") == 0 && Text(Knows(game, "dig")) == "2: food 50 strength -30", $"{Level(game, "strength")} left, {Text(Knows(game, "dig"))}");
        }
        // Whoever knows what it costs doesn't even begin, as always.
        using var knows = Meadow([new("dig", null, Food(50), new("strength", -30))], food: 20, learns: null); knows.ReportNeedDelta(new("meadow", "tired", "wing", "strength", -90, 0, "game", "a long day"));
        Require(Did(Play(knows, 40)).Length == 0 && Level(knows, "strength") == 10, "They know that they can't.");
    }

    // Whoever is nearly full can't tell how good it would have been. They don't forget what they once felt either.
    private static void NearlyFull()
    {
        using var game = Meadow([new("flower", null, Food(40))], food: 91, threshold: 100); Play(game, 3); Require(Text(Knows(game, "flower")).EndsWith("food 10", StringComparison.Ordinal), Text(Knows(game, "flower")));
        game.ReportNeedDelta(new("meadow", "storm", "wing", "food", -60, 3, "game", "a storm")); Play(game, 6); Require(Text(Knows(game, "flower")).EndsWith("food 40", StringComparison.Ordinal), Text(Knows(game, "flower")));
        Play(game, 60); Require(Level(game, "food") > 90 && Knows(game, "flower") is { Times: > 5 } f && f.Effects.Single().Delta == 40, Text(Knows(game, "flower")));
    }

    // They can tell from a part of the work what all of it does, and what the rest of it will do.
    private static void PartOfIt()
    {
        using var game = Meadow([new("graze", null, Food(60), new("strength", -20)) { Takes = 10, Parts = true }]); Play(game, 4); var step = game.ReadAutonomy(new("wing")).Actor!.Step!;
        Require(step.ActionId == "graze" && game.InterruptActivity(new("wing", step.Token, 4, "noise", "sim")), "Setup: a noise.");
        Require(Text(Knows(game, "graze")) == "1: food 60 strength -20" && Level(game, "strength") == 92, $"{Text(Knows(game, "graze"))}, {Level(game, "strength")}");
        Require(game.ContinueActivity(new("wing", step.Token, "resume")), "Setup: it's quiet again."); Play(game, 12);
        Require(Text(Knows(game, "graze")) == "2: food 60 strength -20" && Level(game, "strength") == 80, $"{Text(Knows(game, "graze"))}, {Level(game, "strength")}");
    }

    // It takes more out of them than they have, and a noise interrupts them halfway. They've nothing left, and know what they felt.
    private static void TooWeakAndInterrupted()
    {
        using var game = Meadow([new("graze", null, Food(60), new("strength", -20)) { Takes = 10, Parts = true }]); game.ReportNeedDelta(new("meadow", "tired", "wing", "strength", -92, 0, "game", "a long day")); Play(game, 5); var step = game.ReadAutonomy(new("wing")).Actor!.Step!;
        Require(step.ActionId == "graze" && game.InterruptActivity(new("wing", step.Token, 5, "noise", "sim")), "Setup: a noise."); Require(Text(Knows(game, "graze")) == "1: food 60 strength -16" && Level(game, "strength") == 0, $"{Text(Knows(game, "graze"))}, {Level(game, "strength")}");
    }

    // Whoever has found out what a work does sees the rest of it for what it is. Little is left to graze, so they take a berry first.
    private static void TheRestOfIt()
    {
        int seen = 0;
        for (int i = 0; i < 12; i++)
        {
            // They know the berry and the grass, and then berries grow again.
            string me = "wing" + i; using var game = Meadow([new("graze", null, Food(60)) { Takes = 10, Parts = true }, new("berry", null, Food(30)) { Units = 1 }], who: me); long now = 20; if (Did(Play(game, now), me) is not ["berry", "graze"]) continue;
            void Down(int level) => game.ReportNeedDelta(new("meadow", "hungry" + now, me, "food", level - Level(game, "food", me), now, "game", "hungry"));
            game.SupplyTarget(new("t-berry", "berry", 900, 2)); Down(5); Play(game, ++now); if (game.ReadAutonomy(new(me)).Actor!.Step is not { ActionId: "graze" } step) continue;
            Play(game, now += 8); Require(game.InterruptActivity(new(me, step.Token, 9, "noise", "sim")), "Setup: a noise."); Down(20); Require(game.ContinueActivity(new(me, step.Token, "resume")), "Setup: it's quiet again.");
            string[] did = Did(Play(game, now + 12), me); seen++; Require(did is ["berry", ..], $"Creature {i}: {string.Join(" ", did)}");
        }
        Require(seen > 5, $"Only {seen} of 12 graze again.");
    }

    // Two tiring things, and a flower. With nothing left to eat they no longer care that the flower could be tiring as well.
    private static void TiredAndHungry()
    {
        foreach (string[]? looks in new[] { null, new[] { "red" } })
            for (int i = 0; i < 20; i++)
            {
                string me = "wing" + i; using var game = Meadow([new("climb", looks, new NeedEffect("strength", -20)), new("dig", looks, new NeedEffect("strength", -20)), new("flower", looks, Food(60))], who: me);
                string[] did = Did(Play(game, 400), me); Require(did.Count(d => d == "flower") > 3, $"Creature {i}: {string.Join(" ", did)}, food {Level(game, "food", me)}");
            }
    }

    // They rest while they aren't tired, and taste a stone right after a meal. That doesn't tell them that it's good for nothing, because they couldn't have noticed. So they try it once more when they could.
    private static void NothingToNotice()
    {
        for (int i = 0; i < 20; i++)
        {
            string me = "wing" + i; using var game = Meadow([new("rest", null, new NeedEffect("strength", 40)), new("dig", null, Food(60), new NeedEffect("strength", -30))], who: me); var log = Play(game, 600); var rest = Knows(game, "rest", me);
            Require(log.Any(e => e.Kind == "completed" && e.Tick > 500) && rest?.Effects.Single() is { NeedId: "strength", Delta: >= 30 }, $"Creature {i}: {string.Join(" ", Did(log, me))}, {Text(rest)}");
        }
        for (int i = 0; i < 20; i++)
        {
            string me = "wing" + i; using var game = Meadow([new("stone", null), new("flower", null, Food(60))], who: me, food: 100, threshold: 100); var log = Play(game, 400); var stone = Knows(game, "stone", me);
            Require((stone?.Times ?? 0) <= 2 && Did(log, me).Count(d => d == "flower") > 5, $"Creature {i}: {string.Join(" ", Did(log, me))}");
        }
        // They know that it could be more, and hope for it. Once they've done it hungry, they know.
        using var full = Meadow([new("flower", null, Food(60))], food: 100, threshold: 100); Play(full, 5); Require(Knows(full, "flower") is { AtLeast: ["food", "strength"] } first && first.Effects.Sum(e => e.Delta) < 10, "Setup: nearly full. " + Text(Knows(full, "flower")));
        full.ReportNeedDelta(new("meadow", "run", "wing", "food", -70, full.ReadAutonomy(new()).Tick, "game", "a long flight")); Play(full, 8); Require(Knows(full, "flower") is { AtLeast: ["strength"] } && Text(Knows(full, "flower")).EndsWith("food 60", StringComparison.Ordinal), Text(Knows(full, "flower")));
    }

    // What somebody else wants of them isn't weighed by fear or hope. They set off for it and do it once they're there, or stay where they are.
    private static void WhatTheyPromise()
    {
        static EngineSession Yard(bool learns, string[] atHome, params (string Id, NeedEffect[] Does)[] things)
        {
            var game = EngineSession.Connect(World()); game.DefineNeed(new("food", 100, 0)); game.DefineNeed(new("strength", 100, 0));
            foreach (var (id, does) in things) { game.DefineResource(new(id, 1_000) { Looks = ["red"] }); game.DefineAction(new(id, 1, id, 1, 1, does)); game.SupplyTarget(new(id, id, 900, 1)); }
            game.SetupAutonomy(new([new("here", ["yard"], atHome), new("yard", ["here"], [.. things.Select(t => t.Id).Except(atHome)])], Retention: 5_000)); game.ReviseHabitat(new(1, "connect", "here", "yard", 5)); game.ReviseHabitat(new(2, "connect", "yard", "here", 5));
            return game;
        }
        static void Asks(EngineSession game, string what, int from, int to, int importance, int cost = 0, int every = 0, bool away = true)
        {
            game.SetCommitment(new("wing", what, "guild", 1, what, from, to, importance, what, EstimatedCost: cost, Period: every)); if (away) game.ReportDirection(new("wing", what, 1, 1, game.ReadAutonomy(new()).Tick, 300, "yard", what, "town", "reported"));
        }
        // Two red things have made them tired. The third is red as well.
        foreach (bool learns in new[] { true, false }) foreach (bool away in new[] { true, false }) foreach (int importance in new[] { 1, 100 })
        {
            using var game = Yard(learns, away ? ["climb", "dig"] : ["climb", "dig", "sing"], ("climb", [new("strength", -40)]), ("dig", [new("strength", -40)]), ("sing", [])); Join(game, "wing", food: 100, threshold: 50, learns: learns);
            Asks(game, "climb", 0, 10, 90, away: false); Play(game, 5); Asks(game, "dig", 5, 20, 90, away: false); Play(game, 10); Asks(game, "sing", 20, 40, importance, every: 40, away: away); var log = Play(game, 300);
            Require(Did(log).Count(d => d == "sing") == 7 && (!away || log.Count(e => e.Kind == "arrived") == 14), $"Learns: {learns}, away: {away}, {importance}: sings {Did(log).Count(d => d == "sing")} times on {log.Count(e => e.Kind == "arrived")} ways.");
        }
        // It would feed them, but they don't know that. So they don't set off for the one that's not worth it to them, whatever it does.
        foreach (int cost in new[] { 0, 200 }) foreach (NeedEffect[] does in new NeedEffect[][] { [], [Food(60)], [Food(-20)] })
        {
            using var game = Yard(true, [], ("try", does)); Join(game, "wing", food: 60, threshold: 20); Asks(game, "try", 0, 20, 1, cost, every: 40); var log = Play(game, 300); int ways = log.Count(e => e.Kind == "arrived"), done = Did(log).Length;
            // Once they know that it makes them hungry, it's not worth it any more.
            Require(ways == 2 * done && (cost > 0 ? done == 0 : does is [{ Delta: < 0 }] ? done == 1 : done >= 2), $"Costs {cost}, does {does.FirstOrDefault()?.Delta}: {ways} ways, {done} done.");
        }
    }

    // They're too weak for what they've begun, and don't know that. When a fire breaks out they stop at the next tick, however big the game's steps are.
    private static void FireWhileTheyreWeak()
    {
        var lives = new List<string>();
        foreach (int step in new[] { 1, 3, 7, 40 })
        {
            using var game = Meadow([new("graze", null, Food(20), new("strength", -40)) { Takes = 10, Parts = true }], food: 20); Require(game.ReviseHabitat(new(1, "add", "yard")) && game.ReviseHabitat(new(2, "connect", "here", "yard")) && game.ReviseHabitat(new(3, "connect", "yard", "here")), "Setup: a way out.");
            game.ReportNeedDelta(new("meadow", "blow", "wing", "strength", -98, 0, "game", "a blow")); game.AdvanceAutonomy(new(0, 256, 1)); Require(game.ReadAutonomy(new("wing")).Actor!.Step?.ActionId == "graze", "Setup: they graze.");
            game.ReportHazard(new("fire", "site", 100, "fire", 0, 60, 1, "watch", ["here"])); var log = Play(game, 40, step); lives.Add($"{log.First(e => e.Kind != "idle").Tick} {Text(Knows(game, "graze"))}");
        }
        Require(lives.Distinct().Count() == 1 && lives[0].StartsWith("1 ", StringComparison.Ordinal), string.Join(", ", lives));
    }

    // A share of the group's work takes until after they've promised to cook. Whether they begin with it depends on how important the promise is, and not on what cooking would do for them: they don't know that.
    private static void AShareBeforeAPromise()
    {
        var begins = new HashSet<string>();
        foreach (int importance in new[] { 10, 45, 55, 90 })
        {
            var lives = new List<string>();
            foreach (NeedEffect[] does in new NeedEffect[][] { [], [Food(60)], [new("strength", -60)] })
            {
                using var game = EngineSession.Connect(World() with { Judgment = "exact" }); game.DefineNeed(new("food", 100, 0, 10)); game.DefineNeed(new("strength", 100, 0)); foreach (var (id, takes, what) in new[] { ("raise", 10, Array.Empty<NeedEffect>()), ("cook", 1, does) }) { game.DefineResource(new(id, 1_000)); game.DefineAction(new(id, 1, id, 1, takes, what)); game.SupplyTarget(new(id, id, 900, 1)); }
                game.SetupAutonomy(new([new("here", ["wood"], ["raise"]) { Attributes = new() { ["places"] = 0 } }, new("wood", ["here"], ["cook"])], Retention: 5_000)); game.BindActor(new("wing", "wing", "creature", Affiliations: ["north"])); game.AddNeed(new("wing", "food", 80)); game.AddNeed(new("wing", "strength", 100)); game.EnrollActor(new("wing", "here", 50) { Learns = true });
                game.SetCommitment(new("wing", "word", "guild", 1, "cook", 8, 14, importance)); game.SetGroupPlan(new("north", 1, "here", [new("rest", "places", 60) { Enough = 9 }])); game.OfferProject(new("north", "more", 1, ["rest"]) { ActionId = "raise", TargetId = "raise", Within = 12 });
                lives.Add(string.Join(" ", Play(game, 30).Where(e => e.Kind == "completed").Take(1).Select(e => $"{e.Tick}{e.Step!.ActionId}")));
            }
            Require(lives.Distinct().Count() == 1, $"{importance}: {string.Join(", ", lives)}"); begins.Add(lives[0]);
        }
        Require(begins.Count > 1, "Setup: importance matters. " + string.Join(", ", begins));
    }

    // An offer doesn't tell them what it's good for.
    private static void WhatTheyreOffered()
    {
        foreach (string how in new[] { "right", "duty", "work" })
        {
            var answers = new List<string>();
            foreach (NeedEffect[] does in new NeedEffect[][] { [], [Food(60)], [Food(-60)] })
            {
                using var game = EngineSession.Connect(World()); game.DefineNeed(new("food", 100, 1)); game.DefineNeed(new("strength", 100, 0)); game.DefineResource(new("thing", 1_000)); game.DefineAction(new("try", 1, "thing", 1, 1, does) { AgreementOnly = true }); game.SupplyTarget(new("thing", "thing", 900, 1));
                game.SetupAutonomy(new([new("here", [], ["thing"])], Retention: 5_000)); Join(game, "wing"); Join(game, "bo"); game.ReportEntitlement(new("meadow", "card", "guild", 1, 0, 100, true, TargetId: "thing"));
                game.SubmitOffer(new("p", 1, "wing", "bo", "guild", 5, [how == "work" ? new OfferTerm("t", "try", 1, "thing", 2, 30) : how == "right" ? new OfferTerm("t") { ValidUntil = 60, Rights = [new LinkedRight("r", "card", 0, 60, ActionId: "try", Version: 1, TargetId: "thing")] } : new OfferTerm("t") { ValidUntil = 60, Duties = [new LinkedDuty("d", "try", 1, "thing", 2, 30)] }]));
                var answer = game.ConsiderOffer(new("p", 1, "wing", "guild")); answers.Add($"{answer.Decision} {answer.Reason}");
            }
            Require(answers.Distinct().Count() == 1, $"As a {how}: {string.Join(", ", answers)}");
        }
    }

    // They've eaten yellow things while they were rested, so they couldn't notice whether yellow is good against being tired. When they are, they'd as soon try another yellow thing as a blue one.
    private static void FullOfItDoesntCount()
    {
        int yellow = 0;
        for (int i = 0; i < 40; i++)
        {
            string me = "wing" + i; using var game = Meadow([new("sun", ["yellow"], Food(60)), new("lemon", ["yellow"], new NeedEffect("strength", 40)) { Units = 0 }, new("bell", ["blue"], new NeedEffect("strength", 40)) { Units = 0 }], who: me); Play(game, 200); Require(Knows(game, "sun", me) is { Times: > 2, AtLeast: ["strength"] }, "Setup: " + Text(Knows(game, "sun", me)));
            Require(game.ReviseHabitat(new(1, "detach", "here", "t-sun")), "Setup: no sun any more."); foreach (string id in new[] { "lemon", "bell" }) game.SupplyTarget(new("t-" + id, id, 900, 1)); game.ReportNeedDelta(new("meadow", "run", me, "strength", -90, 200, "game", "a long flight")); yellow += Did(Play(game, 260), me).First(d => d != "sun") == "lemon" ? 1 : 0;
        }
        Require(yellow is > 8 and < 32, $"{yellow} of 40 try the yellow one first.");
    }

    // They're hungry and a bit tired, but not so much that it bothers them. So they don't hope that something new is good for that too, and stay with what they know.
    private static void OnlyForWhatBothers()
    {
        for (int i = 0; i < 20; i++)
        {
            string me = "wing" + i; using var game = Meadow([new("flower", ["red"], Food(8)), new("stone", ["grey"]) { Units = 0 }], who: me, world: World() with { Judgment = "exact" }); game.ReportNeedDelta(new("meadow", "run", me, "strength", -24, 0, "game", "a long flight")); Play(game, 20); Require(Knows(game, "flower", me) is { Times: > 1 }, "Setup: they know the flower.");
            game.SupplyTarget(new("t-stone", "stone", 900, 1)); Require(!Did(Play(game, 60), me).Contains("stone"), $"Creature {i} tries the stone.");
        }
    }

    // They've been on the bed when they weren't tired, and they've been hurt by a thorn that's as brown. Now they've nothing to eat, and they're too weak to dig for something. The bed looks bad for food, but they still hope that it's good for their strength.
    private static void ABrownBedAndABrownThorn()
    {
        for (int i = 0; i < 20; i++)
        {
            string me = "wing" + i; using var game = Meadow([new("bed", ["brown"], new NeedEffect("strength", 40)), new("thorn", ["brown"], Food(-25)), new("dig", ["green"], Food(60), new("strength", -30))], who: me, food: 100, threshold: 60); int at = 0;
            foreach (string id in new[] { "bed", "thorn", "dig" }) { game.SetCommitment(new(me, "try-" + id, "guild", 1, id, at, at + 3, 90)); Play(game, at += 4); } Require(Knows(game, "bed", me) is { Effects: [], AtLeast: [.., "strength"] } && Knows(game, "thorn", me) != null && Knows(game, "dig", me) != null, "Setup: " + Text(Knows(game, "bed", me)));
            foreach (var (need, left) in new[] { ("food", 0), ("strength", 20) }) game.ReportNeedDelta(new("meadow", "bad-" + need, me, need, left - Level(game, need, me), at, "game", "a bad day")); var log = Play(game, 600); Require(log.Any(e => e.Kind == "completed" && e.Step!.ActionId == "dig" && e.Tick > 500), $"Creature {i}: {string.Join(" ", Did(log, me))}");
        }
    }

    // They've dug while they were full, so they know that it takes 30 strength, but not how filling it is. With nothing left to eat they dig if they have that much. With less they can't, just like somebody who knows it all.
    private static void WhatTheyKnowItCosts()
    {
        foreach (bool learns in new[] { true, false }) foreach (int left in new[] { 29, 30 })
        {
            using var game = Meadow([new("dig", null, Food(60), new("strength", -30))], food: 100, learns: learns); game.SetCommitment(new("wing", "try", "guild", 1, "dig", 0, 3, 90)); Play(game, 4);
            foreach (var (need, level) in new[] { ("food", 0), ("strength", left) }) game.ReportNeedDelta(new("meadow", "bad-" + need, "wing", need, level - Level(game, need), 4, "game", "a bad day"));
            string did = string.Join(" ", Did(Play(game, 60))); Require(did == (left < 30 ? "" : "dig"), $"{left} strength, learns {learns}: {did}");
        }
    }

    // The food is far away, and they get weaker on the way. They've dug there once while they were full, so they know that it takes strength, but not that it fills them. They have to rest until it's enough for when they get there. Wherever somebody who knows everything gets by, they do as well.
    private static void StrongEnoughOnArrival()
    {
        int fine = 0; for (int seed = 0; seed < 60; seed++)
        {
            var d = new Random(seed); int falls = d.Next(1, 4), far = d.Next(1, 7) * 5, takes = d.Next(2, 6) * 15, bed = d.Next(1, 5) * 5, bothers = d.Next(1, 20) * 5, start = d.Next(1, 11) * 10; var eats = new int[2];
            foreach (bool learns in new[] { false, true })
            {
                using var game = EngineSession.Connect(World() with { Judgment = "exact" }); game.DefineNeed(new("food", 100, 1)); game.DefineNeed(new("strength", 100, falls));
                foreach (var (id, does) in new (string, NeedEffect[])[] { ("bed", [new("strength", bed)]), ("dig", [Food(60), new("strength", -takes)]) }) { game.DefineResource(new(id, 1_000_000) { Looks = [id] }); game.DefineAction(new(id, 1, id, 1, 1, does)); game.SupplyTarget(new(id, id, 900_000, 1)); }
                game.SetupAutonomy(new([new("home", ["field"], ["bed"]), new("field", ["home"], ["dig"])], Retention: 5_000)); game.ReviseHabitat(new(1, "connect", "home", "field", far)); game.ReviseHabitat(new(2, "connect", "field", "home", far)); game.BindActor(new("wing", "wing", "creature")); foreach (string need in new[] { "food", "strength" }) game.AddNeed(new("wing", need, 100)); game.EnrollActor(new("wing", "home", bothers) { Learns = learns ? true : null });
                game.SetCommitment(new("wing", "see", "guild", 1, "dig", 0, 60, 90, "dig")); game.ReportDirection(new("wing", "see", 1, 1, 0, 60, "field", "dig", "town", "reported")); int t = 0; void Set(string need, int level) { if (Level(game, need) != level) game.ReportNeedDelta(new("meadow", $"{need}-{t}", "wing", need, level - Level(game, need), t, "game", "a day")); }
                while (t < 2 * far + 10) { Play(game, ++t); if (t <= far) { Set("food", 100); Set("strength", 100); } }
                Set("food", 0); Set("strength", start); eats[learns ? 1 : 0] = Play(game, t + 1_000).Count(e => e.Kind == "completed" && e.Step?.ActionId == "dig" && e.Tick > t + 500);
            }
            if (eats[0] > 0) { fine++; Require(eats[1] > 0, $"World {seed}: strength falls by {falls}, {far} ticks away, digging takes {takes}, the bed gives {bed}, they mind below {bothers}, begin with {start}. Whoever knows it all eats {eats[0]} times, and whoever finds out never."); }
        }
        Require(fine > 20, $"{fine} worlds to live in.");
    }

    // They only mind being weak below 5, so with 15 strength they have no reason to try out the bed. They know that digging fills them and takes 20. Now they've nothing left to eat, and want strength for that. With 30 they could dig, but it's hardly worth it to them without a bed. It's the same if they dug while they were full, so that they only know what it takes.
    private static void WhatItTakesToEat()
    {
        foreach (bool learns in new[] { true, false }) foreach (var (left, fills, ate) in new[] { (15, 60, 30), (30, 10, 30), (15, 60, 100) })
        {
            using var game = Meadow([new("dig", null, Food(fills), new("strength", -20)), new("bed", null, new NeedEffect("strength", 50))], food: 100, threshold: 5, learns: learns); int at = 0; void Set(string need, int level) { if (level != Level(game, need)) game.ReportNeedDelta(new("meadow", $"set-{need}-{at}", "wing", need, level - Level(game, need), at, "game", "a day")); }
            foreach (var (id, food) in new[] { ("bed", 100), ("dig", ate) }) { Set("food", food); Set("strength", 100); game.SetCommitment(new("wing", "try-" + id, "guild", 1, id, at, at + 3, 90)); Play(game, at += 4); }
            Set("food", 0); Set("strength", left); string[] did = Did(Play(game, at + 200)); int hungry = 0; for (int i = 1; i <= 100; i++) { Play(game, at + 200 + i); if (Level(game, "food") == 0) hungry++; }
            Require(did.Contains("bed") && did.Contains("dig") && hungry < 20, $"{left} strength, digging gives {fills}, dug with {ate} food, learns {learns}: hungry for {hungry} of 100 ticks, and did {string.Join(" ", did.Take(10))}");
        }
    }

    // The same the other way round, with needs that don't go down by themselves. They've napped while they were rested, so they only know that it takes joy, and sung while they were happy, so they only know that it isn't restful. Now they're worn out and haven't the joy for a nap.
    private static void WhatItTakesToRest()
    {
        using var game = EngineSession.Connect(World()); foreach (string need in new[] { "strength", "joy" }) game.DefineNeed(new(need, 100, 0));
        foreach (var (id, does) in new (string, NeedEffect[])[] { ("nap", [new("strength", 60), new("joy", -30)]), ("song", [new("joy", 50)]) }) { game.DefineResource(new(id, 1_000_000)); game.DefineAction(new(id, 1, id, 1, 1, does)); game.SupplyTarget(new("t-" + id, id, 900_000, 1)); }
        game.SetupAutonomy(new([new("here", [], ["t-nap", "t-song"])], Retention: 5_000)); game.BindActor(new("wing", "wing", "creature")); game.AddNeed(new("wing", "strength", 100)); game.AddNeed(new("wing", "joy", 100)); game.EnrollActor(new("wing", "here", 5) { Learns = true }); int at = 0;
        void Set(string need, int level) { if (level != Level(game, need)) game.ReportNeedDelta(new("meadow", $"{need}-{at}", "wing", need, level - Level(game, need), at, "game", "a day")); }
        foreach (var (id, strength) in new[] { ("song", 90), ("nap", 100) }) { Set("strength", strength); game.SetCommitment(new("wing", "try-" + id, "guild", 1, id, at, at + 3, 90)); Play(game, at += 4); }
        Set("strength", 0); Set("joy", 20); string did = string.Join(" ", Did(Play(game, at + 20)).Take(2)); Require(did == "song nap", did);
    }

    // Yellow things have been good to them, plain ones never did anything for them. With nothing left they still try the yellow one first.
    private static void TheBetterHope()
    {
        for (int i = 0; i < 20; i++)
        {
            string me = "wing" + i; using var game = Meadow([new("tulip", ["yellow"], Food(40)) { Units = 1 }, new("daisy", ["yellow"], Food(50)), new("clover", ["green"], Food(50))], who: me, food: 40); game.SetCommitment(new(me, "try", "guild", 1, "tulip", 0, 3, 90)); Play(game, 4);
            game.ReportNeedDelta(new("meadow", "bad", me, "food", -Level(game, "food", me), 4, "game", "a bad day")); string[] did = Did(Play(game, 40), me); Require(did.FirstOrDefault() == "daisy", $"Creature {i}: {string.Join(" ", did)}");
        }
    }

    // A red thorn has hurt them, and now they've nothing left to eat. Two stops away there's a red berry that they've never tried. They're always a little thirsty again when they're half way, there's some danger everywhere, or it's hard to get. None of that keeps them from trying it.
    private static void ThereIsNothingElse()
    {
        foreach (string what in new[] { "thirst", "danger", "cost" }) for (int i = 0; i < 6; i++)
        {
            string me = "wing" + i; using var game = EngineSession.Connect(World()); game.DefineNeed(new("food", 100, 1)); game.DefineNeed(new("water", 100, what == "thirst" ? 4 : 0)); int cost = what == "cost" ? 400 : 0;
            foreach (var (id, looks, does, dear) in new (string, string[]?, NeedEffect, int)[] { ("well", null, new("water", 60), 0), ("thorn", ["red"], new("water", -40), 0), ("berry", ["red"], Food(60), cost) }) { game.DefineResource(new(id, 1_000_000) { Looks = looks }); game.DefineAction(new(id, 1, id, 1, 1, [does], Cost: dear)); game.SupplyTarget(new("t-" + id, id, 900_000, 1)); }
            game.SetupAutonomy(new([new("home", ["yard"], ["t-well", "t-thorn"]), new("yard", ["home", "field"], []), new("field", ["yard"], ["t-berry"])], Retention: 5_000)); int map = 0; foreach (var (a, b) in new[] { ("home", "yard"), ("yard", "home"), ("yard", "field"), ("field", "yard") }) game.ReviseHabitat(new(++map, "connect", a, b, 7));
            game.BindActor(new(me, me, "creature")); game.AddNeed(new(me, "food", 100)); game.AddNeed(new(me, "water", 100)); game.EnrollActor(new(me, "home", 85) { Learns = true }); game.SetCommitment(new(me, "try", "guild", 1, "thorn", 0, 3, 90)); Play(game, 4);
            game.ReportNeedDelta(new("meadow", "bad", me, "food", -Level(game, "food", me), 4, "game", "a bad day")); if (what == "danger") game.ReportHazard(new("storm", "global", 5, "storm", 4, 1, "game"));
            string[] did = Did(Play(game, 400), me); Require(did.Contains("berry"), $"{what}, creature {i}: {string.Join(" ", did.Take(20))}");
        }
    }

    // Red things have cost them a lot of strength, blue ones less. With nothing left to eat they try a flower of one of these colors, and rather the blue one.
    private static void TheLesserEvil()
    {
        for (int i = 0; i < 20; i++)
        {
            string me = "wing" + i; using var game = Meadow([new("ember", ["red"], new NeedEffect("strength", -40)), new("sting", ["blue"], new NeedEffect("strength", -15)), new("poppy", ["red"], Food(50)), new("bell", ["blue"], Food(50))], who: me, food: 100); int at = 0;
            foreach (string id in new[] { "ember", "sting" }) { game.SetCommitment(new(me, "try-" + id, "guild", 1, id, at, at + 3, 90)); Play(game, at += 4); } game.ReportNeedDelta(new("meadow", "bad", me, "food", -Level(game, "food", me), at, "game", "a bad day")); game.ReportNeedDelta(new("meadow", "rest", me, "strength", 60 - Level(game, "strength", me), at, "game", "a nap"));
            string[] did = Did(Play(game, at + 40), me); Require(did.FirstOrDefault() == "bell", $"Creature {i}: {string.Join(" ", did)}");
        }
    }

    // Random meadows: a few things, some of which they've done while they were full, and then a bad day. Wherever somebody who knows everything gets by, whoever has to find out gets by as well, unless they've got into something that nobody gets out of. MEADOWS=0-3000 tells about each one in which they don't.
    private static void AnyMeadow()
    {
        var range = Environment.GetEnvironmentVariable("MEADOWS")?.Split('-').Select(int.Parse).ToArray() ?? [0, 150]; int fine = 0; var bad = new List<string>();
        for (int seed = range[0]; seed < range[1]; seed++)
        {
            var d = new Random(seed); string[] colors = ["red", "blue", "brown"]; int kinds = d.Next(1, 4);
            Thing[] things = [.. Enumerable.Range(0, d.Next(2, 7)).Select(i => new Thing("t" + i, d.Next(4) == 0 ? null : [colors[d.Next(kinds)]], [.. new[] { "food", "strength" }.Where(_ => d.Next(3) > 0).Select(n => new NeedEffect(n, (d.Next(2) == 0 ? 1 : -1) * d.Next(1, 9) * 10))]))];
            var tried = things.Where(_ => d.Next(2) == 0).Select(t => t.Id).ToArray(); int before = d.Next(70, 101), food = d.Next(3) * 10, strength = d.Next(5) * 10; string me = "wing" + seed; var starved = new int[2]; int left = 0, bothers = d.Next(1, 21) * 5;
            string did = ""; foreach (bool learns in new[] { false, true })
            {
                using var game = Meadow(things, who: me, food: 100, threshold: bothers, learns: learns); int at = 0; void Set(string need, int level) { if (level != Level(game, need, me)) game.ReportNeedDelta(new("meadow", $"set-{need}-{at}", me, need, level - Level(game, need, me), at, "game", "a day")); }
                foreach (string id in tried) { Set("food", before); Set("strength", 100); game.SetCommitment(new(me, "try-" + id, "guild", 1, id, at, at + 2, 100)); Play(game, at += 3); }
                Set("food", food); Set("strength", strength); var log = Play(game, at + 600); for (int i = 0; i < 100; i++) { Play(game, at + 601 + i); if (Level(game, "food", me) == 0) starved[learns ? 1 : 0]++; } did = string.Join(" ", Did(log, me).TakeLast(12)); left = Level(game, "strength", me);
            }
            // Bad luck can leave them where nobody could do anything any more.
            bool Lost() { using var game = Meadow(things, who: me, food: 0, threshold: bothers, learns: false); if (left < 100) game.ReportNeedDelta(new("meadow", "same", me, "strength", left - 100, 0, "game", "a day")); Play(game, 100); return Level(game, "food", me) == 0; }
            if (starved[0] < 20) { fine++; if (starved[1] > 60 && !Lost()) bad.Add($"{seed}: {string.Join(", ", things.Select(t => $"{t.Id} {string.Join("", t.Looks ?? ["plain"])}{string.Concat(t.Does.Select(e => $" {e.NeedId}{e.Delta:+0;-0}"))}"))}; did {string.Join(" ", tried)} at food {before}; then food {food} strength {strength}, bothered below {bothers}. Without knowing they're starving {starved[1]} of 100, with it {starved[0]}. {did}"); }
        }
        if (Environment.GetEnvironmentVariable("MEADOWS") != null) { Console.WriteLine($"{range[1] - range[0]} meadows, {fine} to live in, starved in {bad.Count}"); foreach (string b in bad) Console.WriteLine(b); return; }
        Require(fine > 40 && bad.Count == 0, $"{bad.Count} of {fine}: {string.Join(" / ", bad)}");
    }

    // The order takes more strength than they have, although they aren't tired enough to rest for their own sake. They try whether the bed helps. That's no different if they've nothing left to eat and can't do anything about it, because they lack the joy that baking takes. They've been to bed once while they weren't tired.
    private static void WhatAnOrderTakes()
    {
        foreach (bool learns in new[] { false, true }) foreach (bool starving in new[] { false, true })
        {
            using var game = Meadow([new("rest", null, new NeedEffect("strength", 40)), new("bake", null, Food(60), new("joy", -30))], food: 100, threshold: 40, learns: learns, execution: "host", joy: true); game.DefineProcedure(new("smith", 1, [new("forge", "raw", "done", 5, Effects: [new("strength", -70)])]));
            bool delivered = false; void Go(long from, long to)
            {
                for (long t = from; t <= to; t++)
                {
                    delivered |= Play(game, t).Any(e => e.Kind == "delivered"); if (game.ReadAutonomy(new("wing")).Actor is { Waiting: true, Step: { } step } && step.DueTick <= t) delivered |= game.RespondAutonomy(new("wing", step.Token, true) { Work = step.Work is { } w ? new(w.OrderId, w.SubjectId, w.Quantity, w.Output, "here", w.Source) : null }).Kind == "delivered";
                }
            }
            if (starving) { game.SetCommitment(new("wing", "try", "guild", 1, "bake", 0, 3, 90)); Go(1, 4); game.SetCommitment(new("wing", "try-rest", "guild", 1, "rest", 4, 7, 90)); Go(5, 8); Require(Level(game, "joy") == 70 && (!learns || game.ReadAutonomy(new("wing")).Actor!.Findings is [{ ActionId: "bake" }, { ActionId: "rest", Effects: [], AtLeast: ["strength"] }]), "Setup: they've baked, and rested while they weren't tired."); foreach (var (need, less) in new[] { ("food", Level(game, "food")), ("joy", 50) }) game.ReportNeedDelta(new("meadow", "bad-" + need, "wing", need, -less, 8, "game", "a bad day")); }
            int now = starving ? 8 : 0; game.ReportNeedDelta(new("meadow", "work", "wing", "strength", -50, now, "game", "a long day")); game.ReportFacility(new("wing", "here", "ops", 1, now, true, true, [])); game.OpenOrder(new("order", "wing", "iron", 1, "raw", "smith", 1, "done", "here", "ops", 1_000, Importance: 40, Source: "ops")); Go(now + 1, now + 60);
            Require(delivered, $"Learns: {learns}, starving: {starving}. They never deliver.");
        }
    }

    // The game makes the poppy out of something blue. What they've found out about the red one still counts for everything red.
    private static void RedWasGood()
    {
        for (int i = 0; i < 20; i++)
        {
            string me = "wing" + i; using var game = Meadow([new("poppy", ["red"], Food(40)) { Units = 1 }], who: me, threshold: 90); Play(game, 5); Require(Knows(game, "poppy", me)?.Like is ["red"], "Setup");
            int map = 0; foreach (var (id, look) in new[] { ("rose", "red"), ("bell", "blue") }) { game.DefineResource(new(id, 1_000) { Looks = [look] }); game.DefineAction(new(id, 1, id, 1, 1, [])); game.SupplyTarget(new("t-" + id, id, 900, 1)); game.ReviseHabitat(new(++map, "attach", "here", "t-" + id)); }
            game.DefineAction(new("poppy", 2, "bell", 1, 1, [Food(1)])); game.ReportNeedDelta(new("meadow", "hungry", me, "food", 50 - Level(game, "food", me), game.ReadAutonomy(new()).Tick, "game", "hungry"));
            string[] did = Did(Play(game, game.ReadAutonomy(new()).Tick + 6), me); Require(did[0] == "rose", $"Creature {i}: {string.Join(" ", did)}");
        }
    }

    // Everybody knows what both things do, and one of them is yellow. It counts the same whether they take it for a goal, in their free time or as the first of two steps.
    private static void LikingWhatALookPromises()
    {
        foreach (string way in new[] { "goal", "free", "steps" })
        {
            int liked = 0;
            for (int i = 0; i < 20; i++)
            {
                string me = "wing" + i; var free = way == "free"; using var game = EngineSession.Connect(World() with { Judgment = "exact", Enable = ["identity", "behavior", "deliberation"] }); foreach (var (need, falls) in new[] { ("food", 0), ("strength", 0), ("fame", 0) }) game.DefineNeed(new(need, 100, falls));
                var things = new List<string>(); void Add(string id, string look, params NeedEffect[] does) { things.Add(id); game.DefineResource(new(id, 1_000) { Looks = [look] }); game.DefineAction(new(id, 1, id, 1, 1, does) { Discretionary = free ? true : null }); game.SupplyTarget(new(id, id, 900, 1)); }
                // Without a liking, they'd take the first by its name.
                foreach (var (id, look) in new[] { ("a", "blue"), ("b", "yellow") }) if (way == "steps") Add(id, look, new NeedEffect("strength", id == "a" ? 40 : 30)); else Add(id, look, new NeedEffect("fame", 5));
                if (way == "steps") Add("dig", "grey", Food(60), new NeedEffect("strength", -30));
                game.SetupAutonomy(new([new("here", [], [.. things])], Retention: 5_000)); game.BindActor(new(me, me, "creature")); game.AddNeed(new(me, "food", way == "steps" ? 10 : 100)); game.AddNeed(new(me, "strength", way == "steps" ? 0 : 100)); game.AddNeed(new(me, "fame", 50));
                game.EnrollActor(new(me, "here", way == "goal" ? 1 : 40) { Discretionary = free ? new(true, SelfMaintenanceWeight: 60) : null }); Like(game, me, "yellow", 90); if (way == "goal") Require(game.SetAmbition(new(me, "fame", 1, 100, 5, Depth: 3) { Rivals = [] }), "Setup: a goal.");
                string[] did = Did(Play(game, 12), me); Require(did.Length > 0, $"{way}: they do nothing."); liked += did[0] == "b" ? 1 : 0;
            }
            Require(liked == 20, $"{way}: {liked} of 20 begin with what they like.");
        }
    }

    // What the game reads is its own.
    private static void OnlyACopy()
    {
        using var game = Meadow([new("sun", ["yellow"], Food(30))]); Play(game, 30); var sun = game.DescribeBehavior().Resources.Single(); sun.Looks![0] = "red"; var known = Knows(game, "sun")!; known.Like![0] = "red"; known.AtLeast![0] = "food";
        Require(game.DescribeBehavior().Resources.Single().Looks is ["yellow"] && Knows(game, "sun") is { Like: ["yellow"], AtLeast: ["strength"] }, "Changing an answer changes nothing in the game.");
    }

    // A stone does nothing for anybody. They can still have promised to polish it, right here or somewhere else, and whoever learns finds out that there's nothing in it for them.
    private static void DoesNothing()
    {
        foreach (bool learns in new[] { true, false })
            foreach (bool away in new[] { false, true })
            {
                using var game = EngineSession.Connect(World()); game.DefineNeed(new("food", 100, 1)); game.DefineNeed(new("strength", 100, 0)); game.DefineResource(new("stone", 1_000)); game.DefineAction(new("polish", 1, "stone", 1, 1, [])); game.SupplyTarget(new("stone", "stone", 900, 1));
                game.SetupAutonomy(new([new("here", ["yard"], away ? [] : ["stone"]), new("yard", ["here"], away ? ["stone"] : [])], Retention: 5_000) { AttributeCauses = true }); Join(game, "wing", food: 100, threshold: 20, learns: learns);
                for (int i = 0; i < 2; i++) { game.SetCommitment(new("wing", "job" + i, "guild", 1, "polish", 5 + 20 * i, 15 + 20 * i, 90, "stone")); if (away) game.ReportDirection(new("wing", "job" + i, 1, 1, 0, 15 + 20 * i, "yard", "stone", "town", "reported")); }
                string[] did = Did(Play(game, 40)); Require(did.SequenceEqual(["polish", "polish"]) && Text(Knows(game, "polish")) == (learns ? "2: " : "nothing"), $"Learns: {learns}, away: {away}. {string.Join(" ", did)}, {Text(Knows(game, "polish"))}");
            }
    }

    // If nothing helps, they try everything once, look everywhere and then leave it. They can't know whether there's something else, so it makes no difference if there is.
    private static void NothingHelps()
    {
        string? before = null;
        foreach (bool more in new[] { false, true })
        {
            using var game = EngineSession.Connect(World()); game.DefineNeed(new("food", 100, 1)); game.DefineNeed(new("strength", 100, 0)); string[] things = ["stone", "leaf", "bark"];
            foreach (string t in more ? [.. things, "honey"] : things) { game.DefineResource(new(t, 1_000)); game.DefineAction(new(t, 1, t, 1, 1, t == "honey" ? [Food(50)] : [])); }
            for (int i = 0; i < 6; i++) game.SupplyTarget(new("t" + i, things[i % 3], 900, 1));
            string[] sites = ["here", "s1", "s2", "s3", "s4", "s5"]; game.SetupAutonomy(new([.. sites.Select((s, i) => new Site(s, [.. sites.Where(o => o != s)], ["t" + i]))], Retention: 5_000)); Join(game, "wing");
            var log = Play(game, 300); string[] did = Did(log); string all = string.Join(" ", log.Select(e => $"{e.Tick}{e.Kind}{e.SiteId}"));
            Require(did.Order(StringComparer.Ordinal).SequenceEqual(["bark", "leaf", "stone"]), string.Join(" ", did)); Require(log.Where(e => e.Kind == "arrived").Select(e => e.SiteId).Distinct().Count() == 6 && log.Where(e => e.Kind == "arrived").Max(e => e.Tick) < 60, all); Require((before ??= all) == all, $"They know that there's honey.\n{before}\n{all}");
        }
    }

    // The same place, the same hunger. They don't all do the same thing at the same moment, and don't all find it at once.
    private static void ThirtyAlike()
    {
        using var game = Meadow([.. Enumerable.Range(0, 8).Select(i => new Thing("k" + i, null, i == 5 ? [Food(40)] : []))]); string[] who = [.. Enumerable.Range(0, 30).Select(i => "moth" + i)]; foreach (string w in who) Join(game, w);
        var log = Play(game, 80); int firsts = who.Select(w => Did(log, w)[0]).Distinct().Count(), tries = who.Select(w => Array.IndexOf(Did(log, w), "k5")).Distinct().Count();
        Require(who.All(w => Did(log, w).Contains("k5")) && firsts >= 6 && tries >= 5, $"{firsts} first tries, {tries} different numbers of tries.");
    }

    // The heart of it. Two worlds differ only in what one thing really does. Until somebody has done that, everything happens in exactly the same way in both.
    private static void NobodyTells()
    {
        int alike = 0, apart = 0;
        for (int seed = 0; seed < 300; seed++)
        {
            string[] a = Life(seed, null, out string odd), b = Life(seed, odd, out _); int split = Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(i => a[i] != b[i], -1);
            if (split < 0) { Require(a.Length == b.Length, $"World {seed}: one of them goes on longer."); alike++; continue; }
            apart++; Require(a[..split].Any(l => l.Contains("completed " + odd, StringComparison.Ordinal)), $"World {seed}: nobody has done {odd} yet, and still they know something about it.\n  {a[split]}\n  {b[split]}");
        }
        Require(apart > 100 && alike > 5, $"{apart} worlds went apart, {alike} didn't.");

        static string[] Life(int seed, string? changed, out string odd)
        {
            var dice = new Random(seed); using var game = EngineSession.Connect(World("life" + seed) with { Enable = seed % 2 == 0 ? ["identity", "behavior"] : ["identity", "behavior", "deliberation"] }); string[] needs = ["food", "strength", "fun"], looks = ["red", "blue", "cup", "ball"];
            foreach (string n in needs) game.DefineNeed(new(n, 100, dice.Next(3))); string[] kinds = [.. Enumerable.Range(0, 6).Select(i => "k" + i)]; odd = kinds[dice.Next(6)];
            foreach (string k in kinds)
            {
                NeedEffect[] Does() => [.. needs.Where(_ => dice.Next(3) == 0).Select(n => new NeedEffect(n, dice.Next(3) == 0 ? -dice.Next(1, 40) : dice.Next(1, 60)))];
                NeedEffect[] one = Does(), other = [new("food", dice.Next(20, 90))]; int takes = dice.Next(1, 5), cost = dice.Next(5); bool fun = dice.Next(4) == 0;
                game.DefineResource(new(k, 1_000) { Looks = dice.Next(3) == 0 ? null : [looks[dice.Next(2)], looks[2 + dice.Next(2)]] });
                game.DefineAction(new(k, 1, k, 1, takes, k == changed ? other : one, Cost: cost) { Discretionary = fun ? true : null });
            }
            string[] sites = ["here", "s1", "s2", "s3"]; int map = 0; var there = sites.Select(s => Enumerable.Range(0, dice.Next(1, 4)).Select(i => (Id: $"{s}-{i}", Kind: kinds[dice.Next(6)])).ToArray()).ToArray();
            foreach (var (id, kind) in there.SelectMany(t => t)) game.SupplyTarget(new(id, kind, dice.Next(1, 30), 1));
            game.SetupAutonomy(new([.. sites.Select((s, i) => new Site(s, [.. sites.Where(o => o != s)], [.. there[i].Select(t => t.Id)]))], Retention: 1_000) { AttributeCauses = seed % 5 == 0 ? true : null }); foreach (string s in sites) foreach (string o in sites) if (s != o) game.ReviseHabitat(new(++map, "connect", s, o, dice.Next(1, 9)));
            foreach (string w in new[] { "ada", "ben" })
            {
                game.BindActor(new(w, w, "creature")); foreach (string n in needs) game.AddNeed(new(w, n, dice.Next(100)));
                game.EnrollActor(new(w, "here", dice.Next(50, 100)) { Learns = true, Discretionary = dice.Next(2) == 0 ? new(true) : null });
                if (dice.Next(2) == 0) Like(game, w, "red", dice.Next(-60, 90));
            }
            if (seed % 3 == 0) game.ReportHazard(new("fire", "site", dice.Next(20, 90), "fire", 0, 120, 1, "watch", ["s2"]));
            return [.. Play(game, 150).Select(e => $"{e.Tick} {e.ActorId} {e.Kind} {e.Step?.ActionId} {e.SiteId} {e.Step?.Destination} {e.Step?.TargetId}")];
        }
    }

    // What's for their free time isn't known either. That's no reason not to do it, and they notice what it does.
    private static void InFreeTime()
    {
        foreach (bool learns in new[] { true, false })
        {
            using var game = Meadow([new("hum", null, Food(1)) { Fun = true }], food: 100, learns: learns, free: new(true, SelfMaintenanceWeight: 60)); string[] did = Did(Play(game, 20));
            Require(did.Length > 0, $"Learns: {learns}. They do something with their time."); if (learns) Require(Text(Knows(game, "hum")).EndsWith("food 1", StringComparison.Ordinal), Text(Knows(game, "hum")));
        }
    }

    // It takes more out of them than they have. Whoever knows that leaves it, right here or somewhere else. Whoever doesn't know tries it once.
    private static void TooTiredToDance()
    {
        foreach (bool learns in new[] { true, false })
            foreach (bool away in new[] { false, true })
            {
                // If it's away, they walk past it when they look for something to eat.
                using var game = EngineSession.Connect(World()); game.DefineNeed(new("food", 100, 0)); game.DefineNeed(new("strength", 100, 0)); game.DefineResource(new("floor", 1_000)); game.DefineAction(new("dance", 1, "floor", 1, 1, [new("strength", -30)]) { Discretionary = true }); game.SupplyTarget(new("floor", "floor", 900, 1));
                game.DefineResource(new("bread", 1_000)); game.DefineAction(new("eat", 1, "bread", 1, 1, [Food(90)])); game.SupplyTarget(new("bread", "bread", 900, 1));
                game.SetupAutonomy(new([new("here", ["yard"], []), new("yard", ["field", "here"], away ? ["floor"] : []), new("field", ["yard"], away ? ["bread"] : ["bread", "floor"])], Retention: 5_000)); game.ReviseHabitat(new(1, "connect", "here", "yard", 4)); game.ReviseHabitat(new(2, "connect", "field", "yard", 4));
                Join(game, "wing", food: 2, threshold: 5, learns: learns, free: new(true, SelfMaintenanceWeight: 60)); game.ReportNeedDelta(new("meadow", "tired", "wing", "strength", -90, 0, "game", "a long day")); string[] did = Did(Play(game, 300));
                Require(did.Count(d => d == "dance") == (learns ? 1 : 0) && did[0] == "eat", $"Learns: {learns}, away: {away}. {string.Join(" ", did)}"); if (learns) Require(Text(Knows(game, "dance")) == "1: strength -10", Text(Knows(game, "dance")));
            }
    }

    // If the game changes what an action does, they find that out anew.
    private static void NewVersion()
    {
        using var game = Meadow([new("well", null, Food(40)), new("moss", null, Food(10))]); Play(game, 60); Require(Knows(game, "well") is { Version: 1 }, "Setup: they know the well.");
        game.DefineAction(new("well", 2, "well", 1, 1, [Food(-10)])); var log = Did(Play(game, 200)); Require(log.Count(d => d == "well") <= 1 && log[^1] == "moss", string.Join(" ", log));
        var known = game.ReadAutonomy(new("wing")).Actor!.Findings!.Where(f => f.ActionId == "well").Select(f => $"{f.Version}: {f.Effects.Single().Delta}").ToArray(); Require(known.SequenceEqual(["1: 40", "2: -10"]) || known.SequenceEqual(["1: 40"]), string.Join(", ", known));
    }

    // They keep 64 things in mind and forget what they haven't done for longest.
    private static void Forgets()
    {
        using var game = Meadow([.. Enumerable.Range(0, 70).Select(i => new Thing($"k{i:00}", null))], food: 100, threshold: 100); string[] did = Did(Play(game, 200)); var known = game.ReadAutonomy(new("wing")).Actor!.Findings!;
        Require(did.Length > 70 && known.Length == 64 && known.Select(f => f.ActionId).SequenceEqual(did[^64..]), $"{did.Length} done, {known.Length} known.");
    }

    // The same creature lives the same life in steps of any size, on any budget, and when it's saved and opened in between.
    private static void SameLife(string directory)
    {
        Thing[] things = [new("stone", ["grey"]), new("lily", ["yellow", "cup"], Food(25)) { Units = 3 }, new("sun", ["yellow", "flat"], Food(45), new("strength", -7)), new("thorn", ["green", "cup"], Food(-15)), new("graze", ["green"], Food(20)) { Takes = 4, Parts = true }];
        string? told = null;
        foreach (var (step, budget, encoding, again) in new (int, int, string?, bool)[] { (1, 256, null, false), (7, 256, null, false), (200, 1, null, false), (1, 256, null, true), (3, 2, "br1", true), (5, 256, "br2", true) })
        {
            string slot = Path.Combine(directory, $"life-{step}-{budget}-{encoding}-{again}.sim"); var world = World(encoding: encoding); var log = new List<LifeEvent>(); var game = Meadow(things, likes: [("green", 30)], world: world, slot: slot);
            for (long t = 0; t < 200; t += again ? step : 200)
            {
                log.AddRange(Play(game, Math.Min(200, again ? t + step : 200), step, budget));
                if (again) { game.Save(); game.Dispose(); game = EngineSession.Connect(world, slot); }
            }
            string text = JsonSerializer.Serialize(log.Select(e => (e.Tick, e.Kind, e.Step?.ActionId).ToString())) + JsonSerializer.Serialize(game.ReadAutonomy(new("wing")).Actor!.Findings); game.Dispose();
            Require((told ??= text) == text, $"Steps of {step}, budget {budget}, {encoding ?? "plain"}, opened again: {again}\n{told}\n{text}");
        }
        Require(told!.Contains("\"Times\":", StringComparison.Ordinal), told);
    }

    // Whoever doesn't learn knows everything from the start, and their save says nothing about it.
    private static void WithoutIt(string directory)
    {
        string? before = null;
        foreach (bool? learns in new bool?[] { null, false })
        {
            string slot = Path.Combine(directory, $"knows-{learns}.sim"); using (var game = Meadow([new("stone", null), new("flower", [], Food(40)), new("thorn", null, Food(-15))], learns: learns, slot: slot))
            {
                Require(Did(Play(game, 100)) is { Length: > 1 } did && did.All(d => d == "flower"), "They go straight for the flower."); game.Save();
            }
            string save = SaveEdits.Read(slot).ToJsonString(); foreach (string word in new[] { "learns", "findings", "looks\":[" }) Require(!save.Contains(word, StringComparison.Ordinal), $"The save says {word}.");
            Require((before ??= save) == save, "False is the same as left out.");
        }
    }

    // A watched help deficit above the ordinary threshold still gives a learner hope to try an untried local remedy.
    private static void WatchedDeficitMakesHope()
    {
        foreach (bool watched in new[] { false, true })
        {
            using var game = EngineSession.Connect(World());
            game.DefineNeed(new("food", 100, 0));
            game.DefineNeed(new("strength", 100, 0));
            game.DefineResource(new("nectar", 1_000));
            game.DefineAction(new("nectar", 1, "nectar", 1, 1, [Food(30)]));
            game.SupplyTarget(new("flower", "nectar", 100, 1));
            game.SetupAutonomy(new([new("here", [], ["flower"])], Retention: 5_000));
            Join(game, "wing", food: 60, threshold: 40, learns: true);
            if (watched) game.SetHelpPolicy(new("wing", 1, 0, 50, "food", 80, 1, "aid", []));
            string[] did = Did(Play(game, 10));
            Require(watched ? did.Contains("nectar") : did.Length == 0,
                $"Watched={watched}: expected {(watched ? "nectar trial" : "no trial")}, got [{string.Join(", ", did)}].");
        }
    }

    private static void WrongCalls()
    {
        static void Refused(Action call, string why)
        {
            try { call(); } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { Require(e.Message.Contains(why, StringComparison.Ordinal), $"'{e.Message}' doesn't say '{why}'."); return; }
            throw new Exception($"Not refused: {why}");
        }
        using var game = Meadow([new("rose", ["red", "cup"], Food(40))]);
        Require(!game.EnrollActor(new("wing", "here", 75) { Learns = true }), "The same again."); Refused(() => game.EnrollActor(new("wing", "here", 75)), "Conflicting");
        // The order of looks doesn't matter. Anything else is another thing.
        Require(!game.DefineResource(new("rose", 1_000_000) { Looks = ["cup", "red"] }), "The same again."); Refused(() => game.DefineResource(new("rose", 1_000_000) { Looks = ["cup"] }), "Conflicting"); Refused(() => game.DefineResource(new("rose", 1_000_000)), "Conflicting");
        Refused(() => game.DefineResource(new("many", 5) { Looks = [.. Enumerable.Range(0, 9).Select(i => "l" + i)] }), "up to 8 looks"); Require(game.DefineResource(new("many", 5) { Looks = [.. Enumerable.Range(0, 8).Select(i => "l" + i)] }), "Eight are fine.");
        Refused(() => game.DefineResource(new("two", 5) { Looks = ["red", "red"] }), "there twice"); Refused(() => game.DefineResource(new("none", 5) { Looks = [""] }), "looks");
    }

    private static void BrokenSaves(string directory)
    {
        string slot = Path.Combine(directory, "broken.sim"); var world = World();
        using (var game = Meadow([new("stone", ["grey"]), new("sun", ["yellow"], Food(45), new("strength", -7))], likes: [("grey", 50)], world: world, slot: slot)) { Play(game, 60); Require(Knows(game, "stone") != null && Knows(game, "sun") is { Times: > 1 }, "Setup: they know both."); game.Save(); }
        static JsonNode Mind(JsonObject save) => save["behavior"]!["autonomy"]!["minds"]![0]!; static JsonNode Sun(JsonObject save) => Mind(save)["findings"]!.AsArray().Single(f => (string)f!["actionId"]! == "sun")!;
        void Refuse(Action<JsonObject> edit, string why = "Invalid saved findings.") => SaveEdits.Refuse(world, slot, why, edit);
        Refuse(x => Sun(x)["actionId"] = "moon"); Refuse(x => Sun(x)["version"] = 2); Refuse(x => Sun(x)["version"] = 0); Refuse(x => Sun(x)["times"] = 0); Refuse(x => Sun(x)["at"] = 61); Refuse(x => Sun(x)["at"] = -1); Refuse(x => Sun(x)["effects"]![0]!["needId"] = "sleep");
        Refuse(x => Sun(x)["effects"]![0]!["delta"] = 0); Refuse(x => Sun(x)["effects"]![0]!["delta"] = 10_001); Refuse(x => Sun(x)["effects"]!.AsArray().Add(Sun(x)["effects"]![0]!.DeepClone())); Refuse(x => Mind(x)["findings"] = new JsonArray());
        Refuse(x => Mind(x)["findings"]!.AsArray().Add(Sun(x).DeepClone())); Refuse(x => { var all = Mind(x)["findings"]!.AsArray(); var first = all[0]!; all.RemoveAt(0); all.Add(first); }); Refuse(x => { var p = Mind(x)["profile"]!.AsObject(); p.Remove("learns"); });
        Refuse(x => Mind(x)["profile"]!["learns"] = false, "Invalid way of learning.");
        foreach (string list in new[] { "atLeast", "like" })
        {
            Refuse(x => Sun(x)[list] = new JsonArray()); Refuse(x => Sun(x)[list] = new JsonArray("food", "food"));
        }
        Refuse(x => Sun(x)["atLeast"] = new JsonArray("sleep")); Refuse(x => Sun(x)["like"] = new JsonArray([.. Enumerable.Range(0, 10).Select(i => (JsonNode)("look" + i))]));
        // What's possible opens, and they go on by what it says.
        SaveEdits.Open(world, slot, x => Sun(x)["effects"]![0]!["delta"] = -45, game => Require(!Did(Play(game, 200)).Contains("sun"), "They go by what they believe, not by what's true."));
    }
}
