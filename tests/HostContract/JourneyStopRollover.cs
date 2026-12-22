#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using SocietySim.Hosting;

/// <summary>A host can stop journeys for years. The save keeps each actor's latest stop and 4,096 earlier ones (#381).</summary>
internal static class JourneyStopRolloverContract
{
    private const int Earlier = 4_096;
    private const string Late = "Expected current owner, clock, route and cargo.";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(string? encoding) =>
        new(1, "roads", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };

    /// <summary>The meal is at "inn". The two other places lie next to each other, so every way there can be stopped at the third.</summary>
    private static EngineSession Start(string slot, string? encoding, params string[] actors)
    {
        var game = EngineSession.Connect(Manifest(encoding), slot);
        game.DefineNeed(new("food", 100, 0));
        game.DefineResource(new("meal", 1_000));
        game.DefineAction(new("eat", 1, "meal", 1, 1, [new("food", 50)]));
        game.SupplyTarget(new("table", "meal", 900, 1));
        game.SetupAutonomy(new([new("inn", ["north", "south"], ["table"]), new("north", ["inn", "south"], []), new("south", ["inn", "north"], [])], Execution: "host"));
        foreach (string who in actors)
        {
            game.BindActor(new(who, who, "person"));
            game.AddNeed(new(who, "food", 10));
            game.EnrollActor(new(who, "north"));
        }
        return game;
    }

    private static EngineSession Reopen(EngineSession game, string slot, string? encoding)
    {
        game.Save();
        game.Dispose();
        return EngineSession.Connect(Manifest(encoding), slot);
    }

    private static string[] Crowd(int count) => Enumerable.Range(0, count).Select(i => $"walker{i:D3}").ToArray();

    /// <summary>Everybody sets out for the inn and is stopped on the way.</summary>
    private static void Round(EngineSession game, IEnumerable<string> actors, long tick, List<JourneyStop> all)
    {
        while (!game.AdvanceAutonomy(new(tick, 512, game.ReadAutonomy(new()).Batch + 1)).CaughtUp) { }
        foreach (string who in actors)
        {
            var mind = game.ReadAutonomy(new(who)).Actor!;
            Require(mind.Step is { ActionId: null, Destination: "inn" }, $"Setup: {who} must be on the way at tick {tick}.");
            var stop = new JourneyStop("roads", $"stop{all.Count:D6}", who, 0, mind.Step!.Token, mind.Place, "inn", mind.Place == "north" ? "south" : "north", tick, 0, "blocked");
            Require(game.StopJourney(stop), "Setup: stop.");
            all.Add(stop);
        }
    }

    private static string Repeat(EngineSession game, JourneyStop stop)
    {
        try { return game.StopJourney(stop) ? "applied again" : "known"; }
        catch (ArgumentException ex) { return ex.Message; }
    }

