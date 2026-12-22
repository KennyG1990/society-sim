#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>An actor that leaves a visit for shelter or work ends the visit, so a save from any moment opens again (#390).</summary>
internal static class LeftVisitsContract
{
    private const string Impossible = "Invalid active discretionary dwell window.";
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
                    ? new(Enabled: true, Cooldown: 3, DwellTicks: 6, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"])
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
        Repair(Path.Combine(directory, "visit-repair.sim"));
        foreach (string kind in new[] { "order", "shortage" })
            Work(Path.Combine(directory, $"visit-{kind}.sim"), kind);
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
    private static void Repair(string slot)
    {
        using (var game = Gather(slot, "sim"))
        {
            Storm(game, 1);
            game.AdvanceAutonomy(new(1, 32, 2));
            game.Save();
        }
        SaveEdits.Open(Manifest(), slot, save => PutVisitBack(save), game =>
        {
            Require(Step(game) is { Purpose: "shelter", Destination: "cellar" }, "A repaired save must keep the walk to the cellar.");
            Require(Free(game) is { Active: null, LastPreemptReason: "hazard", LastDiscretionaryTick: 1 }, "A repaired save must have ended the visit.");
            game.AdvanceAutonomy(new(4, 32, 3));
            Require(game.ReadAutonomy(new("ada")).Actor!.Place == "cellar", "A repaired world must go on.");
        });
        foreach (string purpose in new[] { "seek", "return", "explore", "discretionary" })
            SaveEdits.Refuse(Manifest(), slot, Impossible, save => PutVisitBack(save)["step"]!["purpose"] = purpose);
    }

    private static JsonObject PutVisitBack(JsonObject save)
    {
        var ada = Mind(save, "ada");
        var free = ada["discretionary"]!.AsObject();
        free["active"] = new JsonObject
        {
            ["kind"] = "gathering", ["targetSiteId"] = "square", ["startedTick"] = 0, ["score"] = 100, ["dwellUntil"] = 6
        };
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
        SaveEdits.Open(Manifest(), slot, save => PutVisitBack(save), game =>
            Require(Step(game)?.Work != null && Free(game) is { Active: null, LastPreemptReason: "order", LastDiscretionaryTick: 1 },
                $"A repaired save must keep the {kind} and have ended the visit."));
    }
}
