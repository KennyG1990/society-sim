#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SocietySim.Hosting;

/// <summary>A look says only what the person could see at that moment, whatever borders do later (#526).</summary>
internal static partial class CapabilityLaddersContract
{
    private static void CheckLooksAtBorders(string directory)
    {
        foreach (string group in new[] { "north", "north+guild" })
        {
            CheckHiddenWay(directory, group);
            CheckGoneWay(directory, group);
            CheckGoneBehindBorder(directory, group);
        }
        CheckTwoBorders(directory);
        CheckClosedRoad(directory);
        CheckClosedPassage(directory);
        CheckManyRetired(directory);
        CheckWithoutRegions(directory);
        CheckOldLooksOfTheSameKind(directory);
        CheckKnownFromElsewhere(directory);
        CheckLadderComesLater(directory);
        CheckLooksBeforeTheLadder(directory);
        CheckNamesInARow(directory);
        CheckRetiredBehindBorder(directory);
        CheckHiddenSaves(directory);
        int[] seen = new int[4];
        Parallel.For(1, 25, seed => CheckRandomLooks(directory, seed, seen));
        Console.WriteLine($"looks at borders: {seen[0]} rounds, {seen[1]} ways known only from somebody else, {seen[2]} that are gone and nobody knows, {seen[3]} that are there and nobody knows");
        Require(seen.All(n => n >= 100), $"Setup: {string.Join(", ", seen)}.");
    }

    /// <summary>The mine is 9 ticks from the camp. Nobody gets back from the island, so there they only have what they remember of the camp.</summary>
    private static Land Memories(string directory, string name, bool ladder = true)
    {
        var land = new Land(directory, name, [("mine", 9)], ["tools"], sim: true);
        Require(land.Game.ReviseHabitat(new(++land.Map, "add", "island")) && land.Game.ReviseHabitat(new(++land.Map, "connect", "camp", "island")), "Setup");
        land.Game.DefineRegion(new("def", 0, "mine land", SiteIds: ["mine"], AllowedAffiliations: ["guild"]));
        if (ladder) Tools(land);
        return land;
    }

    private static void Tools(Land land) => land.Game.DefineLadder(new("tools", 1) { Use = 90, Ways = [new("forge") { Supplies = [new("ore", 10)], Distance = 1 }] });

    /// <summary>Somebody looks around in the camp and leaves for the island.</summary>
    private static void Visit(Land land, string who, string group)
    {
        land.Join(who, "camp", group, food: 10, wake: 80);
        for (int i = 0; i < 9 && land.Game.KnownSite(new(who, "island")).State != "here"; i++) land.Advance();
        Require(land.Game.KnownSite(new(who, "island")).State == "here" && land.Game.KnownSite(new(who, "camp")).LastVisit != null, $"Setup: {who} is on the island and remembers the camp.");
    }

    private static void Border(Land land, bool closed) =>
        land.Game.SetRegionPolicy(new($"pol{++land.Policies}", land.Now, "mine land", GateTransit: closed, AllowNeutralAccess: false));

    private static void Counts(Land land, bool known, string why)
    {
        foreach (string when in new[] { "at once", "opened again" })
        {
            var step = land.Step("tools");
            Require(known ? step.State == "now" && step.Score == 90 - 9 : step.State == "blocked" && step.Missing is [{ Have: 0 }], $"{why}, {when}: {Text(step)}.");
            land.Reopen();
        }
    }

    private static void CheckHiddenWay(string directory, string group)
    {
        using var land = Memories(directory, $"hidden-{group.Length}");
        Visit(land, "ada", group);
        land.Hear("ada", "mine", "ore", "60", 90);
        Counts(land, true, "Ada remembers the way to the mine");
        Border(land, true);
        Visit(land, "bob", "north");
        Counts(land, group != "north", group == "north" ? "Nobody of them gets in" : "Ada still gets in, and Bob couldn't see that way");
        Border(land, false);
        Counts(land, true, "It's open again, and Bob couldn't see that way when he looked");
    }

