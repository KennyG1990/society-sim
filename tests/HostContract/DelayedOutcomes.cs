#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

// #312 part 1: a host can finish a step now and report the real result later. Only learning waits.
internal static class DelayedOutcomesContract
{
    private const string Plain = "SocietySim.Host/1\n";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string contains) where T : Exception
    {
        try { attempt(); }
        catch (T ex)
        {
            Require(ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase), $"Wrong exception '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name} containing '{contains}'.");
    }

    private static HostManifest Manifest(string world, string? encoding = null, params string[] extra) =>
        new(1, world, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", .. extra]) { CheckpointEncoding = encoding };

    // Strike pays slightly more than raid, so an actor with no history always strikes.
    private static EngineSession War(string world, string? slot = null, string? encoding = null, string execution = "host",
        int stock = 10_000, int need = 10_000, string[]? actors = null, params string[] extra)
    {
        var s = EngineSession.Connect(Manifest(world, encoding, extra), slot);
        if (s.ReadBehavior(new()).Actors > 0) return s;
        s.DefineNeed(new("pressure", need, 0));
        s.DefineResource(new("east", 10_000));
        s.DefineResource(new("west", 10_000));
        s.DefineAction(new("strike", 1, "east", 1, 1, [new("pressure", 11)]) { Family = "assault" });
        s.DefineAction(new("raid", 1, "west", 1, 1, [new("pressure", 10)]) { Family = "harass" });
        s.SupplyTarget(new("e1", "east", stock, 1));
        s.SupplyTarget(new("w1", "west", stock, 1));
        s.SetupAutonomy(new([new("hq", [], ["e1", "w1"])], Execution: execution));
        foreach (string id in actors ?? ["cmdr"])
        {
            s.BindActor(new(id, id, "person"));
            s.AddNeed(new(id, "pressure", 100));
            s.EnrollActor(new(id, "hq"));
        }
        return s;
    }

    // Runs until the actor's next step is ready for its result. Everyone else must be answered already.
    private static PendingStep Await(EngineSession s, string actor = "cmdr", string? session = null)
    {
        for (int guard = 0; guard < 32; guard++)
        {
            var now = s.ReadAutonomy(new(actor));
            if (now.Actor!.Waiting) return now.Actor.Step!;
            s.AdvanceAutonomy(new(Math.Max(now.Tick, now.NextTick ?? now.Tick), 64, now.Batch + 1) { SessionId = session });
        }
        throw new Exception($"{actor} never reached a result.");
    }

    private static PendingStep Defer(EngineSession s, string actor = "cmdr")
    {
        var step = Await(s, actor);
        s.RespondAutonomy(new(actor, step.Token, true) { OutcomePending = true });
        return step;
    }

    private static bool Report(EngineSession s, string token, bool success, string actor = "cmdr", long? tick = null) =>
        s.ReportActionOutcome(new(actor, token, tick ?? s.ReadAutonomy(new()).Tick, success));

    private static (int Wins, int Losses) Seen(EngineSession s, string action, string actor = "cmdr") =>
        s.ReadAutonomy(new(actor)).Actor!.Experience.Where(e => e.ActionId == action).Select(e => (e.Wins, e.Losses)).SingleOrDefault();

    private static (int Wins, int Losses) Family(EngineSession s, string family, string actor = "cmdr") =>
        (s.InclinationStatus(new(actor)).Actors.SingleOrDefault()?.FamilyExperience ?? [])
            .Where(e => e.Family == family).Select(e => (e.Wins, e.Losses)).SingleOrDefault();

    private static string State(EngineSession s, params string[] actors) => JsonSerializer.Serialize(new
    {
        minds = actors.Select(a => s.ReadAutonomy(new(a))),
        families = actors.Select(a => s.InclinationStatus(new(a)).Actors),
        stock = s.ReadBehavior(new())
    });

    private static void CheckLateLossChangesTheChoice()
    {
        // Today's only option: the attack was launched, so it counts as a win and is chosen again.
        using (var s = War("late-control"))
        {
            var step = Await(s);
            Require(step.ActionId == "strike", "Setup: strike must be the first choice.");
            s.RespondAutonomy(new("cmdr", step.Token, true));
            Require(Seen(s, "strike") == (1, 0) && Await(s).ActionId == "strike", "Control: an immediate success must count at once.");
        }
        using (var s = War("late-loss"))
        {
            var step = Defer(s);
            var mind = s.ReadAutonomy(new("cmdr")).Actor!;
            Require(mind.LastResult!.Kind == "completed" && mind.Step == null && s.ReadBehavior(new()).Pending == 0, "The step itself must finish at once.");
            Require(s.TryGetTargetStock("e1", out int units, out int reserved) && units == 9_999 && reserved == 0, "Effects and stock must settle at once.");
            Require(s.TryGetNeedLevel("cmdr", "pressure", out int level) && level == 111, "The need must change at once.");
            Require(Seen(s, "strike") == default && Family(s, "assault") == default, "A deferred result must not count yet.");
            Require(mind.Delayed!.Pending.Single() == new PendingOutcome(step.Token, "strike", 1, "e1", mind.LastResult.Tick, "assault"), "The pending result is wrong.");
            Require(Report(s, step.Token, false), "The report was not applied.");
            Require(Seen(s, "strike") == (0, 1) && Family(s, "assault") == (0, 1), "The loss must count once in both places.");
            Require(Await(s).ActionId == "raid", "After a late loss the actor must try something else.");
        }
        // Reporting a win in the same tick must equal an immediate success, for every later choice.
        using var now = War("late-win");
        using var later = War("late-win");
        for (int i = 0; i < 70; i++)
        {
            var a = Await(now);
            var b = Await(later);
            Require(a.ActionId == b.ActionId && a.Token == b.Token, $"Cycle {i} chose {b.ActionId}, expected {a.ActionId}.");
            now.RespondAutonomy(new("cmdr", a.Token, true));
            later.RespondAutonomy(new("cmdr", b.Token, true) { OutcomePending = true });
            Report(later, b.Token, true);
        }
        Require(Seen(now, "strike") == Seen(later, "strike") && Family(now, "assault") == Family(later, "assault"), "A late win counted differently.");
    }

    private static void CheckReports()
    {
        using var s = War("reports");
        var first = Defer(s);
        var second = Defer(s);
        Require(first.ActionId == "strike" && second.ActionId == "strike" && first.Token != second.Token, "Setup: expected two strikes.");
        long at = s.ReadAutonomy(new()).Tick;
        string before = State(s, "cmdr");
        Reject<ArgumentException>(() => Report(s, first.Token, true, tick: at - 1), "behavior clock");
        Reject<ArgumentException>(() => Report(s, first.Token, true, tick: at + 1), "behavior clock");
        Reject<ArgumentException>(() => Report(s, new string('a', 64), true), "Unknown or expired");
        Reject<ArgumentException>(() => Report(s, null!, true), "Unknown or expired");
        Reject<ArgumentException>(() => Report(s, first.Token, true, "nobody"), "Unknown autonomous actor");
        Require(State(s, "cmdr") == before, "A refused report changed the world.");

        // Reverse order. Each counts once.
        Require(Report(s, second.Token, false) && Report(s, first.Token, true), "Reports were not applied.");
        Require(Seen(s, "strike") == (1, 1) && Family(s, "assault") == (1, 1), $"Two reports gave {Seen(s, "strike")}.");
        before = State(s, "cmdr");
        Require(!Report(s, second.Token, false, tick: at), "An identical repeat must do nothing.");
        Reject<ArgumentException>(() => Report(s, second.Token, true, tick: at), "Conflicting");
        Require(State(s, "cmdr") == before, "A repeat changed the world.");
        var third = Await(s);
        Reject<ArgumentException>(() => Report(s, third.Token, true), "Unknown or expired");
        Require(!Report(s, second.Token, false, tick: at), "A repeat must still work after time has passed.");
        Reject<ArgumentException>(() => Report(s, second.Token, false), "Conflicting");

        // Where deferring is refused, the step stays open.
        Reject<ArgumentException>(() => s.RespondAutonomy(new("cmdr", third.Token, false) { OutcomePending = true }), "outcomePending");
        Reject<ArgumentException>(() => s.RespondAutonomy(new("cmdr", third.Token, true) { OutcomePending = false }), "outcomePending");
        var refused = s.TryRespondAutonomy(new("cmdr", third.Token, false) { OutcomePending = true });
        Require(!refused.Accepted && refused.ErrorCode == "invalidReceipt", $"Refusal code {refused.ErrorCode}.");
        var receipt = new HostResult("cmdr", third.Token, true) { OutcomePending = true };
        var done = s.TryRespondAutonomy(receipt);
        Require(done.Accepted && !done.Replayed && s.TryRespondAutonomy(receipt).Replayed, "An identical reply must replay.");
        Reject<ArgumentException>(() => s.RespondAutonomy(receipt with { OutcomePending = null }), "receipt");
        Require(s.ReadAutonomy(new("cmdr")).Actor!.Delayed!.Pending.Length == 1, "A replayed reply deferred twice.");

        // A fork settles its own copy.
        using (var fork = s.Fork())
            Require(Report(fork, third.Token, true) && Seen(fork, "strike") == (2, 1), "The fork did not settle.");
        Require(Seen(s, "strike") == (1, 1) && Report(s, third.Token, false) && Seen(s, "strike") == (1, 2), "The fork changed its parent.");
    }

    private static void CheckLimits(string root)
    {
        string slot = Path.Combine(root, "delayed-limits.sim");
        using (var s = War("limits", slot))
        {
            var steps = Enumerable.Range(0, 34).Select(_ => Defer(s)).ToArray();
            var delayed = s.ReadAutonomy(new("cmdr")).Actor!.Delayed!;
            Require(delayed.Pending.Length == 32 && delayed.Dropped == 2 && delayed.Pending[0].Token == steps[2].Token, "The oldest two must be dropped and counted.");
            Require(Seen(s, "strike") == default && Family(s, "assault") == default, "A dropped result must count as nothing.");
            Reject<ArgumentException>(() => Report(s, steps[1].Token, false), "Unknown or expired");
            long at = s.ReadAutonomy(new()).Tick;
            foreach (var step in steps[2..]) Require(Report(s, step.Token, true), "A kept result was refused.");
            Require(Seen(s, "strike") == (32, 0), $"32 wins gave {Seen(s, "strike")}.");
            Require(!Report(s, steps[2].Token, true, tick: at), "The 32nd newest report must still be repeatable.");
            Report(s, Defer(s).Token, true);
            Reject<ArgumentException>(() => Report(s, steps[2].Token, true, tick: at), "Unknown or expired");
            Require(!Report(s, steps[3].Token, true, tick: at), "Newer reports must stay repeatable.");
            Require(Seen(s, "strike") == (33, 0), "A repeat counted twice.");
            s.Save();
        }
        using var again = War("limits", slot);
        Require(again.ReadAutonomy(new("cmdr")).Actor!.Delayed is { Dropped: 2, Pending.Length: 0, Settled.Length: 32 }, "The limits did not survive a save.");
    }

    private static void CheckChangedWorld()
    {
        using var s = War("changed", stock: 1);
        var strike = Defer(s);
        Require(s.TryGetTargetStock("e1", out int left, out _) && left == 0, "Setup: the target must run out.");
        s.DefineAction(new("strike", 2, "east", 1, 1, [new("pressure", 11)]) { Family = "siege" });
        // The result comes later. Until then, nobody knows that it failed.
        for (var now = s.ReadAutonomy(new()); now.Tick < 5; now = s.ReadAutonomy(new())) s.AdvanceAutonomy(new(5, 64, now.Batch + 1));
        Require(Report(s, strike.Token, false), "A result for an old version was refused.");
        var record = s.ReadAutonomy(new("cmdr")).Actor!.Experience.Single();
        Require(record == new Experience("strike", 1, "e1", 0, 1) { FailedAt = 5 }, $"The result was filed under {record}.");
        Require(Family(s, "assault") == (0, 1) && Family(s, "siege") == default, "The result must credit the family it was dispatched under.");
    }

    private static void CheckGoalsAndTrials()
    {
        // A commitment is kept when the action is carried out. Its family is the one that learns.
        using (var s = War("goals", need: 200))
        {
            s.SetCommitment(new("cmdr", "duty", "hq", 1, "raid", 0, 10, 100, "w1") { Family = "duty" });
            var step = Defer(s);
            var mind = s.ReadAutonomy(new("cmdr")).Actor!;
            Require(step.ActionId == "raid" && mind.Goals!.Single().Fulfilled == 0, $"The commitment must be credited when the step finishes: {step.ActionId}, {mind.Goals!.Single()}.");
            Require(mind.Delayed!.Pending.Single().Family == "duty", "The goal's family must be kept for the report.");
            Report(s, step.Token, false);
            Require(Family(s, "duty") == (0, 1) && Family(s, "harass") == default && Seen(s, "raid") == (0, 1), "The report must credit exactly one family, as an immediate result does.");
            Require(s.ReadAutonomy(new("cmdr")).Actor!.Goals!.Single().Fulfilled == 0, "A late loss must not undo a kept commitment.");
        }
        using (var s = EngineSession.Connect(Manifest("trial")))
        {
            s.DefineNeed(new("pressure", 1_000, 0));
            s.DefineResource(new("ore", 100));
            s.DefineAction(new("smelt", 1, "ore", 1, 1, [new("pressure", 10)]));
            s.SupplyTarget(new("o1", "ore", 100, 1));
            s.SetupAutonomy(new([new("hq", [], ["o1"])], [new("ore", 40, 2)], "host"));
            s.BindActor(new("cmdr", "cmdr", "person"));
            s.AddNeed(new("cmdr", "pressure", 100));
            s.EnrollActor(new("cmdr", "hq"));
            var step = Await(s);
            Require(step.Purpose == "test" && step.Setting != null, "Setup: expected a trial.");
            Reject<ArgumentException>(() => s.RespondAutonomy(new("cmdr", step.Token, true) { OutcomePending = true }), "outcomePending");
            s.RespondAutonomy(new("cmdr", step.Token, true));
        }
        using (var s = EngineSession.Connect(Manifest("leisure")))
        {
            s.DefineNeed(new("pressure", 100, 0));
            s.DefineResource(new("tools", 20));
            s.DefineAction(new("tinker", 1, "tools", 1, 1, [new("pressure", 5)]) { Discretionary = true });
            s.SupplyTarget(new("t1", "tools", 20, 1));
            s.SetupAutonomy(new([new("hq", [], ["t1"])], Execution: "host"));
            s.BindActor(new("cmdr", "cmdr", "person"));
            s.AddNeed(new("cmdr", "pressure", 90));
            s.EnrollActor(new("cmdr", "hq", Threshold: 80)
            { Discretionary = new(Enabled: true, Cooldown: 1, DwellTicks: 1, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100) });
            var step = Await(s);
            Require(step.ActionId == "tinker" && s.ReadAutonomy(new("cmdr")).Actor!.Discretionary!.Active != null, "Setup: expected leisure work.");
            Reject<ArgumentException>(() => s.RespondAutonomy(new("cmdr", step.Token, true) { OutcomePending = true }), "outcomePending");
            s.RespondAutonomy(new("cmdr", step.Token, true));
        }
    }

    private static void CheckHandoffTravelAndRetirement(string root)
    {
        string slot = Path.Combine(root, "delayed-handoff.sim");
        string token, lost;
        using (var s = War("handoff", slot, execution: "mixed"))
        {
            string sid = s.ReadExecution(new()).SessionId;
            s.SetExecutor(new(sid, "cmdr", "host", 1, 0, 0));
            var step = Await(s, session: sid);
            var reply = new ExecutionReply(sid, "cmdr", 1, step.Token, true) { OutcomePending = true };
            s.RespondExecution(reply);
            Require(s.TryRespondExecution(reply).Replayed, "An identical mixed reply must replay.");
            token = step.Token;
            step = Await(s, session: sid);
            s.RespondExecution(new(sid, "cmdr", 1, step.Token, true) { OutcomePending = true });
            lost = step.Token;
            var mind = s.ReadExecution(new("cmdr"));
            s.SetExecutor(new(sid, "cmdr", "sim", 2, mind.Batch, mind.Turns!.Value));
            s.Save();
        }
        using (var s = War("handoff", slot, execution: "mixed"))
        {
            // The host started it, so its result still counts after the engine takes over.
            Require(Report(s, token, false) && Seen(s, "strike") == (0, 1), "A result was refused after the handback.");
            string sid = s.ReadExecution(new()).SessionId;
            var mind = s.ReadExecution(new("cmdr"));
            s.SetExecutor(new(sid, "cmdr", "host", 3, mind.Batch, mind.Turns!.Value));
            long tick = s.ReadAutonomy(new()).Tick;
            Require(s.RetireActor(new("handoff", "fell", "cmdr", s.ResolveActor(new(ActorId: "cmdr"))!.Revision, 3, tick, "killed", sid)), "Setup: retirement failed.");
            Reject<ArgumentException>(() => Report(s, lost, true), "retired");
            Require(s.ReadAutonomy(new("cmdr")).Actor!.Delayed == null, "A retired actor must keep no open results.");
            s.Save();
        }
        using (var s = War("handoff", slot, execution: "mixed"))
            Require(s.ReadAutonomy(new("cmdr")).Actor!.RetiredAt != null, "A retired actor's save did not open.");

        using var road = War("road", extra: "network");
        road.DefineSettlement(new("home", 0, "home"));
        road.DefineSettlement(new("away", 0, "away"));
        road.DefineRoute(new("path", 0, "r1", "home", "away", 5, 5));
        var attack = Defer(road);
        long at = road.ReadAutonomy(new()).Tick;
        road.DispatchCaravan(new("go", at, "c1", "r1", "home", "away", "cmdr"));
        Reject<ArgumentException>(() => Report(road, attack.Token, false), "in transit");
        while (road.ReadAutonomy(new()).Tick < at + 5)
        {
            var now = road.ReadAutonomy(new());
            road.AdvanceAutonomy(new(at + 5, 64, now.Batch + 1));
        }
        road.ArriveCaravan(new("there", at + 5, "c1"));
        Require(Report(road, attack.Token, false) && Seen(road, "strike") == (0, 1), "The result was lost on the road.");
    }

    // Like every other change to what a carrier prefers, a late result makes an idle one reconsider at once.
    private static void CheckIdleCarrier()
    {
        using var s = War("carrier", stock: 1);
        var strike = Defer(s);
        s.DefineResource(new("bench", 10));
        s.DefineProcedure(new("calib", 1, [new("tune", "raw", "done", 1, "bench")]));
        s.OpenOrder(new("order", "cmdr", "part", 1, "raw", "calib", 1, "done", "hq", "dispatch", 5_000));
        s.RespondAutonomy(new("cmdr", Await(s).Token, true));
        for (int guard = 0; guard < 8 && s.ReadAutonomy(new("cmdr")).Actor!.Due <= s.ReadAutonomy(new()).Tick; guard++)
        {
            var now = s.ReadAutonomy(new());
            s.AdvanceAutonomy(new(now.Tick, 8, now.Batch + 1));
        }
        var idle = s.ReadAutonomy(new("cmdr"));
        Require(idle.Actor!.Step == null && idle.Actor.Due > idle.Tick, $"Setup: the carrier must be idle, due {idle.Actor.Due} at {idle.Tick}.");
        Report(s, strike.Token, false);
        var woken = s.ReadAutonomy(new("cmdr"));
        Require(woken.Actor!.Due == woken.Tick && woken.NextTick == woken.Tick, "A late result did not wake the idle carrier.");
    }

    private static (int Wins, int Losses) Step((int Wins, int Losses) c, bool win)
    {
        if (c.Wins + c.Losses >= 64) c = (c.Wins / 2, c.Losses / 2);
        return win ? (c.Wins + 1, c.Losses) : (c.Wins, c.Losses + 1);
    }

    // Random replies and reports against plain counters. One run is saved and reopened, the other never is.
    private static void CheckRandomHistories(string root)
    {
        string[] actors = ["ada", "bo", "cy"];
        int deferred = 0, reported = 0, dropped = 0, reopened = 0;
        for (int seed = 0; seed < 24; seed++)
        {
            string? encoding = seed % 2 == 0 ? null : "br2";
            string slot = Path.Combine(root, $"delayed-random-{seed}.sim");
            var s = War($"random-{seed}", slot, encoding, actors: actors);
            using var steady = War($"random-{seed}", actors: actors);
            var r = new Random(seed);
            double patience = seed % 3 == 0 ? 0.1 : 0.6;
            var counts = new Dictionary<(string, string), (int Wins, int Losses)>();
            var open = actors.ToDictionary(a => a, _ => new List<PendingStep>());
            var lost = actors.ToDictionary(a => a, _ => 0L);
            for (int i = 0; i < 160; i++)
            {
                string who = actors[r.Next(3)];
                if (r.NextDouble() < patience && open[who].Count > 0)
                {
                    int pick = r.Next(open[who].Count);
                    bool win = r.Next(2) == 0;
                    var step = open[who][pick];
                    Require(Report(s, step.Token, win, who) && Report(steady, step.Token, win, who), "A report was refused.");
                    open[who].RemoveAt(pick);
                    counts[(who, step.ActionId!)] = Step(counts.GetValueOrDefault((who, step.ActionId!)), win);
                    reported++;
                }
                else
                {
                    // Answer everyone who is due, so nobody blocks the clock.
                    foreach (string id in actors)
                    {
                        var step = Await(s, id);
                        Require(Await(steady, id).Token == step.Token, $"Seed {seed}: the reopened world chose differently.");
                        int kind = r.Next(4);
                        var reply = new HostResult(id, step.Token, kind != 0) { OutcomePending = kind > 1 ? true : null };
                        s.RespondAutonomy(reply);
                        steady.RespondAutonomy(reply);
                        if (kind > 1)
                        {
                            open[id].Add(step);
                            deferred++;
                            if (open[id].Count > 32) { open[id].RemoveAt(0); lost[id]++; dropped++; }
                        }
                        else counts[(id, step.ActionId!)] = Step(counts.GetValueOrDefault((id, step.ActionId!)), kind == 1);
                    }
                }
                foreach (string id in actors)
                {
                    foreach (var (action, family) in new[] { ("strike", "assault"), ("raid", "harass") })
                    {
                        var want = counts.GetValueOrDefault((id, action));
                        Require(Seen(s, action, id) == want && Family(s, family, id) == want,
                            $"Seed {seed} step {i}: {id} {action} is {Seen(s, action, id)} / {Family(s, family, id)}, expected {want}.");
                    }
                    var delayed = s.ReadAutonomy(new(id)).Actor!.Delayed;
                    Require((delayed?.Pending ?? []).Select(p => p.Token).SequenceEqual(open[id].Select(p => p.Token)) &&
                        (delayed?.Dropped ?? 0) == lost[id], $"Seed {seed} step {i}: {id} waits for the wrong results.");
                }
                if (r.Next(12) == 0)
                {
                    s.Save();
                    s.Dispose();
                    s = War($"random-{seed}", slot, encoding, actors: actors);
                    reopened++;
                }
            }
            Require(State(s, actors) == State(steady, actors), $"Seed {seed}: saving changed the outcome.");
            s.Dispose();
        }
        Require(deferred > 2_000 && reported > 500 && dropped > 50 && reopened > 100,
            $"The random histories were too tame: {deferred} deferred, {reported} reported, {dropped} dropped, {reopened} reopened.");
    }

    private static JsonObject Read(string slot, out string header)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        header = Encoding.UTF8.GetString(raw, 0, nl + 1);
        Stream body = new MemoryStream(raw[(nl + 1 + 32)..]);
        if (header != Plain) body = new BrotliStream(body, CompressionMode.Decompress);
        using var text = new StreamReader(body, Encoding.UTF8);
        return JsonNode.Parse(text.ReadToEnd())!.AsObject();
    }

    private static void Resign(string slot, Action<JsonObject> mutate)
    {
        var world = Read(slot, out string header);
        mutate(world["behavior"]!["autonomy"]!["minds"]!.AsArray().Single()!.AsObject());
        byte[] body = Encoding.UTF8.GetBytes(world.ToJsonString());
        if (header != Plain)
        {
            using var packed = new MemoryStream();
            using (var br = new BrotliStream(packed, CompressionMode.Compress, leaveOpen: true)) br.Write(body);
            body = packed.ToArray();
        }
        File.WriteAllBytes(slot, [.. Encoding.UTF8.GetBytes(header), .. SHA256.HashData(body), .. body]);
    }

    private static void CheckSaves(string root)
    {
        string unused = Path.Combine(root, "delayed-unused.sim");
        using (var s = War("unused", unused))
        {
            s.RespondAutonomy(new("cmdr", Await(s).Token, true));
            Require(!JsonSerializer.Serialize(s.ReadAutonomy(new("cmdr")), new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }).Contains("Delayed"), "An unused option is visible.");
            s.Save();
        }
        string text = Read(unused, out _).ToJsonString();
        Require(!text.Contains("delayed") && !text.Contains("outcomePending"), "An unused option changed the save.");
        Require(ModuleCatalog.Describe().Single(m => m.Id == "behavior") is { DelayedOutcomeVersion: 1 } spec && spec.Operations.Contains("reportActionOutcome"), "Missing delayedOutcomeVersion.");

        foreach (string? encoding in new[] { null, "br2" })
        {
            string slot = Path.Combine(root, $"delayed-tamper-{encoding ?? "plain"}.sim");
            using (var s = War("tamper", slot, encoding))
            {
                Report(s, Defer(s).Token, true);
                Defer(s);
                Defer(s);
                s.Save();
            }
            byte[] good = File.ReadAllBytes(slot);
            Resign(slot, _ => { });
            using (var s = War("tamper", slot, encoding))
                Require(s.ReadAutonomy(new("cmdr")).Actor!.Delayed is { Pending.Length: 2, Settled.Length: 1, Dropped: null }, "Control: a re-signed save must open unchanged.");
            JsonObject D(JsonObject m) => m["delayed"]!.AsObject();
            JsonObject P(JsonObject m, int i = 0) => D(m)["pending"]![i]!.AsObject();
            JsonObject S(JsonObject m) => D(m)["settled"]![0]!.AsObject();
            string bad = new('b', 64);
            var attacks = new (string Name, Action<JsonObject> Do)[]
            {
                ("dropped zero", m => D(m)["dropped"] = 0),
                ("dropped negative", m => D(m)["dropped"] = -1),
                ("dropped above turns", m => D(m)["dropped"] = m["turns"]!.GetValue<long>()),
                ("dropped maximum", m => D(m)["dropped"] = long.MaxValue),
                ("unknown action", m => P(m)["actionId"] = "march"),
                ("missing action", m => P(m).Remove("actionId")),
                ("future version", m => P(m)["version"] = 2),
                ("version zero", m => P(m)["version"] = 0),
                ("unknown target", m => P(m)["targetId"] = "x1"),
                ("future tick", m => P(m, 1)["tick"] = 99),
                ("negative tick", m => P(m)["tick"] = -1),
                ("out of order", m => { P(m)["tick"] = P(m, 1)["tick"]!.GetValue<long>(); P(m, 1)["tick"] = 0; }),
                ("same token twice", m => P(m)["token"] = P(m, 1)["token"]!.GetValue<string>()),
                ("short token", m => P(m)["token"] = "ab"),
                ("bad family", m => P(m)["family"] = " "),
                ("settled in the future", m => S(m)["tick"] = 99),
                ("settled still pending", m => S(m)["token"] = P(m)["token"]!.GetValue<string>()),
                ("empty record", m => { D(m)["pending"] = new JsonArray(); D(m)["settled"] = new JsonArray(); }),
                ("null list", m => D(m).Remove("settled")),
                ("null entry", m => D(m)["pending"]!.AsArray().Add(null)),
                ("33 pending", m => { for (int i = 0; i < 31; i++) { var copy = P(m, 1).DeepClone(); copy["token"] = i.ToString("x64"); D(m)["pending"]!.AsArray().Add(copy); } m["turns"] = 100; }),
                ("receipt without its result", m => P(m, 1)["token"] = bad),
                ("result without its receipt", m => m["lastReceipt"]!.AsObject().Remove("outcomePending")),
                ("receipt says false", m => m["lastReceipt"]!["outcomePending"] = false),
                ("deferred failure", m => m["lastReceipt"]!["success"] = false),
            };
            foreach (var (name, attack) in attacks)
            {
                File.WriteAllBytes(slot, good);
                Resign(slot, attack);
                try { War("tamper", slot, encoding).Dispose(); }
                catch (Exception ex) when (ex is ArgumentException or InvalidDataException or InvalidOperationException) { continue; }
                throw new Exception($"A save with '{name}' opened ({encoding ?? "plain"}).");
            }
        }
    }

    // Each forged save is signed again, so only the outcome checks can refuse it.
    private static void Forge(string slot, Func<EngineSession> open, params (string Name, Action<JsonObject> Do)[] attacks)
    {
        byte[] good = File.ReadAllBytes(slot);
        Resign(slot, _ => { });
        open().Dispose();
        var opened = new List<string>();
        foreach (var (name, attack) in attacks)
        {
            File.WriteAllBytes(slot, good);
            Resign(slot, attack);
            try { open().Dispose(); opened.Add(name); }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException or InvalidOperationException) { }
        }
        File.WriteAllBytes(slot, good);
        Require(opened.Count == 0, $"Forged saves opened: {string.Join(", ", opened)}.");
    }

    private static void CheckForgedOutcomes(string root)
    {
        JsonObject P(JsonObject m, int i) => m["delayed"]!["pending"]![i]!.AsObject();
        JsonObject S(JsonObject m) => m["delayed"]!["settled"]![0]!.AsObject();
        void Set(JsonObject o, params (string Key, JsonNode Value)[] fields) { foreach (var (key, value) in fields) o[key] = value; }

        string slot = Path.Combine(root, "delayed-forged.sim");
        EngineSession Open() => EngineSession.Connect(Manifest("forged"), slot);
        using (var s = Open())
        {
            s.DefineNeed(new("pressure", 10_000, 0));
            foreach (string resource in new[] { "east", "west", "ore" }) s.DefineResource(new(resource, 100));
            s.DefineAction(new("strike", 1, "east", 1, 1, [new("pressure", 11)]));
            s.DefineAction(new("raid", 1, "west", 1, 1, [new("pressure", 10)]));
            s.DefineAction(new("tinker", 1, "east", 1, 1, [new("pressure", 1)]) { Discretionary = true });
            s.DefineAction(new("smelt", 1, "ore", 1, 1, [new("pressure", 1)]));
            foreach (int version in new[] { 1, 2 }) s.DefineAction(new("flank", version, "east", 1, 1, [new("pressure", 1)]));
            foreach (var (target, resource) in new[] { ("e1", "east"), ("e2", "east"), ("w1", "west"), ("o1", "ore") }) s.SupplyTarget(new(target, resource, 100, 1));
            s.SetupAutonomy(new([new("hq", [], ["e1", "w1"])], [new("ore", 40, 2)], "host"));
            s.BindActor(new("cmdr", "cmdr", "person"));
            s.AddNeed(new("cmdr", "pressure", 100));
            s.EnrollActor(new("cmdr", "hq"));
            Defer(s);
            s.DefineAction(new("strike", 2, "east", 1, 1, [new("pressure", 11)]));
            Defer(s);
            Defer(s);
            var now = s.ReadAutonomy(new("cmdr")).Actor!;
            Require(now.Delayed!.Pending.Select(p => (p.ActionId, p.Version)).SequenceEqual([("strike", 1), ("strike", 2), ("strike", 2)]) &&
                now.LastReceipt!.Token == now.Delayed.Pending[2].Token, "Setup: expected three strikes across two versions.");
            s.Save();
        }
        Forge(slot, Open,
            ("a result from tick zero", m => P(m, 0)["tick"] = 0),
            ("dropped with room left", m => { m["delayed"]!["dropped"] = 1; m["turns"] = 100; }),
            ("a leisure action", m => P(m, 0)["actionId"] = "tinker"),
            ("a trial resource", m => Set(P(m, 0), ("actionId", "smelt"), ("targetId", "o1"))),
            ("a target of another resource", m => P(m, 1)["targetId"] = "w1"),
            ("another action than the last receipt", m => P(m, 2)["actionId"] = "flank"),
            ("another target than the last receipt", m => P(m, 2)["targetId"] = "e2"),
            ("an earlier tick than the last receipt", m => P(m, 2)["tick"] = P(m, 1)["tick"]!.GetValue<long>()),
            ("an older version than the last receipt", m => P(m, 2)["version"] = 1),
            ("the last receipt out of order", m =>
            {
                string older = P(m, 1)["token"]!.GetValue<string>(), newest = P(m, 2)["token"]!.GetValue<string>();
                Set(P(m, 1), ("token", newest), ("tick", P(m, 2)["tick"]!.GetValue<long>()));
                P(m, 2)["token"] = older;
            }));

        using (var s = Open())
        {
            Report(s, s.ReadAutonomy(new("cmdr")).Actor!.LastReceipt!.Token, true);
            s.Save();
        }
        Forge(slot, Open,
            ("a report from before its action", m => S(m)["tick"] = m["lastResult"]!["tick"]!.GetValue<long>() - 1),
            ("a last result that contradicts the decision", m => m["lastResult"]!["step"]!["actionId"] = "flank"));

        // Once the next action has started, only the last result still describes the deferred one.
        using (var s = Open())
        {
            Await(s);
            s.Save();
        }
        Forge(slot, Open, ("a leisure action behind the last receipt", m => m["lastResult"]!["step"]!["actionId"] = "tinker"));

        // Only a host can defer a result, so an actor the engine has always run cannot have one.
        foreach (string execution in new[] { "sim", "mixed" })
        {
            string own = Path.Combine(root, $"delayed-forged-{execution}.sim");
            using (var s = War("forged-" + execution, own, execution: execution))
            {
                s.AdvanceAutonomy(new(5, 64, 1) { SessionId = execution == "mixed" ? s.ReadExecution(new()).SessionId : null });
                Require(s.ReadAutonomy(new("cmdr")).Actor!.Turns > 0, "Setup: the engine must have run the actor.");
                s.Save();
            }
            Forge(own, () => War("forged-" + execution, own, execution: execution), ($"a deferred result in a {execution} world", m => m["delayed"] = new JsonObject
            {
                ["pending"] = new JsonArray(new JsonObject { ["token"] = new string('a', 64), ["actionId"] = "strike", ["version"] = 1, ["targetId"] = "e1", ["tick"] = 1 }),
                ["settled"] = new JsonArray()
            }));
        }
    }

    public static (string Name, Action<string> Run)[] Sections =>
    [
        ("late loss", _ => CheckLateLossChangesTheChoice()), ("reports", _ => CheckReports()), ("limits", CheckLimits),
        ("changed world", _ => CheckChangedWorld()), ("goals and trials", _ => CheckGoalsAndTrials()),
        ("handoff, travel, retirement", CheckHandoffTravelAndRetirement), ("idle carrier", _ => CheckIdleCarrier()), ("random", CheckRandomHistories), ("saves", CheckSaves), ("forged saves", CheckForgedOutcomes)
    ];

    public static void Check(string root)
    {
        foreach (var (_, run) in Sections) run(root);
        Console.WriteLine("PASS: #312 a host can report an action's real result later; it counts once, survives saves, and changes nothing when unused.");
    }
}