    private static string Bytes(EngineSession game, string slot)
    {
        game.Save();
        return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(slot)));
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
        [("oldest first", OldestFirst), ("one tick", OneTick), ("back on the road", BackOnTheRoad)];

    public static void Check(string directory)
    {
        System.Threading.Tasks.Parallel.ForEach(Sections, section =>
        {
            string root = Path.Combine(directory, "stops-" + section.Name.Replace(' ', '-'));
            Directory.CreateDirectory(root);
            section.Run(root);
        });
        Console.WriteLine("PASS: JourneyStopRollover (#381)");
    }

    /// <summary>One actor stops once, long ago. The others go on until 192 stops too many have piled up.</summary>
    private static EngineSession Years(string slot, string? encoding, List<JourneyStop> all, bool reopen)
    {
        string[] crowd = Crowd(64);
        var game = Start(slot, encoding, ["idle", .. crowd]);
        Round(game, ["idle", .. crowd], 0, all);
        Require(game.ReportNeedDelta(new("roads", "fed", "idle", "food", 90, 0, "host", "fed")), "Setup: idle has eaten.");
        for (int i = 1; i <= 67; i++)
        {
            if (i % 11 == 0 && reopen) game = Reopen(game, slot, encoding);
            else if (i % 11 == 0) game.Save(); // br2 counts its saves.
            Round(game, crowd, i, all);
        }
        return game;
    }

    private static void OldestFirst(string root)
    {
        System.Threading.Tasks.Parallel.ForEach(new[] { null, "br1", "br2" }, encoding =>
        {
            string slot = Path.Combine(root, $"years-{encoding}.sim"), other = Path.Combine(root, $"years-{encoding}-reopened.sim");
            List<JourneyStop> all = [], same = [];
            var game = Years(slot, encoding, all, reopen: false);
            using (var twin = Years(other, encoding, same, reopen: true))
                Require(Bytes(game, slot) == Bytes(twin, other), $"Opening the save in between must change nothing ({encoding}).");
            foreach (bool opened in new[] { false, true })
            {
                if (opened) game = Reopen(game, slot, encoding);
                string before = Bytes(game, slot);
                int dropped = all.Count - 65 - Earlier;
                Require(dropped == 192, $"Setup: {dropped}.");
                Require(Repeat(game, all[0]) == "known", "An actor's latest stop stays, no matter how old.");
                for (int i = 1; i < all.Count; i++)
                {
                    string answer = Repeat(game, all[i]);
                    Require(answer == (i <= dropped ? Late : "known"), $"Stop {i} of {all.Count}: {answer} ({encoding}, opened: {opened}).");
                }
                Require(encoding == "br2" || Bytes(game, slot) == before, $"Repeats must change nothing ({encoding}).");
            }
            game.Dispose();
        });
    }

    // What happens in one tick can still be repeated in good faith, so it stays until the tick is over.
    private static void OneTick(string root)
    {
        string slot = Path.Combine(root, "tick.sim");
        string[] crowd = Crowd(64);
        var game = Start(slot, null, crowd);
        List<JourneyStop> all = [];
        for (int i = 0; i < 66; i++) Round(game, crowd, 5, all);
        int dropped = all.Count - 64 - Earlier;
        Require(dropped == 64, $"Setup: {dropped}.");
        game = Reopen(game, slot, null);
        Require(all.All(s => Repeat(game, s) == "known"), "Nothing from the current tick may go.");
        while (!game.AdvanceAutonomy(new(6, 512, game.ReadAutonomy(new()).Batch + 1)).CaughtUp) { }
        Require(all.All(s => Repeat(game, s) == "known"), "Time alone drops nothing.");
        game = Reopen(game, slot, null);
        Require(all.All(s => Repeat(game, s) == "known"), "Opening a save drops nothing.");
        Round(game, [crowd[0]], 6, all);
        // The new stop turns one more into an earlier one.
        for (int i = 0; i < all.Count; i++)
            Require(Repeat(game, all[i]) == (i <= dropped ? Late : "known"), $"Stop {i} after the tick.");
        Reopen(game, slot, null).Dispose();
    }

    // When an actor stops again, its old stop is just the oldest one. Its ID can be used again once it's gone.
    private static void BackOnTheRoad(string root)
    {
        string slot = Path.Combine(root, "back.sim");
        List<JourneyStop> all = [];
        var game = Years(slot, null, all, reopen: false);
        var walk = game.ReadAutonomy(new("idle")).Actor!.Step!;
        Require(walk.Destination == "north" && game.RespondAutonomy(new("idle", walk.Token, true)) != null, "Setup: idle walks home.");
        Require(game.ReportNeedDelta(new("roads", "hungry", "idle", "food", -90, 67, "host", "hungry")), "Setup: idle is hungry again.");
        Round(game, ["idle"], 68, all);
        Require(Repeat(game, all[0]) == Late && Repeat(game, all[193]) == "known" && Repeat(game, all[^1]) == "known", "The old stop must go first.");
        game = Reopen(game, slot, null);
        Require(game.ReadAutonomy(new("idle")).Actor!.LastStop == all[^1] && Repeat(game, all[^1]) == "known", "The latest stop must stay.");
        while (!game.AdvanceAutonomy(new(69, 512, game.ReadAutonomy(new()).Batch + 1)).CaughtUp) { }
        var step = game.ReadAutonomy(new("idle")).Actor!;
        Require(game.StopJourney(new("roads", all[0].EventId, "idle", 0, step.Step!.Token, step.Place, "inn", step.Place == "north" ? "south" : "north", 69, 0, "blocked")), "The ID of a dropped stop is free.");
        Reopen(game, slot, null).Dispose();
    }
}
