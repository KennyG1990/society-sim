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

/// <summary>With retainHabitatChanges, a running world folds old map changes instead of refusing new ones for good (#332) and forgets them (#378).</summary>
internal static class HabitatRolloverContract
{
    private const int Limit = 65_536, Retain = 64;
    private const string Full = "Invalid habitat revision.", Conflict = "Conflicting habitat revision.",
        TooOld = "older than the changes that are still known";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Refused(Action act, string expected, string message)
    {
        try { act(); }
        catch (Exception ex) when (ex.Message.Contains(expected, StringComparison.Ordinal)) { return; }
        catch (Exception ex) { throw new Exception($"{message} Got: {ex.Message}"); }
        throw new Exception($"{message} It was accepted.");
    }

    private static HostManifest Manifest(int? retain = Retain) =>
        new(1, "roads", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy(8, 8, 8) { RetainHabitatChanges = retain }
        };

    /// <summary>A host world with a workshop, a triangle of roads, and a door between x and y that opens and closes.</summary>
    private sealed class World : IDisposable
    {
        private readonly string slot;
        private int? retain;
        internal EngineSession Game { get; private set; }
        internal int Changes { get; private set; }

        internal World(string root, string name, int? retain = Retain)
        {
            slot = Path.Combine(root, $"roads-{name}.sim");
            this.retain = retain;
            Game = EngineSession.Connect(Manifest(retain), slot);
            Game.DefineNeed(new("focus", 100, 0));
            Game.DefineResource(new("tool", 100));
            Game.DefineAction(new("craft", 1, "tool", 4, 4, [new("focus", 40)]) { Divisible = true });
            Game.SupplyTarget(new("bench", "tool", 100, 1));
            Game.SetupAutonomy(new([
                new("hub", ["far", "relay"], []), new("relay", ["far", "hub"], []), new("far", ["hub", "relay"], ["bench"]),
                new("x", ["y"], []), new("y", ["x"], [])
            ], Execution: "host", Retention: 1_000));
            Game.BindActor(new("ada", "ada", "worker"));
            Game.AddNeed(new("ada", "focus", 40));
            Game.EnrollActor(new("ada", "hub", 80));
        }

        /// <summary>Makes every road between hub, relay and far take this many ticks.</summary>
        internal void SlowRoads(int ticks)
        {
            foreach (var (from, to) in new[] { ("hub", "relay"), ("relay", "far"), ("hub", "far") })
                Require(Game.ReviseHabitat(new(++Changes, "connect", from, to, ticks)), "Setup: the road was not changed.");
            if (Changes % 2 == 1) Change();
        }

        internal Mind Ada => Game.ReadAutonomy(new("ada")).Actor!;
        internal long Tick => Game.ReadAutonomy(new()).Tick;
        internal int Folded => Game.ReadStats().Epoch?.FoldedHabitatChanges ?? 0;

        internal static HabitatChange Door(int revision) =>
            revision % 2 == 1 ? new(revision, "disconnect", "x", "y") : new(revision, "connect", "x", "y", 1 + revision % 9);

        internal void Change()
        {
            Require(Game.ReviseHabitat(Door(Changes + 1)), "A map change was not applied.");
            Changes++;
        }

        internal void ChangeUpTo(int count)
        {
            while (Changes < count) Change();
        }

        internal void Advance(int ticks = 1)
        {
            var now = Game.ReadAutonomy(new());
            Game.AdvanceAutonomy(new(now.Tick + ticks, 64, now.Batch + 1));
        }

        /// <summary>Runs until ada walks or works, and returns that step.</summary>
        internal PendingStep Step()
        {
            for (int guard = 0; guard < 10; guard++)
            {
                if (Ada.Step is { } step) return step;
                Advance(0);
                if (Ada.Step == null) Advance();
            }
            throw new Exception("Setup: ada never set out.");
        }

