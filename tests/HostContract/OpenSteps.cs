#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// A step that nobody has answered yet must not hold back the folding of old map changes for the whole world, and it must end the same way
/// as in a world that keeps every change. When its actor is gone for good, the host can end it without a result (#482).
/// </summary>
internal static class OpenStepsContract
{
    private const string Reconcile = "Reconcile the pending operation with confirmed evidence before retiring.", BadTrips = "Invalid trip from before the folded changes.";
    private static readonly string?[] Encodings = [null, "br1", "br2"];

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    /// <summary>What a call answers, or why it was refused.</summary>
    private static string Answer(Func<object> call)
    {
        try { return Text(call()); }
        catch (ArgumentException ex) { return "refused: " + ex.Message; }
        catch (InvalidOperationException ex) { return "refused: " + ex.Message; }
    }

    private static string Text(object value) => JsonSerializer.Serialize(value, EngineSession.Json);

    private sealed class World : IDisposable
    {
        private readonly HostManifest manifest;
        private readonly string slot;
        internal EngineSession Game { get; private set; }
        internal int Revision { get; private set; }

        internal World(string root, string name, string? encoding, int? retain, Site[] sites, int actors)
        {
            slot = Path.Combine(root, $"steps-{name}-{encoding ?? "plain"}.sim");
            manifest = new(1, "steps", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
            {
                CheckpointEncoding = encoding,
                Compaction = encoding == "br2" ? new CompactionPolicy(8, 8, 8) { RetainHabitatChanges = retain } : null
            };
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("focus", 100, 1));
            Game.DefineNeed(new("warmth", 100, 0));
            Game.DefineResource(new("tool", 1_000));
            Game.DefineResource(new("log", 1_000));
            Game.DefineAction(new("craft", 1, "tool", 4, 4, [new("focus", 40)]) { Divisible = true });
            Game.DefineAction(new("burn", 1, "log", 3, 2, [new("warmth", 30)]));
            foreach (string bench in new[] { "bench", "desk" }) Game.SupplyTarget(new(bench, "tool", 1_000, 1));
            Game.SupplyTarget(new("stove", "log", 1_000, 1));
            Game.SetupAutonomy(new(sites, Execution: "host", Retention: 100_000));
            for (int i = 0; i < actors; i++)
            {
                Game.BindActor(new($"a{i}", $"a{i}", "worker"));
                Game.AddNeed(new($"a{i}", "focus", 30 + 5 * i));
                Game.AddNeed(new($"a{i}", "warmth", 60 - 5 * i));
                Game.EnrollActor(new($"a{i}", sites[i % sites.Length].SiteId, 80));
            }
        }

        internal Mind Mind(string actor) => Game.ReadAutonomy(new(actor)).Actor!;
        internal long Tick => Game.ReadAutonomy(new()).Tick;
        internal int Folded => Game.ReadStats().Epoch?.FoldedHabitatChanges ?? 0;
        internal TargetStock Stock(string target) => Game.ReadBehavior(new(TargetId: target)).Stock!;

        internal string Change(string kind, string site, string? other = null, int cost = 1)
        {
            string answer = Answer(() => Game.ReviseHabitat(new(Revision + 1, kind, site, other, cost)));
            if (answer == "true") Revision++;
            return answer;
        }

        /// <summary>Opens and closes a road that nobody uses.</summary>
        internal void ChangeUpTo(int revision)
        {
            while (Revision < revision)
            {
                string answer = Revision % 2 == 0 ? Change("disconnect", "attic", "cellar") : Change("connect", "attic", "cellar", 3);
                Require(answer == "true", $"Change {Revision + 1}: {answer}");
            }
        }

        internal string Advance(int ticks = 1)
        {
            var now = Game.ReadAutonomy(new());
            return Answer(() => Game.AdvanceAutonomy(new(now.Tick + ticks, 512, now.Batch + 1)));
        }

        internal string Reply(string actor, bool success, string? token = null) =>
            Answer(() => Game.RespondAutonomy(new(actor, token ?? Mind(actor).Step?.Token ?? new('0', 64), success)));

        internal string Stop(string actor, string site, string id, int? elapsed = null)
        {
            var mind = Mind(actor);
            return Answer(() => Game.StopJourney(new("steps", id, actor, 0, mind.Step?.Token ?? new('0', 64), mind.Place,
                mind.Step?.Destination ?? "none", site, Tick, Revision, "detour", elapsed)));
        }