    private static void CheckGoneWay(string directory, string group)
    {
        using var land = Memories(directory, $"gone-{group.Length}");
        Visit(land, "ada", group);
        land.Hear("ada", "mine", "ore", "60", 90);
        Require(land.Game.ReviseHabitat(new(++land.Map, "disconnect", "camp", "mine")), "Setup");
        Counts(land, true, "Nobody knows yet that the way is gone");
        Visit(land, "bob", "north");
        Counts(land, false, "Bob saw that the way is gone");
        Border(land, true);
        Counts(land, false, "A border that closes later doesn't change what Bob saw");
        Border(land, false);
        Counts(land, false, "Neither does one that opens");
    }

    private static void CheckGoneBehindBorder(string directory, string group)
    {
        using var land = Memories(directory, $"behind-{group.Length}");
        Visit(land, "ada", group);
        land.Hear("ada", "mine", "ore", "60", 90);
        Border(land, true);
        Require(land.Game.ReviseHabitat(new(++land.Map, "disconnect", "camp", "mine")), "Setup");
        Visit(land, "bob", "north");
        Border(land, false);
        Counts(land, true, "Bob couldn't see whether the way was still there");
        Visit(land, "cid", "north");
        Counts(land, false, "Cid saw that it isn't");
    }

    /// <summary>Two people looked while different things were hidden, so both looks are kept. Bob saw that the way is gone, and a border that closes later doesn't change that.</summary>
    private static void CheckTwoBorders(string directory)
    {
        using var land = Memories(directory, "two-borders");
        Require(land.Game.ReviseHabitat(new(++land.Map, "add", "isle")) && land.Game.ReviseHabitat(new(++land.Map, "connect", "camp", "isle")), "Setup");
        void Isle(bool closed) => land.Game.SetRegionPolicy(new($"pol{++land.Policies}", land.Now, "isles", GateTransit: closed, AllowNeutralAccess: false));
        land.Game.DefineRegion(new("def-isle", 0, "isles", SiteIds: ["isle"], AllowedAffiliations: ["sailors"]));
        Isle(true);
        Visit(land, "ada", "north+guild");
        land.Hear("ada", "mine", "ore", "60", 90);
        Isle(false);
        Require(land.Game.ReviseHabitat(new(++land.Map, "disconnect", "camp", "mine")), "Setup");
        Visit(land, "bob", "north");
        Counts(land, false, "Bob saw that the way is gone, whatever was hidden from Ada");
        Border(land, true);
        Counts(land, false, "And the border that's closed now doesn't change what he saw");
    }

    /// <summary>A closed road between two lands that let everybody in hides the way, too.</summary>
    private static void CheckClosedRoad(string directory)
    {
        using var land = Memories(directory, "road");
        land.Game.DefineRegion(new("def-camp", 0, "camp land", SiteIds: ["camp"]));
        land.Game.DefineRegionEdge(new("road", 0, "road", "camp land", "mine land"));
        Visit(land, "ada", "north");
        land.Hear("ada", "mine", "ore", "60", 90);
        land.Game.UpdateRegionEdge(new("shut", land.Now, "road", Open: false));
        Visit(land, "bob", "north");
        var look = land.Game.ReadAutonomy(new("bob")).Actor!.Sightings.Single(s => s.SiteId == "camp");
        Require(!look.Exits.Contains("mine"), $"Bob sees a road that is closed to him: {string.Join(" ", look.Exits)}");
        land.Game.UpdateRegionEdge(new("open", land.Now, "road", Open: true));
        Counts(land, true, "The road was closed when Bob looked");
    }

    /// <summary>Behind a border, nobody can tell whether a door is shut.</summary>
    private static void CheckClosedPassage(string directory)
    {
        using var land = Memories(directory, "door");
        Visit(land, "ada", "north");
        land.Hear("ada", "mine", "ore", "60", 90);
        Border(land, true);
        Require(land.Game.SetPassage(new("camp", "mine", false, 1)), "Setup");
        Visit(land, "bob", "north");
        Border(land, false);
        Counts(land, true, "Bob couldn't see that the door is shut");
        Visit(land, "cid", "north");
        Counts(land, false, "Cid could");
    }

