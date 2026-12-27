#nullable enable
using System;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>Every refused social event says why, and changes nothing (#583).</summary>
internal static class SocialReasonsContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        Reasons(Path.Combine(directory, "reasons.sim"));
        RivalsOneByOne(Path.Combine(directory, "rivals.sim"));
        Announcements(Path.Combine(directory, "announcements.sim"));
        Lessons(Path.Combine(directory, "lessons.sim"));
        Lies(Path.Combine(directory, "lies.sim"));
        LaterElsewhere(Path.Combine(directory, "elsewhere.sim"));
        Console.WriteLine("PASS: #583 a refused social event says why, and changes nothing");
    }

    private static EngineSession Town(string slot, params string[] more)
    {
        var game = EngineSession.Connect(new(1, "reasons", ["actorIds", "witnesses", "accountIds", "openingBalances", "opportunities", "actionOutcomes"], ["identity", "social", .. more]), slot);
        foreach (string who in new[] { "ann", "bob", "cleo", "gone" }) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
        return game;
    }

    private static void Refused(EngineSession game, Action call, string why)
    {
        game.ExportCheckpointBytes(out string before);
        string? said = null;
        try { call(); }
        catch (ArgumentException x) { said = x.Message; }
        Require(said == why, $"Expected '{why}', got '{said ?? "accepted"}'.");
        game.ExportCheckpointBytes(out string after);
        Require(before == after, $"It has changed something: {why}");
    }

    private static void Reasons(string slot)
    {
        using var game = Town(slot);
        SocialEvent E(string kind, long tick = 10, string who = "ann", string? other = null, string? subject = null, string? predicate = null, string? value = null, string? reference = null, long? until = null) =>
            new("new", tick, who, kind, other, subject, predicate, value, reference, until);
        void No(string why, SocialEvent e) => Refused(game, () => game.RecordSocial(e), "Invalid social event: " + why);
        void Yes(string id, SocialEvent e) => Require(game.RecordSocial(e with { EventId = id }), id);

        Yes("town", E("found", 0, subject: "town")); Yes("in-bob", E("join", 0, "bob", subject: "town")); Yes("club", E("found", 0, "cleo", subject: "club"));
        Yes("saw", E("see", 1, subject: "well", predicate: "state", value: "dry")); Yes("said", E("tell", 1, other: "bob", reference: "saw"));
        Yes("c1", E("contest", 2, other: "bob", subject: "town")); Yes("c2", E("contest", 3, other: "bob", subject: "town", until: 5)); Yes("exit", E("exit", 3, "gone"));
        Yes("wild", E("personality", 4, "cleo") with { Personality = new(10, 10, 10, 90) }); Yes("lie", E("lie", 4, "cleo", "ann", "well", "state", "full"));
        // Cleo has seen the loft herself, and only heard of the shed, last from Bob.
        Yes("loft-cleo", E("see", 4, "cleo", subject: "loft", predicate: "state", value: "full")); Yes("loft-ann", E("see", 4, subject: "loft", predicate: "state", value: "half")); Yes("t1", E("tell", 4, other: "cleo", reference: "loft-ann"));
        Yes("shed-ann", E("see", 4, subject: "shed", predicate: "state", value: "half")); Yes("t2", E("tell", 4, other: "cleo", reference: "shed-ann"));
        Yes("shed-bob", E("see", 5, "bob", subject: "shed", predicate: "state", value: "full")); Yes("t3", E("tell", 5, "bob", "cleo", reference: "shed-bob"));
        Yes("vow", E("promise", 5, other: "bob")); Yes("fight", E("contest", 6, "bob", "ann", "town")); Yes("feud", E("rival", 6, "bob", "ann", "town", reference: "fight"));
        Yes("old", E("see", 7, subject: "barn", predicate: "state", value: "full")); Yes("old-told", E("tell", 7, other: "bob", reference: "old")); Yes("not", E("withdraw", 8, reference: "old"));
        Require(game.RecordContest(new("k1", 9, "battle", "yard", ["ann", "cleo"], ["ann"])) && game.RecordContest(new("k2", 10, "battle", "yard", ["ann", "cleo"], ["ann"])), "Setup: contests.");

        No("an event with this ID is already there, with other content.", E("talk", 10, value: "on") with { EventId = "saw" });
        foreach (string kind in new[] { "courier", "announceDelivery", "reading", "instruction" }) No("only the engine writes events of this kind.", E(kind, other: "bob", reference: "saw"));
        No("tick 7 is before the latest one, 8.", E("talk", 7, value: "on"));
        No("the tick is too large.", E("talk", 1_000_000_000_001, value: "on"));
        No("confidence goes from 1 to 100.", E("see", subject: "a", predicate: "b", value: "c") with { Confidence = 0 });
        No("until has to be later than tick.", E("see", subject: "a", predicate: "b", value: "c", until: 10));
        No("actorId isn't bound to anybody.", E("talk", who: "nobody", value: "on"));
        No("other isn't bound to anybody.", E("help", other: "nobody"));
        No("other has to be somebody else than the actor.", E("help", other: "ann"));
        No("the actor has exited.", E("talk", who: "gone", value: "on"));
        No("other has exited.", E("help", other: "gone"));
        No("personality only goes with the kind personality.", E("talk", value: "on") with { Personality = new() });
        No("text only goes with see and lie.", E("talk", value: "on") with { Text = "Hello." });
        No("occurrence only goes with see.", E("talk", value: "on") with { Occurrence = "flood" });
        No("alreadyObserved only goes with see, and only as true.", E("talk", value: "on") with { AlreadyObserved = true });
        No("originTick, channel, retracts, observer and falseClaim are only set by the engine.", E("see", subject: "a", predicate: "b", value: "c") with { Observer = "bob" });
        No("announcementSite is only set by the engine.", E("see", subject: "a", predicate: "b", value: "c") with { AnnouncementSite = "yard" });
        No("a mandate only goes with found, and its rules have to be valid.", E("talk", value: "on") with { Mandate = new(1, 2) });
        No("see needs subject, predicate and value, and takes no reference.", E("see", subject: "a", predicate: "b"));
        No("reference has to be a see or a contest of this actor.", E("withdraw", who: "bob", reference: "saw"));
        No("it's already withdrawn.", E("withdraw", reference: "old"));
        No("other is missing.", E("contest", subject: "town"));
        No("both have to be in the group that subject names.", E("contest", other: "cleo", subject: "town"));
        No("a contest takes no reference, predicate or value.", E("contest", other: "bob", subject: "town", value: "won"));
        No("other is missing.", E("rival", subject: "town", reference: "c2"));
        No("both have to be in the group that subject names.", E("rival", other: "cleo", subject: "town", reference: "k2"));
        No("a rival takes no until.", E("rival", other: "bob", subject: "town", reference: "c2", until: 20));
        No("reference isn't the latest contest that this actor reported with them in this group.", E("rival", other: "bob", subject: "town", reference: "c1"));
        No("the contest has run out.", E("rival", other: "bob", subject: "town", reference: "c2"));
        No("reference has to be the latest contest of these two, reported by this actor or recorded, up to this tick.", E("rival", other: "bob", subject: "town", reference: "nothing"));
        No("they are this actor's rival already.", E("rival", who: "bob", other: "ann", subject: "town", reference: "fight"));
        No("reference has to be a rivalry of this actor that still goes on, and other stays out.", E("standDown", reference: "feud"));
        No("talk takes the value on or off.", E("talk", value: "maybe"));
        foreach (string kind in new[] { "help", "deception", "promise" }) No("other is missing.", E(kind));
        foreach (string kind in new[] { "kept", "broken" }) No("reference has to be a promise of this actor to other that is still open.", E(kind, who: "bob", other: "ann", reference: "vow"));
        No("subject has to name the group.", E("found"));
        No("there already is a group with that name.", E("found", subject: "town"));
        No("reference has to be a group that this actor is in.", E("found", subject: "crew", reference: "club"));
        No("there's no such group.", E("join", subject: "nowhere"));
        No("the actor is already in the group.", E("join", subject: "town"));
        foreach (string kind in new[] { "support", "leave" }) foreach (string? group in new[] { "twon", null }) No("there's no such group.", E(kind, subject: group));
        No("the actor isn't in the group.", E("support", who: "cleo", other: "ann", subject: "town"));
        No("other isn't in the group.", E("support", other: "cleo", subject: "town"));
        No("until only counts in a group with a mandate.", E("support", other: "bob", subject: "town", until: 20));
        No("the actor isn't in the group.", E("leave", who: "cleo", subject: "town"));
        No("personality needs values from 0 to 100, and nothing else.", E("personality") with { Personality = new(101) });
        No("a lie needs other, subject, predicate and value.", E("lie", who: "cleo", other: "ann", subject: "well"));
        No("reference has to be a report the actor has about the same subject and predicate, with another value, that still counts.", E("lie", who: "cleo", other: "ann", subject: "barn", predicate: "state", value: "empty", reference: "saw"));
        No("reference doesn't say what the actor has seen.", E("lie", who: "cleo", other: "ann", subject: "loft", predicate: "state", value: "empty", reference: "loft-ann"));
        No("reference doesn't say what the actor believes.", E("lie", who: "cleo", other: "ann", subject: "shed", predicate: "state", value: "empty", reference: "shed-ann"));
        No("expose needs other and reference, and takes no predicate, value, until or private.", E("expose", other: "cleo"));
        No("the actor hasn't heard that report.", E("expose", who: "bob", other: "cleo", reference: "lie"));
        No("the report doesn't come from other.", E("expose", other: "bob", reference: "lie"));
        Yes("not-told", E("tell", 10, other: "bob", reference: "not"));
        No("an announcement or a withdrawal can't be exposed.", E("expose", who: "bob", other: "ann", reference: "not"));
        Yes("caught", E("expose", 10, other: "cleo", reference: "lie"));
        No("the actor has already exposed that one.", E("expose", other: "cleo", reference: "lie"));
    }

    // After each refusal, the call that is right still works.
    private static void RivalsOneByOne(string slot)
    {
        using var game = Town(slot);
        SocialEvent Rival(string id, long tick, string who, string other, string contest) => new(id, tick, who, "rival", other, "town", Reference: contest);
        SocialEvent Meet(string id, long tick, string who, string other) => new(id, tick, who, "contest", other, "town");
        void No(string why, SocialEvent e) => Refused(game, () => game.RecordSocial(e), "Invalid social event: " + why);
        void Yes(SocialEvent e) => Require(game.RecordSocial(e), e.EventId);
        bool Fight(string id, long tick, params string[] who) => game.RecordContest(new(id, tick, "battle", "yard", who, [who[0]]));
        Yes(new("town", 0, "ann", "found", Subject: "town")); Yes(new("in-bob", 0, "bob", "join", Subject: "town"));
        Yes(Meet("c1", 1, "ann", "bob")); Yes(new("not", 1, "ann", "withdraw", Reference: "c1"));
        No("the contest is withdrawn.", Rival("r", 1, "ann", "bob", "c1"));
        Yes(Meet("c2", 2, "ann", "bob")); Yes(Rival("r1", 2, "ann", "bob", "c2")); Yes(new("peace", 2, "ann", "standDown", Reference: "r1"));
        No("this actor has already taken a rival from that contest.", Rival("r", 2, "ann", "bob", "c2"));
        Yes(Meet("c3", 3, "ann", "bob")); Yes(new("out", 3, "bob", "leave", Subject: "town")); Yes(new("back", 3, "bob", "join", Subject: "town"));
        No("one of them has left the group since that contest.", Rival("r", 3, "ann", "bob", "c3"));
        Require(Fight("k1", 4, "ann", "bob", "cleo"), "k1"); Yes(new("in-cleo", 5, "cleo", "join", Subject: "town"));
        No("one of them has only joined the group since that contest.", Rival("r", 5, "ann", "cleo", "k1"));
        Yes(Rival("r2", 5, "ann", "bob", "k1")); Yes(new("peace2", 5, "ann", "standDown", Reference: "r2"));
        No("this actor has already taken a rival from that contest.", Rival("r", 5, "ann", "bob", "k1"));
        Yes(Rival("r3", 5, "bob", "ann", "k1"));
        Require(Fight("k2", 6, "ann", "cleo"), "k2"); Yes(Rival("r4", 6, "ann", "cleo", "k2"));
        // In a group with rules of its own, a vote can end.
        Yes(new("club", 7, "ann", "found", Subject: "club") { Mandate = new(2, 3) });
        No("until needs other.", new("v", 7, "ann", "support", Subject: "club", Until: 20));
        Yes(new("in-club", 7, "bob", "join", Subject: "club")); Yes(new("v", 7, "ann", "support", "bob", "club", Until: 20));
    }

    private static void Announcements(string slot)
    {
        using var game = Town(slot);
        SocialAnnouncementRequest A(string id, long tick = 5, string site = "yard", string? value = "dry", long learn = 20, long? until = 30) =>
            new(id, tick, site, value == null ? null : "well", value == null ? null : "state", value, learn, until, PresentActors: ["ann"]);
        void No(string why, Action call) => Refused(game, call, "Invalid social event: " + why);
        Require(game.RecordSocial(new("chat", 5, "ann", "talk", Value: "on")) && game.AnnounceSocial(A("first")).Applied, "Setup: an event and an announcement.");
        No("confidence goes from 1 to 100.", () => game.AnnounceSocial(A("a") with { Confidence = 101 }));
        No("tick 4 is before the latest one, 5.", () => game.AnnounceSocial(A("a", 4)));
        No("the tick is too large.", () => game.AnnounceSocial(A("a", 1_000_000_000_001)));
        No("learnUntil has to be later than tick.", () => game.AnnounceSocial(A("a", learn: 5)));
        No("until can't be earlier than learnUntil.", () => game.AnnounceSocial(A("a", until: 19)));
        No("learnUntil can't be later than 1,000,000,000,000.", () => game.AnnounceSocial(A("a", learn: long.MaxValue, until: null)));
        No("until can't be later than 1,000,000,000,000. Leave it out for a report without an end.", () => game.AnnounceSocial(A("a", until: long.MaxValue)));
        No("a retraction needs an ID of its own.", () => game.AnnounceSocial(A("a", value: null, until: null) with { Retracts = "a" }));
        No("there already is an event or an announcement with this ID.", () => game.AnnounceSocial(A("chat")));
        Refused(game, () => game.AnnounceSocial(A("first", 6)), "Conflicting site announcement replay.");
        No("a retraction names the announcement in retracts, and takes no subject, predicate, value, text, occurrence or until.", () => game.AnnounceSocial(A("a") with { Retracts = "first" }));
        No("retracts has to name an announcement that is still there and hasn't been taken back. One that ends without anybody hearing it is gone.", () => game.AnnounceSocial(A("a", value: null, until: null) with { Retracts = "nothing" }));
        No("that announcement was made at another site.", () => game.AnnounceSocial(A("a", site: "barn", value: null, until: null) with { Retracts = "first" }));
        // Ann has heard it, and tells Bob. He can't expose that. And the engine's own ID for what Ann hears is taken in another world.
        Require(game.RecordSocial(new("told", 5, "ann", "tell", "bob", Reference: "first")), "Setup: Ann tells Bob.");
        No("an announcement or a withdrawal can't be exposed.", () => game.RecordSocial(new("a", 5, "bob", "expose", "ann", Reference: "first")));
        using (var other = Town(slot + "-other.sim"))
        {
            Require(other.RecordSocial(new(game.ReadSocial(new("ann")).Reports.Single(r => r.Origin == "first").Receipt, 5, "bob", "talk", Value: "on")), "Setup: the ID.");
            Refused(other, () => other.AnnounceSocial(A("first")), "Invalid social event: another event has the ID that the engine needs for this.");
        }
        No("the ID belongs to an announcement.", () => game.RecordSocial(new("first", 5, "ann", "talk", Value: "on")));
        No("tick 4 is before the latest one, 5.", () => game.LearnAnnouncements(new("bob", "yard", 4)));
        Refused(game, () => game.LearnAnnouncements(new("nobody", "yard", 5)), "Unknown actor.");
    }

    // Teaching and reading go through the treasury, and say as well why they don't work.
    private static void Lessons(string slot)
    {
        using var game = Town(slot, "economy", "institutions", "chronicle");
        foreach (string who in new[] { "ann", "bob", "cleo" }) { game.OpenAccount(new(who, "coin", 100)); game.RecordSocial(new("in-" + who, 0, who, who == "ann" ? "found" : "join", Subject: "town")); }
        foreach (string who in new[] { "bob", "cleo" }) game.RecordSocial(new("v-" + who, 0, who, "support", "ann", "town"));
        game.OpenAccount(new("fund", "coin", 0));
        Require(game.Govern(new("charter", 0, "town", "ann", "charter", Site: "yard", Account: "fund")), "Setup: a treasury.");
        void No(string why, CivicAct act) => Refused(game, () => game.Govern(act), "Invalid social event: " + why);
        game.RecordSocial(new("page", 1, "ann", "see", Subject: "well", Predicate: "state", Value: "dry"));
        Require(game.Govern(new("shelf", 1, "town", "ann", "archive", Reference: "page")), "Setup: on the shelf.");
        game.RecordSocial(new("told", 1, "ann", "tell", "bob", Reference: "page"));
        No("the actor already knows what the page says.", new("read", 1, "town", "bob", "study", Reference: "shelf"));
        // Bob knows of the same flood already, from a look of his own.
        game.RecordSocial(new("flood", 1, "ann", "see", Subject: "river", Predicate: "state", Value: "high") { Occurrence = "flood" });
        Require(game.Govern(new("shelf-2", 1, "town", "ann", "archive", Reference: "flood")) && game.RecordSocial(new("wet", 1, "bob", "see", Subject: "river", Predicate: "state", Value: "high") { Occurrence = "flood" }), "Setup: the flood.");
        No("the actor already has a report about the same occurrence.", new("read-2", 1, "town", "bob", "study", Reference: "shelf-2"));
        // Ann teaches.
        Require(game.Govern(new("pay", 1, "town", "ann", "contribute", Amount: 20)) && game.Govern(new("staff", 1, "town", "ann", "volunteer")), "Setup: a teacher.");
        CivicAct Teach(string whom, string what) => new("lesson", 1, "town", "ann", "instruct", Site: "yard", Other: "ann", Reference: whom, Amount: 1, Service: "lesson") { Origin = what };
        No("nobody can teach themselves.", Teach("ann", "page"));
        No("the pupil already knows that.", Teach("bob", "page"));
        // Ann knows of the fire from Cleo.
        game.RecordChronicle(new("fire", 1, "fire", 80, "The mill burned down.", Witnesses: ["cleo"]));
        Require(game.RecordSocial(new("tale", 1, "cleo", "tell", "ann", Reference: "fire")), "Setup: Cleo tells Ann.");
        No("the pupil told that in the first place.", Teach("cleo", "tale"));
        Require(game.Govern(Teach("cleo", "flood")), "She can teach Cleo about the flood.");
        Require(game.Govern(new("read", 1, "town", "cleo", "study", Reference: "shelf")), "Cleo can read it.");
    }

    // Cleo's own look has run out. She doesn't believe what Ann had told her before it either, so what she says is made up. And a letter has brought Bob a lie under an ID of its own.
    private static void Lies(string slot)
    {
        using var game = Town(slot, "network");
        void No(string why, SocialEvent e) => Refused(game, () => game.RecordSocial(e), "Invalid social event: " + why);
        game.RecordSocial(new("wild", 0, "cleo", "personality") { Personality = new(5, 90, 10, 10) });
        game.DefineSettlement(new("s1", 0, "inn")); game.DefineSettlement(new("s2", 0, "yard")); game.DefineRoute(new("r1", 0, "road", "yard", "inn", 1, 1));
        game.RecordSocial(new("a", 1, "ann", "see", Subject: "well", Predicate: "state", Value: "dry")); game.RecordSocial(new("t", 1, "ann", "tell", "cleo", Reference: "a"));
        game.RecordSocial(new("c", 2, "cleo", "see", Subject: "well", Predicate: "state", Value: "full", Until: 4));
        game.SendDelayedMessage(new("m", 2, "cleo", "bob", "yard", "inn", "road", Subject: "well", Predicate: "state", Value: "wet", IsFalseClaim: true));
        Require(game.DeliverDelayedMessages(new("post", 3)).DeliveredCount == 1, "Setup: a letter.");
        No("a made-up claim takes no reference.", new("l", 5, "cleo", "lie", "bob", "well", "state", "wet", "a"));
        No("other already has a report with this ID.", new("netmsg/m", 5, "cleo", "lie", "bob", "well", "state", "wet"));
        Require(game.RecordSocial(new("l", 5, "cleo", "lie", "bob", "well", "state", "wet")), "Like this she can.");
    }

    // Time has gone on in another module.
    private static void LaterElsewhere(string slot)
    {
        using var game = Town(slot, "economy", "commerce");
        game.Trade(new("stock", "stock", "ann", 8, Site: "yard", Good: "wood", Units: 1));
        Refused(game, () => game.RecordSocial(new("a", 7, "ann", "talk", Value: "on")), "Social input predates an existing commitment: tick 7 is before 8, the latest one of another module.");
        Refused(game, () => game.AnnounceSocial(new("a", 7, "yard", "well", "state", "dry", 20, PresentActors: ["ann"])), "Social input predates an existing commitment: tick 7 is before 8, the latest one of another module.");
        Refused(game, () => game.LearnAnnouncements(new("ann", "yard", 7)), "Social input predates an existing commitment: tick 7 is before 8, the latest one of another module.");
    }
}
