#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Whether what somebody said was right depends on what had happened when they said it (#561). Later news doesn't change it.</summary>
internal static class TruthStaysContract
{
    private static readonly string[] People = ["ada", "bob", "cleo", "dan", "eve"];
    private static HostManifest World(string? encoding = null) => new(1, "truth", ["actorIds", "witnesses"], ["identity", "social"]) { CheckpointEncoding = encoding };
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" }) NobodyHeard(Path.Combine(directory, $"{encoding}.sim"), encoding);
        SomebodyHeardLater(Path.Combine(directory, "later.sim"));
        ByLetter(Path.Combine(directory, "letter.sim"));
        SeenAndWithdrawnLater();
        InTheSameTick();
        OnlyTheEngine(Path.Combine(directory, "marks.sim"));
        int told = 0;
        Parallel.For(0, 60, new() { MaxDegreeOfParallelism = 4 }, seed => Interlocked.Add(ref told, AnyTown(Path.Combine(directory, $"town-{seed}.sim"), seed)));
        Require(told > 600, $"They tell each other something {told} times.");
        Console.WriteLine("PASS: #561 whether somebody told the truth doesn't change once other news comes in");
    }

    private static EngineSession Town(string? slot, string? encoding = null, HostManifest? world = null)
    {
        var game = EngineSession.Connect(world ?? World(encoding), slot);
        foreach (string who in People) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
        return game;
    }

    private static SocialEvent Tell(string id, long tick, string who, string whom, string what) => new(id, tick, who, "tell", whom, Reference: what);
    private static SocialEvent See(string id, long tick, string who, string what, string value) => new(id, tick, who, "see", Subject: what, Predicate: "state", Value: value);
    private static string Truth(EngineSession game, string id) => game.ReadVeracity(new(id)) is var v && v.Classification == "sincere" ? "sincere" : $"{v.Classification}:{v.ContradictedOrigin}:{v.KnownValue}";

    // The announcement is taken back, and nobody hears that. From tick 8 on nothing is left of it.
    private static void NobodyHeard(string slot, string? encoding)
    {
        using var game = Town(slot, encoding);
        game.AnnounceSocial(new("fair", 1, "square", "fair", "state", "on", LearnUntil: 20, Until: 50, PresentActors: ["ada"]));
        game.RecordSocial(Tell("before", 1, "ada", "dan", "fair"));
        game.AnnounceSocial(new("sorry", 2, "square", LearnUntil: 8, PresentActors: []) { Retracts = "fair" });
        game.RecordSocial(Tell("told", 3, "ada", "bob", "fair"));
        void As(EngineSession now, string when) => Require(Truth(now, "before") == "sincere" && Truth(now, "told") == "honestError::", $"{encoding}, {when}: {Truth(now, "before")} {Truth(now, "told")}");
        As(game, "at once");
        // If the game sends the same again, it's no other event.
        Require(!game.RecordSocial(Tell("told", 3, "ada", "bob", "fair")), "That's the same again.");
        game.RecordSocial(See("sun", 7, "eve", "sky", "blue"));
        As(game, "at 7");
        game.Save();
        File.Copy(slot, slot + ".copy.sim", true);
        using (var again = EngineSession.Connect(World(encoding), slot + ".copy.sim")) As(again, "opened at 7");
        game.RecordSocial(See("rain", 9, "eve", "sky", "gray"));
        As(game, "at 9");
        game.Save();
        File.Copy(slot, slot + ".copy.sim", true);
        using (var again = EngineSession.Connect(World(encoding), slot + ".copy.sim")) As(again, "opened at 9");
        // Nothing is left of it, so whoever tells it now isn't wrong.
        game.RecordSocial(Tell("after", 9, "ada", "cleo", "fair"));
        Require(Truth(game, "after") == "sincere" && Truth(game, "told") == "honestError::", "It's over by then.");
    }

    // The same if somebody hears it later on. In a save from before, only that shows that it was too late for the one, but not for the other.
    private static void SomebodyHeardLater(string slot)
    {
        using (var game = Town(slot))
        {
            game.AnnounceSocial(new("fair", 1, "square", "fair", "state", "on", LearnUntil: 20, Until: 50, PresentActors: ["ada", "eve"]));
            game.RecordSocial(Tell("before", 2, "ada", "dan", "fair"));
            game.AnnounceSocial(new("sorry", 2, "square", LearnUntil: 8, PresentActors: []) { Retracts = "fair" });
            game.RecordSocial(Tell("told", 3, "ada", "bob", "fair"));
            game.Save();
            File.Copy(slot, slot + ".old.sim");
            // It isn't in saves from before. Opening one adds it, because nobody has heard it yet.
            SaveEdits.Open(World(), slot + ".old.sim", Unmark, old => Require(Truth(old, "before") == "sincere" && Truth(old, "told") == "honestError::", "An old save, before anybody has heard it."));
            Require(game.LearnAnnouncements(new("eve", "square", 5)).AnnouncementIds is ["sorry"], "Setup: Eve hears it.");
            game.RecordSocial(Tell("again", 6, "ada", "cleo", "fair"));
            Require(Truth(game, "before") == "sincere" && Truth(game, "told") == "honestError::" && Truth(game, "again") == "honestError::", "Only the first was right.");
            game.Save();
        }
        var saved = SaveEdits.Read(slot)["social"]!["events"]!.AsArray();
        Require(saved.Where(e => e!["takenBack"] != null).Select(e => (string)e!["eventId"]!).SequenceEqual(["told"]), "Afterwards the save shows it anyway, so only that one is marked.");
        SaveEdits.Open(World(), slot, Unmark, old => Require(Truth(old, "before") == "sincere" && Truth(old, "told") == "honestError::" && Truth(old, "again") == "honestError::", "An old save, after Eve has heard it."));
    }

    private static void Unmark(JsonNode save) { foreach (var e in save["social"]!["events"]!.AsArray()) e!.AsObject().Remove("takenBack"); }

    // By the time a letter arrives, what it says has been taken back.
    private static void ByLetter(string slot)
    {
        var world = World() with { Enable = ["identity", "social", "network"] };
        using (var game = Town(slot, world: world))
        {
            foreach (string place in new[] { "north", "south" }) game.DefineSettlement(new("the-" + place, 0, place));
            game.DefineRoute(new("the-road", 0, "road", "north", "south", 2, 2));
            game.AnnounceSocial(new("fair", 1, "north", "fair", "state", "on", LearnUntil: 20, PresentActors: ["ada"]));
            Require(game.SendDelayedMessage(new("letter", 1, "ada", "bob", "north", "south", "road", SourceEventId: "fair")), "Setup: Ada writes to Bob.");
            game.AnnounceSocial(new("sorry", 2, "north", LearnUntil: 8, PresentActors: []) { Retracts = "fair" });
            Require(game.DeliverDelayedMessages(new("post", 3)).DeliveredCount == 1, "Setup: the letter arrives.");
            game.RecordSocial(See("sun", 9, "eve", "sky", "blue"));
            Require(Truth(game, Letter(game)) == "honestError::", $"It was wrong when it came: {Truth(game, Letter(game))}");
            game.Save();
        }
        using (var game = EngineSession.Connect(world, slot)) Require(Truth(game, Letter(game)) == "honestError::", "The save has it as well.");
        // Something she has seen herself can't be taken back that way.
        SaveEdits.Refuse(world, slot, "Invalid social event", save => { foreach (var e in save["social"]!["events"]!.AsArray()) if ((string)e!["kind"]! == "courier") e["announcementSite"] = null; });

        SameIdAsALetter(slot + ".same.sim", world);
        TwoLiesWithOneId(slot + ".two", world);

        static string Letter(EngineSession game) => game.ReadSocial(new("bob")).Reports.Single(r => r.Origin == "fair").Receipt;
    }

    // Ada makes something up in a letter. Then there's an announcement with the ID that Bob's report has, and it's taken back. That's not what Bob tells. Later the same ID is used again.
    private static void SameIdAsALetter(string slot, HostManifest world)
    {
        using (var game = Town(slot, world: world))
        {
            foreach (string place in new[] { "north", "south" }) game.DefineSettlement(new("the-" + place, 0, place));
            game.DefineRoute(new("the-road", 0, "road", "north", "south", 2, 2));
            foreach (string who in new[] { "ada", "eve" }) game.RecordSocial(new("mood-" + who, 0, who, "personality") { Personality = new(Honesty: 10) });
            game.RecordSocial(See("off", 1, "eve", "fair", "off"));
            foreach (string letter in new[] { "l1", "l2" }) game.SendDelayedMessage(new(letter, 1, "ada", "bob", "north", "south", RouteId: "road", Subject: letter, Predicate: "state", Value: "on", IsFalseClaim: true));
            Require(game.DeliverDelayedMessages(new("post", 3)).DeliveredCount == 2, "Setup: both letters arrive.");
            game.AnnounceSocial(new("netmsg/l1", 4, "square", "fair", "state", "on", LearnUntil: 30, PresentActors: []));
            game.AnnounceSocial(new("sorry", 4, "square", LearnUntil: 20, PresentActors: []) { Retracts = "netmsg/l1" });
            Require(game.RecordSocial(Tell("t1", 5, "bob", "dan", "netmsg/l1")) && game.RecordSocial(Tell("t2", 5, "bob", "dan", "netmsg/l2")), "Setup: Bob tells both.");
            string first = Truth(game, "t1"), second = Truth(game, "t2");
            Require(first == "honestError::" && second == first, $"Ada made both up: {first} {second}");
            game.RecordSocial(new("netmsg/l2", 6, "eve", "withdraw", Reference: "off"));
            Require(Truth(game, "t2") == second, "That's another event with the same ID.");
            game.Save();
        }
        // It can be opened again and again, and nothing is added.
        for (int i = 0; i < 2; i++)
        {
            using var game = EngineSession.Connect(world, slot);
            Require(Truth(game, "t1") == "honestError::" && Truth(game, "t2") == "honestError::", "The save has it as well.");
            game.Save();
        }
        Require(SaveEdits.Read(slot)["social"]!["events"]!.AsArray().All(e => e!["takenBack"] == null), "Nobody told an announcement.");
    }

    // Ada makes something up in a letter, and Eve tells a lie that has the same ID as what the letter brought. Each of them stays what it was, whichever came first.
    private static void TwoLiesWithOneId(string slot, HostManifest world)
    {
        foreach (bool letterFirst in new[] { true, false })
        {
            string at = $"{slot}.{letterFirst}.sim";
            var expected = new Dictionary<string, string>();
            using (var game = Town(at, world: world))
            {
                foreach (string place in new[] { "north", "south" }) game.DefineSettlement(new("the-" + place, 0, place));
                game.DefineRoute(new("the-road", 0, "road", "north", "south", 2, 2));
                foreach (string who in new[] { "ada", "eve" }) game.RecordSocial(new("mood-" + who, 0, who, "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                void All(string when)
                {
                    foreach (var (id, was) in expected)
                        Require(JsonSerializer.Serialize(game.ReadVeracity(new(id))) == was, $"Letter first {letterFirst}, {when}: {id} was {was} and is {JsonSerializer.Serialize(game.ReadVeracity(new(id)))}.");
                }
                void Letter() { string id = game.DeliverDelayedMessages(new("post", 3)).SocialEventIds.Single(); Told(id); game.RecordSocial(Tell("t1", 3, "bob", "dan", "netmsg/l1")); Told("t1"); }
                void Lie() { game.RecordSocial(new("netmsg/l1", 3, "eve", "lie", "cleo", Subject: "gate", Predicate: "state", Value: "on")); Told("netmsg/l1"); game.RecordSocial(Tell("t2", 3, "cleo", "ada", "netmsg/l1")); Told("t2"); }
                void Told(string id) => expected.Add(id, JsonSerializer.Serialize(game.ReadVeracity(new(id))));
                if (letterFirst) { Letter(); Lie(); } else { Lie(); Letter(); }
                All("at once");
                Require(expected["t1"].Contains("honestError"), $"Ada made it up: {expected["t1"]}");
                game.Save();
            }
            using var again = EngineSession.Connect(world, at);
            foreach (var (id, was) in expected) Require(JsonSerializer.Serialize(again.ReadVeracity(new(id))) == was, $"Letter first {letterFirst}, opened: {id}.");
        }
    }

    // What somebody sees or withdraws later doesn't change it either.
    private static void SeenAndWithdrawnLater()
    {
        using var game = Town(null);
        game.RecordSocial(See("empty", 1, "ada", "bin", "empty"));
        game.RecordSocial(See("full", 2, "cleo", "bin", "full"));
        game.RecordSocial(Tell("stale", 3, "ada", "bob", "empty"));
        Require(Truth(game, "stale") == "honestError:full:full", "Cleo knew better.");
        // Cleo sees it again later, and then she says that she was wrong.
        game.RecordSocial(See("half", 4, "cleo", "bin", "half"));
        Require(Truth(game, "stale") == "honestError:full:full", "What she saw last isn't what she knew then.");
        game.RecordSocial(new("oops", 5, "cleo", "withdraw", Reference: "full"));
        Require(Truth(game, "stale") == "honestError:full:full", "Nobody had withdrawn it then.");
        game.RecordSocial(See("door", 6, "ada", "door", "open"));
        game.RecordSocial(Tell("right", 6, "ada", "bob", "door"));
        game.RecordSocial(Tell("too", 6, "bob", "cleo", "door"));
        game.RecordSocial(See("shut", 6, "eve", "door", "shut"));
        game.RecordSocial(new("wrong", 6, "ada", "withdraw", Reference: "door"));
        game.RecordSocial(Tell("spread", 6, "bob", "dan", "door"));
        Require(Truth(game, "right") == "sincere" && Truth(game, "too") == "sincere" && Truth(game, "spread") == "honestError:shut:shut", $"In the same tick, what comes first counts: {Truth(game, "right")} {Truth(game, "too")} {Truth(game, "spread")}");
    }

    // It's taken back in the same tick, and Eve is there. Only what comes first counts.
    private static void InTheSameTick()
    {
        using var game = Town(null);
        game.AnnounceSocial(new("fair", 1, "square", "fair", "state", "on", LearnUntil: 20, Until: 50, PresentActors: ["ada", "eve"]));
        game.RecordSocial(Tell("before", 2, "ada", "bob", "fair"));
        Require(game.AnnounceSocial(new("sorry", 2, "square", LearnUntil: 8, PresentActors: ["eve"]) { Retracts = "fair" }).Delivered == 1, "Setup: Eve hears it.");
        game.RecordSocial(Tell("after", 2, "ada", "cleo", "fair"));
        Require(Truth(game, "before") == "sincere" && Truth(game, "after") == "honestError::", $"{Truth(game, "before")} {Truth(game, "after")}");
        // Somebody else hears it only now. That makes no difference.
        Require(game.LearnAnnouncements(new("dan", "square", 2)).Delivered == 0 && game.AnnounceSocial(new("feast", 2, "square", "feast", "state", "on", LearnUntil: 20, PresentActors: ["ada", "eve", "dan"])).Applied &&
            game.AnnounceSocial(new("no", 2, "square", LearnUntil: 8, PresentActors: ["eve"]) { Retracts = "feast" }).Delivered == 1, "Setup: Eve hears that there's no feast.");
        game.RecordSocial(Tell("feast-told", 2, "ada", "bob", "feast"));
        Require(Truth(game, "feast-told") == "honestError::" && game.LearnAnnouncements(new("dan", "square", 2)).AnnouncementIds is ["no"] && Truth(game, "feast-told") == "honestError::", "Dan hears it after Ada has told it.");
        // Two people see something else at the same time. The one with the first ID is named, whoever was faster.
        game.RecordSocial(See("door", 3, "ada", "door", "open"));
        game.RecordSocial(See("z", 4, "dan", "door", "shut")); game.RecordSocial(See("a", 4, "eve", "door", "gone"));
        game.RecordSocial(Tell("old", 4, "ada", "bob", "door"));
        Require(Truth(game, "old") == "honestError:a:gone", Truth(game, "old"));
    }

    private static void OnlyTheEngine(string slot)
    {
        using (var game = Town(slot))
        {
            game.RecordSocial(See("door", 1, "ada", "door", "open"));
            foreach (var e in new[] { Tell("no", 1, "ada", "bob", "door"), See("no", 1, "ada", "door", "open") })
                try { game.RecordSocial(e with { TakenBack = true }); throw new Exception("A game can't set that."); }
                catch (ArgumentException e2) when (e2.Message == "Invalid social event: takenBack is only set by the engine.") { }
            game.AnnounceSocial(new("fair", 1, "square", "fair", "state", "on", LearnUntil: 20, PresentActors: ["ada"]));
            game.RecordSocial(Tell("seen", 2, "ada", "bob", "door"));
            game.RecordSocial(Tell("told", 2, "ada", "bob", "fair"));
            game.Save();
        }
        void Marked(string id, bool ok, bool value = true)
        {
            Action<JsonNode> edit = save => save["social"]!["events"]!.AsArray().Single(e => (string)e!["eventId"]! == id)!["takenBack"] = value;
            if (ok) SaveEdits.Open(World(), slot, edit, game => Require(Truth(game, id) == "honestError::", "That's what it says."));
            else SaveEdits.Refuse(World(), slot, "Invalid social event", edit);
        }
        Marked("told", true);
        Marked("told", false, false);
        Marked("seen", false);
        Marked("door", false);
    }

    /// <summary>
    /// Any town: people see things, take them back, tell each other, and hear announcements. The truth of everything they've told is compared with a plain second record from the
    /// moment when they said it. The same goes for a town with much more news, and one that's opened again now and then.
    /// </summary>
    private static int AnyTown(string slot, int seed)
    {
        var random = new Random(seed);
        string? encoding = (seed % 3) switch { 0 => null, 1 => "br1", _ => "br2" };
        using var plain = Town(null);
        using var busy = Town(null);
        var opened = Town(slot, encoding);
        var expected = new Dictionary<string, string>();
        var said = new Dictionary<string, (string Subject, string Value, long Tick)>();
        var sights = new List<(string Id, string Who, string Subject, string Value, long Tick)>();
        var withdrawn = new HashSet<string>();
        var back = new Dictionary<string, (string By, long Until)>();
        var heard = new HashSet<string>();
        long tick = 1;
        string One(IReadOnlyList<string> of) => of[random.Next(of.Count)];
        for (int step = 0; step < 90; step++)
        {
            tick += random.Next(0, 3);
            string id = $"e{step}", who = One(People), whom = One(People), what = One(["bin", "door"]), value = One(["open", "shut", "gone"]);
            if (random.Next(2) == 0) busy.RecordSocial(See($"n{step}", tick, One(People), "sky", $"c{step}"));
            // All three do the same and answer the same.
            bool All(Func<EngineSession, object> act)
            {
                string? Try(EngineSession game) { try { return JsonSerializer.Serialize(act(game)); } catch (ArgumentException e) { return e.Message; } }
                string? first = Try(plain);
                Require(Try(busy) == first && Try(opened) == first, $"Town {seed}, step {step}: {first} / {Try(busy)}");
                return first == "true" || first?.StartsWith('{') == true;
            }
            switch (random.Next(14))
            {
                case 0 or 1:
                    if (All(g => g.RecordSocial(See(id, tick, who, what, value)))) { said[id] = (what, value, tick); sights.Add((id, who, what, value, tick)); }
                    break;
                case 2 when sights.Count > 0:
                    var sight = sights[random.Next(sights.Count)];
                    if (All(g => g.RecordSocial(new(id, tick, sight.Who, "withdraw", Reference: sight.Id)))) withdrawn.Add(sight.Id);
                    break;
                case 3:
                    long until = tick + random.Next(2, 12);
                    if (All(g => g.AnnounceSocial(new(id, tick, "square", what, "state", value, LearnUntil: until, Until: until + 40, PresentActors: [who])))) said[id] = (what, value, tick);
                    break;
                case 4 when said.Keys.Where(k => sights.All(s => s.Id != k)).ToArray() is { Length: > 0 } announced:
                    string target = One(announced);
                    until = tick + random.Next(2, 12);
                    string[] there = random.Next(3) == 0 ? [who] : [];
                    if (All(g => g.AnnounceSocial(new(id, tick, "square", LearnUntil: until, PresentActors: there) { Retracts = target })))
                    {
                        back[target] = (id, until);
                        if (plain.ReadSocial(new(who)).Reports.Any(r => r.Origin == id)) heard.Add(id);
                    }
                    break;
                case 5:
                    All(g => g.LearnAnnouncements(new(who, "square", tick)));
                    heard.UnionWith(plain.ReadSocial(new(who)).Reports.Where(r => r.Retracts != null).Select(r => r.Origin));
                    break;
                default:
                    if (said.Count == 0) break;
                    // Mostly something they know and the other doesn't.
                    string[] knows = [.. plain.ReadSocial(new(who)).Reports.Where(r => r.Retracts == null && plain.ReadSocial(new(whom)).Reports.All(h => h.Origin != r.Origin)).Select(r => r.Origin)];
                    string origin = knows.Length > 0 && random.Next(5) > 0 ? One(knows) : One([.. said.Keys]);
                    if (!All(g => g.RecordSocial(Tell(id, tick, who, whom, origin)))) break;
                    var (subject, claim, at) = said[origin];
                    // What each of them saw last. Whoever has seen it since and still thinks so is right.
                    var last = sights.Where(s => s.Subject == subject).GroupBy(s => s.Who).Select(g => g.Last()).Where(s => !withdrawn.Contains(s.Id)).ToArray();
                    var latest = last.Where(s => s.Tick == last.Max(l => l.Tick) && s.Tick >= at).OrderBy(s => s.Id, StringComparer.Ordinal).ToArray();
                    bool wrong = latest.Length > 0 && latest.All(s => s.Value != claim);
                    bool gone = withdrawn.Contains(origin) || back.TryGetValue(origin, out var by) && (tick < by.Until || heard.Contains(by.By));
                    expected[id] = wrong ? $"honestError:{latest[0].Id}:{latest[0].Value}" : gone ? "honestError::" : "sincere";
                    break;
            }
            if (step % 7 == 0) { opened.Save(); opened.Dispose(); opened = EngineSession.Connect(World(encoding), slot); }
            foreach (var (told, truth) in expected)
                foreach (var game in new[] { plain, busy, opened })
                    Require(Truth(game, told) == truth, $"Town {seed}, step {step} at {tick}: {told} was {truth}, and now it's {Truth(game, told)}.");
        }
        opened.Dispose();
        return expected.Count;
    }
}