        internal JourneyStop StopAtRelay(string id)
        {
            var step = Step();
            Require(step is { ActionId: null, Destination: "far" }, $"Setup: expected a walk to far, got {step}.");
            var stop = new JourneyStop("roads", id, "ada", 0, step.Token, "hub", "far", "relay", Tick, Changes, "divert");
            Require(Game.StopJourney(stop), "Setup: the stop was not applied.");
            return stop;
        }

        internal JsonObject Saved() => Saved(Game, slot);

        internal static JsonObject Saved(EngineSession game, string slot)
        {
            game.Save();
            byte[] data = File.ReadAllBytes(slot);
            int body = Array.IndexOf(data, (byte)'\n') + 1 + SHA256.HashSizeInBytes;
            using var text = new BrotliStream(new MemoryStream(data, body, data.Length - body), CompressionMode.Decompress);
            return JsonNode.Parse(text)!.AsObject();
        }

        internal void Reopen() => ReopenWith(retain);

        internal void ReopenWith(int? newRetain)
        {
            Game.Save();
            Game.Dispose();
            retain = newRetain;
            Game = EngineSession.Connect(Manifest(retain), slot);
        }

        /// <summary>Expects an edited save to be refused, even though its checksum is right.</summary>
        internal void Forged(string expected, Action<JsonObject> change, Action<EngineSession>? opened = null)
        {
            var save = Saved();
            change(save["behavior"]!["autonomy"]!.AsObject());
            using var packed = new MemoryStream();
            using (var brotli = new BrotliStream(packed, CompressionLevel.Fastest, leaveOpen: true))
                brotli.Write(Encoding.UTF8.GetBytes(save.ToJsonString()));
            byte[] body = packed.ToArray();
            string copy = slot + ".forged", refused = "opened";
            File.WriteAllBytes(copy, [.. "SocietySim.Host/E\n"u8, .. SHA256.HashData(body), .. body]);
            try
            {
                using var forged = EngineSession.Connect(Manifest(retain), copy);
                opened?.Invoke(forged);
            }
            catch (InvalidDataException ex) { refused = ex.InnerException?.Message ?? ex.Message; }
            Require(refused.Contains(expected, StringComparison.Ordinal), $"Expected '{expected}', got '{refused}'.");
        }

