#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Whoever knows a chronicle entry can tell it, and the listener knows it from then on by hearsay (#584).</summary>
internal static class ToldEntriesContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    private static HostManifest World(string? encoding = null) => new(1, "told", ["actorIds", "witnesses", "significantEvents", "incidentReports", "ruleDefinitions", "opportunities", "actionOutcomes"],
        ["identity", "memory", "social", "chronicle", "retrieval"]) { CheckpointEncoding = encoding };

    public static void Check(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" }) TheirOwnAccount(Path.Combine(directory, $"own-{encoding}.sim"), encoding);
        WhatTheyHeard(Path.Combine(directory, "heard.sim"));
        WhatTheyCant(Path.Combine(directory, "cant.sim"));
        ByThemselves(Path.Combine(directory, "talk.sim"));
        OnlyThatEntry(Path.Combine(directory, "secret"));
        SameNames(Path.Combine(directory, "names"));
        InOtherWays(Path.Combine(directory, "ways"));
        OldCopies(Path.Combine(directory, "old"));
        AtOnePlace(Path.Combine(directory, "place"));
        BrokenSaves(Path.Combine(directory, "broken.sim"));
        Console.WriteLine("PASS: #584 whoever knows a chronicle entry can tell it");
    }

    private static EngineSession Town(string slot, string? encoding = null)
    {
        var game = EngineSession.Connect(World(encoding), slot);
        foreach (string who in People) game.BindActor(new(who, who, "person", Capabilities: who == "fay" ? [] : ["witness"]) { DisplayName = char.ToUpper(who[0]) + who[1..] });
        return game;
    }

    private static SocialEvent Tell(string id, long tick, string who, string to, string what) => new(id, tick, who, "tell", to, Reference: what);

    /// <summary>How somebody knows of an entry: how, by which evidence, and since when.</summary>
    private static string Knows(EngineSession game, string who, string entry = "fire", long? at = null)
    {
        var shown = game.ChronicleStatus(new("actor", who, at, Limit: 256)).Entries.SingleOrDefault(e => e.EntryId == entry);
        var told = game.ExplainChronicle(new(entry, "actor", who, at));
        Require(told.Found == (shown != null), $"{who}: both questions give the same.");
        return shown == null ? "" : $"{shown.Basis}:{string.Join(",", shown.EvidenceIds)}";
    }

    private static readonly string[] People = ["ann", "bob", "cleo", "dan", "eve", "fay"];

    /// <summary>What everybody has heard and thinks of the others. (With br2, two saves of the same world can differ.)</summary>
    private static string Lives(EngineSession game) => string.Join("\n", People.Select(who => JsonSerializer.Serialize(game.ReadSocial(new(who)))));

    private static void Refused(EngineSession game, SocialEvent e, string why)
    {
        string before = Lives(game);
        string? said = null;
        try { game.RecordSocial(e); } catch (ArgumentException x) { said = x.Message; }
        Require(said == why && before == Lives(game), $"Expected '{why}', got '{said ?? "accepted"}'.");
    }

    // Ann was there, and there's no report of it. She tells Bob, he tells Cleo, and so on, up to four times. It's in the save.
    private static void TheirOwnAccount(string slot, string? encoding)
    {
        var game = Town(slot, encoding);
        void Again() { game.Save(); game.Dispose(); game = EngineSession.Connect(World(encoding), slot); }
        game.RecordChronicle(new("fire", 3, "fire", 80, "The mill burned down.", Site: "mill", Witnesses: ["ann"]));
        Require(Knows(game, "ann") == "witnessed:" && Knows(game, "bob") == "", "Setup: only Ann knows.");
        var first = Tell("t1", 4, "ann", "bob", "fire");
        Require(game.RecordSocial(first) && Knows(game, "bob") == "hearsay:" && Knows(game, "bob", at: 3) == "" && Knows(game, "cleo") == "", $"Bob knows since 4: {Knows(game, "bob")}");
        Again();
        Require(!game.RecordSocial(first) && !game.RecordSocial(Tell("t1b", 4, "ann", "bob", "fire")), "Saying it again changes nothing.");
        Refused(game, first with { Other = "cleo" }, "Invalid social event: an event with this ID is already there, with other content.");
        var report = game.ReadSocial(new("bob")).Reports.Single();
        Require(report is { Origin: "t1", Observer: "ann", Speaker: "ann", Hops: 1, Subject: "fire", Predicate: "chronicle", Value: "fire", Text: "The mill burned down.", EntryId: "fire", Private: false }, $"What Bob has heard: {report}");
        // Bob can name the entry or the report. Whoever hears it a second time already knows it.
        Require(game.RecordSocial(Tell("t2", 5, "bob", "cleo", "fire")) && !game.RecordSocial(Tell("t2b", 5, "bob", "cleo", "t1")) && Knows(game, "cleo") == "hearsay:", "Bob tells Cleo.");
        Require(game.RecordSocial(Tell("t3", 6, "cleo", "dan", "fire")) && game.RecordSocial(Tell("t4", 7, "dan", "eve", "t1")) && Knows(game, "eve") == "hearsay:", "It gets around.");
        Again();
        Refused(game, Tell("t5", 8, "eve", "fay", "fire"), "Social report has reached the maximum relay depth of 4 hops.");
        Require(game.ReadSocial(new("eve")).Reports.Single() is { Hops: 4, Observer: "ann", EntryId: "fire" }, "Everybody knows that it's from Ann.");
        // Ann can tell Eve and Fay as well. Eve knows it already, Fay doesn't. Fay can't be a witness, but she can listen, and tell what she has seen in the chronicle.
        Require(!game.RecordSocial(Tell("t6", 8, "ann", "eve", "fire")) && game.RecordSocial(Tell("t7", 8, "ann", "fay", "fire")) && Knows(game, "fay") == "hearsay:", "Ann tells Fay herself.");
        game.RecordChronicle(new("rain", 8, "rain", 20, "It rained.\nFor hours.", Witnesses: ["fay"]));
        Require(!game.RecordSocial(first), "The very first call again changes nothing, even much later.");
        Require(game.RecordSocial(Tell("t8", 9, "fay", "ann", "rain")) && Knows(game, "ann", "rain") == "hearsay:" && game.ReadSocial(new("ann")).Reports.Single() is { Text: null, EntryId: "rain" }, "A summary of several lines isn't passed on as text.");
        game.Dispose();
    }

    // There's a report about it. Then that one is passed on, and the entry shows it as evidence.
    private static void WhatTheyHeard(string slot)
    {
        using var game = Town(slot);
        game.RecordSocial(new("saw", 1, "ann", "see", Subject: "well", Predicate: "state", Value: "dry", Until: 20));
        game.RecordSocial(Tell("said", 2, "ann", "bob", "saw"));
        game.RecordChronicle(new("dry", 2, "drought", 50, "The well ran dry.", EvidenceIds: ["saw"], Witnesses: ["ann"]));
        Require(game.RecordSocial(Tell("t1", 3, "bob", "cleo", "dry")) && Knows(game, "cleo", "dry") == "hearsay:saw" && Knows(game, "cleo", "dry", 20) == "", "Bob passes on what he has heard, with its end.");
        Require(game.ReadSocial(new("cleo")).Reports.Single() is { Origin: "saw", Observer: "ann", Speaker: "bob", Hops: 2, EntryId: null }, "It's Ann's report.");
        // Ann was there, but she also has the report, so she passes that on.
        Require(game.RecordSocial(Tell("t2", 3, "ann", "dan", "dry")) && Knows(game, "dan", "dry") == "hearsay:saw", "So does Ann.");
        // Bob only knows the second report about it by its other name, the tale that brought it.
        game.RecordChronicle(new("again", 3, "drought", 50, "Still dry.", EvidenceIds: ["said"]));
        Require(game.RecordSocial(Tell("t3", 4, "bob", "eve", "again")) && Knows(game, "eve", "again") == "hearsay:" && Knows(game, "eve", "dry") == "hearsay:saw", "Bob tells Eve, and she knows this one, too.");
        Require(!game.RecordSocial(Tell("t3b", 4, "bob", "eve", "again")) && game.RecordSocial(Tell("t3c", 4, "eve", "cleo", "again")) && Knows(game, "cleo", "again") == "hearsay:" && Knows(game, "cleo", "again", at: 3) == "" && game.ReadSocial(new("cleo")).Reports.Length == 1, "Eve tells Cleo, who had the report already. Now she knows what it belongs to.");
        // Ann has two reports about each of these. She can't pass on the older one, so she takes the other.
        foreach (string what in new[] { "private", "over", "withdrawn", "far" })
        {
            string old = "old-" + what, good = "good-" + what;
            SocialEvent See(string id, string who, string value) => new(id, 5, who, "see", Subject: what, Predicate: "state", Value: value);
            if (what != "far") game.RecordSocial(See(old, "ann", "one") with { Private = what == "private", Until = what == "over" ? 6 : null });
            else
            {
                game.RecordSocial(See(old, "bob", "one"));
                foreach (var (from, to) in new[] { ("bob", "cleo"), ("cleo", "dan"), ("dan", "eve"), ("eve", "ann") }) Require(game.RecordSocial(Tell("on-" + to, 5, from, to, old)), "Setup: from one to the next.");
            }
            if (what == "withdrawn") game.RecordSocial(new("no-" + what, 5, "ann", "withdraw", Reference: old));
            game.RecordSocial(See(good, "ann", "two"));
        }
        foreach (string what in new[] { "private", "over", "withdrawn", "far" })
        {
            game.RecordChronicle(new(what, 6, "news", 50, "Something about it.", EvidenceIds: ["old-" + what, "good-" + what], Witnesses: ["ann"]));
            Require(game.RecordSocial(Tell("tell-" + what, 6, "ann", "fay", what)) && Knows(game, "fay", what) == "hearsay:good-" + what, $"{what}: Ann passes on the one that she can.");
        }
        // She takes back what she told Fay last. The call that told it is still the same one, although she'd pass on the other report now.
        game.RecordSocial(new("older", 6, "ann", "see", Subject: "gate", Predicate: "state", Value: "shut")); game.RecordSocial(new("newer", 6, "ann", "see", Subject: "gate", Predicate: "color", Value: "red"));
        game.RecordChronicle(new("gate", 6, "news", 50, "The gate.", EvidenceIds: ["older", "newer"]));
        Require(game.RecordSocial(Tell("gate-1", 6, "ann", "fay", "gate")) && game.RecordSocial(new("sorry", 6, "ann", "withdraw", Reference: "older")) && !game.RecordSocial(Tell("gate-1", 6, "ann", "fay", "gate")), "The same call again changes nothing.");
        Require(!game.RecordSocial(Tell("gate-2", 6, "ann", "fay", "gate")) && Knows(game, "fay", "gate") == "hearsay:older", "And Fay knows it already. She hasn't heard that it was wrong.");
        // Dan has lied to Bob, and Bob has found out. He tells what happened in his own words, and doesn't pass on the lie.
        game.RecordSocial(new("wild", 6, "dan", "personality") { Personality = new(10, 90, 10, 10) });
        game.RecordSocial(new("lie", 6, "dan", "lie", "bob", "barn", "state", "empty")); game.RecordSocial(new("look", 7, "bob", "see", Subject: "barn", Predicate: "state", Value: "full"));
        Require(game.RecordSocial(new("caught", 7, "bob", "expose", "dan", Reference: "lie")), "Setup: Bob has found out.");
        game.RecordChronicle(new("scandal", 7, "scandal", 50, "Dan has lied about the barn.", EvidenceIds: ["lie"]));
        Require(Knows(game, "bob", "scandal") == "witnessed:lie" && game.RecordSocial(Tell("t4", 7, "bob", "cleo", "scandal")) && Knows(game, "cleo", "scandal") == "hearsay:" &&
            game.ReadSocial(new("cleo")).Reports.All(r => r.Origin != "lie"), $"Bob tells Cleo: {Knows(game, "bob", "scandal")}, {Knows(game, "cleo", "scandal")}");
    }

    private static void WhatTheyCant(string slot)
    {
        using var game = Town(slot);
        const string unknown = "Speaker does not hold the referenced social report.";
        game.RecordChronicle(new("fire", 1, "fire", 80, "The mill burned down.", Witnesses: ["ann"]));
        game.RecordChronicle(new("fair", 1, "fair", 30, "There is a fair.", Visibility: "public"));
        game.RecordSocial(new("secret", 1, "ann", "see", Subject: "vault", Predicate: "state", Value: "open", Private: true));
        game.RecordChronicle(new("vault", 1, "theft", 90, "The vault stood open.", EvidenceIds: ["secret"], Witnesses: ["ann"]));
        game.RecordSocial(new("wild", 1, "dan", "personality") { Personality = new(10, 90, 10, 10) });
        game.RecordSocial(new("lie", 1, "dan", "lie", "bob", "barn", "state", "empty"));
        game.RecordChronicle(new("barn", 1, "rumor", 50, "The barn is said to be empty.", EvidenceIds: ["lie"], Witnesses: ["dan"]));
        // What somebody doesn't know of looks the same as what isn't there.
        foreach (string what in new[] { "fire", "vault", "barn", "nothing" }) Refused(game, Tell("no", 2, "bob", "cleo", what), unknown);
        Refused(game, Tell("no", 2, "bob", "cleo", "fair"), "Everybody can see this chronicle entry already.");
        Refused(game, Tell("no", 2, "ann", "bob", "vault"), "Private social report cannot be told.");
        Refused(game, Tell("no", 2, "ann", "ann", "fire"), "An actor cannot tell a social report to themselves.");
        Refused(game, Tell("no", 2, "ann", "nobody", "fire"), "Invalid social event: other isn't bound to anybody.");
        Refused(game, new("no", 2, "ann", "tell", Reference: "fire"), "Tell requires a recipient in other.");
        Refused(game, Tell("no", 2, "ann", "bob", "fire") with { Entry = new(Kind: "fire") }, "Invalid social event: entry is only set by the engine.");
        // An entry can be about something later than now.
        game.RecordChronicle(new("later", 9, "omen", 50, "It will happen.", Witnesses: ["ann"]));
        Refused(game, Tell("no", 2, "ann", "bob", "later"), unknown);
        // Whoever told the lie can tell that story as their own. Whoever has fallen for it can't.
        Require(game.RecordSocial(Tell("t1", 2, "dan", "cleo", "barn")) && Knows(game, "cleo", "barn") == "hearsay:" && Knows(game, "bob", "barn") == "", "Dan tells it.");
        // The same names for a report and an entry: the report comes first, as before.
        game.RecordSocial(new("fair", 3, "ann", "see", Subject: "square", Predicate: "state", Value: "full"));
        Require(game.RecordSocial(Tell("t2", 3, "ann", "bob", "fair")) && game.ReadSocial(new("bob")).Reports.Single(r => r.Origin == "fair").Value == "full", "Ann tells her report.");
        Require(game.RecordSocial(Tell("t2b", 3, "ann", "cleo", "fair") with { Private = true }), "What goes for a report still does.");
        // Without the chronicle there's nothing to tell, but what was told stays.
        game.Configure(World() with { Enable = ["identity", "memory", "social", "retrieval"] });
        Refused(game, Tell("no", 3, "ann", "bob", "fire"), unknown);
        Require(game.RecordSocial(Tell("t3", 3, "cleo", "eve", "t1")), "Cleo passes on Dan's story.");
        game.Configure(World());
        Require(Knows(game, "eve", "barn") == "hearsay:", "Eve knows it.");
    }

    // People who talk to each other pass it on by themselves, and it can be found when somebody is asked about it.
    private static void ByThemselves(string slot)
    {
        using var game = Town(slot);
        game.RecordChronicle(new("fire", 1, "fire", 80, "The mill burned down.", Witnesses: ["ann"]));
        game.RecordSocial(Tell("t1", 1, "ann", "bob", "fire"));
        var found = game.SearchContext(new("bob", "mill burned", 1, ListenerId: "cleo")).Hits;
        Require(found.Any(r => r.Evidence.Text.Contains("The mill burned down.") && r.Evidence.Text.Contains("Ann")), $"Bob knows that Ann said so: {string.Join(" / ", found.Select(r => r.Evidence.Text))}");
        Require(game.ReadTellable(new("bob", "cleo")).Reports.Any(r => r.EntryId == "fire"), "He could pass it on.");
    }

    // Whoever is told one entry learns that one, and not another that rests on something with the same name.
    private static void OnlyThatEntry(string slot)
    {
        using var game = Town(slot);
        game.RecordSocial(new("fire", 1, "cleo", "see", Subject: "dan", Predicate: "state", Value: "running", Private: true));
        game.RecordChronicle(new("arson", 1, "crime", 90, "Dan set the mill on fire.", EvidenceIds: ["fire"]));
        game.RecordChronicle(new("fire", 1, "fire", 80, "The mill burned down.", Witnesses: ["ann"]));
        Require(game.RecordSocial(Tell("t1", 2, "ann", "bob", "fire")) && Knows(game, "bob") == "hearsay:" && Knows(game, "bob", "arson") == "" && Knows(game, "ann", "arson") == "", "Nobody but Cleo knows who did it.");
        // The fewest calls that could tell whether somebody knows something: none of these is answered with false.
        foreach (string who in new[] { "bob", "eve" })
        {
            Refused(game, Tell("t2", 1, "ann", who, "fire"), "Invalid social event: tick 1 is before the latest one, 2.");
            Refused(game, Tell("t2", 2, "ann", who, "fire") with { Confidence = 0 }, "Invalid social event: confidence goes from 1 to 100.");
            foreach (var e in new[] { Tell("t2", 2, "ann", who, "fire") with { Private = true }, Tell("t2", 2, "ann", who, "fire") with { Until = 9 }, Tell("t2", 2, "ann", who, "fire") with { Subject = "mill" } })
                Refused(game, e, "Invalid social event: whoever tells a chronicle entry can't set subject, predicate, value, until or private.");
        }
    }

    // A report, a lie or a tale has the same ID as the entry. Whoever is told the entry knows it all the same.
    private static void SameNames(string slot)
    {
        foreach (string what in new[] { "over", "withdrawn", "lie" })
        {
            using var game = Town($"{slot}-{what}.sim");
            game.RecordSocial(new("wild", 0, "dan", "personality") { Personality = new(10, 90, 10, 10) });
            if (what == "lie") game.RecordSocial(new("fire", 1, "dan", "lie", "bob", "mill", "state", "fine"));
            else game.RecordSocial(new("fire", 1, "bob", "see", Subject: "mill", Predicate: "state", Value: "burning", Until: what == "over" ? 3 : null));
            if (what == "withdrawn") game.RecordSocial(new("no", 2, "bob", "withdraw", Reference: "fire"));
            game.RecordChronicle(new("fire", 3, "fire", 80, "The mill burned down.", Witnesses: ["ann"]));
            Require(Knows(game, "bob") == "" && game.RecordSocial(Tell("t1", 4, "ann", "bob", "fire")) && Knows(game, "bob") == "hearsay:", $"{what}: Ann tells Bob.");
            Require(!game.RecordSocial(Tell("t2", 4, "ann", "bob", "fire")) && game.ReadSocial(new("bob")).Relationships.Single(r => r.Other == "ann").Affinity == 1, $"{what}: once is enough.");
            Require(game.RecordSocial(Tell("t3", 4, "bob", "cleo", "t1")) && Knows(game, "cleo") == "hearsay:", $"{what}: Bob passes on what he has heard.");
        }
        using var tale = Town(slot + "-tale.sim");
        tale.RecordSocial(new("saw", 1, "cleo", "see", Subject: "oven", Predicate: "state", Value: "hot")); tale.RecordSocial(Tell("said", 1, "cleo", "dan", "saw"));
        tale.RecordChronicle(new("said", 1, "talk", 30, "Cleo talked about the oven."));
        Require(Knows(tale, "dan", "said") == "hearsay:" && tale.RecordSocial(Tell("t1", 2, "dan", "eve", "said")) && Knows(tale, "eve", "said") == "hearsay:", "The entry is about the tale that Dan has heard.");
        // Bob knows of the same flood already, from a look of his own that he keeps to himself. So Ann takes the other report.
        tale.RecordSocial(new("r1", 2, "ann", "see", Subject: "river", Predicate: "state", Value: "high") { Occurrence = "flood" }); tale.RecordSocial(new("r2", 2, "ann", "see", Subject: "bridge", Predicate: "state", Value: "gone"));
        tale.RecordSocial(new("mine", 2, "bob", "see", Subject: "river", Predicate: "state", Value: "high", Private: true) { Occurrence = "flood" });
        tale.RecordChronicle(new("flood", 2, "flood", 50, "The river took the bridge.", EvidenceIds: ["r1", "r2"], Witnesses: ["ann"]));
        Require(tale.RecordSocial(Tell("t2", 2, "ann", "bob", "flood")) && Knows(tale, "bob", "flood") == "hearsay:r2", $"The other report: {Knows(tale, "bob", "flood")}");
    }

    // By letter, all around until it's back where it came from, and what other modules make of it.
    private static void InOtherWays(string slot)
    {
        var world = World();
        world = world with { Enable = [.. world.Enable, "network", "affect"] };
        string Lives(EngineSession g) => string.Join("\n", People.Select(who => JsonSerializer.Serialize(g.ReadSocial(new(who))) + Knows(g, who) + Knows(g, who, "dry")));
        var game = EngineSession.Connect(world, slot + ".sim");
        foreach (string who in People) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
        game.DefineSettlement(new("s1", 0, "inn")); game.DefineSettlement(new("s2", 0, "yard")); game.DefineRoute(new("r1", 0, "road", "yard", "inn", 1, 1));
        game.RecordChronicle(new("fire", 1, "fire", 80, "The mill burned down.", Witnesses: ["ann"]));
        game.RecordSocial(new("saw", 1, "ann", "see", Subject: "well", Predicate: "state", Value: "dry")); game.RecordChronicle(new("dry", 1, "drought", 50, "The well ran dry.", EvidenceIds: ["saw"]));
        game.RecordSocial(Tell("t1", 1, "ann", "bob", "fire")); game.RecordSocial(Tell("t2", 1, "ann", "bob", "dry"));
        foreach (string what in new[] { "t1", "saw" }) game.SendDelayedMessage(new("letter-" + what, 2, "bob", "cleo", "yard", "inn", "road", SourceEventId: what));
        Require(game.DeliverDelayedMessages(new("post", 3)).DeliveredCount == 2 && Knows(game, "cleo") == "hearsay:" && Knows(game, "cleo", "dry") == "hearsay:saw", "Two letters.");
        Require(!game.RecordSocial(Tell("t3", 4, "bob", "cleo", "fire")) && game.RecordSocial(Tell("t4", 4, "cleo", "dan", "fire")) && game.RecordSocial(Tell("t5", 4, "dan", "eve", "fire")), "It goes on from Cleo.");
        // Dan has it by three hands. Ann doesn't get her own story back, neither by the entry nor by the report, and still tells it as somebody who was there.
        Require(!game.RecordSocial(Tell("t6", 4, "dan", "ann", "fire")) && !game.RecordSocial(Tell("t7", 4, "dan", "ann", "t1")) && game.RecordSocial(Tell("t8", 4, "ann", "fay", "fire")), "Ann knows best.");
        Require(game.ReadSocial(new("fay")).Reports.Single() is { Hops: 1, Observer: "ann" } && game.ReadSocial(new("ann")).Reports.All(r => r.EntryId == null), "Fay hears it first-hand.");
        game.SendDelayedMessage(new("letter-back", 4, "bob", "ann", "yard", "inn", "road", SourceEventId: "t1"));
        game.DeliverDelayedMessages(new("post-2", 5));
        Require(game.ReadSocial(new("ann")).Reports.All(r => r.EntryId == null), "Nor by letter.");
        // Cleo and Ann were both there when it rained. Cleo hears Ann's story from Bob, and still tells her own.
        game.RecordChronicle(new("rain", 5, "rain", 20, "It rained.", Witnesses: ["ann", "cleo"]));
        Require(game.RecordSocial(Tell("r1", 5, "ann", "bob", "rain")) && game.RecordSocial(Tell("r2", 5, "bob", "cleo", "r1")) && game.RecordSocial(Tell("r3", 5, "cleo", "dan", "rain")) &&
            game.ReadSocial(new("dan")).Reports.Single(r => r.EntryId == "rain") is { Hops: 1, Observer: "cleo" }, "Cleo was there as well.");
        // It's about a tale of Ann's, so Bob can't tell her that by passing it on. But he was there when she told it.
        game.RecordChronicle(new("chatter", 5, "talk", 20, "Ann tells everybody.", EvidenceIds: ["r1"], Witnesses: ["bob"]));
        Require(game.RecordSocial(Tell("r5", 5, "bob", "ann", "chatter")) && Knows(game, "ann", "chatter") == "hearsay:", "He tells her in his own words.");
        Require(game.ReadTellable(new("bob", "ann")).Reports.All(r => r.Origin != "r1") && game.ReadTellable(new("bob", "fay")).Reports.Any(r => r.Origin == "r1"), "And the list of what he could tell her leaves out her own story.");
        // The chronicle also has an entry about Ann telling it. Whoever has heard her story can tell that one, too.
        game.RecordChronicle(new("gossip", 5, "talk", 20, "Ann talks a lot about the rain.", EvidenceIds: ["r1"]));
        Require(Knows(game, "bob", "gossip") == "hearsay:r1" && game.RecordSocial(Tell("r4", 5, "bob", "eve", "gossip")) && Knows(game, "eve", "gossip") == "hearsay:r1" && Knows(game, "eve", "rain") == "hearsay:", "Eve knows both.");
        // What somebody asks about a tale is about the report that it brought.
        game.RecordSocial(Tell("t9", 5, "ann", "dan", "saw"));
        var (own, byEntry, byReport) = (game.ReadVeracity(new("t1")), game.ReadVeracity(new("t2")), game.ReadVeracity(new("t9")));
        Require(own is { Origin: "t1", Classification: "sincere", ClaimedValue: "fire" } && byEntry is { Origin: "saw", ClaimedValue: "dry" } && byEntry.Classification == byReport.Classification, $"{own} {byEntry} {byReport}");
        game.RecordSocial(new("sorry", 5, "ann", "withdraw", Reference: "saw"));
        // Dan hasn't heard that. He tells it further, once as the entry and once as the report.
        Require(game.RecordSocial(Tell("t10", 5, "dan", "eve", "dry")) && game.RecordSocial(Tell("t11", 5, "dan", "fay", "saw")), "Setup: Dan tells it.");
        foreach (var (told, truth) in new[] { ("t2", "sincere"), ("t9", "sincere"), ("t10", "honestError"), ("t11", "honestError") })
            Require(game.ReadVeracity(new(told)).Classification == truth, $"{told}: {game.ReadVeracity(new(told)).Classification}");
        // Bob is glad about what Ann told him. Dan knows the same report, so he can see why.
        game.RecordSocial(new("merit", 5, "ann", "see", Subject: "bob", Predicate: "merit", Value: "steady")); game.RecordChronicle(new("praise", 5, "praise", 50, "Bob did well.", EvidenceIds: ["merit"]));
        game.RecordSocial(Tell("p1", 5, "ann", "bob", "praise")); game.RecordSocial(Tell("p2", 5, "ann", "dan", "merit"));
        Require(game.RecordAffect(new("glad", 6, "bob", "recognition", "p1", OtherActorId: "ann", Intensity: 1)) && game.AffectStatus(new("bob", 6, ListenerId: "dan")).Actors.Single().VisibleCauses.Any(c => c.EvidenceId == "p1"), "Dan sees why.");
        string before = Lives(game);
        game.Save(); game.Dispose();
        using var again = EngineSession.Connect(world, slot + ".sim");
        Require(Lives(again) == before, "The save has all of it.");
    }

    // The listener has the report already, but their copy is over, or they know that it was wrong. Then telling them the entry by it would be no use.
    private static void OldCopies(string slot)
    {
        var world = World();
        world = world with { Enable = [.. world.Enable, "network"] };
        foreach (string how in new[] { "over", "withdrawn", "their own", "warned" }) foreach (string bob in new[] { "only heard", "has another", "was there" })
        {
            using var game = EngineSession.Connect(world, $"{slot}-{how}-{bob}.sim");
            foreach (string who in People) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
            game.DefineSettlement(new("s1", 0, "inn")); game.DefineSettlement(new("s2", 0, "yard")); game.DefineRoute(new("r1", 0, "road", "yard", "inn", 1, 1)); game.DefineRoute(new("r2", 0, "track", "yard", "inn", 50, 1));
            game.RecordSocial(new("saw", 1, "ann", "see", Subject: "well", Predicate: "state", Value: "dry")); game.RecordSocial(Tell("said", 1, "ann", "bob", "saw"));
            game.RecordSocial(new("other", 1, "bob", "see", Subject: "bucket", Predicate: "state", Value: "empty"));
            game.RecordChronicle(new("dry", 1, "drought", 50, "The well ran dry.", EvidenceIds: bob == "has another" ? ["other", "saw"] : ["saw"], Witnesses: bob == "was there" ? ["bob"] : []));
            if (how == "over")
            {
                game.SendDelayedMessage(new("m", 1, "ann", "cleo", "yard", "inn", "road", SourceEventId: "saw", Until: 5));
                Require(game.DeliverDelayedMessages(new("post", 2)).DeliveredCount == 1, "Setup: a letter.");
            }
            else if (how == "warned")
            {
                // Ann's second letter comes first. It says that the other one is wrong.
                game.SendDelayedMessage(new("m", 1, "ann", "cleo", "yard", "inn", "track", SourceEventId: "saw")); game.SendDelayedMessage(new("no", 1, "ann", "cleo", "yard", "inn", "road", Retracts: "m"));
                Require(game.DeliverDelayedMessages(new("post", 3)).DeliveredCount == 1, "Setup: a letter.");
            }
            else
            {
                game.RecordSocial(Tell("said-2", 1, "ann", "cleo", "saw")); game.RecordSocial(new("no", 2, "ann", "withdraw", Reference: "saw")); game.RecordSocial(Tell("said-3", 2, "ann", "cleo", "no"));
            }
            string to = how == "their own" ? "ann" : "cleo";
            game.RecordSocial(new("later", 6, "fay", "see", Subject: "sky", Predicate: "state", Value: "blue"));
            Require(Knows(game, to, "dry") == "", $"{how}: setup, they don't know it.");
            bool told = game.RecordSocial(Tell("t1", 6, "bob", to, "dry"));
            string known = Knows(game, to, "dry");
            Require(told == (bob != "only heard") && known == (bob == "has another" ? "hearsay:other" : bob == "was there" ? "hearsay:" : "") && !game.RecordSocial(Tell("t2", 6, "bob", to, "dry")), $"{how}, Bob {bob}: {told} {known}");
            Require((game.ReadSocial(new(to)).Relationships.SingleOrDefault(r => r.Other == "bob")?.Affinity ?? 0) == (told ? 1 : 0), $"{how}, Bob {bob}: they like him for what helps.");
            // Dan was there and has told Bob. Bob's own report about it is over. He can tell Fay, and Dan knows it already.
            if (how == "over")
            {
                game.RecordSocial(new("glimpse", 6, "bob", "see", Subject: "tower", Predicate: "state", Value: "dark", Until: 7)); game.RecordChronicle(new("tower", 6, "storm", 50, "The tower fell.", EvidenceIds: ["glimpse"], Witnesses: ["dan"]));
                game.RecordSocial(new("later-2", 8, "eve", "see", Subject: "sky", Predicate: "state", Value: "red"));
                Require(game.RecordSocial(Tell("d1", 8, "dan", "bob", "tower")) && !game.RecordSocial(Tell("d2", 8, "bob", "dan", "tower")) && game.RecordSocial(Tell("d3", 8, "bob", "fay", "tower")), "Dan knows it, Fay doesn't.");
                continue;
            }
            // Something of Bob's own that he keeps to himself comes before all that: he can't tell what it's about.
            game.RecordSocial(new("mine", 6, "bob", "see", Subject: "rope", Predicate: "state", Value: "cut", Private: true));
            game.RecordChronicle(new("rope", 6, "crime", 50, "Somebody cut the rope.", EvidenceIds: ["saw", "mine"], Witnesses: ["bob"]));
            Refused(game, Tell("t3", 6, "bob", to, "rope"), "Private social report cannot be told.");
        }
    }

    // People who are somewhere can only tell those who are there. What they tell isn't in the public feed, however they do it.
    private static void AtOnePlace(string slot)
    {
        var world = World();
        world = world with { Enable = [.. world.Enable, "behavior", "network"] };
        using var game = EngineSession.Connect(world, slot + ".sim");
        game.DefineNeed(new("food", 100, 0));
        game.SetupAutonomy(new([new("hall", [], []), new("yard", [], [])], Execution: "sim"));
        foreach (string who in People) { game.BindActor(new(who, who, "person", Capabilities: ["witness"])); game.AddNeed(new(who, "food", 100)); game.EnrollActor(new(who, who is "eve" or "fay" ? "yard" : "hall")); }
        game.BeginDeltaFeed(new(Capacity: 256, IncludePrivate: true));
        game.RecordChronicle(new("murder", 0, "murder", 80, "Dan killed the mayor.", Witnesses: ["ann", "eve"]));
        foreach (string who in new[] { "eve", "fay" }) Refused(game, Tell("no", 0, "ann", who, "murder"), "Participants are not together.");
        game.RecordSocial(new("news-1", 0, "bob", "see", Subject: "gate", Predicate: "state", Value: "open"));
        Require(game.RecordSocial(Tell("t1", 0, "ann", "bob", "murder")), "Ann tells Bob.");
        Require(game.RecordSocial(Tell("t2", 0, "bob", "cleo", "t1")), "Bob tells Cleo what he has heard.");
        game.RecordSocial(new("news-2", 0, "bob", "see", Subject: "door", Predicate: "state", Value: "open"));
        foreach (string who in new[] { "ann", "bob" }) game.RecordSocial(new("talk-" + who, 0, who, "talk", Value: "on"));
        for (var now = game.ReadAutonomy(new()); now.Tick < 16; now = game.ReadAutonomy(new())) game.AdvanceAutonomy(new(now.Tick + 1, 64, now.Batch + 1));
        Require(game.ReadSocial(new("ann")).Reports.Length == 2, $"Bob doesn't waste a turn on telling Ann her own story: {game.ReadSocial(new("ann")).Reports.Length}");
        foreach (string who in new[] { "cleo", "dan" }) game.RecordSocial(new("talk-" + who, 16, who, "talk", Value: "on"));
        for (var now = game.ReadAutonomy(new()); now.Tick < 200; now = game.ReadAutonomy(new())) game.AdvanceAutonomy(new(now.Tick + 1, 64, now.Batch + 1));
        Require(new[] { "cleo", "dan" }.All(who => Knows(game, who, "murder") == "hearsay:") && Knows(game, "fay", "murder") == "", "It gets around by itself, but not to the yard.");
        Require(game.ReadSocial(new("ann")).Reports.All(r => r.EntryId == null), "Nobody tells Ann her own story.");
        game.DefineSettlement(new("s1", 200, "hall")); game.DefineSettlement(new("s2", 200, "yard")); game.DefineRoute(new("r1", 200, "road", "hall", "yard", 1, 1));
        Require(game.SendDelayedMessage(new("letter", 200, "bob", "fay", "hall", "yard", "road", Subject: "murder", SourceEventId: "t1")), "Bob writes to Fay about it.");
        var feed = game.PollDeltas(new(0, 256)).Entries.Where(e => JsonSerializer.Serialize(e).Contains("murder")).ToArray();
        Require(feed.All(e => e.Private) && feed.Count(e => e.Kind == "socialExchange") == 3, $"Three times somebody told it, and all of that is private: {string.Join("\n", feed.Select(e => e.ToString()))}");
    }

    private static void BrokenSaves(string slot)
    {
        using (var game = Town(slot))
        {
            game.RecordChronicle(new("fire", 1, "fire", 80, "The mill burned down.", Witnesses: ["ann"]));
            game.RecordSocial(new("saw", 1, "ann", "see", Subject: "well", Predicate: "state", Value: "dry")); game.RecordChronicle(new("dry", 1, "drought", 50, "The well ran dry.", EvidenceIds: ["saw"]));
            game.RecordSocial(Tell("t0", 1, "ann", "bob", "dry"));
            game.RecordSocial(Tell("t1", 1, "ann", "bob", "fire"));
            game.Save();
        }
        void Broken(Action<JsonObject> edit) => SaveEdits.Refuse(World(), slot, "Inconsistent social history.", save => edit(save["social"]!["events"]!.AsArray()[^1]!.AsObject()));
        Broken(e => e["entry"] = null);
        Broken(e => e["entry"]!["kind"] = null);
        Broken(e => e["entry"]!["kind"] = " ");
        Broken(e => e["entry"]!["text"] = "Two\nlines.");
        Broken(e => e["entry"]!["via"] = "nothing");
        Broken(e => e["entry"] = JsonNode.Parse("{\"via\":\"nothing\"}"));
        SaveEdits.Refuse(World(), slot, "Inconsistent social history.", save => save["social"]!["events"]!.AsArray()[^2]!["entry"]!["kind"] = "news");
        Broken(e => e["reference"] = null);
        Broken(e => e["private"] = true);
        Broken(e => e["until"] = 50);
        Broken(e => e["subject"] = "mill");
        Broken(e => { e["kind"] = "help"; e["reference"] = null; });
        SaveEdits.Open(World(), slot, save => save["social"]!["events"]!.AsArray()[^1]!["entry"]!["text"] = null);
    }
}
