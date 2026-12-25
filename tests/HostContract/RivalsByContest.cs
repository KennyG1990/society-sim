#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Somebody can take each of the people they've competed with as a rival, also from a contest that was recorded with its winners, and witnesses remember names (#582, #585).</summary>
internal static class RivalsByContestContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    private static void Refused(Action call, string what)
    {
        try { call(); }
        catch (Exception x) when (x is ArgumentException or InvalidOperationException) { return; }
        throw new Exception($"Expected a refusal: {what}");
    }

    private static HostManifest World(string? encoding = null) => new(1, "rivals", ["actorIds", "witnesses", "significantEvents"], ["identity", "memory", "social"]) { CheckpointEncoding = encoding };

    public static void Check(string directory)
    {
        EachOpponent(Path.Combine(directory, "each.sim"));
        FromTheRecord(Path.Combine(directory, "record.sim"));
        OnlyTogether(Path.Combine(directory, "together.sim"));
        foreach (string? encoding in new[] { null, "br1", "br2" }) Saved(Path.Combine(directory, $"saved-{encoding}.sim"), encoding);
        TwoGroups(Path.Combine(directory, "groups.sim"));
        NoLongerAWitness(Path.Combine(directory, "witness.sim"));
        BrokenSaves(Path.Combine(directory, "broken.sim"));
        Names(Path.Combine(directory, "names.sim"));
        Console.WriteLine("PASS: #582 #585 rivals by the latest contest with each person, also from recorded ones, and names for witnesses");
    }

    private static EngineSession Town(string slot, string? encoding = null, params string[] outside)
    {
        var game = EngineSession.Connect(World(encoding), slot);
        foreach (string who in new[] { "ann", "bob", "cleo", "dan" })
        {
            game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
            if (!outside.Contains(who)) game.RecordSocial(new("in-" + who, 0, who, who == "ann" ? "found" : "join", Subject: "town"));
        }
        return game;
    }

    private static void Meet(EngineSession game, string id, long tick, string who, string other, long? until = null) =>
        Require(game.RecordSocial(new(id, tick, who, "contest", Other: other, Subject: "town", Until: until)), id);
    private static void Fight(EngineSession game, string id, long tick, params string[] who) => Require(game.RecordContest(new(id, tick, "battle", "pewter", who, [who[0]])), id);
    private static SocialEvent Rival(string id, long tick, string who, string other, string contest) => new(id, tick, who, "rival", Other: other, Subject: "town", Reference: contest);
    private static string Rivals(EngineSession game, string who) =>
        string.Join(" ", game.ReadSocial(new(who)).Relationships.Where(r => r.Rivalry != null).Select(r => $"{r.Other}:{r.Rivalry!.Observation}"));

    private static void EachOpponent(string slot)
    {
        using var game = Town(slot);
        Meet(game, "b1", 1, "ann", "bob"); Meet(game, "b2", 2, "ann", "bob"); Meet(game, "c1", 3, "ann", "cleo"); Meet(game, "d1", 4, "ann", "dan", until: 10);
        Refused(() => game.RecordSocial(Rival("r", 5, "ann", "bob", "b1")), "an older contest with the same person");
        Refused(() => game.RecordSocial(Rival("r", 5, "ann", "bob", "c1")), "a contest with somebody else");
        Refused(() => game.RecordSocial(Rival("r", 5, "bob", "ann", "b2")), "a contest that ann reported");
        Require(game.RecordSocial(Rival("rb", 5, "ann", "bob", "b2")) && game.RecordSocial(Rival("rc", 5, "ann", "cleo", "c1")) && Rivals(game, "ann") == "bob:b2 cleo:c1", $"Each of them: {Rivals(game, "ann")}");
        Meet(game, "b0", 5, "ann", "bob");
        Refused(() => game.RecordSocial(Rival("r", 5, "ann", "bob", "b0")), "the same rival again");
        Refused(() => game.RecordSocial(Rival("r", 10, "ann", "dan", "d1")), "a contest that has run out");
        Require(game.RecordSocial(Rival("rd", 9, "ann", "dan", "d1")), "It still counts at 9.");
        // Each contest is good for one choice, and one that's withdrawn for none.
        game.RecordSocial(new("peace", 11, "ann", "standDown", Reference: "rb"));
        Refused(() => game.RecordSocial(Rival("r", 11, "ann", "bob", "b2")), "the same contest again");
        Meet(game, "b3", 12, "ann", "bob");
        game.RecordSocial(new("oops", 12, "ann", "withdraw", Reference: "b3"));
        Refused(() => game.RecordSocial(Rival("r", 12, "ann", "bob", "b3")), "a contest that's withdrawn");
        Require(Rivals(game, "ann") == "cleo:c1 dan:d1", Rivals(game, "ann"));
    }

    // It's the latest contest in that group. One in another group since then changes nothing, and a save with such a rival opens.
    private static void TwoGroups(string slot)
    {
        using var game = Town(slot);
        game.RecordSocial(new("in-guild", 0, "ann", "found", Subject: "guild"));
        game.RecordSocial(new("in-guild-bob", 0, "bob", "join", Subject: "guild"));
        Meet(game, "t1", 1, "ann", "bob");
        Require(game.RecordSocial(new("g1", 2, "ann", "contest", Other: "bob", Subject: "guild")), "Setup: in the guild.");
        Refused(() => game.RecordSocial(Rival("r", 3, "ann", "bob", "g1")), "a contest in another group");
        Require(game.RecordSocial(Rival("ab", 3, "ann", "bob", "t1")), "The latest one in town.");
        game.Save();
        using var again = EngineSession.Connect(World(), Copy(slot));
        Require(Rivals(again, "ann") == "bob:t1", Rivals(again, "ann"));
    }

    // Somebody who saw a contest loses the ability to be a witness later. The save opens all the same, also without the social part.
    private static void NoLongerAWitness(string slot)
    {
        var parts = World() with { Enable = ["identity", "memory"] };
        using (var game = Town(slot))
        {
            Require(game.RecordContest(new("k1", 1, "battle", "pewter", ["ann", "bob"], ["ann"], ["cleo"])), "k1");
            game.RecordSocial(Rival("ab", 2, "ann", "bob", "k1"));
            game.BindActor(new("cleo", "cleo", "person", Capabilities: [], ExpectedRevision: 1));
            Refused(() => game.RecordContest(new("k2", 2, "battle", "pewter", ["ann", "bob"], ["ann"], ["cleo"])), "somebody who can't be a witness");
            game.Save();
        }
        using (var again = EngineSession.Connect(World(), Copy(slot))) Require(Rivals(again, "ann") == "bob:k1" && again.ContestStatus().Contests.Length == 1, "It opens.");
        using (var again = EngineSession.Connect(parts, Copy(slot))) Require(again.Recall("cleo").Length == 1, "It opens without the social part.");
        SaveEdits.Refuse(World(), slot, "Inconsistent", save => save["contests"]!["outcomes"]![0]!["witnesses"]![0] = "nobody");
    }

    private static void FromTheRecord(string slot)
    {
        using var game = Town(slot);
        Fight(game, "k1", 1, "ann", "bob"); Fight(game, "k2", 2, "ann", "bob", "cleo"); Fight(game, "k3", 3, "ann", "cleo"); Fight(game, "k4", 6, "ann", "dan");
        Refused(() => game.RecordSocial(Rival("r", 5, "ann", "bob", "k1")), "an older one with the same person");
        Refused(() => game.RecordSocial(Rival("r", 5, "ann", "bob", "k3")), "one that bob wasn't in");
        Refused(() => game.RecordSocial(Rival("r", 5, "bob", "cleo", "k3")), "one that bob wasn't in, the other way round");
        Refused(() => game.RecordSocial(Rival("r", 5, "ann", "dan", "k4")), "one that is still to come");
        Refused(() => game.RecordSocial(Rival("r", 5, "ann", "dan", "nothing")), "one that never was");
        Refused(() => game.RecordSocial(new("r", 5, "ann", "rival", Other: "bob", Subject: "town")), "none named");
        // Both sides, whoever won. Somebody else who took part has a choice of their own.
        Require(game.RecordSocial(Rival("ab", 5, "ann", "bob", "k2")) && game.RecordSocial(Rival("ba", 5, "bob", "ann", "k2")) && game.RecordSocial(Rival("cb", 5, "cleo", "bob", "k2")), "k2");
        Require(Rivals(game, "ann") == "bob:k2" && Rivals(game, "bob") == "ann:k2" && Rivals(game, "cleo") == "bob:k2", "k2 for each");
        Require(!game.RecordSocial(Rival("ab", 5, "ann", "bob", "k2")), "Saying it twice changes nothing.");
        Refused(() => game.RecordSocial(Rival("r", 5, "ann", "bob", "k2")), "the same choice again");
        Fight(game, "k0", 5, "bob", "ann");
        Refused(() => game.RecordSocial(Rival("r", 5, "ann", "bob", "k0")), "the same rival again");
        game.RecordSocial(new("peace", 6, "ann", "standDown", Reference: "ab"));
        Refused(() => game.RecordSocial(Rival("r", 6, "ann", "bob", "k2")), "the same contest again");
        Require(game.RecordSocial(Rival("ad", 6, "ann", "dan", "k4")) && game.RecordSocial(Rival("ac", 6, "ann", "cleo", "k3")), "One each.");
        // Two at the same tick: the one recorded last is the latest. One recorded late but dated before isn't.
        Fight(game, "k5", 8, "ann", "bob"); Fight(game, "k6", 8, "bob", "ann"); Fight(game, "k7", 7, "ann", "bob");
        Refused(() => game.RecordSocial(Rival("r", 8, "ann", "bob", "k5")), "the earlier one of the same tick");
        Refused(() => game.RecordSocial(Rival("r", 8, "ann", "bob", "k7")), "one dated before");
        Require(game.RecordSocial(Rival("ab2", 8, "ann", "bob", "k6")), "k6");
        // The same ID can stand for one they've reported themselves. Then that one counts.
        Fight(game, "k8", 9, "cleo", "dan"); Meet(game, "k8", 9, "cleo", "ann");
        Refused(() => game.RecordSocial(Rival("r", 9, "cleo", "dan", "k8")), "their own report comes first");
        Require(game.RecordSocial(Rival("ca", 9, "cleo", "ann", "k8")), "k8");
    }

    private static void OnlyTogether(string slot)
    {
        using var game = Town(slot, null, "cleo", "dan");
        Fight(game, "k1", 1, "ann", "bob", "cleo", "dan");
        Refused(() => game.RecordSocial(Rival("r", 1, "ann", "cleo", "k1")), "somebody outside the group");
        game.RecordSocial(new("in-dan", 1, "dan", "join", Subject: "town"));
        game.RecordSocial(new("in-cleo", 2, "cleo", "join", Subject: "town"));
        Refused(() => game.RecordSocial(Rival("r", 2, "ann", "cleo", "k1")), "somebody who joined afterwards");
        Refused(() => game.RecordSocial(Rival("r", 2, "cleo", "ann", "k1")), "by somebody who joined afterwards");
        Require(game.RecordSocial(Rival("ad", 2, "ann", "dan", "k1")), "Somebody who joined at that tick was there.");
        game.RecordSocial(new("out", 3, "bob", "leave", Subject: "town"));
        game.RecordSocial(new("back", 3, "bob", "join", Subject: "town"));
        Refused(() => game.RecordSocial(Rival("r", 3, "ann", "bob", "k1")), "somebody who has been away since");
        // Whoever leaves is nobody's rival any more, as before.
        game.RecordSocial(new("gone", 4, "dan", "leave", Subject: "town"));
        Require(Rivals(game, "ann") == "", Rivals(game, "ann"));
        // Leaving first is no reason to refuse the save.
        game.Save();
        using var again = EngineSession.Connect(World(), Copy(slot));
        Require(Rivals(again, "ann") == "", "It opens.");
    }

    private static string Copy(string slot) { string copy = slot + "-copy.sim"; File.Copy(slot, copy, true); return copy; }

    // Every state it can be saved in opens again and goes on the same way, also with a contest recorded afterwards at the same tick.
    private static void Saved(string slot, string? encoding)
    {
        using var game = Town(slot, encoding);
        void Again(string when)
        {
            game.Save();
            using var other = EngineSession.Connect(World(encoding), Copy(slot));
            foreach (string who in new[] { "ann", "bob", "cleo" }) Require(Rivals(other, who) == Rivals(game, who), $"{when}: {Rivals(other, who)}");
            bool Can(EngineSession one, string contest) { try { using var trial = one.Fork(); return trial.RecordSocial(Rival("trial", 5, "bob", "ann", contest)); } catch (ArgumentException) { return false; } }
            foreach (string contest in new[] { "k1", "k2", "k3" }) Require(Can(game, contest) == Can(other, contest), $"{when}: {contest}");
        }
        Fight(game, "k1", 1, "ann", "bob"); Again("a contest");
        Require(game.RecordSocial(Rival("ab", 5, "ann", "bob", "k1")), "k1"); Again("a rival");
        Fight(game, "k2", 5, "ann", "bob"); Again("another contest at the same tick");
        Fight(game, "k3", 6, "bob", "ann"); Again("another one later");
        game.RecordSocial(new("peace", 6, "ann", "standDown", Reference: "ab")); Again("peace");
        Require(game.RecordSocial(Rival("ab2", 6, "ann", "bob", "k3")) && Rivals(game, "ann") == "bob:k3", "k3"); Again("rivals again");
    }

    private static void BrokenSaves(string slot)
    {
        using (var game = Town(slot))
        {
            Fight(game, "k1", 1, "ann", "bob"); Fight(game, "k2", 2, "cleo", "dan");
            game.RecordSocial(Rival("ab", 5, "ann", "bob", "k1"));
            game.Save();
        }
        void Broken(Action<JsonArray> edit) => SaveEdits.Refuse(World(), slot, "Inconsistent social history.", save => edit(save["contests"]!["outcomes"]!.AsArray()));
        Broken(all => all.RemoveAt(0));
        Broken(all => all[0]!["participants"] = new JsonArray("ann", "cleo"));
        Broken(all => all[0]!["tick"] = 6);
        Broken(all => { all[1]!["participants"] = new JsonArray("ann", "bob"); all[1]!["winners"] = new JsonArray("ann"); });
        SaveEdits.Refuse(World(), slot, "Inconsistent social history.", save => save["contests"] = null);
        // Dan joined at 3 and competed with Ann at 4. At 2 they weren't together yet.
        string late = slot + "-late.sim";
        using (var game = Town(late, null, "dan"))
        {
            game.RecordSocial(new("in-dan", 3, "dan", "join", Subject: "town"));
            Fight(game, "k1", 4, "ann", "dan");
            game.RecordSocial(Rival("ad", 5, "ann", "dan", "k1"));
            game.Save();
        }
        SaveEdits.Refuse(World(), late, "Inconsistent social history.", save => save["contests"]!["outcomes"]![0]!["tick"] = 2);
        SaveEdits.Open(World(), late, save => save["contests"]!["outcomes"]![0]!["tick"] = 3);
        // Without a rival from it, nobody looks at the contests for that.
        SaveEdits.Open(World(), slot, save => { var events = save["social"]!["events"]!.AsArray(); events.RemoveAt(events.Count - 1); save["contests"] = null; });
    }

    private static void Names(string slot)
    {
        using (var game = EngineSession.Connect(World(), slot))
        {
            game.BindActor(new("p1", "person/1", "person", Capabilities: ["witness"]) { DisplayName = "Ann" });
            game.BindActor(new("p2", "person/2", "person", Capabilities: ["witness"]));
            game.BindActor(new("p3", "person/3", "person", Capabilities: ["witness"]) { DisplayName = "Bob" });
            string Last(string id, string[] winners)
            {
                game.RecordContest(new(id, 1, "battle", "pewter", ["person/1", "person/2", "person/3"], winners, ["person/3"]));
                return game.Recall("person/3").Single(m => m.EventId == "contest/" + id).Text;
            }
            Require(Last("k1", ["person/1"]) == "battle at pewter winners: Ann", Last("k1", ["person/1"]));
            Require(Last("k2", ["person/2", "person/3"]) == "battle at pewter winners: person/2, Bob", Last("k2", ["person/2", "person/3"]));
            // They remember it as it was told then.
            game.BindActor(new("p1", "person/1", "person", Capabilities: ["witness"], ExpectedRevision: 1) { DisplayName = "Anna" });
            Require(Last("k1", ["person/1"]) == "battle at pewter winners: Ann", "A new name doesn't change an old memory.");
            Require(Last("k3", ["person/1"]) == "battle at pewter winners: Anna", "It counts from then on.");
            // Names that are too long for one memory are no reason to refuse the contest.
            string[] crowd = [.. Enumerable.Range(0, 20).Select(i => "c" + i)];
            foreach (string who in crowd) game.BindActor(new(who, who, "person") { DisplayName = who + new string('x', 240) });
            Require(game.RecordContest(new("k4", 1, "battle", "pewter", crowd, crowd, ["person/3"])), "k4");
            Require(game.Recall("person/3").Single(m => m.EventId == "contest/k4").Text == "battle at pewter winners: " + string.Join(", ", crowd), "Then their IDs are used.");
            game.Save();
        }
        using var again = EngineSession.Connect(World(), slot);
        Require(again.Recall("person/3").Single(m => m.EventId == "contest/k1").Text == "battle at pewter winners: Ann", "It's saved.");
    }
}