    /// <summary>More places than a person keeps notes about are retired behind a border. Nobody who can't get in sees that, and the save opens.</summary>
    private static void CheckManyRetired(string directory)
    {
        using var land = Memories(directory, "many");
        Visit(land, "ada", "north+guild");
        land.Hear("ada", "mine", "ore", "60", 90);
        Border(land, true);
        string[] pits = [.. Enumerable.Range(0, 70).Select(i => $"pit{i:00}")];
        foreach (string pit in pits)
        {
            Require(land.Game.ReviseHabitat(new(++land.Map, "add", pit)) && land.Game.ReviseHabitat(new(++land.Map, "connect", "camp", pit)), "Setup");
            land.Game.BindRegionSite(new("bind-" + pit, land.Now, "mine land", pit));
            Require(land.Game.ReviseHabitat(new(++land.Map, "retire", pit)), "Setup");
        }
        Require(land.Game.ReviseHabitat(new(++land.Map, "disconnect", "mine", "camp")) && land.Game.ReviseHabitat(new(++land.Map, "retire", "mine")), "Setup");
        Visit(land, "bob", "north");
        Counts(land, true, "Bob can't see that the mine is gone");
        Require(HiddenAt(land, "bob", "camp") is { } hidden && hidden.SequenceEqual(pits.Prepend("mine")), $"All of it was hidden from him: {string.Join(", ", HiddenAt(land, "bob", "camp") ?? [])}.");
        // As the guide says: nothing is left of what no longer belongs to a region.
        foreach (string pit in pits) land.Game.BindRegionSite(new("free-" + pit, land.Now, "mine land", pit, "unbind"));
        Visit(land, "cid", "north");
        land.Reopen();
        Require(HiddenAt(land, "cid", "camp") is ["mine"], $"Only the mine is hidden: {string.Join(", ", HiddenAt(land, "cid", "camp") ?? [])}.");
        Visit(land, "gil", "north+guild");
        Counts(land, false, "Gil sees that it's gone");
    }

    /// <summary>What the save says was hidden from somebody when they looked at a place.</summary>
    private static string[]? HiddenAt(Land land, string who, string site) =>
        SaveEdits.Read(land.Slot)["behavior"]!["autonomy"]!["minds"]!.AsArray().Single(m => (string)m!["profile"]!["actorId"]! == who)!["sightings"]!.AsArray()
            .Single(s => (string)s!["siteId"]! == site)!["hidden"]?.AsArray().Select(h => (string)h!).ToArray();

    /// <summary>The module is on, but there's no region, or it has no place. So nothing can be hidden, and older engines can open the save.</summary>
    private static void CheckWithoutRegions(string directory)
    {
        using var land = new Land(directory, "no-regions", [("mine", 9)], ["tools"], sim: true);
        Tools(land);
        land.Join("ada");
        land.Advance();
        land.Reopen();
        Require(HiddenAt(land, "ada", "camp") == null, "No region.");
        land.Game.DefineRegion(new("def", land.Now, "mine land", AllowedAffiliations: ["guild"], GateTransit: true, AllowNeutralAccess: false));
        land.Join("bob");
        land.Advance();
        land.Reopen();
        Require(HiddenAt(land, "bob", "camp") == null, "A region without places.");
        land.Game.BindRegionSite(new("bind", land.Now, "mine land", "mine"));
        land.Join("cid");
        land.Advance();
        land.Reopen();
        Require(HiddenAt(land, "cid", "camp") is ["mine"] && HiddenAt(land, "ada", "camp") is null or ["mine"], "Now there's something to hide.");
    }

