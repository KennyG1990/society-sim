#nullable enable
using System;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>Without a tick, the chronicle is what people know of it now, and each report somebody knows is found by its own ID as well as by the tale that brought it (#581, #586).</summary>
internal static class ChronicleNowContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        AsOfNow(Path.Combine(directory, "now"));
        LookingAtSomebody(Path.Combine(directory, "look"));
        KnownByEitherId(Path.Combine(directory, "ids"));
        OnlyTheLatest(Path.Combine(directory, "latest"));
        Console.WriteLine("PASS: #581 #586 the chronicle answers for now, and only works out what it shows");
    }

    private static EngineSession Town(string slot)
    {
        var game = EngineSession.Connect(new(1, "chronicle-now", ["actorIds", "witnesses", "significantEvents", "incidentReports", "ruleDefinitions"],
            ["identity", "memory", "social", "chronicle", "retrieval"]), slot + ".sim");
        foreach (string who in new[] { "ann", "bob", "cleo" }) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
        return game;
    }

    private static string Seen(EngineSession game, string who, long? at = null)
    {
        var shown = game.ChronicleStatus(new("actor", who, at));
        var told = game.ExplainChronicle(new("dry", "actor", who, at));
        string One(ChronicleNodeView[] rows) => string.Join(" ", rows.Select(r => $"{r.EntryId}:{r.Basis}:{string.Join(",", r.EvidenceIds)}"));
        Require(shown.TotalEntries == shown.Entries.Length && told.Found == (told.Nodes.Length > 0) && One(shown.Entries) == One(told.Nodes), $"Both questions give the same: {One(shown.Entries)} / {One(told.Nodes)}");
        return One(shown.Entries);
    }

    private static void AsOfNow(string slot)
    {
        using var game = Town(slot);
        game.RecordSocial(new("saw", 5, "ann", "see", Subject: "well", Predicate: "state", Value: "dry", Until: 50));
        game.RecordSocial(new("said", 6, "ann", "tell", Other: "bob", Reference: "saw"));
        game.RecordChronicle(new("dry", 6, "drought", 50, "The well ran dry.", EvidenceIds: ["saw"], Witnesses: ["ann"]));
        Require(Seen(game, "ann") == "dry:witnessed:saw" && Seen(game, "bob") == "dry:hearsay:saw" && Seen(game, "cleo") == "", $"Now: {Seen(game, "ann")} / {Seen(game, "bob")}");
        foreach (string who in new[] { "ann", "bob", "cleo" }) Require(Seen(game, who) == Seen(game, who, 6), $"{who}: now is 6.");
        Require(game.ChronicleStatus().Entries.Single().EntryId == "dry" && game.ExplainChronicle(new("dry")).Found, "The world's view stays.");
        // Before it happened nobody knows of it, and somebody who hears of it later doesn't know it yet.
        Require(Seen(game, "ann", 4) == "" && Seen(game, "bob", 5) == "", "Earlier ticks stay as they were.");

        // Somebody can hear of it long after it happened.
        game.Observe(new("dusk", 20, "It got dark.", ["cleo"]));
        game.RecordSocial(new("late", 20, "ann", "tell", Other: "cleo", Reference: "saw"));
        Require(Seen(game, "cleo") == "dry:hearsay:saw" && Seen(game, "cleo", 19) == "", $"Cleo knows since 20: {Seen(game, "cleo", 19)}");

        // What will only be known from 1,000 on doesn't make it later.
        game.Learn(new("feast", "chronicle", "canon", "host", 1_000, "There will be a feast.", ["ann"]));
        Require(Seen(game, "bob") == "dry:hearsay:saw", "A card for later doesn't make it later.");

        // Any other part of the session can move time on. At 50 the report has run out.
        foreach (long tick in new long[] { 49, 50, 51 })
        {
            game.Observe(new("rain-" + tick, tick, "It didn't rain.", ["cleo"]));
            Require(Seen(game, "bob") == (tick < 50 ? "dry:hearsay:saw" : "") && Seen(game, "ann") == (tick < 50 ? "dry:witnessed:saw" : "dry:witnessed:"), $"At {tick}: {Seen(game, "ann")} / {Seen(game, "bob")}");
            Require(Seen(game, "bob", 49) == "dry:hearsay:saw" && Seen(game, "bob", 50) == "", "A tick that's named counts as before.");
        }
    }

    // Whoever looks at somebody else goes by what they know themselves, and by now as well.
    private static void LookingAtSomebody(string slot)
    {
        using var game = Town(slot);
        game.RecordSocial(new("saw", 5, "ann", "see", Subject: "well", Predicate: "state", Value: "dry", Until: 50));
        game.RecordSocial(new("said", 6, "ann", "tell", Other: "bob", Reference: "saw"));
        game.RecordChronicle(new("search", 6, "search", 50, "Bob looked for water.", Actors: ["bob"], EvidenceIds: ["saw"]));
        game.Learn(new("feast", "chronicle", "canon", "host", 1_000, "There will be a feast.", ["ann"]));
        string Sees(string who) => string.Join(" ", game.InspectActor(new("bob", "actor", who)).Epistemic.Chronicle!.Entries.Select(e => $"{e.EntryId}:{e.Basis}:{string.Join(",", e.EvidenceIds)}"));
        Require(Sees("ann") == "search:witnessed:saw" && Sees("bob") == "search:hearsay:saw" && Sees("cleo") == "", $"{Sees("ann")} / {Sees("bob")} / {Sees("cleo")}");
    }

    private static void KnownByEitherId(string slot)
    {
        using var game = Town(slot);
        game.RecordSocial(new("wild", 0, "cleo", "personality") { Personality = new(10, 10, 10, 90) });
        game.RecordSocial(new("saw", 1, "ann", "see", Subject: "well", Predicate: "state", Value: "dry"));
        game.RecordSocial(new("said", 2, "ann", "tell", Other: "bob", Reference: "saw"));
        game.RecordChronicle(new("dry", 2, "drought", 50, "The well ran dry.", EvidenceIds: ["said"]));
        Require(Seen(game, "bob") == "dry:hearsay:said" && Seen(game, "ann") == "", $"By the tale that brought it: {Seen(game, "bob")} / {Seen(game, "ann")}");
        game.RecordSocial(new("wrong", 3, "ann", "withdraw", Reference: "saw"));
        Require(Seen(game, "bob") == "dry:hearsay:said", "They haven't heard yet that it's withdrawn.");
        game.RecordSocial(new("sorry", 4, "ann", "tell", Other: "bob", Reference: "wrong"));
        Require(Seen(game, "bob") == "" && Seen(game, "bob", 3) == "dry:hearsay:said", "Now they have.");

        // That something was taken back is no evidence for it.
        game.RecordChronicle(new("again", 4, "drought", 50, "The well ran dry again.", EvidenceIds: ["wrong", "sorry"]));
        Require(!game.ExplainChronicle(new("again", "actor", "bob")).Found, "A withdrawal says nothing about the well.");

        // A lie is no evidence until somebody has seen through it.
        game.RecordSocial(new("lie", 5, "cleo", "lie", Other: "bob", Subject: "barn", Predicate: "state", Value: "empty"));
        game.RecordChronicle(new("barn", 5, "rumor", 50, "The barn is empty.", EvidenceIds: ["lie"]));
        bool Knows(string who, long? at = null) => game.ExplainChronicle(new("barn", "actor", who, at)).Found;
        Require(Knows("cleo") && !Knows("bob"), "Only who told the lie.");
        // Neither is it for whoever hears it from somebody who believed it.
        game.RecordSocial(new("passed", 5, "bob", "tell", Other: "ann", Reference: "lie"));
        game.RecordChronicle(new("talk", 5, "rumor", 50, "They say that the barn is empty.", EvidenceIds: ["passed"]));
        Require(!game.ExplainChronicle(new("talk", "actor", "ann")).Found && !game.ExplainChronicle(new("talk", "actor", "bob")).Found, "Passing it on makes it no truer.");
        game.RecordSocial(new("look", 6, "bob", "see", Subject: "barn", Predicate: "state", Value: "full"));
        Require(game.RecordSocial(new("caught", 7, "bob", "expose", Other: "cleo", Reference: "lie")) && Knows("bob") && !Knows("bob", 6) && !Knows("ann"), "Whoever has seen through it, and only since then.");
    }

    // There can be more entries than are shown. The number counts all of them, and those shown are the latest, by tick and then by ID.
    private static void OnlyTheLatest(string slot)
    {
        using var game = Town(slot);
        foreach (var (id, tick) in new[] { ("e", 3), ("d", 7), ("b", 7), ("a", 9), ("c", 1) })
            game.RecordChronicle(new(id, tick, "fire", 50, "It burned.", Witnesses: id == "d" ? ["bob"] : ["ann"]));
        foreach (var (limit, all, ann) in new[] { (1, "a", "a"), (3, "b d a", "e b a"), (4, "e b d a", "c e b a"), (5, "c e b d a", "c e b a") })
        {
            var world = game.ChronicleStatus(new(Limit: limit)); var own = game.ChronicleStatus(new("actor", "ann", Limit: limit));
            Require(world.TotalEntries == 5 && string.Join(" ", world.Entries.Select(e => e.EntryId)) == all && own.TotalEntries == 4 && string.Join(" ", own.Entries.Select(e => e.EntryId)) == ann,
                $"The latest {limit}: {string.Join(" ", world.Entries.Select(e => e.EntryId))} / {string.Join(" ", own.Entries.Select(e => e.EntryId))}");
        }
    }
}