        internal ActorLoss Loss(string actor, string? openStep = "unknown") => new("steps", $"loss-{actor}", actor, 1, 0, Tick, "lost") { OpenStep = openStep };

        internal JsonObject Saved()
        {
            Game.Save();
            return SaveEdits.Read(slot);
        }

        internal void Reopen()
        {
            Game.Save();
            Game.Dispose();
            Game = EngineSession.Connect(manifest, slot);
        }

        internal void Refuse(string reason, Action<JsonObject> autonomy)
        {
            Game.Save();
            SaveEdits.Refuse(manifest, slot, reason, save => autonomy(save["behavior"]!["autonomy"]!.AsObject()));
        }

        public void Dispose() => Game.Dispose();
    }

    private static readonly Site[] Town =
    [
        new("home", ["relay", "far"], []), new("relay", ["home", "far"], []), new("far", ["home", "relay"], ["bench"]),
        new("attic", ["cellar"], []), new("cellar", ["attic"], [])
    ];

    private static World Open(string root, string name, string? encoding = "br2", int? retain = 8, int actors = 1) =>
        new(root, name, encoding, retain, Town, actors);

    /// <summary>Runs until the actor is on their way to the bench.</summary>
    private static PendingStep Walk(World world, string actor = "a0")
    {
        for (int i = 0; i < 100; i++)
        {
            if (world.Mind(actor).Step is { ActionId: null, Destination: "far" } walk) return walk;
            Require(world.Mind(actor).Step == null, $"Setup: {actor} is doing something else: {world.Mind(actor).Step}");
            world.Advance();
        }
        throw new Exception($"Setup: {actor} never set out.");
    }

