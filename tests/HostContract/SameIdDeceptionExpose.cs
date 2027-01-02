#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>
/// Per-claim deception identity across colliding IDs: exposing one claim marks only the exposed claim,
/// real sightings and other observers sharing a deceptive letter ID stay sincere and shareable,
/// and later lies never taint earlier tells (#613).
/// </summary>
internal static class SameIdDeceptionExposeContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest World(string? encoding = null, string[]? extraCapabilities = null, string[]? extraModules = null) =>
        new(1, "same-id-deception",
            extraCapabilities == null ? ["actorIds", "witnesses"] : ["actorIds", "witnesses", .. extraCapabilities],
            extraModules == null ? ["identity", "social", "network"] : ["identity", "social", "network", .. extraModules])
        {
            CheckpointEncoding = encoding
        };

    private static EngineSession OpenTown(string slot, string? encoding, string[] actors, string[]? extraCapabilities = null, string[]? extraModules = null)
    {
        var game = EngineSession.Connect(World(encoding, extraCapabilities, extraModules), slot);
        game.DefineSettlement(new("the-north", 0, "north"));
        game.DefineSettlement(new("the-south", 0, "south"));
        game.DefineRoute(new("the-road", 0, "road", "north", "south", 2, 2));
        foreach (string actor in actors)
            game.BindActor(new(actor, actor, "person", Capabilities: ["witness"]));
        return game;
    }

    private static SocialEvent Lie(string id, long tick, string who, string whom, string subject, string predicate, string value) =>
        new(id, tick, who, "lie", whom, Subject: subject, Predicate: predicate, Value: value);

    private static SocialEvent See(string id, long tick, string who, string subject, string predicate, string value) =>
        new(id, tick, who, "see", Subject: subject, Predicate: predicate, Value: value);

    private static SocialEvent Tell(string id, long tick, string who, string whom, string reference) =>
        new(id, tick, who, "tell", whom, Reference: reference);

    private static SocialEvent Expose(string id, long tick, string who, string whom, string reference, string? proof = null) =>
        new(id, tick, who, "expose", whom, Subject: proof, Reference: reference);

    public static void Check(string directory)
    {
        foreach (string? encoding in new[] { null, "br1", "br2" })
            ExposeSameIdMarksOnlyHeardClaim(directory, encoding);
        SightingWithOwnMadeUpLetterIdIsSincereAndShareable(directory);
        OtherObserverSightingWithSameIdStaysSincere(directory);
        LaterLieWithSameIdDoesNotTaintEarlierTell(directory);
        TaughtLieViaInstructionPreservesDeceptionTracking(directory);
        CollidingExposeDoesNotLeakInEvidenceBasis(directory);
        ChronicleTellDoesNotRelayCollidingExposedLie(directory);
        OwnWordsChronicleTellReusingCollidingIdStaysSincere(directory);
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            CoalitionNormAndAffectCollisionParity(directory, encoding);
            HistoricalAsOfTickReceiptAndOwnWordsCollisions(directory, encoding);
        }
        Console.WriteLine("PASS: #613 per-claim deception tracking and exposure across colliding IDs");
    }

    private static void ExposeSameIdMarksOnlyHeardClaim(string directory, string? encoding)
    {
        string tag = encoding ?? "plain";

        // 1a. Letter first ("netmsg/l1") -> lie second ("netmsg/l1"), distinct claims.
        {
            string slot = Path.Combine(directory, $"1a-{tag}.sim");
            string letterReceipt;
            using (var game = OpenTown(slot, encoding, ["ada", "bob", "cleo"]))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                letterReceipt = game.DeliverDelayedMessages(new("post-1a", 3)).SocialEventIds.Single();
                game.RecordSocial(Lie("netmsg/l1", 4, "ada", "cleo", "gate", "state", "open"));
                game.RecordSocial(See("bob-see", 5, "bob", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-bob", 6, "bob", "ada", "netmsg/l1", "bob-see"));
                Assert1AB(game, letterReceipt, "1a-live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(encoding), slot))
                Assert1AB(reopened, letterReceipt, "1a-reopen");
        }

        // 1b. Letter first -> lie second, IDENTICAL claim ("fair" "state" "on").
        {
            string slot = Path.Combine(directory, $"1b-{tag}.sim");
            string letterReceipt;
            using (var game = OpenTown(slot, encoding, ["ada", "bob", "cleo"]))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                letterReceipt = game.DeliverDelayedMessages(new("post-1b", 3)).SocialEventIds.Single();
                game.RecordSocial(Lie("netmsg/l1", 4, "ada", "cleo", "fair", "state", "on"));
                game.RecordSocial(See("bob-see", 5, "bob", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-bob", 6, "bob", "ada", "netmsg/l1", "bob-see"));
                Assert1AB(game, letterReceipt, "1b-live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(encoding), slot))
                Assert1AB(reopened, letterReceipt, "1b-reopen");
        }

        // 1c. Reverse order: lie to Cleo first -> letter to Bob second, identical claim; Cleo exposes Ada.
        {
            string slot = Path.Combine(directory, $"1c-{tag}.sim");
            string letterReceipt;
            using (var game = OpenTown(slot, encoding, ["ada", "bob", "cleo"]))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.RecordSocial(Lie("netmsg/l1", 1, "ada", "cleo", "fair", "state", "on"));
                game.SendDelayedMessage(new("l1", 2, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                letterReceipt = game.DeliverDelayedMessages(new("post-1c", 4)).SocialEventIds.Single();
                game.RecordSocial(See("cleo-see", 5, "cleo", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-cleo", 6, "cleo", "ada", "netmsg/l1", "cleo-see"));
                AssertReverse(game, letterReceipt, "1c-live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(encoding), slot))
                AssertReverse(reopened, letterReceipt, "1c-reopen");
        }

        // 1d. Forwarded expose via tell: Bob forwards Ada's letter to Dan -> Dan exposes Ada.
        {
            string slot = Path.Combine(directory, $"1d-{tag}.sim");
            string letterReceipt;
            using (var game = OpenTown(slot, encoding, ["ada", "bob", "cleo", "dan"]))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                letterReceipt = game.DeliverDelayedMessages(new("post-1d", 3)).SocialEventIds.Single();
                game.RecordSocial(Lie("netmsg/l1", 4, "ada", "cleo", "fair", "state", "on"));
                Require(game.RecordSocial(Tell("t-bob-dan", 5, "bob", "dan", "netmsg/l1")), "1d: Bob tells Dan");
                game.RecordSocial(See("dan-see", 6, "dan", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-dan", 7, "dan", "ada", "netmsg/l1", "dan-see"));
                Assert1D(game, letterReceipt, "1d-live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(encoding), slot))
                Assert1D(reopened, letterReceipt, "1d-reopen");
        }

        // 1e. Two speakers colliding on "netmsg/l1": Ada sends letter to Bob, Eve tells lie to Cleo.
        {
            string slot = Path.Combine(directory, $"1e-{tag}.sim");
            string letterReceipt;
            using (var game = OpenTown(slot, encoding, ["ada", "bob", "cleo", "eve"]))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.RecordSocial(new("mood-eve", 0, "eve", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                letterReceipt = game.DeliverDelayedMessages(new("post-1e", 3)).SocialEventIds.Single();
                game.RecordSocial(Lie("netmsg/l1", 4, "eve", "cleo", "fair", "state", "on"));
                game.RecordSocial(See("bob-see", 5, "bob", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-bob", 6, "bob", "ada", "netmsg/l1", "bob-see"));
                AssertTwoSpeakers(game, letterReceipt, "1e-live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(encoding), slot))
                AssertTwoSpeakers(reopened, letterReceipt, "1e-reopen");
        }

        void Assert1AB(EngineSession g, string letterReceipt, string phase)
        {
            Require(g.ReadVeracity(new(letterReceipt)).Exposed, $"[{tag}:{phase}] Letter must be exposed");
            Require(!g.ReadVeracity(new("netmsg/l1")).Exposed, $"[{tag}:{phase}] Unexposed lie must stay Exposed=false");

            var decs = g.ReadSocial(new("ada")).Deceptions ?? [];
            Require(decs.Length == 2, $"[{tag}:{phase}] Expected 2 deceptions in ReadSocial, got {decs.Length}");
            Require(decs.Single(d => d.EventId == letterReceipt).Exposed, $"[{tag}:{phase}] ReadSocial letter exposed");
            Require(!decs.Single(d => d.EventId == "netmsg/l1").Exposed, $"[{tag}:{phase}] ReadSocial lie not exposed");

            var world = g.InspectActor(new("ada", View: "world")).Truth!.Deceptions;
            Require(world.Length == 2, $"[{tag}:{phase}] Expected 2 deceptions in InspectActor world, got {world.Length}");
            Require(world.Single(d => d.EventId == letterReceipt).Exposed, $"[{tag}:{phase}] World letter exposed");
            Require(!world.Single(d => d.EventId == "netmsg/l1").Exposed, $"[{tag}:{phase}] World lie not exposed");

            var bobKnown = g.InspectActor(new("ada", View: "actor", ObserverId: "bob")).Epistemic.KnownDeceptions;
            Require(bobKnown.Length == 1 && bobKnown[0].EventId == letterReceipt,
                $"[{tag}:{phase}] Bob should see only exposed letter; got {string.Join(",", bobKnown.Select(x => x.EventId))}");
            var cleoKnown = g.InspectActor(new("ada", View: "actor", ObserverId: "cleo")).Epistemic.KnownDeceptions;
            Require(cleoKnown.Length == 0,
                $"[{tag}:{phase}] Cleo must not see Bob's expose via colliding origin; got {string.Join(",", cleoKnown.Select(x => x.EventId))}");
        }

        void AssertReverse(EngineSession g, string letterReceipt, string phase)
        {
            Require(g.ReadVeracity(new("netmsg/l1")).Exposed, $"[{tag}:{phase}] Lie to Cleo must be exposed");
            Require(!g.ReadVeracity(new(letterReceipt)).Exposed, $"[{tag}:{phase}] Letter to Bob must stay Exposed=false");

            var world = g.InspectActor(new("ada", View: "world")).Truth!.Deceptions;
            Require(world.Single(d => d.EventId == "netmsg/l1").Exposed, $"[{tag}:{phase}] World lie exposed");
            Require(!world.Single(d => d.EventId == letterReceipt).Exposed, $"[{tag}:{phase}] World letter not exposed");

            var cleoKnown = g.InspectActor(new("ada", View: "actor", ObserverId: "cleo")).Epistemic.KnownDeceptions;
            Require(cleoKnown.Length == 1 && cleoKnown[0].EventId == "netmsg/l1", $"[{tag}:{phase}] Cleo knows only netmsg/l1");
            var bobKnown = g.InspectActor(new("ada", View: "actor", ObserverId: "bob")).Epistemic.KnownDeceptions;
            Require(bobKnown.Length == 0, $"[{tag}:{phase}] Bob must know 0 exposed lies");
        }

        void Assert1D(EngineSession g, string letterReceipt, string phase)
        {
            Require(g.ReadVeracity(new(letterReceipt)).Exposed, $"[{tag}:{phase}] Forwarded letter must be exposed");
            Require(!g.ReadVeracity(new("netmsg/l1")).Exposed, $"[{tag}:{phase}] Unexposed lie to Cleo must stay Exposed=false");
            var danKnown = g.InspectActor(new("ada", View: "actor", ObserverId: "dan")).Epistemic.KnownDeceptions;
            Require(danKnown.Length == 1 && danKnown[0].EventId == letterReceipt, $"[{tag}:{phase}] Dan knows only letterReceipt");
            var cleoKnown = g.InspectActor(new("ada", View: "actor", ObserverId: "cleo")).Epistemic.KnownDeceptions;
            Require(cleoKnown.Length == 0, $"[{tag}:{phase}] Cleo must know 0 exposed lies");
        }

        void AssertTwoSpeakers(EngineSession g, string letterReceipt, string phase)
        {
            Require(g.ReadVeracity(new(letterReceipt)).Exposed, $"[{tag}:{phase}] Ada letter must be exposed");
            Require(!g.ReadVeracity(new("netmsg/l1")).Exposed, $"[{tag}:{phase}] Eve lie must stay Exposed=false");
            var adaWorld = g.InspectActor(new("ada", View: "world")).Truth!.Deceptions;
            Require(adaWorld.Single().EventId == letterReceipt && adaWorld[0].Exposed, $"[{tag}:{phase}] Ada deception exposed");
            var eveWorld = g.InspectActor(new("eve", View: "world")).Truth!.Deceptions;
            Require(eveWorld.Single().EventId == "netmsg/l1" && !eveWorld[0].Exposed, $"[{tag}:{phase}] Eve deception stays unexposed");
        }
    }

    private static void SightingWithOwnMadeUpLetterIdIsSincereAndShareable(string directory)
    {
        // 2a. Different claim on Ada's sighting ("sky" "state" "blue") with colliding ID "netmsg/l1".
        {
            string slot = Path.Combine(directory, "2a.sim");
            string letterReceipt;
            string shareReceipt;
            using (var game = OpenTown(slot, null, ["ada", "bob", "dan", "eve"]))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                letterReceipt = game.DeliverDelayedMessages(new("post-2a-1", 3)).SocialEventIds.Single();

                Require(game.RecordSocial(See("netmsg/l1", 4, "ada", "sky", "state", "blue")), "2a: Ada sees with netmsg/l1");
                Require(game.RecordSocial(Tell("t-see", 5, "ada", "dan", "netmsg/l1")), "2a: Ada tells Dan");
                game.SendDelayedMessage(new("l2", 5, "ada", "eve", "north", "south", RouteId: "road", SourceEventId: "netmsg/l1"));
                shareReceipt = game.DeliverDelayedMessages(new("post-2a-2", 7)).SocialEventIds.Single();

                bool threwDeceptive = false;
                try
                {
                    game.SendDelayedMessage(new("l-bob", 8, "bob", "eve", "south", "north", RouteId: "road", SourceEventId: "netmsg/l1"));
                }
                catch (ArgumentException)
                {
                    threwDeceptive = true;
                }
                Require(threwDeceptive, "2a: Bob's deceptive letter netmsg/l1 must still be blocked from sharing");

                game.RecordSocial(See("dan-see", 8, "dan", "sky", "state", "gray"));
                bool threwNotLie = false;
                try
                {
                    game.RecordSocial(Expose("ex-dan-see", 9, "dan", "ada", "netmsg/l1", "dan-see"));
                }
                catch (ArgumentException ex) when (ex.Message == "Report was not an intentional deception by this speaker.")
                {
                    threwNotLie = true;
                }
                Require(threwNotLie, "2a: Exposing Ada's sincere sighting netmsg/l1 must fail");

                Assert2A(game, letterReceipt, shareReceipt, "live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(), slot))
                Assert2A(reopened, letterReceipt, shareReceipt, "reopen");

            static void Assert2A(EngineSession g, string letterReceipt, string shareReceipt, string phase)
            {
                Require(g.ReadVeracity(new("t-see")).Classification == "sincere",
                    $"2a-{phase}: t-see was {g.ReadVeracity(new("t-see")).Classification}");
                Require(g.ReadVeracity(new(shareReceipt)).Classification == "sincere",
                    $"2a-{phase}: shared letter was {g.ReadVeracity(new(shareReceipt)).Classification}");
                Require(!g.ReadVeracity(new(letterReceipt)).Exposed, $"2a-{phase}: Bob letter stays Exposed=false");
            }
        }

        // 2b. Identical claim ("fair" "state" "on") on Ada's sighting after sending false letter with "netmsg/l1".
        {
            string slot = Path.Combine(directory, "2b.sim");
            using (var game = OpenTown(slot, null, ["ada", "bob", "dan"]))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                game.DeliverDelayedMessages(new("post-2b", 3));
                Require(game.RecordSocial(See("netmsg/l1", 4, "ada", "fair", "state", "on")), "2b: Ada sees same claim");
                Require(game.RecordSocial(Tell("t-see-same", 5, "ada", "dan", "netmsg/l1")), "2b: Ada tells Dan");
                Require(game.ReadVeracity(new("t-see-same")).Classification == "sincere",
                    $"2b-live: t-see-same was {game.ReadVeracity(new("t-see-same")).Classification}");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(), slot))
                Require(reopened.ReadVeracity(new("t-see-same")).Classification == "sincere", "2b-reopen: t-see-same must stay sincere");
        }
    }

    private static void OtherObserverSightingWithSameIdStaysSincere(string directory)
    {
        string slot = Path.Combine(directory, "scene3.sim");
        using (var game = OpenTown(slot, null, ["ada", "bob", "cleo", "dan", "eve", "fay"]))
        {
            game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
            game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
            game.DeliverDelayedMessages(new("post-3", 3));

            Require(game.RecordSocial(See("netmsg/l1", 4, "eve", "fair", "state", "on")), "3: Eve sees fair=on");
            Require(game.RecordSocial(Tell("t-eve", 5, "eve", "dan", "netmsg/l1")), "3: Eve tells Dan");
            Require(game.RecordSocial(Tell("t-eve2", 6, "dan", "cleo", "netmsg/l1")), "3: Dan tells Cleo");
            Require(game.RecordSocial(Tell("t-bob", 6, "bob", "fay", "netmsg/l1")), "3: Bob forwards letter to Fay");

            Assert3(game, "live");
            game.Save();
        }
        using (var reopened = EngineSession.Connect(World(), slot))
            Assert3(reopened, "reopen");

        static void Assert3(EngineSession g, string phase)
        {
            Require(g.ReadVeracity(new("t-eve")).Classification == "sincere", $"3-{phase}: t-eve must be sincere");
            Require(g.ReadVeracity(new("t-eve2")).Classification == "sincere", $"3-{phase}: t-eve2 must be sincere");
            Require(g.ReadVeracity(new("t-bob")).Classification == "honestError", $"3-{phase}: t-bob must be honestError");
        }
    }

    private static void LaterLieWithSameIdDoesNotTaintEarlierTell(string directory)
    {
        string slot = Path.Combine(directory, "scene4.sim");
        string courierEvId;
        using (var game = OpenTown(slot, null, ["ada", "bob", "dan"]))
        {
            game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
            Require(game.RecordSocial(See("netmsg/l1", 1, "ada", "fair", "state", "on")), "4: Ada sees fair=on");
            Require(game.RecordSocial(Tell("t-before", 2, "ada", "dan", "netmsg/l1")), "4: Ada tells Dan before letter");
            game.SendDelayedMessage(new("l1", 3, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
            courierEvId = game.DeliverDelayedMessages(new("post-4", 5)).SocialEventIds.Single();

            Assert4(game, courierEvId, "live");
            game.Save();
        }
        using (var reopened = EngineSession.Connect(World(), slot))
            Assert4(reopened, courierEvId, "reopen");

        static void Assert4(EngineSession g, string courierEvId, string phase)
        {
            Require(g.ReadVeracity(new("t-before")).Classification == "sincere",
                $"4-{phase}: earlier tell must remain sincere, got {g.ReadVeracity(new("t-before")).Classification}");
            Require(g.ReadVeracity(new(courierEvId)).Classification == "fabrication",
                $"4-{phase}: later false courier must be fabrication, got {g.ReadVeracity(new(courierEvId)).Classification}");
        }
    }

    private static void TaughtLieViaInstructionPreservesDeceptionTracking(string directory)
    {
        string slot = Path.Combine(directory, "scene5-instruction.sim");
        string[] caps = ["accountIds", "openingBalances"];
        string[] mods = ["economy", "institutions"];
        string letterReceipt;
        using (var game = OpenTown(slot, null, ["ada", "bob", "cleo", "dan", "eve"], caps, mods))
        {
            foreach (string who in new[] { "ada", "bob", "cleo", "dan", "eve" })
                game.OpenAccount(new(who, "coin", 100));
            game.OpenAccount(new("fund", "coin", 0));

            Require(game.RecordSocial(new("in-bob", 0, "bob", "found", Subject: "town")), "5: bob founds town");
            Require(game.RecordSocial(new("in-cleo", 0, "cleo", "join", Subject: "town")), "5: cleo joins town");
            Require(game.RecordSocial(new("in-dan", 0, "dan", "join", Subject: "town")), "5: dan joins town");
            Require(game.RecordSocial(new("v-cleo", 0, "cleo", "support", "bob", "town")), "5: cleo supports bob");
            Require(game.RecordSocial(new("v-dan", 0, "dan", "support", "bob", "town")), "5: dan supports bob");
            Require(game.Govern(new("charter", 0, "town", "bob", "charter", Site: "north", Account: "fund")), "5: charter");
            Require(game.Govern(new("pay", 0, "town", "bob", "contribute", Amount: 20)), "5: contribute");
            Require(game.Govern(new("staff", 0, "town", "bob", "volunteer")), "5: volunteer");

            game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
            game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
            letterReceipt = game.DeliverDelayedMessages(new("post-5", 3)).SocialEventIds.Single();
            game.RecordSocial(Lie("netmsg/l1", 4, "ada", "eve", "fair", "state", "on"));

            Require(game.Govern(new("lesson-1", 4, "town", "bob", "instruct", Site: "north", Other: "bob", Reference: "cleo", Amount: 1, Service: "lesson") { Origin = "netmsg/l1" }),
                "5: bob teaches netmsg/l1 to cleo");

            bool threwShare = false;
            try
            {
                game.SendDelayedMessage(new("l-cleo", 5, "cleo", "dan", "south", "north", RouteId: "road", SourceEventId: "netmsg/l1"));
            }
            catch (ArgumentException)
            {
                threwShare = true;
            }
            Require(threwShare, "5: Cleo must not share taught lie via SendDelayedMessage");

            Require(game.RecordSocial(Tell("t-cleo-dan", 5, "cleo", "dan", "netmsg/l1")), "5: Cleo tells Dan netmsg/l1");
            game.RecordSocial(See("dan-see", 6, "dan", "fair", "state", "off"));
            game.RecordSocial(Expose("ex-dan", 7, "dan", "ada", "netmsg/l1", "dan-see"));

            Assert5(game, letterReceipt, "live");
            game.Save();
        }
        using (var reopened = EngineSession.Connect(World(null, caps, mods), slot))
            Assert5(reopened, letterReceipt, "reopen");

        static void Assert5(EngineSession g, string letterReceipt, string phase)
        {
            Require(g.ReadVeracity(new("t-cleo-dan")).Classification == "honestError",
                $"5-{phase}: t-cleo-dan must be honestError, got {g.ReadVeracity(new("t-cleo-dan")).Classification}");
            Require(g.ReadVeracity(new(letterReceipt)).Exposed, $"5-{phase}: letterReceipt must be exposed after Dan exposes taught claim");
            Require(!g.ReadVeracity(new("netmsg/l1")).Exposed, $"5-{phase}: colliding lie to Eve must stay Exposed=false");
            var danKnown = g.InspectActor(new("ada", View: "actor", ObserverId: "dan")).Epistemic.KnownDeceptions;
            Require(danKnown.Length == 1 && danKnown[0].EventId == letterReceipt,
                $"5-{phase}: Dan must know only letterReceipt, got {string.Join(",", danKnown.Select(x => x.EventId))}");
            var eveKnown = g.InspectActor(new("ada", View: "actor", ObserverId: "eve")).Epistemic.KnownDeceptions;
            Require(eveKnown.Length == 0, $"5-{phase}: Eve must know 0 exposed lies");
        }
    }

    private static void CollidingExposeDoesNotLeakInEvidenceBasis(string directory)
    {
        string[] caps = ["significantEvents", "incidentReports"];
        string[] mods = ["chronicle"];

        // 6a. Exposing Ada's false letter ("netmsg/l1") must not leak unexposed direct lie ("netmsg/l1") via chronicle evidence basis.
        {
            string slot = Path.Combine(directory, "scene6a.sim");
            string letterReceipt;
            using (var game = OpenTown(slot, null, ["ada", "bob", "cleo"], caps, mods))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                letterReceipt = game.DeliverDelayedMessages(new("post-6a", 3)).SocialEventIds.Single();
                game.RecordSocial(Lie("netmsg/l1", 4, "ada", "cleo", "gate", "state", "open"));
                game.RecordSocial(See("bob-see", 5, "bob", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-bob", 6, "bob", "ada", "netmsg/l1", "bob-see"));
                game.RecordChronicle(new("c-lie", 6, "rumor", 50, "Gate rumor.", EvidenceIds: ["netmsg/l1"]));
                game.RecordChronicle(new("c-letter", 6, "rumor", 50, "Fair rumor.", EvidenceIds: [letterReceipt]));
                Require(game.RecordSocial(Tell("t-bob-cleo-letter", 6, "bob", "cleo", "c-letter")),
                    "6a: Bob tells c-letter in his own words after exposing false letter");
                var cleoLetterRep = game.ReadSocial(new("cleo")).Reports.Single(r => r.Speaker == "bob");
                Require(cleoLetterRep.Origin == "t-bob-cleo-letter" && cleoLetterRep.EntryId == "c-letter",
                    $"6a: Bob must tell c-letter in own words, not forward Ada's false letter (got {cleoLetterRep.Origin})");

                Assert6A(game, "live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(null, caps, mods), slot))
                Assert6A(reopened, "reopen");

            static void Assert6A(EngineSession g, string phase)
            {
                Require(!g.ExplainChronicle(new("c-lie", "actor", "bob")).Found, $"6a-{phase}: Bob must not see c-lie backed by unexposed colliding lie");
                var bobEntries = g.ChronicleStatus(new("actor", "bob", Limit: 64)).Entries.Select(e => e.EntryId).ToArray();
                Require(!bobEntries.Contains("c-lie") && bobEntries.Contains("c-letter"),
                    $"6a-{phase}: Bob chronicle entries wrong: {string.Join(",", bobEntries)}");
                var letterExp = g.ExplainChronicle(new("c-letter", "actor", "bob"));
                Require(letterExp.Found && letterExp.Nodes.Single().Basis == "witnessed", $"6a-{phase}: Bob sees exposed c-letter as witnessed");
                Require(!g.ExplainChronicle(new("c-letter", "actor", "bob", AsOfTick: 5)).Found, $"6a-{phase}: c-letter not visible to Bob before expose");
            }
        }

        // 6b. Exposing Ada's false letter ("netmsg/l1") must not make Bob see Eve's genuine Sighting ("netmsg/l1").
        {
            string slot = Path.Combine(directory, "scene6b.sim");
            using (var game = OpenTown(slot, null, ["ada", "bob", "eve"], caps, mods))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                game.DeliverDelayedMessages(new("post-6b", 3));
                game.RecordSocial(See("bob-see", 5, "bob", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-bob", 6, "bob", "ada", "netmsg/l1", "bob-see"));
                game.RecordSocial(See("netmsg/l1", 7, "eve", "fair", "state", "on"));
                game.RecordChronicle(new("c-see", 7, "sighting", 50, "Eve saw fair.", EvidenceIds: ["netmsg/l1"], Witnesses: ["eve"]));

                Assert6B(game, "live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(null, caps, mods), slot))
                Assert6B(reopened, "reopen");

            static void Assert6B(EngineSession g, string phase)
            {
                Require(!g.ExplainChronicle(new("c-see", "actor", "bob")).Found, $"6b-{phase}: Bob must not see Eve's genuine sighting via colliding exposed letter");
                Require(g.ChronicleStatus(new("actor", "bob", Limit: 64)).Entries.All(e => e.EntryId != "c-see"), $"6b-{phase}: ChronicleStatus omits c-see for Bob");
                var eveExp = g.ExplainChronicle(new("c-see", "actor", "eve"));
                Require(eveExp.Found && eveExp.Nodes.Single().Basis == "witnessed", $"6b-{phase}: Eve sees c-see as witnessed");
            }
        }
    }

    private static void ChronicleTellDoesNotRelayCollidingExposedLie(string directory)
    {
        string[] caps = ["significantEvents", "incidentReports"];
        string[] mods = ["chronicle"];

        // 7a-7c: Genuine "see" sharing colliding ID "netmsg/l1", plus secondary evidence "other-see" and own-words fallback.
        {
            string slot = Path.Combine(directory, "scene7-see.sim");
            using (var game = OpenTown(slot, null, ["ada", "bob", "dan", "eve", "fay"], caps, mods))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                game.DeliverDelayedMessages(new("post-7a", 3));
                game.RecordSocial(See("bob-see", 5, "bob", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-bob", 6, "bob", "ada", "netmsg/l1", "bob-see"));

                game.RecordSocial(See("netmsg/l1", 7, "eve", "fair", "state", "on"));
                Require(game.RecordSocial(Tell("t-eve-fay", 7, "eve", "fay", "netmsg/l1")), "7a: Eve tells Fay netmsg/l1");
                game.RecordChronicle(new("c1", 7, "rumor", 50, "Fair is on.", EvidenceIds: ["t-eve-fay"], Witnesses: ["eve"]));

                // 7a: Fay tries to tell c1 to Bob -> must return false and never bind Hear to Bob's colliding exposed lie.
                Require(!game.RecordSocial(Tell("t-fay-bob", 8, "fay", "bob", "c1")), "7a: Fay->Bob c1 via colliding ID must return false");
                Require(!game.ExplainChronicle(new("c1", "actor", "bob")).Found, "7a: Bob must not learn c1 from colliding ID");
                bool bobRejected = false;
                try { game.RecordSocial(Tell("t-bob-dan-bad", 8, "bob", "dan", "c1")); }
                catch (ArgumentException) { bobRejected = true; }
                Require(bobRejected, "7a: Bob cannot tell c1 to Dan after rejected hear");

                // 7b: With secondary valid evidence "other-see", ReportToTell skips colliding "netmsg/l1" and uses "other-see".
                game.RecordSocial(See("other-see", 8, "eve", "sky", "state", "blue"));
                Require(game.RecordSocial(Tell("t-eve-fay-2", 8, "eve", "fay", "other-see")), "7b: Eve tells Fay other-see");
                game.RecordChronicle(new("c2", 8, "weather", 50, "Sky and fair.", EvidenceIds: ["t-eve-fay", "other-see"], Witnesses: ["eve"]));
                Require(game.RecordSocial(Tell("t-fay-bob-2", 8, "fay", "bob", "c2")), "7b: Fay->Bob c2 must succeed via other-see");
                Require(game.RecordSocial(Tell("t-bob-dan-2", 9, "bob", "dan", "c2")), "7b: Bob->Dan c2 succeeds cleanly");

                // 7c: Witness Eve tells c1 to Bob in her own words -> Bob relays honest own-words chronicle report to Dan.
                Require(game.RecordSocial(Tell("t-eve-bob", 9, "eve", "bob", "c1")), "7c: Witness Eve tells c1 to Bob in own words");
                Require(game.RecordSocial(Tell("t-bob-dan-c1", 10, "bob", "dan", "c1")), "7c: Bob relays own-words c1 to Dan");

                Assert7ABC(game, "live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(null, caps, mods), slot))
                Assert7ABC(reopened, "reopen");

            static void Assert7ABC(EngineSession g, string phase)
            {
                var v2 = g.ReadVeracity(new("t-bob-dan-2"));
                Require(v2.Classification == "sincere" && v2.Origin == "other-see",
                    $"7b-{phase}: Bob->Dan c2 must be sincere via other-see, got {v2.Classification}/{v2.Origin}");
                var vc1 = g.ReadVeracity(new("t-bob-dan-c1"));
                Require(vc1.Classification == "sincere" && vc1.Origin == "t-eve-bob",
                    $"7c-{phase}: Bob->Dan own-words c1 must be sincere via t-eve-bob, got {vc1.Classification}/{vc1.Origin}");
                Require(!g.ExplainChronicle(new("c1", "actor", "dan", AsOfTick: 9)).Found,
                    $"7a-{phase}: Dan must not know c1 before tick 10");
            }
        }

        // 7d-7e: Announcement sharing Origin "netmsg/l1" (so !events.ContainsKey("netmsg/l1")) tests case "tell" DeceptionOf guard & ReportToTell.Helps guard directly.
        {
            string slot = Path.Combine(directory, "scene7-announcement.sim");
            using (var game = OpenTown(slot, null, ["ada", "bob", "dan", "eve", "fay"], caps, mods))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                game.DeliverDelayedMessages(new("post-7d", 3));
                game.RecordSocial(See("bob-see", 5, "bob", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-bob", 6, "bob", "ada", "netmsg/l1", "bob-see"));

                game.AnnounceSocial(new("netmsg/l1", 7, "north", Subject: "fair", Predicate: "state", Value: "on", LearnUntil: 20, PresentActors: ["fay"]));
                game.RecordChronicle(new("c-ann", 7, "notice", 50, "Fair announcement.", EvidenceIds: ["netmsg/l1"], Witnesses: ["eve"]));

                // 7d: Even when !events.ContainsKey("netmsg/l1"), case "tell" rejects Hear when inbox[bob]["netmsg/l1"] is a deception.
                Require(!game.RecordSocial(Tell("t-fay-bob-ann", 8, "fay", "bob", "c-ann")), "7d: Fay->Bob c-ann via colliding announcement Origin must return false");
                Require(!game.ExplainChronicle(new("c-ann", "actor", "bob")).Found, "7d: Bob must not bind Hear on c-ann to colliding false letter");

                // 7e: ReportToTell.Helps skips colliding "netmsg/l1" in favor of usable "other-see".
                game.RecordSocial(See("other-see", 8, "eve", "sky", "state", "blue"));
                Require(game.RecordSocial(Tell("t-eve-fay-2", 8, "eve", "fay", "other-see")), "7e: Eve tells Fay other-see");
                game.RecordChronicle(new("c-ann-both", 8, "weather", 50, "Notice and sky.", EvidenceIds: ["netmsg/l1", "other-see"], Witnesses: ["eve"]));
                Require(game.RecordSocial(Tell("t-fay-bob-both", 9, "fay", "bob", "c-ann-both")), "7e: Fay->Bob c-ann-both must skip colliding announcement Origin and deliver other-see");
                Require(game.RecordSocial(Tell("t-bob-dan-both", 10, "bob", "dan", "c-ann-both")), "7e: Bob->Dan c-ann-both succeeds via other-see");

                Assert7DE(game, "live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(null, caps, mods), slot))
                Assert7DE(reopened, "reopen");

            static void Assert7DE(EngineSession g, string phase)
            {
                Require(!g.ExplainChronicle(new("c-ann", "actor", "bob")).Found, $"7d-{phase}: Bob must not see c-ann");
                var vb = g.ReadVeracity(new("t-bob-dan-both"));
                Require(vb.Classification == "sincere" && vb.Origin == "other-see",
                    $"7e-{phase}: Bob->Dan c-ann-both must be sincere via other-see, got {vb.Classification}/{vb.Origin}");
            }
        }
    }

    private static void OwnWordsChronicleTellReusingCollidingIdStaysSincere(string directory)
    {
        string slot = Path.Combine(directory, "scene8-own-words.sim");
        string[] caps = ["significantEvents", "incidentReports"];
        string[] mods = ["chronicle"];
        string letterReceipt;
        using (var game = OpenTown(slot, null, ["ada", "bob", "cleo", "dan"], caps, mods))
        {
            game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
            game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
            letterReceipt = game.DeliverDelayedMessages(new("post-8", 3)).SocialEventIds.Single();

            game.RecordChronicle(new("c-own", 4, "harvest", 50, "Good harvest.", Witnesses: ["bob"]));
            Require(game.RecordSocial(Tell("netmsg/l1", 5, "bob", "cleo", "c-own")), "8: Bob tells c-own to Cleo with EventId=netmsg/l1");
            Require(game.RecordSocial(Tell("t-cleo-dan", 6, "cleo", "dan", "c-own")), "8: Cleo relays c-own to Dan");

            Assert8(game, letterReceipt, "live");
            game.Save();
        }
        using (var reopened = EngineSession.Connect(World(null, caps, mods), slot))
            Assert8(reopened, letterReceipt, "reopen");

        static void Assert8(EngineSession g, string letterReceipt, string phase)
        {
            var own = g.ReadVeracity(new("netmsg/l1"));
            Require(own.Classification == "sincere" && own.ClaimedValue == "harvest",
                $"8-{phase}: own-words tell reusing netmsg/l1 must be sincere/'harvest', got {own.Classification}/{own.ClaimedValue}");
            var relay = g.ReadVeracity(new("t-cleo-dan"));
            Require(relay.Classification == "sincere" && relay.ClaimedValue == "harvest",
                $"8-{phase}: Cleo->Dan relay must be sincere/'harvest', got {relay.Classification}/{relay.ClaimedValue}");
            var letter = g.ReadVeracity(new(letterReceipt));
            Require(letter.Classification == "fabrication" && letter.ClaimedValue == "on",
                $"8-{phase}: Ada's letter must remain fabrication/'on', got {letter.Classification}/{letter.ClaimedValue}");
        }
    }

    private static void CoalitionNormAndAffectCollisionParity(string directory, string? encoding)
    {
        string tag = encoding ?? "plain";
        string[] mods = ["memory", "coalitions", "affect"];

        // 9a. NormEvidenceBasis with late-same-tick AnnounceSocial("netmsg/l1") restores cleanly across save/reopen.
        {
            string slot = Path.Combine(directory, $"9a-{tag}.sim");
            using (var game = OpenTown(slot, encoding, ["ada", "bob", "cleo", "fay"], extraModules: mods))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                game.DeliverDelayedMessages(new("post-9a", 3));
                Require(game.RecordSocial(Tell("t-bob-cleo", 4, "bob", "cleo", "netmsg/l1")), $"9a-{tag}: Bob tells Cleo");
                game.RecordSocial(See("bob-see", 5, "bob", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-bob", 6, "bob", "ada", "netmsg/l1", "bob-see"));
                game.DefineNorm(new("norm-ev", 6, "no-lies", "deception", 10, 10, 2, "Do not lie."));

                bool cleoThrew = false;
                try
                {
                    game.ReportNormBreach(new("b-cleo", 6, "no-lies", "cleo", "ada", "netmsg/l1"));
                }
                catch (ArgumentException)
                {
                    cleoThrew = true;
                }
                Require(cleoThrew, $"9a-{tag}: Cleo must not cite unexposed colliding lie in ReportNormBreach");

                Require(game.ReportNormBreach(new("b-bob", 6, "no-lies", "bob", "ada", "netmsg/l1")),
                    $"9a-{tag}: Bob cites his exposed false letter");
                game.AnnounceSocial(new("netmsg/l1", 6, "north", "fair", "state", "on", LearnUntil: 20, PresentActors: ["fay"]));

                Require(game.CoalitionStatus(new(ActorId: "bob")).Breaches.Single().EventId == "b-bob",
                    $"9a-{tag}-live: breach present");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(encoding, extraModules: mods), slot))
            {
                Require(reopened.CoalitionStatus(new(ActorId: "bob")).Breaches.Single().EventId == "b-bob",
                    $"9a-{tag}-reopen: coalition history must restore after same-tick colliding announcement");
            }
        }

        // 9b. HasVisibleReport rejects future rel.Tick and originMatch-only leakage against colliding false letter.
        {
            string slot = Path.Combine(directory, $"9b-{tag}.sim");
            using (var game = OpenTown(slot, encoding, ["ada", "bob", "dan", "eve"], extraModules: mods))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                game.DeliverDelayedMessages(new("post-9b", 3));

                game.RecordSocial(See("gen-see", 4, "eve", "harbor", "state", "calm"));
                game.Observe(new("t-eve-dan", 5, "Eve recognized Dan.", ["dan"], Subject: "eve"));
                Require(game.RecordAffect(new("aff-dan", 5, "dan", "recognition", "t-eve-dan", OtherActorId: "eve")),
                    $"9b-{tag}: record Dan recognition affect");
                game.Observe(new("t-eve-dan-gen", 5, "Harbor notice for Dan.", ["dan"], Subject: "eve"));
                Require(game.RecordAffect(new("aff-dan-gen", 5, "dan", "recognition", "t-eve-dan-gen", OtherActorId: "eve")),
                    $"9b-{tag}: record Dan genuine-collision affect");

                game.RecordSocial(See("bob-see", 6, "bob", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-bob", 6, "bob", "ada", "netmsg/l1", "bob-see"));
                Require(game.RecordSocial(Tell("t-eve-bob-gen", 6, "eve", "bob", "gen-see")),
                    $"9b-{tag}: Eve shares genuine sighting with Bob at tick 6");

                game.RecordSocial(See("netmsg/l1", 7, "eve", "fair", "state", "on"));
                Require(game.RecordSocial(Tell("t-eve-dan", 7, "eve", "dan", "netmsg/l1")),
                    $"9b-{tag}: Eve tells Dan colliding netmsg/l1 at tick 7");
                Require(game.RecordSocial(Tell("t-eve-dan-gen", 7, "eve", "dan", "gen-see")),
                    $"9b-{tag}: Eve tells Dan gen-see with future EventId t-eve-dan-gen at tick 7");

                Assert9B(game, "live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(encoding, extraModules: mods), slot))
                Assert9B(reopened, "reopen");

            void Assert9B(EngineSession g, string phase)
            {
                var bobViewAt6 = g.AffectStatus(new("dan", AsOfTick: 6, ListenerId: "bob")).Actors.Single();
                Require(bobViewAt6.VisibleCauses.All(c => c.EventId != "aff-dan" && c.EventId != "aff-dan-gen"),
                    $"9b-{tag}-{phase}: Bob must not see Dan's future-rel-colliding memory affects at tick 6");
                var bobViewAt7 = g.AffectStatus(new("dan", AsOfTick: 7, ListenerId: "bob")).Actors.Single();
                Require(bobViewAt7.VisibleCauses.All(c => c.EventId != "aff-dan"),
                    $"9b-{tag}-{phase}: Bob must not see Dan's memory affect via colliding originMatch at tick 7");
                var danSelf = g.AffectStatus(new("dan", AsOfTick: 6, ListenerId: "dan")).Actors.Single();
                Require(danSelf.VisibleCauses.Any(c => c.EventId == "aff-dan"),
                    $"9b-{tag}-{phase}: Dan sees his own recognition affect at tick 6");
            }
        }

        // 9c. HasVisibleReport rejects matching a listener's non-deceptive colliding announcement against a tell that forwards a lie.
        {
            string slot = Path.Combine(directory, $"9c-{tag}.sim");
            using (var game = OpenTown(slot, encoding, ["ada", "bob", "dan", "eve"], extraModules: mods))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "eve", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                game.DeliverDelayedMessages(new("post-9c", 3));

                game.Observe(new("t-lie-dan", 4, "Eve met Dan.", ["dan"], Subject: "eve"));
                Require(game.RecordAffect(new("aff-lie", 4, "dan", "recognition", "t-lie-dan", OtherActorId: "eve")),
                    $"9c-{tag}: record Dan recognition affect");

                game.AnnounceSocial(new("netmsg/l1", 5, "north", "fair", "state", "on", LearnUntil: 20, PresentActors: ["bob"]));
                Require(game.RecordSocial(Tell("t-lie-dan", 6, "eve", "dan", "netmsg/l1")),
                    $"9c-{tag}: Eve forwards Ada's false letter to Dan");

                Assert9C(game, "live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(encoding, extraModules: mods), slot))
                Assert9C(reopened, "reopen");

            void Assert9C(EngineSession g, string phase)
            {
                var bobView = g.AffectStatus(new("dan", AsOfTick: 6, ListenerId: "bob")).Actors.Single();
                Require(bobView.VisibleCauses.All(c => c.EventId != "aff-lie"),
                    $"9c-{tag}-{phase}: Bob holding genuine netmsg/l1 announcement must not match lie tell t-lie-dan");
            }
        }
    }

    private static void HistoricalAsOfTickReceiptAndOwnWordsCollisions(string directory, string? encoding)
    {
        string tag = encoding ?? "plain";
        string[] caps = ["significantEvents", "incidentReports"];
        string[] mods = ["chronicle"];

        // 10a. Later colliding Lie("netmsg/l1", 4) must not erase earlier AsOfTick=3 visibility of exposed letter.
        {
            string slot = Path.Combine(directory, $"10a-{tag}.sim");
            using (var game = OpenTown(slot, encoding, ["ada", "bob", "cleo"], caps, mods))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                game.DeliverDelayedMessages(new("post-10a", 3));
                game.RecordSocial(See("bob-see", 3, "bob", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-bob", 3, "bob", "ada", "netmsg/l1", "bob-see"));
                game.RecordChronicle(new("c-rumor", 3, "rumor", 50, "Fair rumor.", EvidenceIds: ["netmsg/l1"]));

                Assert10AEarly(game, "pre");

                game.RecordSocial(Lie("netmsg/l1", 4, "ada", "cleo", "gate", "state", "open"));
                game.RecordChronicle(new("c-lie", 4, "rumor", 50, "Gate rumor.", EvidenceIds: ["netmsg/l1"]));

                Assert10AFull(game, "live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(encoding, caps, mods), slot))
                Assert10AFull(reopened, "reopen");

            void Assert10AEarly(EngineSession g, string phase)
            {
                var bobExp = g.ExplainChronicle(new("c-rumor", "actor", "bob", AsOfTick: 3));
                Require(bobExp.Found && bobExp.Nodes.Single().Basis == "witnessed",
                    $"10a-{tag}-{phase}: Bob must see c-rumor at AsOfTick=3");
                var adaExp = g.ExplainChronicle(new("c-rumor", "actor", "ada", AsOfTick: 3));
                Require(adaExp.Found && adaExp.Nodes.Single().Basis == "witnessed",
                    $"10a-{tag}-{phase}: Ada must see c-rumor at AsOfTick=3");
            }

            void Assert10AFull(EngineSession g, string phase)
            {
                Assert10AEarly(g, phase);
                Require(!g.ExplainChronicle(new("c-lie", "actor", "bob", AsOfTick: 4)).Found,
                    $"10a-{tag}-{phase}: Bob must not see c-lie backed by tick-4 lie");
                Require(!g.ExplainChronicle(new("c-lie", "actor", "cleo", AsOfTick: 4)).Found,
                    $"10a-{tag}-{phase}: Cleo must not see unexposed c-lie");
            }
        }

        // 10b. ReportByReceipt takes precedence over colliding Origin in EvidenceBasis.
        {
            string slot = Path.Combine(directory, $"10b-{tag}.sim");
            using (var game = OpenTown(slot, encoding, ["ada", "bob", "cleo"], caps, mods))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                game.DeliverDelayedMessages(new("post-10b", 3));
                game.RecordSocial(See("bob-see", 3, "bob", "fair", "state", "off"));
                game.RecordSocial(Expose("ex-bob", 3, "bob", "ada", "netmsg/l1", "bob-see"));
                game.RecordChronicle(new("c-early", 3, "rumor", 50, "Early rumor.", EvidenceIds: ["netmsg/l1"]));

                game.RecordSocial(See("sky-see", 4, "cleo", "sky", "state", "blue"));
                Require(game.RecordSocial(Tell("netmsg/l1", 5, "cleo", "bob", "sky-see")),
                    $"10b-{tag}: Cleo tells sky-see to Bob using EventId=netmsg/l1");
                game.RecordChronicle(new("c-sky", 5, "weather", 50, "Blue sky.", EvidenceIds: ["netmsg/l1"]));

                Assert10B(game, "live");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(encoding, caps, mods), slot))
                Assert10B(reopened, "reopen");

            void Assert10B(EngineSession g, string phase)
            {
                var skyExp = g.ExplainChronicle(new("c-sky", "actor", "bob", AsOfTick: 5));
                Require(skyExp.Found && skyExp.Nodes.Single().Basis == "hearsay",
                    $"10b-{tag}-{phase}: Bob must see c-sky by Receipt netmsg/l1 as hearsay");
                var earlyExp = g.ExplainChronicle(new("c-early", "actor", "bob", AsOfTick: 3));
                Require(earlyExp.Found && earlyExp.Nodes.Single().Basis == "witnessed",
                    $"10b-{tag}-{phase}: Bob still sees c-early at AsOfTick=3 as witnessed");
            }
        }

        // 10c. Own-words chronicle tell whose EventId already exists in recipient inbox refuses cleanly without state change.
        {
            string slot = Path.Combine(directory, $"10c-{tag}.sim");
            using (var game = OpenTown(slot, encoding, ["ada", "bob", "cleo"], caps, mods))
            {
                game.RecordSocial(new("mood-ada", 0, "ada", "personality") { Personality = new(Honesty: 10) });
                game.SendDelayedMessage(new("l1", 1, "ada", "bob", "north", "south", RouteId: "road", Subject: "fair", Predicate: "state", Value: "on", IsFalseClaim: true));
                game.DeliverDelayedMessages(new("post-10c", 3));
                game.RecordChronicle(new("c-own", 4, "harvest", 50, "Good harvest.", Witnesses: ["cleo"]));

                int bobReportsBefore = game.ReadSocial(new("bob")).Reports.Length;
                string? msg = null;
                try
                {
                    game.RecordSocial(Tell("netmsg/l1", 5, "cleo", "bob", "c-own"));
                }
                catch (ArgumentException ex)
                {
                    msg = ex.Message;
                }
                Require(msg == "Invalid social event: other already has a report with this ID.",
                    $"10c-{tag}: Expected controlled ArgumentException, got '{msg ?? "none"}'");
                Require(game.ReadSocial(new("bob")).Reports.Length == bobReportsBefore &&
                    !game.ExplainChronicle(new("c-own", "actor", "bob")).Found,
                    $"10c-{tag}: Refused own-words tell must not alter Bob's state");
                game.Save();
            }
            using (var reopened = EngineSession.Connect(World(encoding, caps, mods), slot))
                Require(!reopened.ExplainChronicle(new("c-own", "actor", "bob")).Found,
                    $"10c-{tag}-reopen: Bob still must not know c-own");
        }
    }
}