        public void Dispose() => Game.Dispose();
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("one long session", LongSession), ("old stop", OldStop), ("forged stop", ForgedStop), ("slow road", SlowRoad), ("paused activity", PausedActivity),
        ("trip under way", TripUnderWay), ("refused change", RefusedChange), ("resealed stop", ResealedStop), ("same save", SameSave),
        ("same answers", SameAnswers), ("fingerprints", Fingerprints), ("larger window", LargerWindow),
        ("smaller window", SmallerWindow), ("folding turned off", FoldingTurnedOff), ("no folding", NoFolding)
    ];

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        foreach (var (_, run) in Sections) run(root);
        Console.WriteLine("PASS: HabitatRollover (#332, #378) a running world folds and forgets old map changes, and only trips and work under way hold it back.");
    }

    private static void LongSession(string root)
    {
        using var world = new World(root, "long");
        void Repeats()
        {
            foreach (int revision in new[] { world.Changes - Retain + 1, world.Changes - 1, world.Changes })
            {
                Require(!world.Game.ReviseHabitat(World.Door(revision)), $"Repeating change {revision} must do nothing.");
                Refused(() => world.Game.ReviseHabitat(World.Door(revision) with { SiteId = "hub" }), Conflict, $"A different change {revision} was accepted.");
            }
            string before = world.Game.ReadStats().ToString()!;
            foreach (int revision in new[] { 1, 2, Limit, world.Changes - Retain })
                foreach (var late in new[] { World.Door(revision), World.Door(revision) with { SiteId = "hub" } })
                    Refused(() => world.Game.ReviseHabitat(late), TooOld, $"Change {revision} came too late.");
            Require(world.Game.ReadStats().ToString() == before, "A late repeat must change nothing.");
            Refused(() => world.Game.ReviseHabitat(World.Door(world.Changes + 2)), Full, "A change skipped a revision.");
        }
        while (world.Changes < Limit + 4_000)
        {
            world.ChangeUpTo(world.Changes + 101);
            Require(world.Changes - world.Folded <= Retain + 256, $"The running world kept {world.Changes - world.Folded} changes.");
        }
        Repeats();
        var save = world.Saved();
        var map = save["behavior"]!["autonomy"]!;
        Require(map["changes"]!.AsArray().Count == Retain && map["foldedMap"]!["foldedThroughRevision"]!.GetValue<int>() == world.Changes - Retain &&
            !map["foldedMap"]!.AsObject().ContainsKey("foldedHashes"), "The save must keep the newest changes and fold the rest.");
        using (var young = new World(root, "young"))
        {
            // Only the numbers get longer: one more digit per kept change, and a few more elsewhere.
            young.ChangeUpTo(2_001);
            int grown = save.ToJsonString().Length - young.Saved().ToJsonString().Length;
            Require(grown is >= 0 and <= Retain + 32, $"The save grew by {grown} characters between change 2,001 and {world.Changes}.");
        }
        world.Reopen();
        Repeats();
        world.Change();
    }

    private static void ForgedStop(string root)
    {
        using var world = new World(root, "forged", retain: 8);
        world.ChangeUpTo(10);
        world.StopAtRelay("first");
        foreach (int revision in new[] { 10, 17, 18 })
        {
            world.ChangeUpTo(revision);
            world.Reopen();
            Require(world.Folded == revision - 8, $"Setup: expected {revision - 8} folded changes, got {world.Folded}.");
            world.Forged("Expected a confirmed intermediate site", a => Stop(a)["siteId"] = "y");
        }
        world.ChangeUpTo(300);
        world.Reopen();
        Require(world.Folded == 292, "Setup: the stop must be older than the folded changes.");
        // The old map is gone, but everything the stop says about itself is still checked.
        static JsonObject Stop(JsonObject autonomy) => autonomy["stops"]![0]!["stop"]!.AsObject();
        const string badStop = "Expected a confirmed intermediate site";
        world.Forged(badStop, a => Stop(a)["origin"] = "x");
        world.Forged(badStop, a => Stop(a)["destination"] = "relay");
        world.Forged(badStop, a => Stop(a)["siteId"] = "nowhere");
        world.Forged(badStop, a => Stop(a)["mapRevision"] = world.Changes + 1);
        world.Forged(badStop, a => Stop(a)["mapRevision"] = 9);
        world.Forged(badStop, a => Stop(a)["token"] = new string('0', 64));
        world.Forged("Inconsistent elapsed travel.", a => Stop(a)["tick"] = world.Tick + 1);
        world.Forged("Inconsistent elapsed travel.", a => Stop(a)["elapsed"] = 10_001);
        world.Forged("Invalid stop history.", a => Stop(a)["siteId"] = "y");
        world.Forged("Missing stop receipt.", a => a.Remove("stops"));
    }

    // A stop edited together with its trip, token and proof, so that only the checks on its facts can refuse it.
    private static void ResealedStop(string root)
    {
        using var world = new World(root, "resealed", retain: 8);
        // ada waits for the host's answer to her first walk until tick 20,000, then sets out again.
        world.Step();
        world.Advance();
        world.Advance(20_000);
        world.Game.RespondAutonomy(new("ada", world.Ada.Step!.Token, false));
        world.ChangeUpTo(10);
        // By now she has forgotten the bench, so she explores the relay. She stops at far.
        var walk = world.Step();
        var stop = new JourneyStop("roads", "late", "ada", 0, walk.Token, "hub", "relay", "far", world.Tick, world.Changes, "divert");
        Require(walk.Destination == "relay" && walk.DueTick == stop.Tick + 1 && stop.Tick >= 20_000 && world.Game.StopJourney(stop), "Setup: the stop must come late.");
        world.ChangeUpTo(300);
        world.Reopen();
        Require(world.Folded == 292, "Setup: the stop must be older than the folded changes.");

        static string Hash(object value) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, EngineSession.Json)));
        static void Reseal(JsonObject autonomy, Func<StopRecord, StopRecord> edit)
        {
            var row = edit(autonomy["stops"]![0].Deserialize<StopRecord>(EngineSession.Json)!);
            string token = Hash(new { world = "roads", row.Stop.ActorId, row.Turns, Place = row.Stop.Origin, trip = row.Trip with { Token = "" } });
            row = row with { Stop = row.Stop with { Token = token }, Trip = row.Trip with { Token = token }, Proof = "" };
            row = row with { Proof = Hash(row) };
            autonomy["stops"]![0] = JsonSerializer.SerializeToNode(row, EngineSession.Json);
            var ada = autonomy["minds"]!.AsArray().Single()!.AsObject();
            ada["lastStop"] = JsonSerializer.SerializeToNode(row.Stop, EngineSession.Json);
            ada["lastResult"]!["tick"] = row.Stop.Tick;
            ada["lastResult"]!["step"] = JsonSerializer.SerializeToNode(row.Trip, EngineSession.Json);
        }
        world.Forged("opened", a => Reseal(a, row => row));
        world.Forged("Expected a confirmed intermediate site", a => Reseal(a, row => row with
        {
            Stop = row.Stop with { MapRevision = -1 }, Trip = row.Trip with { MapRevision = -1 }
        }));
        // No road takes longer than 10,000 ticks, so the trip can't have begun before that.
        long earliest = stop.Tick + 1 - 10_000;
        world.Forged("opened", a => Reseal(a, row => row with { Stop = row.Stop with { Tick = earliest } }));
        world.Forged("Inconsistent elapsed travel.", a => Reseal(a, row => row with { Stop = row.Stop with { Tick = earliest - 1 } }));
        // Every road takes at least one tick, so no trip ends at tick 0.
        void Due(string expected, long due) => world.Forged(expected, a => Reseal(a, row => row with { Stop = row.Stop with { Tick = 0 }, Trip = row.Trip with { DueTick = due } }));
        Due("opened", 1);
        Due("Inconsistent elapsed travel.", 0);
        Due("Inconsistent elapsed travel.", -1);
    }

    private static void OldStop(string root)
    {
        using var world = new World(root, "stop");
        world.ChangeUpTo(10);
        var stop = world.StopAtRelay("first");
        void Repeats()
        {
            Require(!world.Game.StopJourney(stop) && world.Ada.LastStop == stop, "Repeating the stop must do nothing.");
            Refused(() => world.Game.StopJourney(stop with { Reason = "other" }), "Conflicting stop receipt.", "A different stop took the same ID.");
        }
        world.ChangeUpTo(Limit / 2);
        world.Reopen();
        world.ChangeUpTo(Limit + 1_000);
        Repeats();
        world.Reopen();
        Require(world.Folded == world.Changes - Retain, "A finished stop must not hold the fold back.");
        Repeats();
        world.Change();
    }

    private static void SlowRoad(string root)
    {
        using var world = new World(root, "slow", retain: 8);
        world.SlowRoads(50);
        var walk = world.Step();
        world.Advance(3);
        var stop = world.StopAtRelay("early");
        Require(walk.DueTick - stop.Tick > 40, "Setup: the stop must come early in a long trip.");
        world.ChangeUpTo(300);
        world.Reopen();
        Require(world.Folded == 292 && world.Ada.LastStop == stop, "An early stop on a slow road was lost.");
        world.Reopen();
        Require(!world.Game.StopJourney(stop), "Repeating the stop must do nothing.");
    }

    private static void PausedActivity(string root)
    {
        using var world = new World(root, "pause");
        world.ChangeUpTo(10);
        var walk = world.Step();
        world.Advance();
        world.Game.RespondAutonomy(new("ada", walk.Token, true));
        var work = world.Step();
        Require(work.ActionId == "craft", $"Setup: expected work, got {work}.");
        world.Advance(2);
        Require(world.Game.InterruptActivity(new("ada", work.Token, 2, "rain", "host")), "Setup: the activity was not paused.");
        Require(world.Ada.Step == null, "Setup: the pause must end the step.");
        world.ChangeUpTo(Limit / 2);
        world.Reopen();
        world.ChangeUpTo(Limit + 1_000);
        world.Reopen();
        Require(world.Ada.Progress is { State: "paused", Completed: 2 }, "The pause was lost.");
        world.Change();
        Require(world.Game.ContinueActivity(new("ada", work.Token, "resume")), "The activity could not go on.");
        world.Reopen();
        Require(world.Ada.Progress is { State: "ready" }, "The activity did not go on.");
    }

    private static void TripUnderWay(string root)
    {
        using var world = new World(root, "trip", retain: 8);
        world.ChangeUpTo(10);
        var walk = world.Step();
        Require(walk.MapRevision == 10, "Setup: the trip must know its map.");
        world.ChangeUpTo(1_000);
        world.Reopen();
        Require(world.Folded == 9 && world.Ada.Step == walk, "A trip under way must keep the map it started with.");
        foreach (int revision in new[] { 9, 10, 992 })
            Refused(() => world.Game.ReviseHabitat(World.Door(revision)), TooOld, $"Change {revision} is held for the trip only.");
        Require(!world.Game.ReviseHabitat(World.Door(993)), "The newest changes must still be known.");
        world.ChangeUpTo(Limit + 9);
        Refused(world.Change, Full, "Changes the trip still needs were dropped.");
        world.Reopen();
        Refused(world.Change, Full, "Reopening dropped changes the trip still needs.");
        world.Advance();
        world.Game.RespondAutonomy(new("ada", walk.Token, true));
        world.Change();
        world.ChangeUpTo(world.Changes + 1_000);
        world.Reopen();
        Require(world.Ada.Place == "far" && world.Folded > Limit, "The fold must go on after the trip.");
    }

    // The next change would fold. Whatever is wrong with it, a refused one must not.
    private static void RefusedChange(string root)
    {
        using var world = new World(root, "refused", retain: 8);
        world.ChangeUpTo(8 + 256);
        int next = world.Changes + 1;
        string before = world.Game.ReadStats().ToString()!;
        Require(world.Folded == 0, "Setup: nothing may be folded yet.");
        foreach (var wrong in new HabitatChange[]
        {
            World.Door(next) with { Revision = next + 1 }, World.Door(next) with { Cost = 0 }, World.Door(next) with { SiteId = "nowhere" },
            new(next, "connect", "x", "y", 10_001), new(next, "connect", "x"), new(next, "connect", "x", "nowhere"),
            new(next, "expose", "x"), new(next, "untag", "x", "none"), new(next, "vanish", "x")
        })
        {
            bool refused = false;
            try { world.Game.ReviseHabitat(wrong); }
            catch (ArgumentException) { refused = true; }
            Require(refused && world.Folded == 0 && world.Game.ReadStats().ToString() == before, $"{wrong} must be refused and fold nothing.");
        }
        world.Change();
        Require(world.Folded == 256, $"The next good change must fold, got {world.Folded}.");
    }

    // Whether a change is still known depends only on its age, not on when the world last folded or was opened.
    private static void SameAnswers(string root)
    {
        static string Answer(World world, HabitatChange change)
        {
            try { return world.Game.ReviseHabitat(change).ToString(); }
            catch (ArgumentException ex) { return ex.Message; }
        }
        foreach (int retain in new[] { 0, 1, 5 })
            foreach (bool underWay in new[] { false, true })
            {
                using var running = new World(root, $"answers-running-{retain}-{underWay}", retain);
                using var reopened = new World(root, $"answers-reopened-{retain}-{underWay}", retain);
                var worlds = new[] { running, reopened };
                foreach (var world in worlds)
                {
                    world.ChangeUpTo(4);
                    if (underWay) Require(world.Step().MapRevision == 4, "Setup: the trip must know its map.");
                }
                while (running.Changes < 600)
                {
                    foreach (var world in worlds) world.ChangeUpTo(world.Changes + 7);
                    reopened.Reopen();
                    int now = running.Changes;
                    foreach (int revision in new[] { 1, 3, 4, 5, now - 200, now - retain - 1, now - retain, now - retain + 1, now - 1, now }.Where(r => r >= 1 && r <= now))
                        foreach (var change in new[] { World.Door(revision), World.Door(revision) with { SiteId = "hub" } })
                        {
                            string expected = revision <= now - retain ? TooOld : change.SiteId == "hub" ? Conflict : "False";
                            foreach (var world in worlds)
                                Require(Answer(world, change).Contains(expected, StringComparison.Ordinal),
                                    $"Retain {retain}, change {revision} of {now}, {(world == running ? "running" : "reopened")}: expected '{expected}', got '{Answer(world, change)}'.");
                        }
                }
            }
    }

    // Saves from before #378 hold a fingerprint of every folded change. They open, and the fingerprints are gone in the next save.
    private static void Fingerprints(string root)
    {
        using var world = new World(root, "fingerprints", retain: 8);
        world.ChangeUpTo(300);
        static JsonObject Map(JsonObject autonomy) => autonomy["foldedMap"]!.AsObject();
        void Old(JsonObject autonomy, int from, int to)
        {
            var hashes = new JsonObject();
            for (int revision = from; revision <= to; revision++) hashes[revision.ToString()] = $"{revision:x32}";
            Map(autonomy)["foldedHashes"] = hashes;
        }
        world.Forged("opened", a => Old(a, 1, 292), game =>
        {
            string slot = Path.Combine(root, "roads-fingerprints.sim.forged");
            Require(!Map(World.Saved(game, slot)["behavior"]!["autonomy"]!.AsObject()).ContainsKey("foldedHashes"), "The next save must drop the fingerprints.");
            Refused(() => game.ReviseHabitat(World.Door(292)), TooOld, "Change 292 came too late.");
            Require(!game.ReviseHabitat(World.Door(293)) && game.ReviseHabitat(World.Door(301)), "An older save must go on.");
        });
        world.Forged("Invalid folded habitat hashes.", a => Old(a, 1, 291));
        world.Forged("Invalid folded habitat hashes.", a => Old(a, 1, 293));
        world.Forged("Invalid folded habitat hashes.", a => Map(a)["foldedHashes"] = new JsonObject());
        world.Forged("Invalid folded habitat fingerprint.", a => Old(a, 2, 293));
        world.Forged("Invalid folded habitat fingerprint.", a => { Old(a, 1, 292); Map(a)["foldedHashes"]!["7"] = new string('z', 32); });
        world.Forged("Invalid folded habitat fingerprint.", a => { Old(a, 1, 292); Map(a)["foldedHashes"]!["7"] = "abc"; });
    }

    // A larger window doesn't bring back what is already forgotten.
    private static void LargerWindow(string root)
    {
        using var world = new World(root, "larger", retain: 8);
        world.ChangeUpTo(300);
        world.ReopenWith(64);
        foreach (int revision in new[] { 1, 236, 237, 292 })
            Refused(() => world.Game.ReviseHabitat(World.Door(revision)), TooOld, $"Change {revision} is forgotten.");
        world.ChangeUpTo(350);
        Refused(() => world.Game.ReviseHabitat(World.Door(292)), TooOld, "Change 292 is forgotten.");
        Require(!world.Game.ReviseHabitat(World.Door(293)), "Change 293 must still be known.");
    }

    // A smaller window counts as soon as the world is open again.
    private static void SmallerWindow(string root)
    {
        using var world = new World(root, "smaller", retain: 64);
        world.ChangeUpTo(300);
        Require(!world.Game.ReviseHabitat(World.Door(237)), "Setup: change 237 must be known before.");
        world.ReopenWith(8);
        foreach (int revision in new[] { 1, 237, 292 })
            Refused(() => world.Game.ReviseHabitat(World.Door(revision)), TooOld, $"Change {revision} is older than the new window.");
        Require(!world.Game.ReviseHabitat(World.Door(293)), "Change 293 must still be known.");
        world.ChangeUpTo(310);
        world.Reopen();
        Refused(() => world.Game.ReviseHabitat(World.Door(302)), TooOld, "The new window must stay after the next save.");
        Require(!world.Game.ReviseHabitat(World.Door(303)), "Change 303 must still be known.");
    }

    // Without the setting a folded world opens as it is. What is forgotten stays forgotten, and nothing more is.
    private static void FoldingTurnedOff(string root)
    {
        using var world = new World(root, "turned-off", retain: 8);
        world.ChangeUpTo(300);
        world.ReopenWith(null);
        for (int open = 0; open < 3; open++, world.Reopen())
        {
            world.ChangeUpTo(300 + 400 * open);
            Require(world.Folded == 292, $"Without the setting {world.Folded} changes are folded instead of 292.");
            Refused(() => world.Game.ReviseHabitat(World.Door(292)), TooOld, "Change 292 is forgotten.");
            foreach (int revision in new[] { 293, world.Changes })
            {
                Require(!world.Game.ReviseHabitat(World.Door(revision)), $"Repeating change {revision} must do nothing.");
                Refused(() => world.Game.ReviseHabitat(World.Door(revision) with { SiteId = "hub" }), Conflict, $"A different change {revision} was accepted.");
            }
        }
    }

    // Without folding every change stays, and every repeat is still recognized.
    private static void NoFolding(string root)
    {
        using var world = new World(root, "all", retain: null);
        world.ChangeUpTo(1_000);
        for (int open = 0; open < 2; open++, world.Reopen())
            foreach (int revision in new[] { 1, 500, 1_000 })
            {
                Require(!world.Game.ReviseHabitat(World.Door(revision)), $"Repeating change {revision} must do nothing.");
                Refused(() => world.Game.ReviseHabitat(World.Door(revision) with { SiteId = "hub" }), Conflict, $"A different change {revision} was accepted.");
            }
    }

    // A world that folds while running saves the same as one that is reopened all the time.
    private static void SameSave(string root)
    {
        using var running = new World(root, "running", retain: 5);
        using var reopened = new World(root, "reopened", retain: 5);
        string[] Save(World world)
        {
            var save = world.Saved();
            Require(save["epoch"]!.AsObject().Remove("sequence"), "Setup: expected a save count.");
            return save.Select(part => $"{part.Key}: {part.Value?.ToJsonString()}").ToArray();
        }
        int revision = 0;
        void Both(Func<int, HabitatChange> change)
        {
            revision++;
            Require(running.Game.ReviseHabitat(change(revision)) && reopened.Game.ReviseHabitat(change(revision)), "A map change was not applied.");
        }
        for (int i = 0; i < 300; i++)
        {
            string site = $"s{i:D3}", shelf = $"shelf{i:D3}";
            foreach (var world in new[] { running, reopened }) world.Game.SupplyTarget(new(shelf, "tool", 1, 1));
            Both(r => new(r, "add", site));
            Both(r => new(r, "connect", site, "hub", 1 + r % 7));
            Both(r => new(r, "attach", site, shelf));
            Both(r => new(r, "tag", site, "den"));
            Both(r => new(r, i % 2 == 0 ? "shelter" : "untag", site, i % 2 == 0 ? null : "den"));
            if (i % 3 == 0) Both(r => new(r, "detach", site, shelf));
            if (i % 4 == 0) Both(r => new(r, "disconnect", site, "hub"));
            if (i % 8 == 0) Both(r => new(r, "connect", site, "hub", 9));
            if (i % 5 == 0) Both(r => new(r, "retire", site));
            if (i % 5 == 4) Both(r => new(r, "connect", $"s{i - 1:D3}", site, 3));
            if (i % 7 == 0) reopened.Reopen();
            if (i % 50 == 0) Require(Save(running).SequenceEqual(Save(reopened)), $"The saves differ after {revision} changes.");
        }
        Require(Save(running).SequenceEqual(Save(reopened)), "The saves differ.");
        running.Reopen();
        Require(Save(running).SequenceEqual(Save(reopened)), "The saves differ after reopening.");
    }
}
