#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;
using World = PlacesInUseContract.World;

/// <summary>After years, a busy place has lost any number of neighbors and targets. That must not slow down the world (#415).</summary>
[RunsAlone]
internal static class BusyPlacesContract
{
    private const int Lost = 60_000;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        CheckOpeningTime(root);
        CheckStops(root);
        CheckRunning(root);
        Console.WriteLine("PASS: BusyPlaces (#415) places that are gone don't slow down opening, changing the map, looking around or news about a region.");
    }

    private static void CheckOpeningTime(string root)
    {
        const int spread = 300;
        using var world = new World(root, "opening") { Timed = true };
        for (int i = 0; i < spread; i++) world.Place($"road{i:000}", i == 0 ? "hub" : $"road{i - 1:000}");
        world.Saved();
        double Opens(bool atHub) => world.Opens(map => Lose(map, atHub));
        Opens(false);
        double apart = Opens(false), together = Opens(true);
        Require(together < 4 * apart + 1, $"Opening takes {together:F1} s with {Lost} lost neighbors at one place, and {apart:F1} s when they are spread out.");

        // The same with many changes that are not folded yet. A door opens and closes, and stalls come and go.
        double Replays(bool atHub) => world.Opens(map =>
        {
            Lose(map, atHub);
            int revision = map["foldedThroughRevision"]!.GetValue<int>();
            var changes = new JsonArray();
            void Change(string kind, string site, string? other = null)
            {
                var change = new JsonObject { ["revision"] = ++revision, ["kind"] = kind, ["siteId"] = site };
                if (other != null) change["other"] = other;
                changes.Add(change);
            }
            for (int i = 0; i < 20_000; i++) Change(i % 2 == 0 ? "disconnect" : "connect", "hub", "kitchen");
            for (int i = 0; i < 6_000; i++)
            {
                Change("add", $"tent{i}");
                Change("connect", "hub", $"tent{i}");
                Change("retire", $"tent{i}");
            }
            map.Parent!.AsObject()["changes"] = changes;
        });
        apart = Replays(false);
        together = Replays(true);
        Require(together < 4 * apart + 1, $"Repeating the changes takes {together:F1} s with {Lost} lost neighbors at one place, and {apart:F1} s when they are spread out.");

        void Lose(JsonObject map, bool atHub)
        {
            var sites = map["sites"]!.AsArray();
            var exits = sites.ToDictionary(s => s!["siteId"]!.GetValue<string>(), s => s!["neighbors"]!.AsArray());
            for (int i = 0; i < Lost; i++)
            {
                string id = $"stall{i:00000}", from = atHub ? "hub" : $"road{i % spread:000}";
                sites.Add(new JsonObject { ["siteId"] = id, ["neighbors"] = new JsonArray(), ["targets"] = new JsonArray() });
                exits[from].Add(id);
                map["retiredSites"]!.AsArray().Add(id);
                map["travelCosts"]!.AsArray().Add(new JsonObject { ["from"] = from, ["to"] = id, ["ticks"] = 2 });
                map["disconnected"]!.AsArray().Add(new JsonObject { ["from"] = from, ["to"] = id });
                map["brokenAt"]!.AsArray().Add(new JsonObject { ["from"] = from, ["to"] = id, ["revision"] = 1 });
            }
            map["foldedThroughRevision"] = map["foldedThroughRevision"]!.GetValue<int>() + 4 * Lost;
        }
    }

    /// <summary>In a world with many lost places, everyone has made a stop on the way. Opening it must not search the lost places for each stop.</summary>
    private static void CheckStops(string root)
    {
        const int people = 4_000;
        using var world = new World(root, "stops", people: people, host: true) { Timed = true };
        world.Place("porch");
        world.Change("connect", "porch", "kitchen");
        world.Saved();
        world.Replace(map =>
        {
            var hub = map["sites"]!.AsArray().Single(s => s!["siteId"]!.GetValue<string>() == "hub")!["neighbors"]!.AsArray();
            for (int i = 0; i < Lost; i++)
            {
                string id = $"a{i:00000}";
                map["sites"]!.AsArray().Add(new JsonObject { ["siteId"] = id, ["neighbors"] = new JsonArray(), ["targets"] = new JsonArray() });
                hub.Add(id);
                map["retiredSites"]!.AsArray().Add(id);
                map["travelCosts"]!.AsArray().Add(new JsonObject { ["from"] = "hub", ["to"] = id, ["ticks"] = 2 });
                map["disconnected"]!.AsArray().Add(new JsonObject { ["from"] = "hub", ["to"] = id });
                map["brokenAt"]!.AsArray().Add(new JsonObject { ["from"] = "hub", ["to"] = id, ["revision"] = 1 });
            }
            map["foldedThroughRevision"] = map["foldedThroughRevision"]!.GetValue<int>() + 4 * Lost;
        });
        world.Reopen();
        double before = world.Opens(_ => { });
        world.EveryoneStops(people);
        double after = world.Opens(_ => { });
        Require(after < 2 * before + 1, $"Opening takes {after:F1} s with {people} stops and {before:F1} s without.");
        world.Reopen();
        Require(Enumerable.Range(0, people).All(i => world.Mind($"p{i}") is { Place: "porch", LastStop: not null }), "Everyone must still be where they stopped.");
    }

    /// <summary>In a running world: changes to the map, people who come and go, and news about a region.</summary>
    private static void CheckRunning(string root)
    {
        const int people = 1_000, changes = 6_000, news = 50;
        var took = new[] { 1, Lost }.Select(lost =>
        {
            using var world = new World(root, $"running{lost}", people: people, hunger: 1) { Timed = true };
            string chest = world.Supply();
            world.Change("attach", "hub", chest);
            world.Change("add", "far");
            world.Game.DefineRegion(new("setup", 0, "north"));
            var gone = Enumerable.Range(0, lost).Select(_ => world.Supply()).ToArray();
            world.Saved();
            world.Replace(map =>
            {
                var hub = map["sites"]!.AsArray().Single(s => s!["siteId"]!.GetValue<string>() == "hub")!;
                for (int i = 0; i < lost; i++)
                {
                    string id = $"stall{i:00000}";
                    map["sites"]!.AsArray().Add(new JsonObject { ["siteId"] = id, ["neighbors"] = new JsonArray(), ["targets"] = new JsonArray() });
                    hub["neighbors"]!.AsArray().Add(id);
                    hub["targets"]!.AsArray().Add(gone[i]);
                    map["retiredSites"]!.AsArray().Add(id);
                    map["detached"]!.AsArray().Add(gone[i]);
                    map["detachedAt"]!.AsArray().Add(new JsonObject { ["key"] = gone[i], ["revision"] = 1 });
                }
                map["foldedThroughRevision"] = map["foldedThroughRevision"]!.GetValue<int>() + 5 * lost;
            });
            double Took(Action what)
            {
                var watch = Stopwatch.StartNew();
                what();
                return watch.Elapsed.TotalSeconds;
            }
            double edits = Took(() =>
            {
                for (int i = 0; i < changes; i++)
                {
                    world.Change("retire", world.Place($"tent{i}"));
                    world.Change("detach", "hub", chest);
                    world.Change("attach", "hub", chest);
                }
            });
            double days = Took(() => { for (int i = 0; i < 20; i++) world.Advance(10); });
            Require(world.Game.ReadAutonomy(new()).Tick == 200 && world.Mind("p7").Turns > 10, $"Setup: p7 made {world.Mind("p7").Turns} steps.");
            double regions = Took(() =>
            {
                for (int i = 0; i < news; i++) world.Game.BindRegionSite(new($"news{i}", 200, "north", "far", i % 2 == 0 ? "bind" : "unbind"));
            });
            return (edits, days, regions);
        }).ToArray();
        void Same(string what, double few, double many) =>
            Require(many < 4 * few + 1, $"{what} takes {many:F1} s where {Lost} neighbors and targets are gone, and {few:F1} s where one is.");
        Same($"Changing the map {5 * changes} times", took[0].edits, took[1].edits);
        Same($"Living there with {people} people", took[0].days, took[1].days);
        Same($"Telling {people} people about a region {news} times", took[0].regions, took[1].regions);
    }
}
