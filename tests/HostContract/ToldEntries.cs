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
        Require(game.RecordSocial(Tell("t3", 4, "bob", "eve", "again")) && Knows(game, "eve", "dry") == "hearsay:saw", "Bob tells Eve.");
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
        Require(game.RecordSocial(Tell("gate-2", 6, "ann", "fay", "gate")) && Knows(game, "fay", "gate") == "hearsay:newer,older", $"And now she tells her about the other. (Fay hasn't heard that the first was wrong.) {Knows(game, "fay", "gate")}");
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

    private static void BrokenSaves(string slot)
    {
        using (var game = Town(slot))
        {
            game.RecordChronicle(new("fire", 1, "fire", 80, "The mill burned down.", Witnesses: ["ann"]));
            game.RecordSocial(Tell("t1", 1, "ann", "bob", "fire"));
            game.Save();
        }
        void Broken(Action<JsonObject> edit) => SaveEdits.Refuse(World(), slot, "Inconsistent social history.", save => edit(save["social"]!["events"]!.AsArray()[^1]!.AsObject()));
        Broken(e => e["entry"] = null);
        Broken(e => e["entry"]!["kind"] = null);
        Broken(e => e["entry"]!["kind"] = " ");
        Broken(e => e["entry"]!["text"] = "Two\nlines.");
        Broken(e => e["entry"]!["via"] = "nothing");
        Broken(e => e["reference"] = null);
        Broken(e => e["private"] = true);
        Broken(e => e["until"] = 50);
        Broken(e => e["subject"] = "mill");
        Broken(e => { e["kind"] = "help"; e["reference"] = null; });
        SaveEdits.Open(World(), slot, save => save["social"]!["events"]!.AsArray()[^1]!["entry"]!["text"] = null);
    }
}