    /// <summary>Runs until the actor works at the bench.</summary>
    private static PendingStep Work(World world, string actor = "a0")
    {
        for (int i = 0; i < 100; i++)
        {
            var mind = world.Mind(actor);
            if (mind.Step is { ActionId: not null } work) return work;
            if (mind.Waiting) world.Reply(actor, true); else world.Advance();
        }
        throw new Exception($"Setup: {actor} never works.");
    }

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        Require(ModuleCatalog.Describe().Single(m => m.Id == "behavior") is { RetirementVersion: 2, HabitatCompactionVersion: 2 }, "A host must see what it can ask for.");
        CheckFarAway(root);
        CheckSlowRoad(root);
        CheckSameAnswers(root);
        CheckFullList(root);
        foreach (string? encoding in Encodings) CheckLost(root, encoding);
        CheckLostOnTheWay(root);
        CheckLostResuming(root);
        foreach (bool due in new[] { true, false }) CheckLostCarrier(root, due);
        foreach (bool due in new[] { true, false }) CheckLostClaimant(root, due);
        CheckEditedSaves(root);
        Console.WriteLine("PASS: OpenSteps (#482) an unanswered step holds back no map changes, ends as it would have, and can end with its lost actor.");
    }

    /// <summary>Someone far away answers after more changes than the engine keeps. That's fine for a trip, and for work whose target is still there.</summary>
    private static void CheckFarAway(string root)
    {
        const int many = 66_000;
        using (var world = Open(root, "far-trip", retain: 64))
        {
            world.ChangeUpTo(2);
            var walk = Walk(world);
            Require(walk.MapRevision == 2, "Setup: the trip must know its map.");
            world.ChangeUpTo(many / 2);
            Require(world.Folded > many / 2 - 400, $"A trip held the changes back: {world.Folded} of {world.Revision} are folded.");
            world.Reopen();
            Require(world.Folded == world.Revision - 64 && world.Mind("a0").Step == walk, "The trip must be the same after opening the save.");
            world.ChangeUpTo(many);
            world.Reopen();
            world.Advance();
            Require(world.Reply("a0", true, walk.Token).Contains("\"arrived\"") && world.Mind("a0").Place == "far", "They must arrive after all that time.");
            Require(Work(world) is { ActionId: "craft" }, "And then go on.");
        }
        foreach (bool gone in new[] { false, true })
            using (var world = Open(root, $"far-work-{gone}"))
            {
                world.ChangeUpTo(2);
                var work = Work(world);
                Require(world.Stock("bench").Reserved == 4 && work.MapRevision == 2, "Setup: the work must hold its tools.");
                // What happened to the target after they began still counts, even when it's back.
                if (gone) Require(world.Change("detach", "far", "bench") == "true" && world.Change("attach", "far", "bench") == "true", "Setup.");
                world.ChangeUpTo(gone ? 1_000 : many);
                world.Reopen();
                Require(world.Folded == world.Revision - 8 && world.Mind("a0").Step == work, "The work must be the same after opening the save.");
                world.Advance(4);
                string answer = world.Reply("a0", true, work.Token);
                var stock = world.Stock("bench");
                Require(gone ? answer.StartsWith("refused: ") && stock is { Units: 1_000, Reserved: 4 } : answer.Contains("\"completed\"") && stock is { Units: 996, Reserved: 0 },
                    $"Target {(gone ? "gone in between" : "there all the time")}: {answer}, {stock}.");
                if (gone) Require(!world.Reply("a0", false, work.Token).StartsWith("refused") && world.Stock("bench") is { Units: 1_000, Reserved: 0 }, "Saying it failed must free the tools.");
            }
    }

    /// <summary>A stop may not say that someone was under way for longer than they were. The road can have any length by then.</summary>
    private static void CheckSlowRoad(string root)
    {
        foreach (string? encoding in Encodings)
        foreach (int now in new[] { 1, 90 })
        foreach (bool reopened in new[] { false, true })
        {
            using var world = Open(root, $"slow-{now}-{reopened}", encoding);
            foreach (var (from, to) in new[] { ("home", "far"), ("home", "relay"), ("relay", "far") }) Require(world.Change("connect", from, to, 40) == "true", "Setup.");
            // On the second trip, from where they stopped, nothing may be left of the first.
            foreach (var (from, by, ticks) in new[] { ("home", "relay", 40), ("relay", "home", 55) })
            {
                if (from == "relay") foreach (string to in new[] { "far", "home" }) Require(world.Change("connect", "relay", to, ticks) == "true", "Setup.");
                var walk = Walk(world);
                long left = walk.DueTick - ticks;
                Require(world.Mind("a0").Place == from && left >= 0 && left <= world.Tick, $"Setup: the trip can't have begun at {left}.");
                Require(world.Change("connect", from, "far", now) == "true", "Setup.");
                for (int round = 0; round < 3; round++)
                {
                    world.ChangeUpTo(world.Revision + 300);
                    if (reopened) world.Reopen();
                }
                Require(world.Folded > (encoding == "br2" ? walk.MapRevision : -1), "Setup: the map of the trip must be gone.");
                world.Advance(10);
                int most = (int)(world.Tick - left);
                string late = world.Stop("a0", by, $"at-{by}", elapsed: most + 1), right = world.Stop("a0", by, $"at-{by}", elapsed: most);
                Require(late == "refused: Inconsistent elapsed travel." && right == "true", $"From {from}, {now} ticks now, {encoding}: {late}, {right}.");
                if (reopened) world.Reopen();
                Require(world.Mind("a0").Place == by, "They must have stopped.");
            }
            world.Reopen();
        }
        // Whoever learns how long their ways take has the time in the step. Then the map needs to remember nothing.
        using var learner = Open(root, "slow-learner");
        Require(learner.Change("connect", "home", "far", 40) == "true" && learner.Change("connect", "home", "relay", 40) == "true" &&
            learner.Game.SetRouteLearning(new("a0", 1, "walk")), "Setup.");
        Require(Walk(learner).TravelTicks == 40, "Setup: the step must know its time.");
        learner.ChangeUpTo(300);
        var folded = learner.Saved()["behavior"]!["autonomy"]!["foldedMap"]!.AsObject();
        Require((int)folded["foldedThroughRevision"]! == 292 && !folded.ContainsKey("trips"), "There's nothing to remember.");
        learner.Refuse(BadTrips, a => a["foldedMap"]!["trips"] = new JsonArray());
        learner.Refuse(BadTrips, a => a["foldedMap"]!["trips"] = new JsonArray(new JsonObject { ["actorId"] = "a0", ["ticks"] = 40 }));
    }

    /// <summary>Whatever happens to a map, every answer must be the one that a world gives that keeps all its changes.</summary>
    private static void CheckSameAnswers(string root)
    {
        var seen = new Dictionary<string, int>();
        for (int seed = 1; seed <= 24; seed++)
        {
            var random = new Random(seed);
            string[] places = ["p0", "p1", "p2", "p3", "p4"];
            Site[] sites = [.. places.Select((p, i) => new Site(p, [places[(i + 1) % 5], places[(i + 2) % 5]], i switch { 0 => ["bench"], 2 => ["stove"], 3 => ["desk"], _ => [] })),
                new("attic", ["cellar"], []), new("cellar", ["attic"], [])];
            using World kept = new(root, $"kept{seed}", null, null, sites, 4), folding = new(root, $"folding{seed}", "br2", seed % 3, sites, 4),
                reopened = new(root, $"reopened{seed}", "br2", seed % 5, sites, 4);
            World[] all = [kept, folding, reopened];
            void All(string what, Func<World, string> act)
            {
                string expected = act(kept);
                foreach (var world in all.Skip(1))
                {
                    string got = act(world);
                    Require(got == expected, $"Seed {seed}, {what}: {got} instead of {expected}.");
                }
                string key = $"{what.Split(' ')[0]} {(expected.StartsWith("refused") ? "refused" : "ok")}";
                seen[key] = seen.GetValueOrDefault(key) + 1;
            }
            for (int step = 0; step < 400; step++)
            {
                string actor = $"a{random.Next(4)}", from = places[random.Next(5)], to = places[random.Next(5)];
                var mind = kept.Mind(actor);
                bool old = mind.Step?.MapRevision is int began && began < folding.Folded;
                switch (random.Next(12))
                {
                    case 0 or 1 or 2:
                        int cost = random.Next(3) == 0 ? 1 : random.Next(2, 12);
                        All("connect", w => w.Change("connect", from, to, cost));
                        break;
                    case 3: All("disconnect", w => w.Change("disconnect", from, to)); break;
                    case 4:
                        string target = new[] { "bench", "stove", "desk" }[random.Next(3)];
                        if (random.Next(3) == 0) foreach (string place in places) All("detach", w => w.Change("detach", place, target));
                        else All("attach", w => w.Change("attach", from, target));
                        break;
                    case 5 or 6 or 7:
                        int ticks = random.Next(1, 5);
                        All("advance", w => w.Advance(ticks));
                        break;
                    case 8:
                        bool success = random.Next(4) > 0;
                        All(old ? $"reply-old-{success}" : $"reply-{success}", w => w.Reply(actor, success));
                        break;
                    case 9 or 10:
                        int? elapsed = random.Next(3) == 0 ? null : random.Next(1, 12);
                        All(old ? "stop-old" : "stop", w => w.Stop(actor, to, $"stop{step}", elapsed));
                        break;
                    default:
                        if (step < 300) break;
                        All(old ? "lost-old" : "lost", w => Answer(() => w.Game.RetireActor(w.Loss(actor))));
                        break;
                }
                // So much happens elsewhere that even a world that is never opened again folds.
                if (random.Next(25) == 0)
                    for (int i = 0; i < 150; i++)
                        foreach (var world in all) Require(world.Change("disconnect", "attic", "cellar") == "true" && world.Change("connect", "attic", "cellar", 2) == "true", "Setup.");
                if (random.Next(15) == 0) reopened.Reopen();
                if (step % 5 == 0)
                {
                    All("state", w => string.Join('\n', Enumerable.Range(0, 4).Select(i => Text(w.Mind($"a{i}")))) +
                        string.Join('\n', new[] { "bench", "stove", "desk" }.Select(t => Text(w.Stock(t)))) + Text(w.Game.ReadAutonomy(new())));
                }
            }
            foreach (var world in all) world.Reopen();
            All("end", w => string.Join('\n', Enumerable.Range(0, 4).Select(i => Text(w.Mind($"a{i}")))));
        }
        foreach (string key in new[] { "stop-old ok", "stop-old refused", "reply-old-True ok", "reply-old-False ok", "lost-old ok", "stop ok", "detach ok", "attach ok" })
            Require(seen.GetValueOrDefault(key) >= 15, $"Setup: '{key}' happened {seen.GetValueOrDefault(key)} times: {string.Join(", ", seen)}.");
    }

    /// <summary>A world that keeps all changes says that its list is full. Before, it gave the answer to a wrong number.</summary>
    private static void CheckFullList(string root)
    {
        using var world = Open(root, "full", retain: null);
        world.ChangeUpTo(65_536);
        string full = world.Change("connect", "home", "far", 2), wrong = Answer(() => world.Game.ReviseHabitat(new(world.Revision + 2, "connect", "home", "far")));
        Require(full == "refused: The limit 'habitatChanges' is reached: 65536. Set compaction.retainHabitatChanges below 65536 to go on." && wrong == "refused: Invalid habitat revision.", $"{full} {wrong}");
        using var most = Open(root, "nearly-all", retain: 65_535);
        most.ChangeUpTo(65_540);
        // The newest change goes in after the folding, so one more than it keeps is there until the next one.
        Require(most.Folded == 4, $"Even the largest list that folds must make room, folded {most.Folded}.");
    }

    /// <summary>Two work at the bench, or are on their way there, when one of them is lost.</summary>
    private static void CheckLost(string root, string? encoding)
    {
        foreach (bool works in new[] { true, false })
        foreach (bool due in new[] { true, false })
        foreach (bool old in new[] { true, false })
        {
            using var world = Open(root, $"lost-{works}-{due}-{old}", encoding, actors: 1);
            foreach (string to in new[] { "far", "relay" }) Require(world.Change("connect", "home", to, 5) == "true", "Setup.");
            var step = works ? Work(world) : Walk(world);
            if (due) world.Advance((int)(step.DueTick - world.Tick));
            Require(world.Mind("a0").Waiting == due, "Setup: the step must be " + (due ? "due." : "open."));
            if (old) world.ChangeUpTo(400);
            world.Reopen();
            int held = works ? 4 : 0;
            Require(world.Stock("bench").Reserved == held, "Setup.");

            string before = Text(world.Saved()["behavior"]!);
            void Refused(string expected, ActorLoss loss)
            {
                string answer = Answer(() => world.Game.RetireActor(loss));
                Require(answer == "refused: " + expected && Text(world.Saved()["behavior"]!) == before, $"Expected '{expected}' and no change, got '{answer}'.");
            }
            Refused(Reconcile, world.Loss("a0", null));
            foreach (string wrong in new[] { "", "done", "Unknown" })
                Refused("The open step of a lost actor can only end as unknown. If you know the result, answer it first.", world.Loss("a0", wrong));
            Refused("Stale or repeated loss.", world.Loss("a0") with { Tick = world.Tick + 1 });

            var loss = world.Loss("a0");
            long tick = world.Tick;
            Require(world.Game.RetireActor(loss), "One call must be enough.");
            for (int open = 0; open < 2; open++)
            {
                var mind = world.Mind("a0");
                Require(mind is { Step: null, Waiting: false, LastReceipt: null } && mind.RetiredAt == tick && mind.Terminal!.Loss == loss &&
                    mind.LastResult == new LifeEvent("a0", tick, "unknown", works ? "far" : "home", step), $"The record must say what was open: {Text(mind)}");
                Require(world.Stock("bench") is { Units: 1_000, Reserved: 0 }, $"Nothing is used up, and nothing is held: {world.Stock("bench")}");
                var all = world.Game.ReadBehavior(new("a0"));
                Require(all.Pending == 0 && all.Levels!.All(l => l.Level <= 60) && world.Game.ReadAutonomy(new()).Waiting == 0 && (!works || all.LastDecision!.State == "cancelled"),
                    $"Nothing may count as done: {Text(all)}");
                Require(!world.Game.RetireActor(loss), "Repeating the loss must do nothing.");
                Require(Answer(() => world.Game.RetireActor(loss with { OpenStep = null })) == "refused: Conflicting terminal event.", "Another loss took the same ID.");
                Require(world.Reply("a0", true, step.Token).StartsWith("refused: "), "Nobody can answer for them any more.");
                // The rule isn't in use any more, so it can change.
                world.Game.DefineAction(new("craft", 2, "tool", 4, 4, [new("focus", 44)]) { Divisible = true });
                world.Reopen();
            }
            // And there's work for the next one.
            world.Game.BindActor(new("a1", "a1", "worker"));
            world.Game.AddNeed(new("a1", "focus", 20));
            world.Game.EnrollActor(new("a1", "home", 80));
            Require(Work(world, "a1").ActionId == "craft", "The next one must be able to work.");
            world.Reopen();
        }
        using var idle = Open(root, "lost-idle", encoding);
        Require(idle.Mind("a0").Step == null && idle.Game.RetireActor(idle.Loss("a0")), "Someone without a step can be lost the same way.");
        idle.Reopen();
        Require(idle.Mind("a0") is { LastResult: null, Terminal.Loss.OpenStep: "unknown" }, "There was nothing to end.");
    }

    /// <summary>Someone has put their work down, and is lost on the way back to it. Or before they set out.</summary>
    private static void CheckLostOnTheWay(string root)
    {
        foreach (string state in new[] { "paused", "ready" })
        {
            using var world = Open(root, $"pause-{state}");
            var work = Work(world);
            world.Advance(2);
            Require(world.Game.InterruptActivity(new("a0", work.Token, 2, "rain", "host")), "Setup: the work was not put down.");
            if (state == "ready") Require(world.Game.ContinueActivity(new("a0", work.Token, "resume")), "Setup: the work can't go on.");
            Require(world.Mind("a0") is { Step: null } mind && mind.Progress!.State == state && world.Stock("bench") is { Units: 998, Reserved: 0 }, "Setup.");
            Require(Answer(() => world.Game.RetireActor(world.Loss("a0", null))) == "refused: " + Reconcile, "Without saying so, the paused work must refuse the loss.");
            Require(world.Game.RetireActor(world.Loss("a0")), "The paused work must end with them.");
            world.Reopen();
            Require(world.Mind("a0").Progress is { State: "abandoned", Completed: 2, Consumed: 2 } && world.Mind("a0").LastResult!.Kind == "interrupted" &&
                world.Stock("bench") is { Units: 998, Reserved: 0 }, "What they did before stays.");
        }
    }

    private static void CheckLostResuming(string root)
    {
        using var world = Open(root, "resuming");
        var work = Work(world);
        world.Advance(2);
        Require(world.Game.InterruptActivity(new("a0", work.Token, 2, "rain", "host")) && world.Game.ContinueActivity(new("a0", work.Token, "resume")), "Setup.");
        var rest = Work(world);
        Require(world.Mind("a0").Progress!.State == "resuming" && world.Stock("bench") is { Units: 998, Reserved: 2 }, "Setup: they must be working on the rest.");
        Require(world.Game.RetireActor(world.Loss("a0")), "One call must be enough.");
        world.Reopen();
        Require(world.Mind("a0") is { Progress: { State: "abandoned", Completed: 2 }, LastResult: { Kind: "unknown" } last } && last.Step == rest &&
            world.Stock("bench") is { Units: 998, Reserved: 0 }, "Only the first half was used up.");
    }

    /// <summary>Someone is lost while they carry finished goods to the depot. The answers must lead the host to the end.</summary>
    private static void CheckLostCarrier(string root, bool due)
    {
        var manifest = new HostManifest(1, "steps", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
        using var game = EngineSession.Connect(manifest, Path.Combine(root, $"carrier-{due}.sim"));
        game.DefineNeed(new("rest", 100, 0));
        game.SetupAutonomy(new([new("shop", ["depot"], []), new("depot", ["shop"], [])], Execution: "host"));
        game.ReviseHabitat(new(1, "connect", "shop", "depot", 9));
        game.DefineProcedure(new("job", 1, [new Operation("cut", "raw", "done", 1)]));
        game.BindActor(new("a0", "a0", "worker"));
        game.AddNeed(new("a0", "rest", 100));
        game.EnrollActor(new("a0", "shop"));
        game.ReportFacility(new("a0", "shop", "boss", 1, 0, true, false, []));
        game.ReportFacility(new("a0", "depot", "boss", 1, 0, true, true, []));
        game.OpenOrder(new("order", "a0", "chair", 1, "raw", "job", 1, "done", "depot", "boss", 900, Source: "boss"));
        Mind Carrier() => game.ReadAutonomy(new("a0")).Actor!;
        long Tick() => game.ReadAutonomy(new()).Tick;
        void Advance() => game.AdvanceAutonomy(new(Tick() + 1, 64, game.ReadAutonomy(new()).Batch + 1));
        for (int i = 0; i < 30 && Carrier().Step is not { Work: null, Destination: "depot" }; i++)
        {
            if (Carrier() is { Waiting: true, Step: { } work })
                game.RespondAutonomy(new("a0", work.Token, true) { Work = new("order", "chair", 1, "done", "shop", "boss") });
            Advance();
        }
        var trip = Carrier().Step!;
        Require(trip is { Work: null, Destination: "depot" }, "Setup: they must be on the way with the chair.");
        while (due && !Carrier().Waiting) Advance();
        string Lost() => Answer(() => game.RetireActor(new("steps", "loss", "a0", 1, 0, Tick(), "lost") { OpenStep = "unknown" }));
        string Return() => Answer(() => game.ReturnOrder(new("order", "a0", "boss", 0, "shop", "chair", 1, "done")));
        Require(Lost() == "refused: End the open step first: cancelStep, or an answer once it is due. Then resolve what the actor still holds.", Lost());
        Require(Return().StartsWith("refused: "), "Setup: the goods can't be settled while the trip is open.");
        if (due) game.RespondAutonomy(new("a0", trip.Token, false));
        else game.CancelStep(new("a0", trip.Token, Tick(), "accident", "lost"));
        Require(Lost() == "refused: Resolve partial order custody before retiring.", Lost());
        Require(Return() == "true" && Lost() == "true", $"Now the chair is settled and they can go: {Lost()}");
    }

    /// <summary>Someone took a job, and is lost on the way to the workshop. They never began, so somebody else can have it.</summary>
    private static void CheckLostClaimant(string root, bool due)
    {
        using var world = Open(root, $"claimant-{due}");
        world.Game.DefineProcedure(new("job", 1, [new Operation("cut", "raw", "done", 1, Tool: "saw")]));
        world.Game.PostShortageOrder(new("ticket", "order", "chair", 1, "raw", "job", 1, "done", "relay", "boss", 900));
        Require(world.Game.ClaimShortageOrder(new("ticket", "a0", "boss", 1, world.Tick)), "Setup: a0 must have the job.");
        foreach (string site in new[] { "home", "far", "relay" })
            world.Game.ReportFacility(new("a0", site, "boss", 1, world.Tick, true, site == "relay", site == "far" ? ["saw"] : []));
        var step = Walk(world);
        while (due && !world.Mind("a0").Waiting) world.Advance();
        ShortageTicketView Ticket() => world.Game.ShortageStatus(new("ticket")).Tickets.Single();
        Require(step is { Work: null, Cargo: not null } && Ticket() is { Status: "claimed", Claimant: "a0" }, $"Setup: {step} {Ticket()}");
        Require(world.Game.RetireActor(world.Loss("a0")), "They hold nothing that would have to be settled.");
        for (int open = 0; open < 2; open++)
        {
            Require(Ticket() is { Status: "open", Claimant: null }, $"The job must be free again: {Ticket()}");
            world.Reopen();
        }
    }

    private static void CheckEditedSaves(string root)
    {
        using var world = new World(root, "edited", "br2", 4, Town, 3);
        foreach (string to in new[] { "far", "relay" }) Require(world.Change("connect", "home", to, 30) == "true", "Setup.");
        var walk = Walk(world);
        world.ChangeUpTo(50);
        world.Advance(3);
        var trips = world.Saved()["behavior"]!["autonomy"]!["foldedMap"]!["trips"]!.AsArray();
        Require(trips.Select(t => (string)t!["actorId"]!).SequenceEqual(trips.Select(t => (string)t!["actorId"]!).Order(StringComparer.Ordinal)) &&
            (int)trips.Single(t => (string)t!["actorId"]! == "a0")!["ticks"]! == 30, $"Setup: {trips.ToJsonString()}");
        static JsonArray Trips(JsonObject autonomy) => autonomy["foldedMap"]!["trips"]!.AsArray();
        static JsonNode First(JsonObject autonomy) => Trips(autonomy).Single(t => (string)t!["actorId"]! == "a0")!;
        world.Refuse(BadTrips, a => a["foldedMap"]!.AsObject().Remove("trips"));
        world.Refuse(BadTrips, a => Trips(a).Clear());
        world.Refuse(BadTrips, a => Trips(a).Remove(First(a)));
        world.Refuse(BadTrips, a => Trips(a).Add(First(a).DeepClone()));
        world.Refuse("A row is empty.", a => Trips(a).Add((JsonNode?)null));
        world.Refuse(BadTrips, a => First(a)["actorId"] = "nobody");
        long started = walk.DueTick - 30;
        // They can't have left before the beginning or after now.
        foreach (long ticks in new[] { 0, -1, 10_001, walk.DueTick + 1, walk.DueTick - world.Tick - 1 }) world.Refuse(BadTrips, a => First(a)["ticks"] = ticks);
        world.Refuse("actorId", a => First(a)["actorId"] = null);
        world.Refuse("speed", a => First(a)["speed"] = 1);
        Require(started >= 0, "Setup.");
        // Now everyone has been due for a while.
        world.Advance(40);
        Require(world.Mind("a0") is { Waiting: true } late && late.Step == walk, "Setup.");
        world.Saved();
        foreach (long ticks in new[] { 0, -1 }) world.Refuse(BadTrips, a => First(a)["ticks"] = ticks);

        // Nobody who is still there has a step that ended as unknown, and nobody's lost step can be swapped.
        Require(world.Game.RetireActor(world.Loss("a0")), "Setup.");
        static JsonObject Of(JsonObject autonomy, string actor) => autonomy["minds"]!.AsArray().Single(m => (string)m!["profile"]!["actorId"]! == actor)!.AsObject();
        Require(world.Saved()["behavior"]!["autonomy"]!["foldedMap"]!["trips"]?.AsArray().Any(t => (string)t!["actorId"]! == "a0") != true, "A lost actor isn't under way.");
        world.Refuse("Invalid unknown result.", a => Of(a, "a1")["lastResult"] = Of(a, "a0")["lastResult"]!.DeepClone());
        world.Refuse("Invalid unknown result.", a => Of(a, "a0")["terminal"]!["loss"]!.AsObject().Remove("openStep"));
        world.Refuse("Invalid unknown result.", a => Of(a, "a0")["terminal"]!["loss"]!["openStep"] = "done");
        world.Refuse("Invalid unknown result.", a => Of(a, "a0")["lastResult"]!["tick"] = world.Tick - 1);
        world.Refuse("Invalid unknown result.", a => Of(a, "a0")["lastResult"]!["siteId"] = "relay");
        world.Refuse("Invalid unknown result.", a => Of(a, "a0")["lastResult"]!.AsObject().Remove("step"));
        world.Refuse("Invalid unknown result.", a => Of(a, "a0")["lastResult"]!["step"]!["actionId"] = "craft");
        world.Refuse("Invalid terminal record.", a => Of(a, "a0")["lastResult"]!["step"]!["destination"] = "relay");
        world.Refuse("Invalid terminal record.", a => Of(a, "a0")["lastResult"]!["kind"] = "arrived");
        // Even somebody who works out the proof again can't say that.
        void Sealed(string reason, Action<JsonObject> edit) => world.Refuse(reason, a =>
        {
            var lost = Of(a, "a0");
            edit(lost);
            var m = lost.Deserialize<Mind>(EngineSession.Json)!;
            lost["terminal"]!["proof"] = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                new { world = "steps", loss = m.Terminal!.Loss, m.Place, m.Turns, m.LastResult, m.LastReceipt }, EngineSession.Json)));
        });
        Sealed("Invalid terminal record.", m => { m.Remove("lastResult"); m["terminal"]!["loss"]!["openStep"] = "done"; });
        Sealed("Invalid unknown result.", m => m["lastResult"]!["siteId"] = "relay");
        Sealed("Invalid unknown result.", m => m["lastResult"]!["actorId"] = "a1");
        Sealed("Invalid unknown result.", m => m["lastResult"]!["tick"] = world.Tick - 1);
        Sealed("Invalid unknown result.", m => m["lastResult"]!["step"]!["actionId"] = "craft");
        Sealed("Invalid unknown result.", m => m["lastReceipt"] = new JsonObject { ["actorId"] = "a0", ["token"] = walk.Token, ["success"] = true });
        Sealed("Invalid unknown result.", m => m["terminal"]!["loss"]!.AsObject().Remove("openStep"));
        // The proof that this works at all: a reason that is only different.
        bool sealing = false;
        try { Sealed("Invalid", m => m["terminal"]!["loss"]!["reason"] = "gone"); }
        catch (Exception ex) when (ex.Message.Contains("got 'opened'")) { sealing = true; }
        Require(sealing, "Setup: the test must work out the proof as the engine does.");

        // Work that somebody cancelled still needs its record, also when something else has happened to them since.
        using var other = Open(root, "cancelled");
        var work = Work(other);
        Require(Answer(() => other.Game.CancelStep(new("a0", work.Token, other.Tick, "evidence", "blocked") { Disposition = "transient", RetryAfterTicks = 60, ReasonCode = "blocked" }))
            .Contains("stepCancelled"), "Setup.");
        for (int i = 0; i < 20 && other.Mind("a0").LastResult?.Kind != "arrived"; i++)
            if (other.Mind("a0").Waiting) other.Reply("a0", true); else other.Advance();
        Require(other.Mind("a0").LastResult?.Kind == "arrived" && other.Game.ReadBehavior(new("a0")).LastDecision?.State == "cancelled", "Setup: they must have gone away from it.");
        other.Refuse("Missing step cancellation for cancelled intent.", a => a.Remove("stepCancellations"));
    }
}
