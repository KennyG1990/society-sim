#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using SocietySim.Hosting;

/// <summary>The limits for sites, exits and targets count what is in use, so a world can keep making places for years (#415).</summary>
internal static class PlacesInUseContract
{
    private const int Sites = 2_048, Exits = 64, Targets = 256;
    private const string TooManySites = "Duplicate or excess site.", TooManyExits = "Exit limit.", TooManyTargets = "Target limit.",
        Retired = "A retired site ID can't be used again.", TooMuch = "more in use than the limits allow",
        TooManyChanges = "holds more than its changes could have made", TooMuchSeen = "holds more than a site can have in use";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    /// <summary>A hub with a kitchen next door. Food doesn't run down, so a person eats once and then stays at the hub.</summary>
    private sealed class World : IDisposable
    {
        private readonly HostManifest manifest;
        private readonly string slot;
        private int revision, supplied;
        internal EngineSession Game { get; private set; }

        internal World(string root, string name, string? encoding = "br2", int people = 0)
        {
            bool folding = encoding == "br2";
            slot = Path.Combine(root, $"places-{name}-{encoding ?? "plain"}.sim");
            manifest = new(1, "places", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
            {
                CheckpointEncoding = encoding,
                Compaction = folding ? new CompactionPolicy(8, 8, 8) { RetainHabitatChanges = 0 } : null
            };
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("food", 100, 0));
            Game.DefineResource(new("bread", 1_000));
            Game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)]));
            Game.SupplyTarget(new("oven", "bread", 1_000, 1));
            Game.SetupAutonomy(new([new("hub", ["kitchen"], []), new("kitchen", ["hub"], ["oven"])], Execution: "sim", Retention: 100_000));
            for (int i = 0; i < people; i++)
            {
                Game.BindActor(new($"p{i}", $"p{i}", "worker"));
                Game.AddNeed(new($"p{i}", "food", 40));
                Game.EnrollActor(new($"p{i}", "hub", 80));
            }
        }

        internal void Change(string kind, string site, string? other = null)
        {
            Require(Game.ReviseHabitat(new(revision + 1, kind, site, other)), $"{kind} {site} {other} was not applied.");
            revision++;
        }

        internal void Refused(string expected, string kind, string site, string? other = null)
        {
            string answer = "accepted";
            try { Game.ReviseHabitat(new(revision + 1, kind, site, other)); }
            catch (ArgumentException ex) { answer = ex.Message; }
            Require(answer.Contains(expected, StringComparison.Ordinal), $"{kind} {site} {other}: expected '{expected}', got '{answer}'.");
        }

        /// <summary>Adds a site next to the hub, or next to another one.</summary>
        internal string Place(string id, string from = "hub")
        {
            Change("add", id);
            Change("connect", from, id);
            return id;
        }

        internal string Supply()
        {
            string id = $"chest{supplied++}";
            Game.SupplyTarget(new(id, "bread", 1, 1));
            return id;
        }

        internal Mind Mind(string actor) => Game.ReadAutonomy(new(actor)).Actor!;
        internal Sighting Seen(string actor, string site) => Mind(actor).Sightings.Single(s => s.SiteId == site);

        internal void Advance(int ticks)
        {
            var now = Game.ReadAutonomy(new());
            Require(Game.AdvanceAutonomy(new(now.Tick + ticks, 512, now.Batch + 1)).CaughtUp, "Setup: the clock fell behind.");
        }

        /// <summary>Makes a person look around where they are.</summary>
        internal void LookAround(string actor)
        {
            long tick = Game.ReadAutonomy(new()).Tick;
            for (int i = 0; i < 50 && Seen(actor, "hub").Tick <= tick; i++) Advance(10);
            Require(Mind(actor).Place == "hub" && Seen(actor, "hub").Tick > tick, $"Setup: {actor} never looked around the hub.");
        }

        internal void Reopen()
        {
            Game.Save();
            Game.Dispose();
            Game = EngineSession.Connect(manifest, slot);
        }

        internal JsonObject Saved()
        {
            Game.Save();
            byte[] data = File.ReadAllBytes(slot);
            int body = Array.IndexOf(data, (byte)'\n') + 1 + SHA256.HashSizeInBytes;
            using var text = new BrotliStream(new MemoryStream(data, body, data.Length - body), CompressionMode.Decompress);
            return JsonNode.Parse(text)!.AsObject();
        }

        /// <summary>Expects an edited save to be refused, even though its checksum is right.</summary>
        internal void Forged(string expected, Action<JsonObject> change) => Forged(expected, "foldedMap", change);

        internal void ForgedSight(string expected, string actor, Action<JsonObject> change) => Forged(expected, null, autonomy =>
            change(autonomy["minds"]!.AsArray().Single(m => m!["profile"]!["actorId"]!.GetValue<string>() == actor)!["sightings"]!.AsArray()
                .Single(x => x!["siteId"]!.GetValue<string>() == "hub")!.AsObject()));

        /// <summary>Opens an edited save and measures how long that takes.</summary>
        internal double Opens(Action<JsonObject> change)
        {
            string copy = Edited("foldedMap", change);
            var watch = Stopwatch.StartNew();
            EngineSession.Connect(manifest, copy).Dispose();
            return watch.Elapsed.TotalSeconds;
        }

        private void Forged(string expected, string? part, Action<JsonObject> change)
        {
            string copy = Edited(part, change), answer = "opened";
            try { EngineSession.Connect(manifest, copy).Dispose(); }
            catch (InvalidDataException ex) { answer = ex.InnerException?.Message ?? ex.Message; }
            Require(answer.Contains(expected, StringComparison.Ordinal), $"Expected '{expected}', got '{answer}'.");
        }

        private string Edited(string? part, Action<JsonObject> change)
        {
            var save = Saved();
            var autonomy = save["behavior"]!["autonomy"]!.AsObject();
            change(part == null ? autonomy : autonomy[part]!.AsObject());
            // The number of folded changes is in the save twice.
            save["epoch"]!["foldedHabitatChanges"] = autonomy["foldedMap"]!["foldedThroughRevision"]!.GetValue<int>();
            using var packed = new MemoryStream();
            using (var brotli = new BrotliStream(packed, CompressionLevel.Fastest, leaveOpen: true))
                brotli.Write(Encoding.UTF8.GetBytes(save.ToJsonString()));
            byte[] body = packed.ToArray();
            string copy = slot + ".forged";
            File.WriteAllBytes(copy, [.. "SocietySim.Host/E\n"u8, .. SHA256.HashData(body), .. body]);
            return copy;
        }

        public void Dispose() => Game.Dispose();
    }

    private static void Drop(JsonArray list, string id) => list.Remove(list.Single(x => x!.GetValue<string>() == id));

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        foreach (string? encoding in new[] { "br2", "br1", null })
        {
            CheckSites(root, encoding);
            CheckExits(root, encoding);
            CheckTargets(root, encoding);
        }
        CheckEditedSaves(root);
        CheckOpeningTime(root);
        CheckNotes(root);
        CheckYears(root);
        Console.WriteLine("PASS: PlacesInUse (#415) retired sites, their exits and detached targets make room again, and people don't note lost places forever.");
    }

    private static void CheckSites(string root, string? encoding)
    {
        using var world = new World(root, "sites", encoding);
        for (int i = 2; i < Sites; i++) world.Change("add", $"s{i}");
        world.Refused(TooManySites, "add", "new0");
        for (int i = 2; i < 5; i++) world.Change("retire", $"s{i}");
        world.Reopen();
        for (int i = 0; i < 3; i++) world.Change("add", $"new{i}");
        void Full()
        {
            world.Refused(TooManySites, "add", "new3");
            foreach (string kind in new[] { "add", "retire", "shelter" }) world.Refused(Retired, kind, "s2");
            world.Refused("Missing endpoint.", "connect", "hub", "s2");
        }
        Full();
        world.Reopen();
        Full();
        if (encoding == "br2") world.Forged(TooMuch, map => Drop(map["retiredSites"]!.AsArray(), "s3"));
        world.Change("retire", "new1");
        world.Change("add", "new3");
        world.Refused(TooManySites, "add", "new4");
    }

    private static void CheckExits(string root, string? encoding)
    {
        using var world = new World(root, "exits", encoding);
        for (int i = 1; i < Exits; i++) world.Place($"s{i}");
        world.Change("add", "next");
        world.Refused(TooManyExits, "connect", "hub", "next");
        // A closed road may open again, so it keeps its place.
        world.Change("disconnect", "hub", "s1");
        world.Refused(TooManyExits, "connect", "hub", "next");
        world.Change("connect", "hub", "s1");
        world.Change("retire", "s2");
        world.Change("disconnect", "hub", "s3");
        world.Change("retire", "s3");
        world.Reopen();
        world.Change("connect", "hub", "next");
        world.Place("last");
        world.Change("add", "over");
        world.Refused(TooManyExits, "connect", "hub", "over");
        world.Reopen();
        world.Refused(TooManyExits, "connect", "hub", "over");
        if (encoding == "br2") world.Forged(TooMuch, map => Drop(map["retiredSites"]!.AsArray(), "s2"));
    }

    private static void CheckTargets(string root, string? encoding)
    {
        using var world = new World(root, "targets", encoding);
        var chests = Enumerable.Range(0, Targets + 3).Select(_ => world.Supply()).ToArray();
        foreach (string chest in chests[..Targets]) world.Change("attach", "hub", chest);
        world.Refused(TooManyTargets, "attach", "hub", chests[Targets]);
        world.Refused("Target already attached.", "attach", "hub", chests[0]);
        for (int i = 0; i < 3; i++) world.Change("detach", "hub", chests[i]);
        world.Reopen();
        for (int i = 0; i < 2; i++) world.Change("attach", "hub", chests[Targets + i]);
        world.Change("attach", "hub", chests[0]);
        void Full()
        {
            // An old target needs room to come back, just as a new one does.
            world.Refused(TooManyTargets, "attach", "hub", chests[1]);
            world.Refused(TooManyTargets, "attach", "hub", chests[Targets + 2]);
        }
        Full();
        world.Reopen();
        Full();
        if (encoding == "br2") world.Forged(TooMuch, map => Drop(map["detached"]!.AsArray(), chests[1]));
        world.Refused("Occupied or duplicate target.", "attach", "kitchen", chests[1]);
        world.Change("detach", "hub", chests[5]);
        world.Change("attach", "hub", chests[1]);
        world.Refused(TooManyTargets, "attach", "hub", chests[5]);
    }

    private static void CheckEditedSaves(string root)
    {
        // 70 exits and 260 targets at the hub, more than may be in use at once.
        using var world = new World(root, "edited", people: 1);
        world.Advance(20);
        for (int i = 0; i < 70; i++)
        {
            world.Place($"s{i:00}");
            if (i >= 10) world.Change("retire", $"s{i - 10:00}");
        }
        world.Change("disconnect", "hub", "s69");
        for (int i = 0; i < 260; i++)
        {
            if (i >= 10) world.Change("detach", "hub", $"chest{i - 10}");
            world.Change("attach", "hub", world.Supply());
        }
        world.LookAround("p0");
        world.Saved();
        world.Reopen();

        // Every addition, retirement, exit, closing, target and detachment took a change of its own.
        var setup = new { Sites = 2, Exits = 2, Targets = 1 };
        int took = 0;
        world.Forged("", map =>
        {
            int Count(string name) => map[name]!.AsArray().Count;
            int Listed(string name) => map["sites"]!.AsArray().Sum(s => s![name]!.AsArray().Count);
            took = Count("sites") - setup.Sites + Count("retiredSites") + Listed("neighbors") - setup.Exits + Count("brokenAt") +
                Listed("targets") - setup.Targets + Count("detachedAt");
            Require(took == map["foldedThroughRevision"]!.GetValue<int>(), $"Setup: {took} entries from {map["foldedThroughRevision"]} changes.");
        });
        world.Forged(TooManyChanges, map => map["foldedThroughRevision"] = took - 1);
        world.Forged(TooManyChanges, map => { map["travelCosts"] = new JsonArray(); map["foldedThroughRevision"] = took - 1; });
        world.Forged(TooManyChanges, map => map["sites"]!.AsArray().Add(new JsonObject { ["siteId"] = "zz", ["neighbors"] = new JsonArray(), ["targets"] = new JsonArray() }));
        world.Forged(TooManyChanges, map => map["retiredSites"]!.AsArray().Add("s65"));

        JsonArray Exits(int from, int count) => [.. Enumerable.Range(from, count).Select(i => (JsonNode)$"s{i:00}")];
        world.ForgedSight("opened", "p0", _ => { });
        world.ForgedSight("opened", "p0", sight => { sight["exits"] = Exits(0, 60); sight["closed"] = Exits(60, 4); });
        world.ForgedSight(TooMuchSeen, "p0", sight => { sight["exits"] = Exits(0, 60); sight["closed"] = Exits(60, 5); });
        world.ForgedSight(TooMuchSeen, "p0", sight => { sight["exits"] = Exits(0, 65); sight.Remove("closed"); });
        JsonArray Chests(int count) => [.. Enumerable.Range(0, count).Select(i => new JsonObject { ["targetId"] = $"chest{i}", ["resourceId"] = "bread", ["available"] = 1 })];
        world.ForgedSight("opened", "p0", sight => sight["targets"] = Chests(Targets));
        world.ForgedSight(TooMuchSeen, "p0", sight => sight["targets"] = Chests(Targets + 1));
        world.ForgedSight("Invalid observation.", "p0", sight => { var all = Chests(3); all[1]!["targetId"] = "oven"; sight["targets"] = all; });
        world.ForgedSight("Invalid remembered map.", "p0", sight => sight["exits"]!.AsArray().Add("nowhere"));
    }

    /// <summary>A busy place collects lost neighbors for years. Opening the save must not take the square of their number.</summary>
    private static void CheckOpeningTime(string root)
    {
        const int lost = 60_000, spread = 300;
        using var world = new World(root, "opening");
        for (int i = 0; i < spread; i++) world.Place($"road{i:000}", i == 0 ? "hub" : $"road{i - 1:000}");
        world.Saved();
        double Opens(bool atHub) => world.Opens(map =>
        {
            var sites = map["sites"]!.AsArray();
            var exits = sites.ToDictionary(s => s!["siteId"]!.GetValue<string>(), s => s!["neighbors"]!.AsArray());
            for (int i = 0; i < lost; i++)
            {
                string id = $"stall{i:00000}", from = atHub ? "hub" : $"road{i % spread:000}";
                sites.Add(new JsonObject { ["siteId"] = id, ["neighbors"] = new JsonArray(), ["targets"] = new JsonArray() });
                exits[from].Add(id);
                map["retiredSites"]!.AsArray().Add(id);
                map["travelCosts"]!.AsArray().Add(new JsonObject { ["from"] = from, ["to"] = id, ["ticks"] = 2 });
                map["disconnected"]!.AsArray().Add(new JsonObject { ["from"] = from, ["to"] = id });
                map["brokenAt"]!.AsArray().Add(new JsonObject { ["from"] = from, ["to"] = id, ["revision"] = 1 });
            }
            map["foldedThroughRevision"] = map["foldedThroughRevision"]!.GetValue<int>() + 4 * lost;
        });
        Opens(false);
        double apart = Opens(false), together = Opens(true);
        Require(together < 4 * apart + 1, $"Opening takes {together:F1} s with {lost} lost neighbors at one place, and {apart:F1} s when they are spread out.");
    }

    private static void CheckNotes(string root)
    {
        using var world = new World(root, "notes", people: 1);
        string State(string site) => world.Game.KnownSite(new("p0", site)).State;
        string[] Notes() => world.Seen("p0", "hub").Removed ?? [];
        // On the way to the kitchen she visits the cellar. From the kitchen she sees the loft and the shed, and later that the shed is closed.
        world.Change("connect", world.Place("cellar"), "hub");
        foreach (string site in new[] { "loft", "shed" }) world.Change("connect", "kitchen", world.Place(site));
        world.Advance(20);
        world.Change("disconnect", "kitchen", "shed");
        world.Game.ReportNeedDelta(new("places", "hungry", "p0", "food", -60, 20, "host", "work"));
        world.Advance(20);
        world.LookAround("p0");
        var kitchen = world.Seen("p0", "kitchen");
        Require(world.Seen("p0", "cellar") != null && kitchen.Exits.SequenceEqual(["hub", "loft"]) && kitchen.Closed!.SequenceEqual(["shed"]),
            "Setup: she must know each place in another way.");
        foreach (string site in new[] { "cellar", "loft", "shed" }) world.Change("retire", site);

        int stalls = 0;
        void Lose(int count, string? closed = null)
        {
            var going = Enumerable.Range(stalls + 1, count).Select(i => world.Place($"stall{i}")).ToList();
            stalls += count;
            if (closed != null)
            {
                going.Add(world.Place(closed));
                world.LookAround("p0");
                world.Change("disconnect", "hub", closed);
            }
            world.LookAround("p0");
            foreach (string site in going) world.Change("retire", site);
            world.LookAround("p0");
            Require(going.All(s => State(s) == "removed"), "She must notice every place that has just gone.");
        }
        Lose(41);
        Lose(20);
        Require(Notes().Length == Exits && State("stall1") == "removed", $"Up to {Exits} notes stay, got {Notes().Length}.");
        Lose(1, closed: "gate");
        void OnlyWhatMatters()
        {
            Require(Notes().SequenceEqual(["cellar", "gate", "loft", "shed", "stall62"]),
                $"Past {Exits} notes, only the new ones and those another memory leads to may stay, got {string.Join(", ", Notes())}.");
            Require(State("cellar") == "removed" && State("loft") == "removed" && State("shed") == "removed" && State("stall1") == "unknown",
                "The answers must follow the notes.");
        }
        OnlyWhatMatters();
        world.Reopen();
        OnlyWhatMatters();
        for (int i = 0; i < 4; i++) Lose(40);
        Require(Notes().Contains("loft") && Notes().Length <= Exits, $"She keeps {Notes().Length} notes after losing {stalls} stalls.");
    }

    private static void CheckYears(string root)
    {
        const int years = 2_600, open = 20, half = years / 2;
        using World reopened = new(root, "reopened", people: 3), running = new(root, "running", people: 3);
        int sizeAtHalf = 0;
        for (int i = 0; i < years; i++)
        {
            foreach (var world in new[] { reopened, running })
            {
                world.Change("connect", world.Place($"stop{i:0000}"), "hub");
                if (i >= open) world.Change("retire", $"stop{i - open:0000}");
                if (i % 10 == 0) world.Advance(10);
            }
            if (i % 400 == 399) reopened.Reopen();
            if (i == half) sizeAtHalf = running.Saved().ToJsonString().Length;
        }
        int grown = running.Saved().ToJsonString().Length - sizeAtHalf;
        Require(grown / (years - half) < 400, $"Each retired place added {grown / (years - half)} characters to the save.");
        for (int i = 0; i < 3; i++)
        {
            string text = JsonSerializer.Serialize(running.Mind($"p{i}"));
            Require(text == JsonSerializer.Serialize(reopened.Mind($"p{i}")), "A world that is reopened now and then must stay the same.");
            Require(running.Mind($"p{i}").Sightings.All(s => (s.Removed?.Length ?? 0) <= Exits), "A person kept too many notes about lost places.");
        }
        Require(JsonNode.DeepEquals(running.Saved()["behavior"], reopened.Saved()["behavior"]), "Both worlds must save the same.");
    }
}