    /// <summary>People to whom borders do the same looked before the first ladder, one before the border closed and one after. Those are two different looks.</summary>
    private static void CheckOldLooksOfTheSameKind(string directory)
    {
        using (var land = Memories(directory, "kind", ladder: false))
        {
            land.Join("cid", "island", "north+guild", food: 10, wake: 80);
            Visit(land, "ada", "north");
            land.Hear("ada", "mine", "ore", "60", 90);
            Border(land, true);
            Visit(land, "bob", "north");
            Tools(land);
            Counts(land, true, "Ada saw the way, Bob couldn't, and Cid gets through");
        }
        using (var land = Memories(directory, "kind-gone", ladder: false))
        {
            Visit(land, "ada", "north+guild");
            land.Hear("ada", "mine", "ore", "60", 90);
            Require(land.Game.ReviseHabitat(new(++land.Map, "disconnect", "camp", "mine")), "Setup");
            Visit(land, "gil", "north+guild");
            Border(land, true);
            Visit(land, "bob", "north");
            Tools(land);
            Counts(land, false, "Bob couldn't see the way, but Gil saw that it's gone");
        }
    }

    /// <summary>Ada saw at the hill that the mine is gone. In the camp, a closed road hides that. She still knows it when she has forgotten what the hill was like.</summary>
    private static void CheckKnownFromElsewhere(string directory)
    {
        using var land = new Land(directory, "elsewhere", [("mine", 9), ("hill", 1)], [], sim: true, retention: 40);
        Require(land.Game.ReviseHabitat(new(++land.Map, "connect", "hill", "mine", 9)), "Setup");
        land.Game.DefineRegion(new("def", 0, "mine land", SiteIds: ["mine"]));
        land.Game.DefineRegion(new("def-camp", 0, "camp land", SiteIds: ["camp"]));
        land.Game.DefineRegionEdge(new("road", 0, "road", "camp land", "mine land"));
        land.Join("ada", food: 10);
        string State() => land.Game.KnownSite(new("ada", "mine")).State;
        long gone = -1, without = 0;
        for (int i = 0; i < 160; i++)
        {
            land.Advance();
            if (i == 1)
            {
                land.Game.UpdateRegionEdge(new("shut", land.Now, "road", Open: false));
                Require(land.Game.ReviseHabitat(new(++land.Map, "retire", "mine")), "Setup");
            }
            if (i % 3 == 0) land.Game.ReportNeedDelta(new("land", $"hungrier{i}", "ada", "food", -100, land.Now, "host", "work"));
            string state = State();
            if (gone < 0 && state == "removed") gone = land.Now;
            Require(gone < 0 || state == "removed", $"Tick {land.Now}: she knew it at {gone}, and now it's {state}.");
            if (gone > 0 && land.Game.ReadAutonomy(new("ada")).Actor!.Sightings.All(s => s.SiteId != "hill" || land.Now - s.Tick >= 40)) without++;
        }
        Require(gone > 0 && without > 0, $"Setup: she knew it from {gone} on, and for {without} ticks without the hill. {JsonSerializer.Serialize(land.Game.ReadAutonomy(new("ada")).Actor, EngineSession.Json)}");
    }

    /// <summary>From looks before the first ladder, only today's borders are known.</summary>
    private static void CheckLadderComesLater(string directory)
    {
        using var land = Memories(directory, "later", ladder: false);
        Visit(land, "ada", "north");
        Border(land, true);
        Visit(land, "bob", "north");
        land.Reopen();
        Require(!SaveEdits.Read(land.Slot).ToJsonString().Contains("\"hidden\"", StringComparison.Ordinal), "Without a ladder, a look says nothing about borders.");
        Border(land, false);
        Tools(land);
        land.Hear("ada", "mine", "ore", "60", 90);
        Counts(land, false, "Bob's look doesn't say that something was hidden");
        Border(land, true);
        land.Join("cat", "camp", "north");
        land.Advance();
        land.Reopen();
        var looks = SaveEdits.Read(land.Slot)["behavior"]!["autonomy"]!["minds"]!.AsArray().ToDictionary(m => (string)m!["profile"]!["actorId"]!, m => m!["sightings"]!.AsArray().Single(s => (string)s!["siteId"]! == "camp")!["hidden"]?.ToJsonString());
        Require(looks["bob"] == null && looks["cat"] == "[\"mine\"]", $"From now on it does: {looks["bob"]}, {looks["cat"]}.");
        Require(!JsonSerializer.Serialize(land.Game.ReadAutonomy(new("cat")), EngineSession.Json).Contains("hidden", StringComparison.OrdinalIgnoreCase), "Nobody is told that there's something that Cat can't see.");
        Require(!JsonSerializer.Serialize(land.Game.InspectActor(new("cat", "world")), EngineSession.Json).Contains("\"hidden\"", StringComparison.OrdinalIgnoreCase), "The inspector doesn't tell, either.");
    }

