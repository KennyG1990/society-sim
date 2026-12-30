#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>
/// Somebody who has moved returns to the new home (#759). Until now everybody went back to where they were enrolled for good, even if the food there had run out.
/// </summary>
internal static class HomeMovesContract
{
    private static readonly HostManifest Manifest = new(1, "moves", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    internal static void Check(string directory)
    {
        WhereTheFoodIs(directory); RightAway(directory); WhatTheyreDoingStays(directory); WhatTheyPromised(directory); OnlyWhereTheyFindTheWay(directory);
        FriendsVisitThemThere(directory); EnrolledAgain(directory); Refused(directory); ARuinedHome(directory); BrokenSaves(directory);
        Console.WriteLine("PASS: #759 somebody who has moved returns to the new home");
    }

    // Four places in a row: west, hill, ford and east, two ticks apart. There's bread in the west and in the east.
    private static EngineSession Row(string directory, string name, int west = 6, string home = "west", int food = 100, string execution = "sim", int decay = 2, bool empty = false)
    {
        var game = EngineSession.Connect(Manifest, Path.Combine(directory, name + ".sim"));
        game.DefineNeed(new("food", 100, decay)); game.DefineResource(new("bread", 1_000)); game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 40)]));
        game.SupplyTarget(new("bread-west", "bread", west, 1)); game.SupplyTarget(new("bread-east", "bread", 1_000, 1));
        game.SetupAutonomy(new([new("west", ["hill"], ["bread-west"]), new("hill", ["west", "ford"], []), new("ford", ["hill", "east"], []), new("east", ["ford"], ["bread-east"])], Execution: execution, Retention: 2_000));
        int map = 0; foreach (var (from, to) in new[] { ("west", "hill"), ("hill", "ford"), ("ford", "east") }) { game.ReviseHabitat(new(++map, "connect", from, to, 2)); game.ReviseHabitat(new(++map, "connect", to, from, 2)); }
        if (!empty) Enter(game, home, food);
        return game;
    }

    private static void Enter(EngineSession game, string home, int food)
    {
        game.BindActor(new("ada", "ada", "person")); game.AddNeed(new("ada", "food", food)); game.EnrollActor(new("ada", home));
    }

    private static Mind Ada(EngineSession game, string who = "ada") => game.ReadAutonomy(new(who)).Actor!;

    private static void Go(EngineSession game, long until, int step = 1)
    {
        for (long t = Math.Min(until, game.ReadAutonomy(new()).Tick + step); ; t = Math.Min(until, t + step))
        {
            AdvanceResult result;
            do result = game.AdvanceAutonomy(new(t, 64, game.ReadAutonomy(new()).Batch + 1)); while (!result.CaughtUp);
            if (t == until) return;
        }
    }

    // How long she's at each place.
    private static int[] Stays(EngineSession game, long until)
    {
        int[] at = new int[4]; string[] places = ["west", "hill", "ford", "east"];
        while (game.ReadAutonomy(new()).Tick < until) { Go(game, game.ReadAutonomy(new()).Tick + 1); var ada = Ada(game); if (ada.Step?.Destination is not { } to || to == ada.Place) at[Array.IndexOf(places, ada.Place)]++; }
        return at;
    }

    // The bread in the west runs out. She finds the bread in the east, and after each meal she walks back to a place where there's nothing. Once she lives in the east, she stays there.
    private static void WhereTheFoodIs(string directory)
    {
        int[] before; string? told = null;
        using (var game = Row(directory, "stays")) { Go(game, 340); before = Stays(game, 640); }
        Require(before is [> 60, 0, 0, < 60], $"Setup: she keeps going back: {string.Join(" ", before)}");
        foreach (bool reopen in new[] { false, true })
            foreach (int step in new[] { 1, 7 })
            {
                var game = Row(directory, $"moves-{reopen}-{step}");
                try
                {
                    Go(game, 340, step); Require(game.MoveHome(new("ada", "east", 1)), "It's new.");
                    if (reopen) { game.Save(); game.Dispose(); game = EngineSession.Connect(Manifest, Path.Combine(directory, $"moves-{reopen}-{step}.sim")); }
                    Go(game, 370, step); int[] after = step == 1 ? Stays(game, 640) : []; Go(game, 641, step);
                    Require(after is [] or [0, 0, 0, 270], $"She stays where the food is: {string.Join(" ", after)}");
                    string now = JsonSerializer.Serialize(Ada(game)) + JsonSerializer.Serialize(game.ReadBehavior(new("ada"))); Require((told ??= now) == now, $"Steps of {step}, reopened {reopen}:\n{told}\n{now}");
                    Require(Ada(game) is { Moved: { Home: "east", Revision: 1 }, Profile.Home: "west" }, "Both homes can be seen.");
                }
                finally { game.Dispose(); }
            }
    }

    // She isn't hungry and would only look again much later. When she moves, she sets off in the same tick.
    private static void RightAway(string directory)
    {
        using var game = Row(directory, "now", home: "hill", decay: 0); Go(game, 60); Require(Ada(game) is { Place: "hill", Step: null } and { Due: > 60 }, $"Setup: she's at home and has nothing to do: {Ada(game)}");
        game.MoveHome(new("ada", "ford", 1)); Go(game, 61); Require(Ada(game) is { Step: { Purpose: "return", Destination: "ford", DueTick: 62 or 63 } }, $"She sets off: {Ada(game).Step}");
        Go(game, 70); Require(Ada(game) is { Place: "ford", Step: null }, "She's there, and stays.");
        game.MoveHome(new("ada", "hill", 2)); Go(game, 80); Require(Ada(game) is { Place: "hill", Step: null }, "She moves back.");
    }

    // The host carries out her steps. One that has begun stays the same, with the same token, and she can still finish it.
    private static void WhatTheyreDoingStays(string directory)
    {
        using var game = Row(directory, "step", food: 50, execution: "host"); Go(game, 1); var step = Ada(game).Step; Require(step is { Purpose: "act" }, $"Setup: she eats: {step}");
        string before = JsonSerializer.Serialize(Ada(game) with { Moved = null }); game.MoveHome(new("ada", "hill", 1)); Require(JsonSerializer.Serialize(Ada(game) with { Moved = null }) == before, "Nothing else about her changes.");
        Go(game, 2); Require(game.RespondAutonomy(new("ada", step!.Token, true)) != null && game.ReadBehavior(new("ada")).Levels!.Single().Level > 80, "She has eaten.");
    }

    // She has promised to eat in the west from 100 on. She moves to the east before that, and is there in time all the same.
    private static void WhatTheyPromised(string directory)
    {
        using var game = Row(directory, "promise", west: 500, decay: 0, food: 90); Require(game.SetCommitment(new("ada", "supper", "guild", 1, "eat", 100, 110, 80, "bread-west")), "Setup: a promise."); Go(game, 20);
        // She has to have seen the east, or she wouldn't find the way.
        game.MoveHome(new("ada", "hill", 1)); Go(game, 60); Require(Ada(game).Place == "hill", $"She lives on the hill: {Ada(game)}");
        Go(game, 130); Require(Ada(game) is { Place: "hill", LastResult: not null } && game.ReadBehavior(new(TargetId: "bread-west")).Stock!.Units == 499, $"She ate in the west and went back to the hill: {Ada(game)}");
    }

    // She has only ever seen the west, where there's enough of everything. Nobody has told her the way to the east, so she stays until she finds it.
    private static void OnlyWhereTheyFindTheWay(string directory)
    {
        using var game = Row(directory, "way", west: 1_000); Go(game, 50); game.MoveHome(new("ada", "east", 1)); Go(game, 100);
        Require(Ada(game) is { Place: "west" } ada && ada.Sightings.All(s => s.SiteId != "east"), $"She doesn't know where that is: {Ada(game)}");
    }

    // Bob has looked around everywhere before she came. He likes to visit her, and goes to where she lives now.
    private static void FriendsVisitThemThere(string directory)
    {
        foreach (bool moved in new[] { false, true })
        {
            using var game = Row(directory, $"friends-{moved}", decay: 0, empty: true); game.DefineNeed(new("tea", 100, 0)); game.BindActor(new("bob", "bob", "person")); game.AddNeed(new("bob", "tea", 0));
            game.EnrollActor(new("bob", "east") { Discretionary = new(true, Cooldown: 5, DwellTicks: 3, SocialWeight: 100, GatheringWeight: 0, SelfMaintenanceWeight: 0) });
            var been = Been(60); Require(been.Contains("west") && Ada(game, "bob").Place == "east", $"Setup: he looks for tea and comes back: {string.Join(", ", been)}");
            Require(game.ReportNeedDelta(new("moves", "tea", "bob", "tea", 100, 60, "host", "a gift")), "Setup: tea."); Enter(game, "hill", 100);
            Require(game.RecordSocial(new("met", 60, "bob", "bond", "ada") { Affinity = 80 }), "Setup: Bob likes her."); if (moved) game.MoveHome(new("ada", "west", 1));
            been = Been(120); Require(been.Contains("hill") && been.Contains("west") == moved, $"Moved {moved}: he was at {string.Join(", ", been)}");

            System.Collections.Generic.HashSet<string> Been(int until)
            {
                var places = new System.Collections.Generic.HashSet<string>(); while (game.ReadAutonomy(new()).Tick < until) { Go(game, game.ReadAutonomy(new()).Tick + 1); places.Add(Ada(game, "bob").Place); }
                return places;
            }
        }
    }

    // A game that sets everything up again when it opens a save asks to enroll her where she was at first. That still changes nothing. Another place is still a conflict.
    private static void EnrolledAgain(string directory)
    {
        using var game = Row(directory, "again"); game.MoveHome(new("ada", "hill", 1)); Require(!game.EnrollActor(new("ada", "west")) && Ada(game).Moved?.Home == "hill", "It's the same enrollment.");
        Fails(game, () => game.EnrollActor(new("ada", "hill")), "Conflicting enrollment.");
    }

    private static void Refused(string directory)
    {
        using var game = Row(directory, "refused"); Go(game, 3); game.ReviseHabitat(new(7, "retire", "east"));
        void No(string who, string home, long revision, string why) => Fails(game, () => game.MoveHome(new(who, home, revision)), why);
        No("bob", "hill", 1, "Unknown autonomous actor."); No("ada", "moon", 1, "Unknown or retired home."); No("ada", "east", 1, "Unknown or retired home."); No("ada", "hill", 0, "Expected next home revision."); No("ada", "hill", 2, "Expected next home revision.");
        No("ada", "", 1, "home"); No("", "hill", 1, "actorId");
        Require(game.MoveHome(new("ada", "hill", 1)) && !game.MoveHome(new("ada", "hill", 1)), "The same again changes nothing."); No("ada", "ford", 1, "Expected next home revision."); No("ada", "ford", 3, "Expected next home revision.");
        Require(game.MoveHome(new("ada", "ford", 2)), "She moves again."); No("ada", "hill", 1, "Expected next home revision.");
    }

    private static void Fails(EngineSession game, Action call, string why)
    {
        game.Save(); string before = JsonSerializer.Serialize(game.ReadAutonomy(new("ada"))); string? said = null; try { call(); } catch (ArgumentException e) { said = e.Message; }
        Require(said?.Contains(why, StringComparison.Ordinal) == true, $"Expected '{why}', got '{said ?? "nothing"}'."); Require(JsonSerializer.Serialize(game.ReadAutonomy(new("ada"))) == before, "A refused call changes nothing.");
    }

    // The new home is given up while she's away. The save opens, and she stays wherever she is.
    private static void ARuinedHome(string directory)
    {
        var game = Row(directory, "ruined", decay: 0); try
        {
            game.MoveHome(new("ada", "ford", 1)); game.ReviseHabitat(new(7, "disconnect", "ford", "east")); game.ReviseHabitat(new(8, "disconnect", "hill", "ford")); game.ReviseHabitat(new(9, "retire", "ford")); game.Save(); game.Dispose();
            game = EngineSession.Connect(Manifest, Path.Combine(directory, "ruined.sim")); Go(game, 80); Require(Ada(game) is { Moved.Home: "ford", Place: not "ford" }, $"{Ada(game)}");
        }
        finally { game.Dispose(); }
    }

    private static void BrokenSaves(string directory)
    {
        string slot = Path.Combine(directory, "broken.sim"); using (var game = Row(directory, "broken")) { game.Save(); Require(!SaveEdits.Read(slot).ToJsonString().Contains("moved", StringComparison.Ordinal), "Whoever hasn't moved has no entry for it."); game.MoveHome(new("ada", "hill", 1)); game.Save(); }
        using (var game = EngineSession.Connect(Manifest, slot)) Require(Ada(game).Moved is { Home: "hill", Revision: 1 }, "It's in the save.");
        foreach (var (name, value) in new (string, System.Text.Json.Nodes.JsonNode?)[] { ("home", "moon"), ("home", ""), ("home", null), ("revision", 0), ("revision", -1) })
            SaveEdits.Refuse(Manifest, slot, string.IsNullOrEmpty(value?.ToString()) ? "home" : "Invalid saved home.", x => x["behavior"]!["autonomy"]!["minds"]![0]!["moved"]![name] = value?.DeepClone());
    }
}
