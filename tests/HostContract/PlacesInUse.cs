#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using SocietySim.Hosting;

/// <summary>The limits for sites, exits and targets count what is in use, so a world can keep making places for years (#415, #478).</summary>
internal static class PlacesInUseContract
{
    private const int Sites = 2_048, Exits = 64, Targets = 256;
    private const string TooManySites = "The limit 'sites' is reached: 2048.", TooManyExits = "The limit 'exits' of site 'hub' is reached: 64.", TooManyTargets = "The limit 'attachedTargets' of site 'hub' is reached: 256.",
        Retired = "A retired site ID can't be used again.", TooMuch = "more in use than the limits allow",
        TooManyChanges = "holds more than its changes could have made", TooMuchSeen = "holds more than a site can have in use";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    /// <summary>A hub with a kitchen next door. Food doesn't run down, so a person eats once and then stays at the hub.</summary>
    internal sealed class World : IDisposable
    {
        private readonly HostManifest manifest;
        private readonly string slot;
        private int revision, supplied;
        internal EngineSession Game { get; private set; }

        internal World(string root, string name, string? encoding = "br2", int people = 0, bool host = false, int retain = 0, int hunger = 0)
        {
            bool folding = encoding == "br2";
            slot = Path.Combine(root, $"places-{name}-{encoding ?? "plain"}.sim");
            manifest = new(1, "places", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "regions"])
            {
                CheckpointEncoding = encoding,
                Compaction = folding ? new CompactionPolicy(8, 8, 8) { RetainHabitatChanges = retain } : null
            };
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("food", 100, hunger));
            Game.DefineResource(new("bread", 1_000));
            Game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)]));
            Game.SupplyTarget(new("oven", "bread", 1_000, 1));
            Game.SetupAutonomy(new([new("hub", ["kitchen"], []), new("kitchen", ["hub"], ["oven"])], Execution: host ? "host" : "sim", Retention: 100_000));
            for (int i = 0; i < people; i++)
            {
                Game.BindActor(new($"p{i}", $"p{i}", "worker"));
                Game.AddNeed(new($"p{i}", "food", 40));
                Game.EnrollActor(new($"p{i}", "hub", 80));
            }
        }

        /// <summary>The overview goes through the whole map. Where only the changes are timed, nobody asks for it.</summary>
        internal bool Timed { get; init; }

        internal void Change(string kind, string site, string? other = null, int cost = 1)
        {
            // What the overview says must agree with what happens.
            string? limit = Timed ? null : kind switch { "add" => "sites", "attach" => "attachedTargets", "connect" => "exits", _ => null };
            var row = limit == null ? null : LimitProbe.Row(Game, limit);
            Require(Game.ReviseHabitat(new(revision + 1, kind, site, other, cost)), $"{kind} {site} {other} was not applied.");
            var then = limit == null ? null : LimitProbe.Row(Game, limit);
            Require(row == null || row.Used < row.Allowed || row.OwnerId != null && (row.OwnerId != site || then == row), $"{kind} {site} {other} was accepted, but the overview said {row}.");
            revision++;
        }

        /// <summary>Makes a change if it's allowed, and returns why not otherwise.</summary>
        internal string Try(string kind, string site, string? other, int cost)
        {
            try { Change(kind, site, other, cost); }
            catch (ArgumentException ex) { return ex.Message; }
            return "";
        }

        /// <summary>Everything the engine knows about the map, in a fixed order.</summary>
        internal string Map()
        {
            object behavior = Field(Game, "behavior"), lists = Property(behavior, "Map");
            var text = new StringBuilder();
            var retired = (HashSet<string>)Field(behavior, "retiredSites");
            var disconnected = (HashSet<(string, string)>)Field(behavior, "disconnected");
            var detached = (HashSet<string>)Field(behavior, "detached");
            // The lists of a site are only brought up to date when they're needed.
            Call(lists, "Finish");
            foreach (var site in ((Dictionary<string, Site>)Field(behavior, "sites")).Values.OrderBy(s => s.SiteId, StringComparer.Ordinal))
            {
                text.AppendLine(JsonSerializer.Serialize(site));
                Func<string, bool> leads = x => !retired.Contains(x) && !disconnected.Contains((site.SiteId, x)), here = x => !detached.Contains(x);
                foreach (var (name, all, used, most) in new[] { ("Exits", site.Neighbors, leads, Exits), ("Targets", site.Targets, here, Targets) })
                {
                    var open = (IReadOnlyList<string>)Call(lists, name, site.SiteId)!;
                    Require(open.Count <= most && open.Where(used).SequenceEqual(all.Where(used)),
                        $"{site.SiteId} has {open.Count} {name.ToLowerInvariant()} to look at, but {all.Count(used)} are in use.");
                }
            }
            foreach (string name in new[] { "retiredSites", "disconnected", "travel", "brokenAt", "detached", "detachedAt" })
                text.Append(name).Append(": ").AppendJoin(' ', ((IEnumerable)Field(behavior, name)).Cast<object>().Select(x => x.ToString()).Order(StringComparer.Ordinal)).AppendLine();
            return text.ToString();
        }

        /// <summary>What the engine looks up when it checks a stop: was there a road, how long was it, and was the place gone?</summary>
        internal (bool Open, int Ticks, bool Retired) Past(string from, string to, int at)
        {
            object behavior = Field(Game, "behavior"), past = Call(behavior, "PastMap")!;
            return ((bool)Call(past, "Connected", from, to, at)!, (int)Call(past, "Ticks", from, to, at)!, (bool)Call(past, "Retired", to, at)!);
        }

        internal int Revision => revision;
        internal int Folded => (int)Property(Field(Game, "behavior"), "foldedThrough");

        private static object Field(object of, string name) => of.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(of)!;

        private static object Property(object of, string name) => of.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(of)!;
        private static object? Call(object of, string name, params object[] with) =>
            of.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(of, with);

        internal void Refused(string expected, string kind, string site, string? other = null)
        {
            string answer = "accepted";
            try { Game.ReviseHabitat(new(revision + 1, kind, site, other)); }
            catch (ArgumentException ex) { answer = ex.Message; }
            Require(answer.Contains(expected, StringComparison.Ordinal), $"{kind} {site} {other}: expected '{expected}', got '{answer}'.");
            if (expected.StartsWith("The limit '", StringComparison.Ordinal)) LimitProbe.Room(Game, expected.Split('\'')[1], 0, kind == "add" ? null : site);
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
            for (long batch = now.Batch + 1; ; batch++)
                if (Game.AdvanceAutonomy(new(now.Tick + ticks, 512, batch)).CaughtUp) return;
        }

        /// <summary>Everyone sets out for the kitchen and stops at the porch.</summary>
        internal void EveryoneStops(int people)
        {
            var now = Game.ReadAutonomy(new());
            for (long batch = now.Batch + 1; ; batch++)
                if (Game.AdvanceAutonomy(new(now.Tick + 1, 512, batch)).CaughtUp) break;
            for (int i = 0; i < people; i++) Stops($"p{i}");
        }

        internal void Stops(string actor)
        {
            var step = Mind(actor).Step ?? throw new Exception($"Setup: {actor} stays at home.");
            Require(step.Destination == "kitchen" && Game.StopJourney(new("places", $"stop-{actor}", actor, 0, step.Token, "hub", "kitchen", "porch",
                Game.ReadAutonomy(new()).Tick, revision, "chat")), $"Setup: {actor} did not stop.");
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

        internal void ForgedChanges(string expected, Action<JsonArray> change) => Forged(expected, null, autonomy => change(autonomy["changes"]!.AsArray()));

        internal void ForgedSight(string expected, string actor, Action<JsonObject> change) => Forged(expected, null, autonomy =>
            change(autonomy["minds"]!.AsArray().Single(m => m!["profile"]!["actorId"]!.GetValue<string>() == actor)!["sightings"]!.AsArray()
                .Single(x => x!["siteId"]!.GetValue<string>() == "hub")!.AsObject()));

        /// <summary>Goes on with an edited save.</summary>
        internal void Replace(Action<JsonObject> change)
        {
            string copy = Edited("foldedMap", change);
            Game.Dispose();
            File.Move(copy, slot, overwrite: true);
            Game = EngineSession.Connect(manifest, slot);
            revision = (int)Property(Field(Game, "behavior"), "CurrentMapRevision");
        }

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
            CheckTrees(root, encoding);
            CheckTargets(root, encoding);
        }
        CheckEditedSaves(root);
        CheckEditedChanges(root);
        CheckRandomChanges(root);
        CheckSeen(root);
        CheckAround(root);
        CheckSavedAgain(root);
        CheckNotes(root);
        CheckClosedNotes(root);
        CheckClosedNotesOfTwo(root);
        CheckYears(root);
        Console.WriteLine("PASS: PlacesInUse (#415, #478) retired sites, exits that are gone and detached targets make room again, and people don't note lost places forever.");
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
        // A road can change its length in a full place. A door that's only shut keeps its place there.
        world.Change("connect", "hub", "s1", 7);
        Require(world.Game.SetPassage(new("hub", "s1", Open: false, 1)), "Setup: the door was not shut.");
        world.Refused(TooManyExits, "connect", "hub", "next");
        // A road that's gone makes room. It needs room itself to come back.
        world.Change("disconnect", "hub", "s1");
        world.Change("connect", "hub", "next");
        world.Refused(TooManyExits, "connect", "hub", "s1");
        world.Change("retire", "s2");
        world.Change("disconnect", "hub", "s3");
        world.Change("retire", "s3");
        world.Reopen();
        world.Change("connect", "hub", "s1");
        world.Place("last");
        world.Change("add", "over");
        world.Refused(TooManyExits, "connect", "hub", "over");
        world.Change("disconnect", "hub", "s4");
        void Full()
        {
            world.Refused("Not connected.", "disconnect", "hub", "s4");
            world.Change("connect", "hub", "over");
            world.Refused(TooManyExits, "connect", "hub", "s4");
            world.Change("disconnect", "hub", "over");
        }
        Full();
        world.Reopen();
        Full();
        world.Change("connect", "hub", "over");
        if (encoding != "br2") return;
        world.Forged(TooMuch, map => Drop(map["retiredSites"]!.AsArray(), "s2"));
        world.Forged(TooMuch, map => { var gone = map["disconnected"]!.AsArray(); gone.Remove(gone.Single(x => x!["to"]!.GetValue<string>() == "s4")); });
    }

    /// <summary>A woodcutter goes from the same shed to another tree for every job (#478).</summary>
    private static void CheckTrees(string root, string? encoding)
    {
        using var world = new World(root, "trees", encoding, retain: 8);
        for (int i = 0; i < 1_000; i++)
        {
            world.Change("disconnect", "hub", world.Place($"tree{i}"));
            if (i is 63 or 64 or 500) world.Reopen();
        }
        // Nobody has to look through the ones that are gone for good.
        for (int i = 0; i < 2 * Exits; i++) world.Change("retire", world.Place($"stump{i}"));
        world.Map();
        // The hub still leads to the kitchen, so there's room for 63 of them at a time.
        for (int i = 0; i < Exits - 1; i++) world.Change("connect", "hub", $"tree{i * 10}");
        world.Refused(TooManyExits, "connect", "hub", "tree999");
        world.Reopen();
        world.Refused(TooManyExits, "connect", "hub", "tree999");
        world.Change("disconnect", "hub", "tree0");
        world.Change("connect", "hub", "tree999");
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
        // They can still know of more roads than that which are gone.
        world.ForgedSight("opened", "p0", sight => { sight["exits"] = Exits(0, 60); sight["closed"] = Exits(60, 5); });
        world.ForgedSight(TooMuchSeen, "p0", sight => { sight["exits"] = Exits(0, 65); sight.Remove("closed"); });
        JsonArray Chests(int count) => [.. Enumerable.Range(0, count).Select(i => new JsonObject { ["targetId"] = $"chest{i}", ["resourceId"] = "bread", ["available"] = 1 })];
        world.ForgedSight("opened", "p0", sight => sight["targets"] = Chests(Targets));
        world.ForgedSight(TooMuchSeen, "p0", sight => sight["targets"] = Chests(Targets + 1));
        world.ForgedSight("Invalid observation.", "p0", sight => { var all = Chests(3); all[1]!["targetId"] = "oven"; sight["targets"] = all; });
        world.ForgedSight("Invalid remembered map.", "p0", sight => sight["exits"]!.AsArray().Add("nowhere"));
        foreach (string list in new[] { "exits", "targets" })
        {
            world.ForgedSight($"'{list}'", "p0", sight => sight.Remove(list));
            world.ForgedSight(list == "exits" ? "'Exits'" : "'Targets'", "p0", sight => sight[list] = null);
        }
        // An empty entry in a list is refused like any other damage.
        foreach (var (list, answer) in new[] { ("exits", "Invalid remembered map."), ("targets", "cannot be null"), ("closed", "Invalid"), ("costs", "Invalid remembered map.") })
            world.ForgedSight(answer, "p0", sight => sight[list] = new JsonArray((JsonNode?)null));
        world.ForgedSight("opened", "p0", sight => sight["costs"] = new JsonArray(new JsonObject { ["to"] = sight["exits"]![0]!.GetValue<string>(), ["ticks"] = 2 }));

        // Whatever the order in the save, the next one lists everything in the same order again.
        string before = world.Saved()["behavior"]!["autonomy"]!["foldedMap"]!.ToJsonString();
        world.Replace(map =>
        {
            foreach (string list in new[] { "sites", "retiredSites", "disconnected", "travelCosts", "brokenAt", "detached", "detachedAt" }) Turn(map[list]!.AsArray());
            foreach (var site in map["sites"]!.AsArray()) { Turn(site!["neighbors"]!.AsArray()); Turn(site["targets"]!.AsArray()); }
        });
        Require(world.Saved()["behavior"]!["autonomy"]!["foldedMap"]!.ToJsonString() == before, "The order in an edited save must not last.");
    }

    private static void Turn(JsonArray list)
    {
        var all = list.Reverse().ToArray();
        list.Clear();
        foreach (var item in all) list.Add(item);
    }

    /// <summary>A busy place collects lost neighbors for years. Opening the save must not take the square of their number.</summary>
    /// <summary>The changes that a save still lists are made again when it's opened. They can't go over the limits either.</summary>
    private static void CheckEditedChanges(string root)
    {
        using var world = new World(root, "changes", retain: 12);
        world.Change("add", "spare");
        for (int i = 1; i < Exits; i++) world.Place($"s{i}");
        for (int i = 0; i < Targets; i++) world.Change("attach", "hub", world.Supply());
        string chest = world.Supply(), more = world.Supply();
        // The save lists these. The hub is full before and after them.
        world.Change("retire", "s1");
        world.Place("late");
        world.Change("detach", "hub", "chest1");
        world.Change("attach", "hub", "chest1");
        world.Change("detach", "hub", "chest2");
        world.Change("attach", "hub", chest);
        world.Refused(TooManyExits, "connect", "hub", "spare");
        world.Refused(TooManyTargets, "attach", "hub", more);
        world.Reopen();
        world.Refused(TooManyExits, "connect", "hub", "spare");
        world.Refused(TooManyTargets, "attach", "hub", more);
        Require(world.Revision - world.Folded == 12, $"Setup: the save lists {world.Revision - world.Folded} changes.");
        foreach (var (kind, other, expected) in new[] { ("connect", "spare", TooManyExits), ("attach", more, TooManyTargets) })
            world.ForgedChanges(expected, changes =>
            {
                var change = changes[^1]!.DeepClone().AsObject();
                (change["revision"], change["kind"], change["siteId"], change["other"]) = (world.Revision + 1, kind, "hub", other);
                changes.Add(change);
            });
    }

    /// <summary>
    /// Reopening repeats the map changes in one go, and folding them does too. Both must give the map that the running world made one change at a time.
    /// And whoever asks about an earlier map must get the answer that was right then.
    /// </summary>
    private static void CheckRandomChanges(string root)
    {
        int accepted = 0, refused = 0, foldedWhileRunning = 0;
        for (int seed = 1; seed <= 20; seed++)
        {
            var random = new Random(seed);
            using var running = new World(root, $"random{seed}", null);
            using var reopened = new World(root, $"random{seed}-again", null);
            using var folded = new World(root, $"random{seed}", "br2");
            using var kept = new World(root, $"random{seed}-kept", "br2", retain: 30);
            World[] all = [running, reopened, folded, kept];
            var roads = new Dictionary<(string, string), List<(int Revision, bool Open, int Ticks)>>();
            var gone = new Dictionary<string, int>();
            var places = new List<string> { "hub", "kitchen" };
            var chests = new List<string> { "oven" };
            // Close to the limits of the hub, so that they decide something.
            for (int i = 0; i < Exits - 6; i++)
            {
                foreach (var world in all) world.Place($"s{i:00}");
                places.Add($"s{i:00}");
                roads[("hub", $"s{i:00}")] = [(running.Revision, true, 1)];
            }
            for (int i = 0; i < Targets - 6; i++)
            {
                foreach (var world in all) world.Change("attach", "hub", world.Supply());
                chests.Add($"chest{i}");
            }
            int made = places.Count, foldedAtFirst = kept.Folded;
            for (int step = 0; step < 500; step++)
            {
                if (step is 200 or 400)
                {
                    reopened.Reopen();
                    folded.Reopen();
                    // This one folds its changes while it runs, and is asked about earlier maps before and after that.
                    if (step == 400 && seed % 2 == 0) kept.Reopen();
                    string map = running.Map();
                    Require(reopened.Map() == map, $"Seed {seed}, change {step}: reopening gives another map.");
                    Require(folded.Map() == map && kept.Map() == map, $"Seed {seed}, change {step}: folding gives another map.");
                }
                if (random.Next(20) == 0)
                    foreach (var world in all)
                        for (int look = 0; look < 200; look++)
                        {
                            var road = random.Next(3) > 0 ? roads.Keys.ElementAt(random.Next(roads.Count)) : (places[random.Next(places.Count)], places[random.Next(places.Count)]);
                            int at = random.Next(8) switch { 0 => 0, 1 => Math.Max(1, world.Folded), 2 => world.Revision, _ => random.Next(Math.Max(1, world.Folded), world.Revision + 1) };
                            var known = roads.GetValueOrDefault(road, []).Where(r => r.Revision <= at).ToArray();
                            bool open = known.Length > 0 ? known[^1].Open : road is ("hub", "kitchen") or ("kitchen", "hub");
                            var past = world.Past(road.Item1, road.Item2, at);
                            Require(past.Open == open && past.Retired == (gone.TryGetValue(road.Item2, out int since) && since <= at),
                                $"Seed {seed}, change {step}, {road} at {at} of {world.Revision}, folded {world.Folded}: {past}, but open {open}.");
                            // The map before the first change says nothing about the time a road takes.
                            int ticks = known.Where(r => r.Open).Select(r => r.Ticks).LastOrDefault(1);
                            Require(at == 0 || past.Ticks == ticks, $"Seed {seed}, change {step}, {road} at {at} of {world.Revision}, folded {world.Folded}: {past}, but {ticks} ticks.");
                        }
                string from = random.Next(3) == 0 ? places[random.Next(places.Count)] : "hub", place = places[random.Next(places.Count)];
                (string kind, string site, string? other) = random.Next(10) switch
                {
                    0 => ("add", $"s{made++}", null),
                    1 => ("retire", place, null),
                    2 or 3 or 4 => ("connect", from, place),
                    5 or 6 => ("disconnect", from, place),
                    7 => ("detach", from, chests[random.Next(chests.Count)]),
                    8 => ("attach", from, chests[random.Next(chests.Count)]),
                    _ => ("attach", from, "new")
                };
                if (kind == "add") places.Add(site);
                if (other == "new")
                {
                    foreach (var world in all) other = world.Supply();
                    chests.Add(other);
                }
                int cost = kind == "connect" ? random.Next(1, 5) : 1;
                string answer = running.Try(kind, site, other, cost);
                if (answer == "" && kind == "retire") gone.Add(site, running.Revision);
                if (answer == "" && (kind is "connect" or "disconnect"))
                {
                    if (!roads.TryGetValue((site, other!), out var changes)) roads.Add((site, other!), changes = []);
                    changes.Add((running.Revision, kind == "connect", cost));
                }
                foreach (var world in all.Skip(1))
                    Require(world.Try(kind, site, other, cost) == answer, $"Seed {seed}, change {step}: {kind} {site} {other} gets different answers.");
                if (answer == "") accepted++; else refused++;
            }
            if (kept.Folded > foldedAtFirst) foldedWhileRunning++;
        }
        Require(accepted > 3_000 && refused > 1_000 && foldedWhileRunning > 5, $"Setup: {accepted} changes accepted, {refused} refused, folded in {foldedWhileRunning} worlds.");
    }

    /// <summary>What is new at a place is there for whoever looks, and what is gone isn't.</summary>
    private static void CheckSeen(string root)
    {
        using var world = new World(root, "seen", people: 1);
        string[] Here() => world.Seen("p0", "hub").Targets.Select(t => t.TargetId).ToArray();
        string chest = world.Supply(), other = world.Supply();
        world.Advance(20);
        world.Change("attach", "hub", chest);
        world.LookAround("p0");
        Require(Here().SequenceEqual([chest]), $"She must see the chest, got {string.Join(", ", Here())}.");
        world.Change("attach", "hub", other);
        world.LookAround("p0");
        Require(Here().SequenceEqual([chest, other]), $"She must see both chests, got {string.Join(", ", Here())}.");
        world.Change("detach", "hub", chest);
        world.LookAround("p0");
        Require(Here().SequenceEqual([other]), $"She must see one chest, got {string.Join(", ", Here())}.");
    }

    /// <summary>What else asks for the neighbors and targets of a place: news about a region, a closed door, and stock that refills until its place is gone.</summary>
    private static void CheckAround(string root)
    {
        using var world = new World(root, "around", people: 1);
        world.Game.DefineRegion(new("setup", 0, "north"));
        world.Place("next");
        world.Change("add", "far");
        world.Game.BindActor(new("away", "away", "worker"));
        world.Game.AddNeed(new("away", "food", 90));
        world.Game.EnrollActor(new("away", "far", 80));
        Require(world.Game.SetPassage(new("hub", "next", Open: false, 1)), "A door to a neighbor can close.");
        try { world.Game.SetPassage(new("hub", "far", Open: false, 1)); throw new Exception("There is no door to a place that is no neighbor."); }
        catch (ArgumentException ex) { Require(ex.Message == "Unknown passage.", ex.Message); }

        world.Game.SupplyTarget(new("spring", "bread", 1, 1) { RegenUnits = 1, RegenIntervalTicks = 10, RegenCap = 100 });
        world.Change("attach", "next", "spring");
        world.Advance(55);
        world.Change("retire", "next");
        world.Advance(50);
        int left = world.Saved()["behavior"]!["targets"]!.AsArray().Single(t => t!["last"]!["targetId"]!.GetValue<string>() == "spring")!["units"]!.GetValue<int>();
        Require(left == 6, $"The spring refills until its place is gone, got {left}.");

        world.Place("mill");
        long due = world.Mind("away").Due;
        world.Game.BindRegionSite(new("news", 105, "north", "mill", "bind"));
        Require(world.Mind("p0").Due == 105 && world.Mind("away").Due == due, $"Only who is next to it must think again: {world.Mind("p0").Due}, {world.Mind("away").Due}.");
    }

    /// <summary>Changes are folded while someone is under way. A save between two such trips must not come back for the second.</summary>
    private static void CheckSavedAgain(string root)
    {
        using var world = new World(root, "again", people: 1, host: true);
        world.Place("porch");
        world.Change("connect", "porch", "kitchen");
        string Leaves()
        {
            for (int i = 0; i < 50 && world.Mind("p0").Step == null; i++) world.Advance(1);
            Require(world.Mind("p0").Step is { ActionId: null }, "Setup: she never sets out.");
            for (int i = 0; i < 700; i++) world.Change(i % 2 == 0 ? "connect" : "disconnect", "porch", "hub");
            Require(world.Folded > world.Mind("p0").Step!.MapRevision, $"Setup: folded through {world.Folded}.");
            string map = world.Map();
            world.Saved();
            return map;
        }
        Leaves();
        int before = world.Folded;
        world.Stops("p0");
        string last = Leaves();
        Require(world.Folded > before, "Setup: nothing was folded for the second trip.");
        world.Reopen();
        Require(world.Map() == last && world.Mind("p0").Step != null, "The save must hold the map as it is now.");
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

    /// <summary>Roads that are gone don't count any more, so someone who keeps looking can have seen any number of them (#478).</summary>
    private static void CheckClosedNotes(string root)
    {
        using var world = new World(root, "closed", people: 1);
        string State(string site) => world.Game.KnownSite(new("p0", site)).State;
        string[] Notes() => world.Seen("p0", "hub").Closed ?? [];
        // From the kitchen she sees the loft. The hub leads there, too, until it doesn't.
        world.Change("connect", "kitchen", world.Place("loft"));
        world.Change("connect", "loft", "hub");
        world.Advance(20);
        world.Game.ReportNeedDelta(new("places", "hungry", "p0", "food", -60, 20, "host", "work"));
        world.Advance(20);
        world.LookAround("p0");
        Require(world.Seen("p0", "kitchen").Exits.Contains("loft") && world.Seen("p0", "hub").Exits.Contains("loft"), "Setup: she must know two ways to the loft.");
        world.Change("disconnect", "hub", "loft");
        world.LookAround("p0");
        Require(Notes().SequenceEqual(["loft"]), $"Setup: {string.Join(", ", Notes())}.");
        int trees = 0;
        string[] Fell(int count)
        {
            string[] going = [.. Enumerable.Range(trees, count).Select(i => world.Place($"tree{i:000}"))];
            trees += count;
            world.LookAround("p0");
            Require(going.All(t => State(t) == "reachable"), "Setup: she must know the way.");
            foreach (string tree in going) world.Change("disconnect", "hub", tree);
            world.LookAround("p0");
            Require(going.All(t => State(t) == "unreachable"), "She must notice every road that has just gone.");
            return going;
        }
        // The kitchen and 63 roads that are gone: that's what a place could have before, and she still knows all of it.
        Fell(40);
        Fell(22);
        Require(Notes().Length == Exits - 1 && State("tree000") == "unreachable", $"Up to {Exits - 1} roads stay, got {Notes().Length}.");
        var last = Fell(1);
        void OnlyWhatMatters()
        {
            Require(Notes().SequenceEqual(["loft", .. last]), $"Only the new ones and those another memory leads to may stay, got {string.Join(", ", Notes())}.");
            Require(State("loft") == "reachable" && State("tree000") == "unknown", $"The answers must follow the notes: {State("loft")}, {State("tree000")}.");
        }
        OnlyWhatMatters();
        world.Reopen();
        OnlyWhatMatters();
        // One look can show that a full place has lost all its roads. She notices each one, and the save still opens.
        last = Fell(Exits - 1);
        OnlyWhatMatters();
        world.Reopen();
        OnlyWhatMatters();
        // A place she only knew by its closed road is gone for good now. That's news to her.
        world.Change("retire", last[0]);
        world.LookAround("p0");
        Require(State(last[0]) == "removed" && world.Seen("p0", "hub").Removed!.SequenceEqual([last[0]]), $"She must notice that it's gone, got {State(last[0])}.");
    }

    /// <summary>Two places lose the same roads. Neither memory may keep the other one's notes forever.</summary>
    private static void CheckClosedNotesOfTwo(string root)
    {
        using var world = new World(root, "closed-two", people: 1);
        int walks = 0;
        void SeeBoth()
        {
            long tick = world.Game.ReadAutonomy(new()).Tick;
            world.Game.ReportNeedDelta(new("places", $"hungry{walks++}", "p0", "food", -60, tick, "host", "work"));
            bool Been() => world.Mind("p0").Sightings.Any(s => s.SiteId == "kitchen" && s.Tick > tick);
            for (int i = 0; i < 50 && !Been(); i++) world.Advance(5);
            Require(Been(), "Setup: she must have been in the kitchen.");
            world.LookAround("p0");
        }
        string[] last = [];
        for (int trees = 0; trees < 200; trees += 25)
        {
            last = [.. Enumerable.Range(trees, 25).Select(i => world.Place($"tree{i:000}"))];
            foreach (string tree in last) foreach (string from in new[] { "hub", "kitchen" }) world.Change("connect", from, tree);
            SeeBoth();
            foreach (string tree in last) foreach (string from in new[] { "hub", "kitchen" }) world.Change("disconnect", from, tree);
            SeeBoth();
            foreach (string place in new[] { "hub", "kitchen" })
            {
                var seen = world.Seen("p0", place);
                Require(seen.Closed!.Length + seen.Exits.Length <= Exits && last.All(seen.Closed.Contains),
                    $"After {trees + 25} trees she keeps {seen.Closed.Length} notes about closed roads of the {place}.");
            }
        }
        world.Reopen();
        // When such a place is gone for good, she notices at the next look.
        world.Change("retire", last[0]);
        world.LookAround("p0");
        Require(world.Game.KnownSite(new("p0", last[0])).State == "removed", "She must notice that it's gone.");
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
