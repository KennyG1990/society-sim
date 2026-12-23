#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>The limits for sites, exits and targets count what is in use, so a world can keep making places for years (#415).</summary>
internal static class PlacesInUseContract
{
    private const int Sites = 2_048, Exits = 64, Targets = 256;
    private const string TooManySites = "Duplicate or excess site.", TooManyExits = "Exit limit.", TooManyTargets = "Target limit.",
        Retired = "A retired site ID can't be used again.", TooMuch = "more in use than the limits allow";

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

        internal World(string root, string name, bool folding = true, int people = 0)
        {
            slot = Path.Combine(root, $"places-{name}-{folding}.sim");
            manifest = new(1, "places", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
            {
                CheckpointEncoding = folding ? "br2" : null,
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
        internal void Forged(string expected, Action<JsonObject> change)
        {
            var save = Saved();
            change(save["behavior"]!["autonomy"]!["foldedMap"]!.AsObject());
            using var packed = new MemoryStream();
            using (var brotli = new BrotliStream(packed, CompressionLevel.Fastest, leaveOpen: true))
                brotli.Write(Encoding.UTF8.GetBytes(save.ToJsonString()));
            byte[] body = packed.ToArray();
            string copy = slot + ".forged", answer = "opened";
            File.WriteAllBytes(copy, [.. "SocietySim.Host/E\n"u8, .. SHA256.HashData(body), .. body]);
            try { EngineSession.Connect(manifest, copy).Dispose(); }
            catch (InvalidDataException ex) { answer = ex.InnerException?.Message ?? ex.Message; }
            Require(answer.Contains(expected, StringComparison.Ordinal), $"Expected '{expected}', got '{answer}'.");
        }

        public void Dispose() => Game.Dispose();
    }

    private static void Drop(JsonArray list, string id) => list.Remove(list.Single(x => x!.GetValue<string>() == id));

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        foreach (bool folding in new[] { true, false })
        {
            CheckSites(root, folding);
            CheckExits(root, folding);
            CheckTargets(root, folding);
        }
        CheckNotes(root);
        CheckYears(root);
        Console.WriteLine("PASS: PlacesInUse (#415) retired sites, their exits and detached targets make room again, and people don't note lost places forever.");
    }

    private static void CheckSites(string root, bool folding)
    {
        using var world = new World(root, "sites", folding);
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
        if (folding) world.Forged(TooMuch, map => Drop(map["retiredSites"]!.AsArray(), "s3"));
        world.Change("retire", "new1");
        world.Change("add", "new3");
        world.Refused(TooManySites, "add", "new4");
    }

    private static void CheckExits(string root, bool folding)
    {
        using var world = new World(root, "exits", folding);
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
        if (folding) world.Forged(TooMuch, map => Drop(map["retiredSites"]!.AsArray(), "s2"));
    }

    private static void CheckTargets(string root, bool folding)
    {
        using var world = new World(root, "targets", folding);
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
        if (folding) world.Forged(TooMuch, map => Drop(map["detached"]!.AsArray(), chests[1]));
        world.Refused("Occupied or duplicate target.", "attach", "kitchen", chests[1]);
        world.Change("detach", "hub", chests[5]);
        world.Change("attach", "hub", chests[1]);
        world.Refused(TooManyTargets, "attach", "hub", chests[5]);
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