    /// <summary>Two people looked before the first ladder, one of the guild and one who isn't.</summary>
    private static void CheckLooksBeforeTheLadder(string directory)
    {
        using (var land = Memories(directory, "before", ladder: false))
        {
            Visit(land, "ada", "north+guild");
            Border(land, true);
            Visit(land, "bob", "north");
            Tools(land);
            land.Hear("ada", "mine", "ore", "60", 90);
            Counts(land, true, "The border is closed for Bob, so his look says nothing about the mine. Ada saw the way");
            Border(land, false);
            Counts(land, false, "It's open for Bob, so his look says that the way is gone");
        }
        using (var land = Memories(directory, "alone", ladder: false))
        {
            Visit(land, "ada", "north");
            Border(land, true);
            Tools(land);
            land.Hear("ada", "mine", "ore", "60", 90);
            Counts(land, false, "Ada saw the way, but can't go there");
            Border(land, false);
            Counts(land, true, "Now she can");
        }
    }

    /// <summary>Two looks that hid different places are two looks, also when the names of the places run together into the same letters.</summary>
    private static void CheckNamesInARow(string directory)
    {
        string[] places = ["x", "yz", "xy", "z"];
        using var land = new Land(directory, "names", [.. places.Select(p => (p, 2))], places, sim: true);
        Require(land.Game.ReviseHabitat(new(++land.Map, "add", "island")) && land.Game.ReviseHabitat(new(++land.Map, "connect", "camp", "island")), "Setup");
        foreach (string p in places)
        {
            land.Game.DefineRegion(new("def-" + p, 0, p + " land", SiteIds: [p], AllowedAffiliations: ["guild"]));
            land.Game.DefineLadder(new(p, 1) { Use = 90, Ways = [new("dig") { Supplies = [new("ore of " + p, 1)], Distance = 1 }] });
        }
        void Close(params string[] closed)
        {
            foreach (string p in places) land.Game.SetRegionPolicy(new($"pol{++land.Policies}", land.Now, p + " land", GateTransit: closed.Contains(p), AllowNeutralAccess: false));
        }
        Close("x", "yz");
        Visit(land, "ada", "north");
        Close("xy", "z");
        Visit(land, "bob", "north");
        Close();
        foreach (string p in places) land.Hear("ada", p, "ore of " + p, "5", 90);
        var plan = land.Plan();
        Require(plan.Steps.Length == 4 && plan.Steps.All(s => s.State == "now"), $"Ada saw two of the ways and Bob the other two: {string.Join(", ", plan.Steps.Select(Text))}.");
    }

