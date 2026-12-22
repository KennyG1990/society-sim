#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SocietySim.Hosting;

/// <summary>An actor that leaves a visit for shelter or work ends the visit, so a save from any moment opens again (#390).</summary>
internal static class LeftVisitsContract
{
    private const string Impossible = "Invalid active discretionary dwell window.";
    private const int MaxCalls = 100, Cooldown = 8;
    private static readonly string?[] Formats = [null, "br1", "br2"];

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(string? encoding = null) =>
        new(1, "visits", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };

    /// <summary>Ada is at a gathering on the square until tick 6. Bob has no free time, so he is the control.</summary>
    private static EngineSession Gather(string slot, string execution, string? encoding = null)
    {
        var game = EngineSession.Connect(Manifest(encoding), slot);
        game.DefineNeed(new("rest", 100, 0));
        game.SetupAutonomy(new([
            new("square", ["cellar", "lane"], []) { Tags = ["plaza"] },
            new("cellar", ["square"], []) { Sheltered = true },
            new("lane", ["square"], [])], Execution: execution));
        foreach (string who in new[] { "ada", "bob" })
        {
            game.BindActor(new(who, who, "person", Tags: who == "ada" ? ["smith"] : []));
            game.AddNeed(new(who, "rest", 100));
            game.EnrollActor(new(who, "square")
            {
                Discretionary = who == "ada"
                    ? new(Enabled: true, Cooldown: Cooldown, DwellTicks: 6, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"])
                    : null
            });
        }
        game.BeginDeltaFeed();
        game.AdvanceAutonomy(new(1, 32, 1));
        Require(Free(game).Active is { Kind: "gathering", DwellUntil: > 3 }, "Setup: ada must be at a gathering that lasts beyond tick 3.");
        return game;
    }

    private static DiscretionaryActorView Free(EngineSession game) => game.DiscretionaryStatus(new("ada")).Actors.Single();
    private static PendingStep? Step(EngineSession game, string who = "ada") => game.ReadAutonomy(new(who)).Actor!.Step;

    private static void Storm(EngineSession game, long tick) =>
        Require(game.ReportHazard(new("storm", "site", 90, "storm", tick, 30, 1, "sky", ["square"])), "Setup: the storm must be new.");

    private static void Ended(EngineSession game, string slot, HostManifest manifest, string reason, string where)
    {
        var free = Free(game);
        Require(free.Active == null && free.LastPreemptReason == reason && free.LastDiscretionaryTick == 1,
            $"{where}: the visit must have ended because of '{reason}', got {free.Active} / {free.LastPreemptReason} / {free.LastDiscretionaryTick}.");
        var told = game.PollDeltas(new(0, 128)).Entries.Where(e => e.Kind == "discretionaryPreempted").ToArray();
        Require(told is [{ ActorId: "ada", SubjectId: "gathering" } one] && one.ReferenceId == reason, $"{where}: hosts must be told once, got {told.Length}.");
        game.Save();
        string copy = slot + ".copy";
        File.Copy(slot, copy, true);
        using var again = EngineSession.Connect(manifest, copy);
        Require(Step(again) == Step(game) && Free(again).LastPreemptReason == reason, $"{where}: the reopened world must be the same.");
    }

    internal static void Check(string directory)
    {
        foreach (string execution in new[] { "sim", "host" })
            foreach (string? encoding in Formats)
                Flee(Path.Combine(directory, $"visit-{execution}-{encoding ?? "plain"}.sim"), execution, encoding);
        foreach (string? encoding in Formats)
            Repair(Path.Combine(directory, $"visit-repair-{encoding ?? "plain"}.sim"), encoding);
        foreach (string kind in new[] { "order", "shortage" })
            Work(Path.Combine(directory, $"visit-{kind}.sim"), kind);
        News(Path.Combine(directory, "visit-news.sim"));

        // A clock that stops must fail the test, not hang the whole run.
        var waiting = Task.Run(() =>
        {
            foreach (int people in new[] { 1, 2, 12 })
            {
                foreach (var (kind, blocker) in new[] { ("order", "observation"), ("order", "access"), ("order", "awaitDeparture"), ("shortage", "awaitDeparture") })
                    SameForAnyBudget(budget => Waiting(Path.Combine(directory, $"visit-{kind}-{blocker}-{people}-{budget}.sim"), kind, blocker, people, budget));
                SameForAnyBudget(budget => Holding(Path.Combine(directory, $"visit-held-{people}-{budget}.sim"), people, budget));
            }
        });
        Require(waiting.Wait(TimeSpan.FromMinutes(2)), "A call never returned.");
        Console.WriteLine("PASS: LeftVisits (#390) shelter and work end a visit, saves from that moment open, older broken saves are repaired.");
    }

    private static void Flee(string slot, string execution, string? encoding)
    {
        string where = $"{execution}/{encoding ?? "plain"}";
        using var game = Gather(slot, execution, encoding);
        Storm(game, 1);
        game.AdvanceAutonomy(new(1, 32, 2));
        Require(Step(game) is { Purpose: "shelter", Destination: "cellar" } && Step(game, "bob") is { Purpose: "shelter" },
            $"{where}: both must be on their way to the cellar, got {Step(game)?.Purpose}.");
        Ended(game, slot, Manifest(encoding), "hazard", where);
        Require(game.DiscretionaryStatus(new("bob")).Actors.All(a => a.Active == null && a.LastPreemptReason == null), $"{where}: bob had no visit to end.");
    }

    /// <summary>Saves written before the fix hold both the walk and the visit. Nothing but that combination is repaired.</summary>
    private static void Repair(string slot, string? encoding)
    {
        var manifest = Manifest(encoding);
        using (var game = Gather(slot, "sim", encoding))
        {
            Storm(game, 1);
            game.AdvanceAutonomy(new(1, 32, 2));
            game.Save();
        }
        // On the way to a visit there is no dwellUntil yet.
        foreach (bool arrived in new[] { true, false })
            SaveEdits.Open(manifest, slot, save => PutVisitBack(save, arrived), game =>
            {
                Require(Step(game) is { Purpose: "shelter", Destination: "cellar" }, "A repaired save must keep the walk to the cellar.");
                Require(Free(game) is { Active: null, LastPreemptReason: "hazard", LastDiscretionaryTick: 1 }, "A repaired save must have ended the visit.");
                game.BeginDeltaFeed();
                game.AdvanceAutonomy(new(4, 32, 3));
                Require(game.ReadAutonomy(new("ada")).Actor!.Place == "cellar", "A repaired world must go on.");
                Require(game.PollDeltas(new(0, 128)).Entries.All(e => e.Kind != "discretionaryPreempted"), "A repaired visit must not end a second time.");
            });
        SaveEdits.Open(manifest, slot, save => PutVisitBack(save)["choice"]!["tick"] = 50, game =>
            Require(Free(game).LastDiscretionaryTick == 1, "A visit can't have ended in the future."));
        foreach (string purpose in new[] { "seek", "return", "explore", "discretionary" })
            SaveEdits.Refuse(manifest, slot, Impossible, save => PutVisitBack(save)["step"]!["purpose"] = purpose);
        Refuse(manifest, slot);
    }

    /// <summary>The repair drops the visit, but a visit that never made sense is still refused.</summary>
    private static void Refuse(HostManifest manifest, string slot)
    {
        void Bad(string reason, Action<JsonObject> edit) =>
            SaveEdits.Refuse(manifest, slot, reason, save => edit(PutVisitBack(save)["discretionary"]!.AsObject()));
        const string intent = "Invalid active discretionary intent.";
        Bad(intent, d => d["active"]!["kind"] = "holiday");
        Bad(intent, d => d["active"]!["targetSiteId"] = "nowhere");
        Bad(intent, d => d["active"]!["startedTick"] = 99);
        Bad(intent, d => d["active"]!["score"] = 0);
        Bad(intent, d => d["active"]!["score"] = 151);
        Bad(Impossible, d => d["active"]!["dwellUntil"] = 99);
        Bad(Impossible, d => d["active"]!["actionId"] = "sew");
        Bad("Invalid active gathering intent.", d => d["active"]!["peerActorId"] = "bob");
        Bad("Invalid active selfMaintenance intent.", d => d["active"]!["kind"] = "selfMaintenance");
        Bad("Invalid last discretionary tick.", d => d["lastDiscretionaryTick"] = 99);
        Bad("reason", d => d["lastPreemptReason"] = "");
    }

    private static JsonObject PutVisitBack(JsonObject save, bool arrived = true, string who = "ada")
    {
        var ada = Mind(save, who);
        var free = ada["discretionary"]!.AsObject();
        free["active"] = new JsonObject
        {
            ["kind"] = "gathering", ["targetSiteId"] = "square", ["startedTick"] = 0, ["score"] = 100, ["dwellUntil"] = 6
        };
        if (!arrived) free["active"]!.AsObject().Remove("dwellUntil");
        free.Remove("lastDiscretionaryTick");
        free.Remove("lastPreemptReason");
        return ada;
    }

    private static JsonObject Mind(JsonObject save, string who) => save["behavior"]!["autonomy"]!["minds"]!.AsArray()
        .Select(m => m!.AsObject()).Single(m => (string?)m["profile"]!["actorId"] == who);

    /// <param name="kind">"order" gives the job to ada, "shortage" lets her claim it herself.</param>
    private static void Work(string slot, string kind)
    {
        using (var game = Gather(slot, "host"))
        {
            game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2)]));
            Require(game.ReportFacility(new("ada", "square", "guild", 1, 1, true, true, [])), "Setup: the workplace must be new.");
            Require(kind == "order"
                ? game.OpenOrder(new("coat", "ada", "coat", 1, "torn", "mending", 1, "whole", "square", "guild", 30, Importance: 90))
                : game.PostShortageOrder(new("coats", "coat", "coat", 1, "torn", "mending", 1, "whole", "square", "guild", 30, Importance: 90, RequiredCapability: "smith")),
                $"Setup: the {kind} must be new.");
            game.AdvanceAutonomy(new(1, 32, 2));
            Require(Step(game) is { Purpose: "operate", Work: not null }, $"Ada must have started the {kind}, got {Step(game)?.Purpose} / {game.ReadAutonomy(new("ada")).Actor!.Choice}.");
            Ended(game, slot, Manifest(), kind, kind);
            game.AdvanceAutonomy(new(2, 32, 3));
            game.Save();
        }
        foreach (bool arrived in new[] { true, false })
            SaveEdits.Open(Manifest(), slot, save => PutVisitBack(save, arrived), game =>
            {
                Require(Step(game)?.Work != null && Free(game) is { Active: null, LastDiscretionaryTick: 1 } free && free.LastPreemptReason == kind,
                    $"A repaired save must keep the {kind} and have ended the visit.");
                long batch = 3;
                for (long tick = 3; tick < 1 + Cooldown; tick++)
                {
                    game.AdvanceAutonomy(new(tick, 32, ++batch));
                    Confirm(game, "ada");
                    Require(Free(game).Active == null, $"The next visit must wait for the cooldown, it began at tick {tick}.");
                }
                game.AdvanceAutonomy(new(2 + Cooldown, 32, ++batch));
                Require(Free(game).Active is { Kind: "gathering", StartedTick: 1 + Cooldown }, $"After the cooldown ada must be free again, got {Free(game).Active}.");
            });
        Refuse(Manifest(), slot);
    }

    /// <summary>Hosts first hear that the visit ended, then what the work changed: it takes the cloth that keeps a shortage closed.</summary>
    private static void News(string slot)
    {
        using var game = EngineSession.Connect(Manifest(), slot);
        game.DefineNeed(new("rest", 100, 0));
        game.DefineResource(new("cloth", 10));
        game.SupplyTarget(new("shelf", "cloth", 6, 1));
        game.SetupAutonomy(new([new("square", [], ["shelf"]) { Tags = ["plaza"] }], Execution: "host"));
        game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 2, Resource: "cloth", Units: 4)]));
        game.BindActor(new("ada", "ada", "person"));
        game.AddNeed(new("ada", "rest", 100));
        game.EnrollActor(new("ada", "square")
        {
            Discretionary = new(Enabled: true, Cooldown: Cooldown, DwellTicks: 6, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"])
        });
        game.AdvanceAutonomy(new(1, 32, 1));
        game.BeginDeltaFeed();
        game.ReportFacility(new("ada", "square", "guild", 1, 1, true, true, []));
        game.PostShortageOrder(new("refill", "later", "scarf", 1, "torn", "mending", 1, "whole", "square", "guild", 30, Importance: 20,
            ShortageTargetId: "shelf", ShortageThreshold: 5));
        game.OpenOrder(new("coat", "ada", "coat", 1, "torn", "mending", 1, "whole", "square", "guild", 30, Importance: 90));
        game.AdvanceAutonomy(new(1, 32, 2));
        string[] told = [.. game.PollDeltas(new(0, 128)).Entries.Select(e => e.Kind).Where(k => k is "discretionaryPreempted" or "shortageOpened")];
        Require(told is ["discretionaryPreempted", "shortageOpened"], $"The end of the visit must be told first, got {string.Join(", ", told)}.");
    }

    private static void Confirm(EngineSession game, string who)
    {
        if (game.ReadAutonomy(new(who)).Actor is { Waiting: true, Step.Work: { } work } actor)
            game.RespondAutonomy(new(who, actor.Step!.Token, true)
            {
                Work = new(work.OrderId, work.SubjectId, work.Quantity, "whole", actor.Place, "guild", null)
            });
    }

    /// <summary>Advances until the engine has caught up. Returns how often anybody decided within one tick.</summary>
    internal static int Advance(EngineSession game, long until, int budget, ref long batch, string where, string? session = null)
    {
        var decided = new Dictionary<(string, long), int>();
        for (int calls = 1; calls <= MaxCalls; calls++)
        {
            var result = game.AdvanceAutonomy(new(until, budget, ++batch) { SessionId = session });
            foreach (var e in result.Events.Where(e => e.Step == null))
                decided[(e.ActorId, e.Tick)] = decided.GetValueOrDefault((e.ActorId, e.Tick)) + 1;
            // Hosts take a short answer as "nothing left to do".
            Require(result.CaughtUp || result.Waiting > 0 || result.Events.Length == budget, $"{where}: the clock stopped for nothing at tick {result.Tick}.");
            if (!result.CaughtUp) continue;
            Require(result.Tick == until, $"{where}: caught up at tick {result.Tick} instead of {until}.");
            return decided.Count == 0 ? 0 : decided.Values.Max();
        }
        throw new Exception($"{where}: the clock stopped at tick {game.ReadAutonomy(new()).Tick}.");
    }

    private static void SameForAnyBudget(Func<int, string> run)
    {
        string all = run(512), one = run(1);
        Require(all == one, $"The step budget must not matter: {all} against {one}.");
    }

    private static string People(EngineSession game, int people) => string.Join("; ", Enumerable.Range(0, people)
        .Select(i => game.ReadAutonomy(new($"a{i}")).Actor!).Select(a => $"{a.Turns} {a.Due} {a.Choice} {a.Discretionary?.LastDiscretionaryTick}"));

    /// <summary>Everybody is at a gathering until tick 20 and can guard the wall or mend coats.</summary>
    private static EngineSession Crowd(string slot, int people, int budget, ref long batch)
    {
        var game = EngineSession.Connect(Manifest(), slot);
        game.DefineNeed(new("duty", 100, 0));
        game.DefineResource(new("post", 1000));
        game.DefineAction(new("guard", 1, "post", 1, 2, [new("duty", 40)]));
        game.SupplyTarget(new("gate", "post", 900, 1));
        game.SetupAutonomy(new([new("square", ["wall"], []) { Tags = ["plaza"] }, new("wall", ["square"], ["gate"])], Execution: "host"));
        game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 6)]));
        game.DefineProcedure(new("drying", 1, [new("hang", "torn", "whole", 1) { Capacity = new("rack") }]));
        for (int i = 0; i < people; i++)
        {
            game.BindActor(new($"h{i}", $"a{i}", "person", Tags: ["smith"]));
            game.AddNeed(new($"a{i}", "duty", 90));
            game.EnrollActor(new($"a{i}", "square")
            {
                Discretionary = new(true, Cooldown: 2, DwellTicks: 20, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"])
            });
        }
        game.BeginDeltaFeed(new(Capacity: 1024));
        Advance(game, 1, budget, ref batch, slot);
        Require(game.DiscretionaryStatus().Actors.All(a => a.Active is { Kind: "gathering", DwellUntil: > 5 }), "Setup: everybody must be at the gathering.");
        return game;
    }

    private static void EndedOnce(EngineSession game, int people, string kind, long tick, string where)
    {
        var ended = game.PollDeltas(new(0, 1024)).Entries.Where(d => d.Kind == "discretionaryPreempted").ToArray();
        Require(ended.Length == people && ended.All(d => d.ReferenceId == kind && d.Tick == tick) &&
            game.DiscretionaryStatus().Actors.All(a => a.Active == null && a.LastPreemptReason == kind),
            $"{where}: every visit must end once because of the {kind}, got {ended.Length} ({string.Join(", ", ended.Select(d => $"{d.ReferenceId} {d.Tick}").Distinct())}).");
    }

    private static void AllWait(EngineSession game, int people, string blocker, int most, string where)
    {
        var reasons = Enumerable.Range(0, people).Select(i => game.ReadAutonomy(new($"a{i}")).Actor!.Choice?.Reason).Distinct().ToArray();
        Require(reasons.Length == 1 && reasons[0] == blocker, $"{where}: got {string.Join(", ", reasons)}.");
        Require(most == 1, $"{where}: everybody must decide once per tick, not {most} times.");
    }

    /// <summary>People at a gathering get work that can't start yet. The visit ends once, and everybody waits in peace.</summary>
    private static string Waiting(string slot, string kind, string blocker, int people, int budget)
    {
        string where = $"{people} waiting with {kind} ({blocker}), budget {budget}";
        long batch = 0;
        using var game = Crowd(slot, people, budget, ref batch);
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
        AllWait(game, people, blocker, Advance(game, 3, budget, ref batch, where), where);
        EndedOnce(game, people, kind, 1, where);
        Advance(game, 4, budget, ref batch, where);
        return People(game, people);
    }

    /// <summary>A save from before the fix: the work is done and still fills its place, and the visit never ended.</summary>
    private static string Holding(string slot, int people, int budget)
    {
        string where = $"{people} holding a place, budget {budget}", result = "";
        long batch = 0;
        using (var game = Crowd(slot, people, budget, ref batch))
        {
            game.ReportCapacity(new("square", "rack", "guild", 1, 1, people, true, "custody"));
            for (int i = 0; i < people; i++)
            {
                game.ReportFacility(new($"a{i}", "square", "guild", 1, 1, true, true, []));
                game.OpenOrder(new($"o{i}", $"a{i}", $"coat{i}", 1, "torn", "drying", 1, "whole", "square", "guild", 90, Importance: 20));
            }
            Advance(game, 2, budget, ref batch, where);
            for (int i = 0; i < people; i++) Confirm(game, $"a{i}");
            AllWait(game, people, "capacityHeld", Advance(game, 3, budget, ref batch, where), where);
            game.Save();
        }
        SaveEdits.Open(Manifest(), slot, save =>
        {
            for (int i = 0; i < people; i++) PutVisitBack(save, who: $"a{i}");
        }, game =>
        {
            game.BeginDeltaFeed(new(Capacity: 1024));
            AllWait(game, people, "capacityHeld", Advance(game, 5, budget, ref batch, where), where);
            EndedOnce(game, people, "order", game.DiscretionaryStatus(new("a0")).Actors.Single().LastDiscretionaryTick ?? -1, where);
            result = People(game, people);
        });
        return result;
    }
}
