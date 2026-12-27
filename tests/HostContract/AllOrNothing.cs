#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>Calls that need further IDs of their own look at all of them first. A refused call changes nothing at all (#593).</summary>
internal static class AllOrNothingContract
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        SeveralHeirs(Path.Combine(directory, "estate.sim"));
        TwoDeaths(Path.Combine(directory, "death.sim"));
        SameNameAsALetter(Path.Combine(directory, "letter.sim"));
        CaughtTwice(Path.Combine(directory, "caught.sim"));
        Console.WriteLine("PASS: #593 a refused call changes nothing, also if it needs further IDs");
    }

    // What the save says and what people believe is the same before and after, and the save opens.
    private static void Refused(EngineSession game, Action call, string why, Func<string>? live = null)
    {
        game.ExportCheckpointBytes(out string before); string? lives = live?.Invoke(), said = null;
        try { call(); } catch (Exception x) when (x is ArgumentException or InvalidOperationException or OverflowException) { said = x.Message; }
        Require(said == why, $"Expected '{why}', got '{said ?? "accepted"}'.");
        game.ExportCheckpointBytes(out string after);
        Require(before == after && lives == live?.Invoke(), $"It has changed something: {why}");
    }

    private static void SeveralHeirs(string slot)
    {
        var world = new HostManifest(1, "estate", ["actorIds", "accountIds", "openingBalances", "witnesses", "opportunities", "actionOutcomes"], ["identity", "economy", "social", "institutions"]);
        using (var game = EngineSession.Connect(world, slot))
        {
            foreach (string who in new[] { "lead", "olga", "pia", "h1", "h2" }) { game.BindActor(new(who, who, "person")); game.OpenAccount(new(who, "coin", 100)); }
            game.OpenAccount(new("fund", "coin", 0));
            game.RecordSocial(new("found", 0, "lead", "found", Subject: "g"));
            foreach (string who in new[] { "olga", "pia", "h1", "h2" }) { game.RecordSocial(new("j-" + who, 0, who, "join", Subject: "g")); game.RecordSocial(new("v-" + who, 0, who, "support", Subject: "g", Other: "lead")); }
            game.Govern(new("charter", 0, "g", "lead", "charter", Site: "town", Account: "fund"));
            foreach (string who in new[] { "h1", "h2" }) game.Govern(new("dep-" + who, 0, "g", "lead", "dependent", Other: who));
            game.Govern(new("will-olga", 0, "g", "olga", "nominate", Other: "h1"));
            game.Govern(new("will-pia", 0, "g", "pia", "nominate") { Allocations = [new("h1", 6_000), new("h2", 4_000)] });
            foreach (string who in new[] { "h1", "h2" }) game.Govern(new("grown-" + who, 0, "g", "lead", "mature", Other: who));
            game.Govern(new("yes-1", 0, "g", "h1", "acceptEstate", Other: "olga", Reference: "will-olga"));
            foreach (string who in new[] { "h1", "h2" }) game.Govern(new("yes-2" + who, 0, "g", who, "acceptEstate", Other: "pia", Reference: "will-pia"));
            Require(game.Govern(new("end/1", 1, "g", "olga", "settleEstate", Other: "h1", Reference: "will-olga", Amount: 100)), "Setup: Olga's estate.");
            Refused(game, () => game.Govern(new("end", 1, "g", "pia", "settleEstate", Reference: "will-pia", Amount: 100)), "Another estate has already paid with the ID 'end/1' that this one needs. Use another eventId.");
            // The second heir is so rich that nothing more fits. The first one doesn't get anything either.
            game.OpenAccount(new("bank", "coin", long.MaxValue)); game.Transfer(new("rich", "bank", "h2", long.MaxValue - 130));
            Refused(game, () => game.Govern(new("too-much", 1, "g", "pia", "settleEstate", Reference: "will-pia", Amount: 100)), "Arithmetic operation resulted in an overflow.");
            Require(game.Balance("pia").Amount == 100 && game.Transfer(new("back", "h2", "bank", long.MaxValue - 130)), "She still has everything.");
            Require(game.Govern(new("pia-end", 1, "g", "pia", "settleEstate", Reference: "will-pia", Amount: 100)) && game.Balance("h1").Amount == 260 && game.Balance("h2").Amount == 140, "It works with another ID.");
            game.Save();
        }
        using var again = EngineSession.Connect(world, slot);
        Require(again.Balance("h1").Amount == 260, "The save opens.");
    }

    // Two people die, and by chance the grief for them would have the same ID. Nobody is dead after a refusal.
    private static void TwoDeaths(string slot)
    {
        var world = new HostManifest(1, "death", ["actorIds", "opportunities", "actionOutcomes", "witnesses"], ["identity", "affect"]);
        using (var game = EngineSession.Connect(world, slot))
        {
            foreach (string who in new[] { "v1", "v2", "z", "y/z" }) game.BindActor(new(who, who, "person"));
            foreach (string who in new[] { "v1", "v2" }) game.RecordLifecycle(new("s-" + who, 0, who, "arrive", Stage: "adult", HomeSite: "hub"));
            game.RecordLifecycle(new("s-z", 0, "z", "arrive", Stage: "child", NeedsCare: true, CanWork: false, GuardianId: "v1", HomeSite: "hub"));
            game.RecordLifecycle(new("s-yz", 0, "y/z", "arrive", Stage: "child", NeedsCare: true, CanWork: false, GuardianId: "v2", HomeSite: "hub"));
            Require(game.RecordLifecycle(new("x/y", 1, "v1", "death")), "Setup: a death.");
            Refused(game, () => game.RecordLifecycle(new("x", 1, "v2", "death")), "Another death already has the ID 'auto/death/x/y/z' that the grief for this one needs. Use another eventId.");
            Require(!game.RecordLifecycle(new("x/y", 1, "v1", "death")) && game.RecordLifecycle(new("w", 1, "v2", "death")), "The first one again changes nothing, and it works with another ID.");
            game.Save();
        }
        EngineSession.Connect(world, slot).Dispose();
    }

    // Ann has written down that the liar was caught, and has been hurt by it. The host uses the same ID for catching them.
    private static void CaughtTwice(string slot)
    {
        var world = new HostManifest(1, "caught", ["actorIds", "eventTimes", "witnesses", "opportunities", "actionOutcomes"], ["identity", "memory", "social", "affect"]);
        using (var game = EngineSession.Connect(world, slot))
        {
            foreach (string who in new[] { "ann", "liar" }) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
            game.RecordSocial(new("wild", 0, "liar", "personality") { Personality = new(10, 90, 10, 10) });
            game.RecordSocial(new("lie", 1, "liar", "lie", "ann", Subject: "well", Predicate: "state", Value: "dry"));
            game.RecordSocial(new("look", 2, "ann", "see", Subject: "well", Predicate: "state", Value: "full"));
            foreach (string id in new[] { "caught", "seen" }) game.Observe(new(id, 3, "The liar was caught.", ["ann"], Subject: "liar", Kind: "betrayal"));
            Require(game.RecordAffect(new("hurt", 3, "ann", "betrayal", "caught", OtherActorId: "liar")), "Setup: she's hurt.");
            Refused(game, () => game.RecordSocial(new("caught", 3, "ann", "expose", "liar", Reference: "lie")), "This evidence has already been cited for this actor and affect kind.", () => JsonSerializer.Serialize(game.ReadSocial(new("ann"))));
            Require(game.RecordSocial(new("seen", 3, "ann", "expose", "liar", Reference: "lie")), "It works with something that hasn't hurt her yet.");
            game.Save();
        }
        EngineSession.Connect(world, slot).Dispose();
    }

    // A letter has brought Bo something under an ID that the engine made. The host uses the same one for what Bo sees, for a contest and for taking something back.
    private static void SameNameAsALetter(string slot)
    {
        var world = new HostManifest(1, "letter", ["actorIds", "opportunities", "actionOutcomes", "witnesses"], ["identity", "social", "network"]);
        using (var game = EngineSession.Connect(world, slot))
        {
            foreach (string who in new[] { "ann", "bo" }) game.BindActor(new(who, who, "person", Capabilities: ["witness"]));
            game.RecordSocial(new("wild", 0, "ann", "personality") { Personality = new(10, 90, 10, 10) });
            game.RecordSocial(new("town", 0, "ann", "found", Subject: "town")); game.RecordSocial(new("in", 0, "bo", "join", Subject: "town"));
            game.DefineSettlement(new("s1", 0, "mill")); game.DefineSettlement(new("s2", 0, "far")); game.DefineRoute(new("r", 0, "road", "far", "mill", 1, 1));
            game.SendDelayedMessage(new("m1", 1, "ann", "bo", "far", "mill", "road", Subject: "mill", Predicate: "door", Value: "shut", IsFalseClaim: true));
            Require(game.DeliverDelayedMessages(new("post", 2)).DeliveredCount == 1 && game.RecordSocial(new("well", 2, "bo", "see", Subject: "well", Predicate: "state", Value: "dry")), "Setup: a letter.");
            string Bo() => JsonSerializer.Serialize(game.ReadSocial(new("bo")));
            foreach (var e in new SocialEvent[] { new("netmsg/m1", 3, "bo", "see", Subject: "mill", Predicate: "door", Value: "open") { Occurrence = "door" }, new("netmsg/m1", 3, "bo", "contest", "ann", "town"), new("netmsg/m1", 3, "bo", "withdraw", Reference: "well") })
                Refused(game, () => game.RecordSocial(e), "Invalid social event: the actor already has a report with this ID.", Bo);
            Require(game.RecordSocial(new("other", 3, "ann", "see", Subject: "mill", Predicate: "door", Value: "ajar") { Occurrence = "door" }), "What happened at the door is still open.");
            Require(game.RecordSocial(new("look", 3, "bo", "see", Subject: "mill", Predicate: "door", Value: "open")), "It works with another ID.");
            game.Save();
        }
        EngineSession.Connect(world, slot).Dispose();
    }
}