    /// <summary>Whoever can't see a way can't see that the place is gone, either. Whoever knew it before still knows.</summary>
    private static void CheckRetiredBehindBorder(string directory)
    {
        foreach (bool known in new[] { false, true })
        {
            using var land = Memories(directory, $"retired-{known}", ladder: false);
            Require(land.Game.ReviseHabitat(new(++land.Map, "connect", "island", "camp")), "Setup: a way back.");
            land.Join("ada");
            land.Advance();
            string State() => land.Game.KnownSite(new("ada", "mine")).State;
            void Look()
            {
                // Whoever gets hungry thinks again, and looks around first. Then they look for food on the island and come back.
                land.Advance();
                long from = land.Now;
                bool Looked() => land.Game.ReadAutonomy(new("ada")).Actor!.Sightings.Single(s => s.SiteId == "camp").Tick >= from;
                Require(land.Game.ReportNeedDelta(new("land", $"hungrier{land.Now}", "ada", "food", -100, land.Now, "host", "work")), "Setup: hungry.");
                for (int i = 0; i < 40 && !Looked(); i++) land.Advance();
                Require(Looked(), $"Setup: she looks again. {JsonSerializer.Serialize(land.Game.ReadAutonomy(new("ada")).Actor, EngineSession.Json)}");
            }
            Require(State() == "reachable", $"Setup: {State()}.");
            if (!known) Border(land, true);
            Require(land.Game.ReviseHabitat(new(++land.Map, "disconnect", "mine", "camp")) && land.Game.ReviseHabitat(new(++land.Map, "retire", "mine")), "Setup");
            Look();
            Require(State() == (known ? "removed" : "unreachable"), $"Ada sees {(known ? "that it's gone" : "only that she can't get there")}: {State()}.");
            Border(land, true);
            Look();
            Require(State() == (known ? "removed" : "unreachable"), $"Behind the border, that stays: {State()}.");
            Border(land, false);
            Look();
            Require(State() == "removed", $"Without a border she sees it: {State()}.");
        }
    }

    private static void CheckHiddenSaves(string directory)
    {
        using var land = Memories(directory, "saves");
        // Nobody gets into the den, either, but no way leads there from the camp. So there's nothing to hide.
        Require(land.Game.ReviseHabitat(new(++land.Map, "add", "lake")) && land.Game.ReviseHabitat(new(++land.Map, "connect", "camp", "lake")) && land.Game.ReviseHabitat(new(++land.Map, "add", "den")), "Setup");
        Require(land.Game.ReviseHabitat(new(++land.Map, "add", "pit")) && land.Game.ReviseHabitat(new(++land.Map, "connect", "camp", "pit")), "Setup");
        land.Game.BindRegionSite(new("bind-pit", 0, "mine land", "pit"));
        land.Game.DefineRegion(new("def-den", 0, "den land", SiteIds: ["den"], AllowedAffiliations: ["guild"]));
        land.Game.SetRegionPolicy(new("pol-den", 0, "den land", GateTransit: true, AllowNeutralAccess: false));
        Border(land, true);
        land.Join("bob", "camp", "north");
        land.Join("gil", "camp", "north+guild");
        land.Advance();
        land.Reopen();
        static JsonNode Look(JsonObject save, int who = 0) => save["behavior"]!["autonomy"]!["minds"]![who]!["sightings"]![0]!;
        var saved = SaveEdits.Read(land.Slot);
        Require(Look(saved)["hidden"]!.ToJsonString() == "[\"mine\",\"pit\"]" && Look(saved, 1)["hidden"]!.ToJsonString() == "[]", $"Setup: {Look(saved).ToJsonString()} and {Look(saved, 1).ToJsonString()}.");
        foreach (var hidden in new Func<JsonArray>[] { () => new("nowhere"), () => new("mine", "mine"), () => new("mine", "island"), () => new("pit", "mine") })
            land.Edited("Invalid remembered map", s => Look(s)["hidden"] = hidden());
        land.Edited("Invalid remembered map", s => Look(s, 1)["hidden"] = new JsonArray("mine"));
        land.Edited("A row is empty.", s => Look(s)["hidden"] = new JsonArray("mine", null));
    }

