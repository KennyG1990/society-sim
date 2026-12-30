#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>
/// Whoever plans ahead looks at short plans first (#749). They used to go through everything that begins with the first thing they know of.
/// If that was more than they could think about, all their plans began with a nap, and after the nap they thought the same again.
/// </summary>
internal static class ShortPlansFirstContract
{
    private const int Full = 10_000;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    internal static void Check(string directory)
    {
        WorkRightAway(directory); NoNapsAndMealsFirst(directory); LooksAreLimited(directory); WhatIsSuggested(directory); FromAnOlderEngine(directory);
        Console.WriteLine("PASS: #749 whoever plans ahead looks at short plans first");
    }

    private static EngineSession Open(string directory, string name) =>
        EngineSession.Connect(new(1, "short", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]) { Judgment = "exact" }, Path.Combine(directory, name + ".sim"));

    private static void Thing(EngineSession game, string id, string target, int duration, params NeedEffect[] effects)
    {
        game.DefineResource(new(id, 1_000_000)); game.DefineAction(new(id, 1, id, 1, duration, effects)); game.SupplyTarget(new(target, id, 1_000_000, 1));
    }

    private static void Ada(EngineSession game, params (string Need, int Level)[] levels)
    {
        game.BindActor(new("ada", "ada", "person")); foreach (var (need, level) in levels) game.AddNeed(new("ada", need, level));
    }

    // What she does from one tick to another.
    private static (long Tick, string What)[] Does(EngineSession game, long from, long to)
    {
        var all = new System.Collections.Generic.List<(long, string)>();
        for (long t = from; t <= to; t++)
        {
            AdvanceResult step;
            do foreach (var e in (step = game.AdvanceAutonomy(new(t, 64, game.ReadAutonomy(new()).Batch + 1))).Events) { if (e.Kind == "act") all.Add((e.Tick, e.Step!.ActionId!)); } while (!step.CaughtUp);
        }
        return [.. all];
    }

    // She's rested, has eaten and is in a good mood. But she'd like to have money, and there's work right here. So she works, whatever else there is to do and
    // whatever it's called, and however much she can think about.
    private static void WorkRightAway(string directory)
    {
        string[] pleasant = ["nap", "snack", "read", "sing", "wash", "play"];
        foreach (bool rivals in new[] { false, true })
            foreach (int budget in new[] { 7, 32, 128, 512 })
                for (int turn = 0; turn < 7; turn++)
                {
                    using var game = Open(directory, $"work-{rivals}-{budget}-{turn}"); string Target(int i) => "t" + (i + turn) % 7;
                    game.DefineNeed(new("purse", Full, 0)); Thing(game, "work", Target(6), 6, new NeedEffect("purse", 500));
                    for (int i = 0; i < 6; i++) { game.DefineNeed(new("n-" + pleasant[i], Full, 1)); Thing(game, pleasant[i], Target(i), 6, new NeedEffect("n-" + pleasant[i], 300)); }
                    game.SetupAutonomy(new([new("home", [], [.. Enumerable.Range(0, 7).Select(i => "t" + i)])]));
                    Ada(game, [("purse", 2_000), .. pleasant.Select(p => ("n-" + p, 9_800))]); game.EnrollActor(new("ada", "home"));
                    game.SetAmbition(new("ada", "purse", 1, 2_000, 2, 4, budget) { Rivals = rivals ? [] : null });
                    var did = Does(game, 0, 60); string world = $"rivals {rivals}, budget {budget}, turn {turn}";
                    Require(did.Length >= 9 && did.All(d => d.What == "work"), $"She works ({world}): {string.Join(" ", did)}");
                }
    }

    // The same with work in two steps, at other places: grain grows on the field and is sold at the market. In between she eats and naps, but never twice in a row.
    // What her bed and the shelf are called doesn't matter.
    private static void NoNapsAndMealsFirst(string directory)
    {
        foreach (bool rivals in new[] { false, true })
        {
            string? before = null;
            foreach (var (bed, shelf) in new[] { ("a", "b"), ("b", "a"), ("y", "z"), ("z", "y") })
            {
                string story = Day(directory, rivals, bed, shelf), world = $"rivals {rivals}, bed {bed}"; string[] did = [.. story.Split(' ').Select(s => s.Split(':')[1])];
                Require(did.Count(d => d == "sell") > 20 && did.Contains("eat") && did.Contains("nap"), $"She works, eats and sleeps ({world}): {story}");
                for (int i = 1; i < did.Length; i++) Require(did[i] != did[i - 1] || did[i] is not ("eat" or "nap"), $"She does it again right away, and it's no use to her ({world}): {story}");
                Require((before ??= story) == story, $"What her bed is called matters ({world}):\n{before}\n{story}");
            }
        }
    }

    private static string Day(string directory, bool rivals, string bed, string shelf)
    {
        using var game = Open(directory, $"field-{rivals}-{bed}"); game.DefineNeed(new("food", 3_000, 10)); game.DefineNeed(new("rest", 3_000, 5)); game.DefineNeed(new("purse", 3_000, 0)); game.DefineNeed(new("grain", 1, 0));
        Thing(game, "nap", bed, 9, new NeedEffect("rest", 1_200)); Thing(game, "eat", shelf, 3, new NeedEffect("food", 900)); Thing(game, "farm", "m1", 5, new NeedEffect("grain", 1)); Thing(game, "sell", "m2", 2, new NeedEffect("grain", -1), new NeedEffect("purse", 60));
        foreach (string more in new[] { "m3", "m4" }) { game.DefineNeed(new("n-" + more, 3_000, 1)); Thing(game, more, more, 4, new NeedEffect("n-" + more, 100)); }
        game.SetupAutonomy(new([new("home", ["field", "market"], [bed, shelf]), new("field", ["home", "market"], ["m1", "m3"]), new("market", ["home", "field"], ["m2", "m4"])]));
        Ada(game, ("food", 2_900), ("rest", 2_900), ("purse", 300), ("grain", 0), ("n-m3", 2_900), ("n-m4", 2_900)); game.EnrollActor(new("ada", "home"));
        _ = Does(game, 0, 60); game.SetAmbition(new("ada", "purse", 1, 5_000) { Rivals = rivals ? [] : null }); var last = game.ReadAutonomy(new("ada")).Actor!; Require(last.Sightings.Length == 3, $"Setup: she knows all three places: {JsonSerializer.Serialize(last.Sightings)}");
        return string.Join(" ", Does(game, 61, 460).Select(d => $"{d.Tick}:{d.What}"));
    }

    private static EngineSession NoMoneyHere(string directory, string name, int budget)
    {
        var game = Open(directory, name); game.DefineNeed(new("purse", Full, 0)); string[] things = ["a", "b", "c", "d"]; foreach (string x in things) { game.DefineNeed(new("n-" + x, Full, 1)); Thing(game, x, x, 400, new NeedEffect("n-" + x, 100)); }
        game.SetupAutonomy(new([new("home", [], things)])); Ada(game, [("purse", 5_000), .. things.Select(x => ("n-" + x, 9_900))]); game.EnrollActor(new("ada", "home", 25)); game.SetAmbition(new("ada", "purse", 1, 1_190, 2, 6, budget) { Rivals = [] });
        return game;
    }

    // Nothing here brings money, so with competing goals she thinks about it for many turns. Time is only enough for two steps, so every longer plan is over after two.
    // There are 4 plans of one step, 16 of two, and 64 that would have a third. They count. For each of the three lengths after that she goes over those 84 again. That
    // doesn't count, but she only looks at six times her budget in a turn.
    private static void LooksAreLimited(string directory)
    {
        foreach (int budget in new[] { 1, 2, 5 })
        {
            using var game = NoMoneyHere(directory, $"looks-{budget}", budget);
            int turns = 0; SearchResultView? search;
            do { Require(Does(game, turns, turns).Length == 0, $"She only thinks (budget {budget}, turn {turns})."); search = game.ReadAutonomy(new("ada")).Actor!.Search; turns++; Require(search!.Expansions <= budget && search.Rechecked <= 5, $"More than her budget: {search}"); } while (search is { Cursor: not null } && turns < 380);
            Require(turns == (84 + 3 * 84 / 6) / budget && search.Reason == "noPlan", $"With a budget of {budget} she's through after {turns} turns: {search}");
        }
    }

    // Digging, melting and forging only pay when the sword is done. With twelve things to do there are far more plans than she can think about. She has time for the 12 single
    // steps, for 12 plans that dig and then do something else, and for 120 with a third step after that. If somebody suggests that she digs, she goes through what begins with that before the
    // rest, and gets to the sword. If not, she does something else, unless digging comes first by its name. Either way she thinks of every single step first: with an apple that's worth more,
    // she eats that.
    private static void WhatIsSuggested(string directory)
    {
        foreach (bool advice in new[] { false, true })
            foreach (bool rivals in new[] { false, true })
                foreach (string order in new[] { "abc", "cab", "xyz" })
                    foreach (var (suggested, apple, first) in new[] { (true, false, "dig"), (false, false, "n-0"), (true, true, "apple") }.Where(x => x.Item1 || order == "xyz"))
                    {
                        using var game = Open(directory, $"sword-{advice}-{rivals}-{order}-{suggested}-{apple}"); foreach (string need in new[] { "ore", "iron" }) game.DefineNeed(new(need, 1, 0)); game.DefineNeed(new("purse", Full, 0));
                        Thing(game, "dig", order[0] + "1", 3, new NeedEffect("ore", 1)); Thing(game, "melt", order[1] + "1", 3, new NeedEffect("ore", -1), new NeedEffect("iron", 1)); Thing(game, "forge", order[2] + "1", 3, new NeedEffect("iron", -1), new NeedEffect("purse", 4_000));
                        for (int i = 0; i < 9; i++) { game.DefineNeed(new("n-" + i, Full, 0)); Thing(game, "n-" + i, "m" + i, 3, new NeedEffect(i == 0 ? "purse" : "n-" + i, i == 0 ? 5 : 1)); }
                        if (apple) Thing(game, "apple", "z9", 3, new NeedEffect("purse", 3_000));
                        game.SetupAutonomy(new([new("home", [], [.. order.Select(c => c + "1"), .. Enumerable.Range(0, 9).Select(i => "m" + i), .. apple ? ["z9"] : Array.Empty<string>()])]));
                        Ada(game, [("ore", 0), ("iron", 0), ("purse", 1_000), .. Enumerable.Range(0, 9).Select(i => ("n-" + i, 9_990))]); game.EnrollActor(new("ada", "home"));
                        game.SetAmbition(new("ada", "purse", 1, 2_000, 2, 4, 12 + 12 + 120, suggested && !advice ? "dig" : null) { Rivals = rivals ? [] : null, AdviceLimit = advice ? 10 : null });
                        if (suggested && advice) Require(game.SuggestAction(new("ada", 1, "tip", "dig", 2_000, 1)), "Setup: some advice.");
                        var did = Does(game, 0, 9); Require(did[0].What == first && (first != "dig" || did[1].What == "melt" && did[2].What == "forge"), $"Advice {advice}, rivals {rivals}, order {order}, suggested {suggested}, apple {apple}: {string.Join(" ", did)}");
                    }
    }

    // An older engine went through the plans in another order. In a save from there she's at place 1,365 of 5,460. That's another plan now, so she starts again.
    // `There` is what that engine wrote for exactly this world. If a search ever stores something else, make a new one, or this passes for the wrong reason.
    private static void FromAnOlderEngine(string directory)
    {
        const string There = "5ac5aff226cfe4ac672749004dfb8ca4f746ba1e8e52ea2ea709c11875106995"; const int Place = 1_365;
        using (var game = NoMoneyHere(directory, "older", 1)) { _ = Does(game, 0, 20); Require(game.ReadAutonomy(new("ada")).Actor!.Search!.Frontier != There, "Setup: it's another order now."); game.Save(); }
        SaveEdits.Open(new(1, "short", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "deliberation"]) { Judgment = "exact" }, Path.Combine(directory, "older.sim"), x => { var search = x["behavior"]!["autonomy"]!["minds"]![0]!["search"]!; search["frontier"] = There; search["cursor"] = Place; }, game =>
        {
            int turns = 0; while (turns < 380) { _ = Does(game, 21 + turns, 21 + turns); turns++; if (game.ReadAutonomy(new("ada")).Actor!.Search!.Cursor == null) break; }
            Require(turns == 126, $"She starts again and is through after {turns} turns.");
        });
    }
}