    /// <summary>People come by, look and go on while ways and borders change. A separate log of what each of them could see leads to the same plan.</summary>
    private static void CheckRandomLooks(string directory, int seed, int[] seen)
    {
        var random = new Random(seed);
        string[] places = ["camp", "p1", "p2", "p3", "p4", "p5"], guilds = ["red", "green"], people = ["ada", "bob", "cid", "dee", "eve"];
        int retention = random.Next(10, 50);
        (string Site, int Ticks)[] around = [.. places.Skip(1).Select(p => (p, random.Next(1, 4)))];
        using var land = new Land(directory, $"looks{seed}", around, places, sim: true, retention: retention);
        var ways = around.SelectMany(p => new[] { (Way: (From: "camp", To: p.Site), p.Ticks), (Way: (From: p.Site, To: "camp"), Ticks: 1) }).ToDictionary(w => w.Way, w => w.Ticks);
        void Connect(string from, string to, int ticks)
        {
            Require(land.Game.ReviseHabitat(new(++land.Map, "connect", from, to, ticks)), "Setup");
            ways[(from, to)] = ticks;
        }
        for (int i = 0; i < 8; i++)
            if (random.Next(1, places.Length) is var a && random.Next(1, places.Length) is var b && a != b) Connect(places[a], places[b], random.Next(1, 5));
        foreach (string p in places)
        {
            land.Put(p, $"ore of {p}", 1);
            land.Game.DefineLadder(new(p, 1) { Use = 1_000, Ways = [new("dig") { Supplies = [new($"ore of {p}", 1)], Distance = 1 }] });
            land.Game.DefineRegion(new($"def-{p}", 0, $"{p} land", SiteIds: [p]));
        }
        land.Game.DefineRegionEdge(new("road", 0, "road", "p1 land", "p2 land"));
        var rules = places.ToDictionary(p => p, _ => (Enter: false, Allowed: guilds));
        var member = people.ToDictionary(p => p, _ => guilds.Where(_ => random.Next(2) == 0).ToArray());
        var revision = people.ToDictionary(p => p, _ => 1);
        bool road = true;
        for (int i = 0; i < people.Length; i++) land.Join(people[i], places[random.Next(places.Length)], string.Join('+', member[people[i]].Prepend("north")), food: 10, wake: 80);
        foreach (string p in places) land.Hear("ada", p, $"ore of {p}", "5", 90);

        // What the world was like in each tick, and whom its borders stopped.
        (Dictionary<(string From, string To), int> Ways, HashSet<(string Who, string From, string To)> Closed) World()
        {
            bool Stops(string who, string from, string to) => rules[to].Enter && !rules[to].Allowed.Intersect(member[who]).Any() || !road && (from, to) == ("p1", "p2");
            return (new(ways), [.. people.SelectMany(who => places.SelectMany(from => places.Where(to => Stops(who, from, to)).Select(to => (who, from, to))))]);
        }
        // What the world was like when they last looked at a place.
        var saw = new Dictionary<(string Who, string Site), (Dictionary<(string From, string To), int> Ways, HashSet<(string Who, string From, string To)> Closed)>();
        var turns = people.ToDictionary(p => p, _ => 0L);
        for (int round = 0; round < 60; round++)
        {
            var then = World();
            land.Advance();
            foreach (string m in people)
            {
                var actor = land.Game.ReadAutonomy(new(m)).Actor!;
                long more = actor.Turns - turns[m] - (actor.Sightings.Any(s => s.Tick == land.Now) ? 1 : 0);
                turns[m] = actor.Turns;
                // Whoever is woken by a change looks again in the same tick, after the change.
                foreach (var s in actor.Sightings.Where(s => !saw.ContainsKey((m, s.SiteId)) || s.Tick == land.Now || s.Tick == land.Now - 1 && more > 0)) saw[(m, s.SiteId)] = then;
            }
            string p = places[random.Next(places.Length)], q = places[random.Next(places.Length)], who = people[random.Next(people.Length)];
            switch (random.Next(8))
            {
                case 0 or 1 or 2:
                    rules[p] = (random.Next(4) > 0, [.. guilds.Where(_ => random.Next(3) == 0)]);
                    land.Game.SetRegionPolicy(new($"pol{++land.Policies}", land.Now, $"{p} land", GateTransit: rules[p].Enter, AllowNeutralAccess: false, AllowedAffiliations: [.. rules[p].Allowed, "nobody"]));
                    break;
                case 3:
                    if (ways.Remove((p, q))) Require(land.Game.ReviseHabitat(new(++land.Map, "disconnect", p, q)), "Setup");
                    break;
                case 4:
                    if (p != q) Connect(p, q, random.Next(1, 5));
                    break;
                case 5:
                    string[] before = member[who];
                    member[who] = [.. guilds.Where(_ => random.Next(2) == 0)];
                    land.Game.BindActor(new(who, who, "worker", Affiliations: [.. member[who], "north"], Capabilities: ["witness"], ExpectedRevision: revision[who]));
                    if (!before.SequenceEqual(member[who])) revision[who]++;
                    break;
                case 6:
                    land.Game.UpdateRegionEdge(new($"road{round}", land.Now, "road", Open: road = !road));
                    break;
            }
            if (random.Next(10) == 0) land.Reopen();

            var today = World();
            var looks = new List<(string Who, string Site, long Tick, bool There, Dictionary<(string From, string To), int> Ways, HashSet<(string Who, string From, string To)> Closed)>();
            foreach (string m in people)
            {
                var actor = land.Game.ReadAutonomy(new(m)).Actor!;
                bool walks = actor.Step is { } step && step.Destination != actor.Place;
                foreach (var s in actor.Sightings.Where(s => s.SiteId != actor.Place && land.Now - s.Tick < retention || s.SiteId == actor.Place && walks))
                    looks.Add((m, s.SiteId, s.Tick, false, saw[(m, s.SiteId)].Ways, saw[(m, s.SiteId)].Closed));
                if (!walks) looks.Add((m, actor.Place, land.Now, true, today.Ways, today.Closed));
            }
            var known = new Dictionary<(string From, string To), int>();
            foreach (var same in looks.GroupBy(l => l.Site))
            {
                var newest = same.OrderByDescending(l => l.Tick).ThenByDescending(l => l.There).ThenBy(l => l.Who, StringComparer.Ordinal).ToArray();
                foreach (string to in places)
                {
                    var tells = newest.FirstOrDefault(l => !l.Closed.Contains((l.Who, same.Key, to)));
                    if (tells.Who == null) continue;
                    if (tells.Ways.TryGetValue((same.Key, to), out int ticks)) known[(same.Key, to)] = ticks;
                    if (known.ContainsKey((same.Key, to)) && tells != newest[0]) System.Threading.Interlocked.Increment(ref seen[1]);
                    if (known.ContainsKey((same.Key, to)) && !ways.ContainsKey((same.Key, to))) System.Threading.Interlocked.Increment(ref seen[2]);
                    if (!known.ContainsKey((same.Key, to)) && ways.ContainsKey((same.Key, to))) System.Threading.Interlocked.Increment(ref seen[3]);
                }
            }
            var near = new Dictionary<string, int>();
            foreach (string m in people)
            {
                var far = new Dictionary<string, int> { ["camp"] = 0 };
                for (bool more = true; more;)
                {
                    more = false;
                    foreach (var ((from, to), ticks) in known)
                        if (!today.Closed.Contains((m, from, to)) && far.TryGetValue(from, out int here) && here + ticks < far.GetValueOrDefault(to, int.MaxValue)) (far[to], more) = (here + ticks, true);
                }
                foreach (var (x, ticks) in far) near[x] = Math.Min(ticks, near.GetValueOrDefault(x, int.MaxValue));
            }
            var plan = land.Plan();
            foreach (string x in places)
            {
                var step = plan.Steps.Single(s => s.CapabilityId == x);
                Require(near.TryGetValue(x, out int ticks) ? step.State == "now" && step.Score == 1_000 - ticks : step.State == "blocked", $"World {seed}, round {round}: {x} is {(near.TryGetValue(x, out int t) ? $"{t} ticks away" : "out of reach")}: {Text(step)}. They know {string.Join(", ", known.Select(k => $"{k.Key.From}-{k.Key.To} {k.Value}"))}.");
            }
            System.Threading.Interlocked.Increment(ref seen[0]);
        }
    }
}
