#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>What the first review of #525 found: who hears of a move or a death too early, too late or never.</summary>
internal static partial class PlaceChoicesContract
{
    private static void CheckWhoHears(string directory)
    {
        CheckOnTheWay(directory);
        CheckAroundTheMourner(directory);
        CheckStrangersMourn(directory);
        CheckKnownFromAfar(directory);
        CheckFriendsHearNothing(directory);
        CheckKnownByLetter(directory);
        CheckTheDeadMeetNobody(directory);
        CheckMournedAlive(directory);
        CheckNobodyAsksForAWhile(directory);
        CheckManyMoves(directory);
        CheckMissingNames(directory);
    }

    /// <summary>Whoever is where somebody set off from doesn't see what happens to them on the way. Whoever is where they sleep does.</summary>
    private static void CheckOnTheWay(string directory)
    {
        foreach (string change in new[] { "move", "lost" })
            foreach (string where in new[] { "here", "asleep", "gone" })
            {
                if (change == "lost" && where == "asleep") continue;
                string what = $"{change}, {where}";
                using var town = new Town(directory, $"hears-{change}-{where}", Spokes, people: [], host: true);
                var game = town.Game;
                Require(game.ReviseHabitat(new(++town.Map, "connect", "hub", "west", 40)), "Setup: a long road.");
                foreach (string who in new[] { "eve", "pal" }) game.BindActor(new(who, who, "worker"));
                game.RecordSocial(new("help", 0, "pal", "help", "eve"));
                game.SetCharacter(new("pal", 1));
                game.ReportHome(new("pal", 1, 0, "south"));
                game.DefineRubric(new("near", 1) { Peers = 1_000 });
                Stay(town, "eve", "hub");
                game.DefineNeed(new("fun", 100, 0));
                game.DefineNeed(new("sleep", 100, 0));
                game.DefineResource(new("game", 10));
                game.DefineAction(new("play", 1, "game", 1, 1, [new("fun", 60)]));
                game.AddNeed(new("pal", "fun", where == "gone" ? 10 : 100));
                game.AddNeed(new("pal", "sleep", where == "asleep" ? 10 : 100));
                game.EnrollActor(new("pal", "hub", 80));
                if (where == "asleep")
                {
                    game.DefineSustainedActivity(new("nap", 1, "hub", 2, 2, 30, [new("sleep", 10)], CheckInterval: 2, StopThreshold: 90, SafeInterruptInterval: 2));
                    Require(game.AdvanceAutonomy(new(0, 16, 1)).Events.Any(e => e.Kind == "sustainedStart"), "Setup: Pal is tired.");
                    game.ReportSustainedActivity(new("places", "in", "pal", game.ReadAutonomy(new("pal")).Actor!.Choice!.GoalId!, "nap", "entered", 0));
                }
                bool OnTheWay() => game.ReadAutonomy(new("pal")).Actor!.Step is { ActionId: null };
                for (int i = 0; i < 9 && where == "gone" && !OnTheWay(); i++) town.Advance(1);
                Require(OnTheWay() == (where == "gone") && game.ReadAutonomy(new("pal")).Actor!.Place == "hub" && Is(town, "eve", "hub"), $"{what}: setup, Pal sets off.");
                Require(Heard(town, "eve") == "knows", $"{what}: setup.");
                if (change == "move") Require(game.ReportHome(new("pal", 2, town.Clock, "north")), "Setup: Pal moves.");
                else Require(game.RetireActor(new("places", "lost", "pal", 1, 0, town.Clock, "gone") { OpenStep = where == "gone" ? "unknown" : null }), "Setup: Pal is lost.");
                string expected = where == "gone" ? "1 south" : "knows";
                Require(Heard(town, "eve") == expected, $"{what}: Eve '{Heard(town, "eve")}', not '{expected}'.");
            }

        // Pal knows where Zoe lives now, and gets lost on the way. Then they can't tell anybody any more, not even where they set off.
        using var lost = new Town(directory, "hears-lost-news", Spokes, people: [], host: true);
        var world = lost.Game;
        Require(world.ReviseHabitat(new(++lost.Map, "connect", "hub", "west", 40)), "Setup: a long road.");
        foreach (string who in new[] { "eve", "pal", "zoe" }) world.BindActor(new(who, who, "worker"));
        foreach (string who in new[] { "eve", "pal" }) world.RecordSocial(new($"help-{who}", 0, "zoe", "help", who));
        world.SetCharacter(new("zoe", 1));
        world.ReportHome(new("zoe", 1, 0, "south"));
        world.DefineRubric(new("near", 1) { Peers = 1_000 });
        Require(world.ReportHome(new("zoe", 2, 0, "north")) && world.RecordSocial(new("told", 0, "zoe", "help", "pal")), "Setup: Zoe moves, and tells Pal.");
        world.DefineNeed(new("fun", 100, 0));
        world.DefineResource(new("game", 10));
        world.DefineAction(new("play", 1, "game", 1, 1, [new("fun", 60)]));
        world.AddNeed(new("pal", "fun", 10));
        world.EnrollActor(new("pal", "hub", 80));
        bool Walks() => world.ReadAutonomy(new("pal")).Actor! is { Place: "hub", Step.ActionId: null, Step: not null };
        for (int i = 0; i < 9 && !Walks(); i++) lost.Advance(1);
        Stay(lost, "eve", "hub");
        string Zoe(string who) => Beliefs(lost)?.AsArray().Any(b => (string)b!["actorId"]! == who && (string)b["peerId"]! == "zoe") == true ? "behind" : "knows";
        Require(Walks() && (Zoe("pal"), Zoe("eve")) == ("knows", "behind"), $"Setup: Pal {Zoe("pal")}, Eve {Zoe("eve")}.");
        Require(world.RetireActor(new("places", "lost", "pal", 1, 0, lost.Clock, "gone") { OpenStep = "unknown" }), "Setup: Pal is lost.");
        Require(Zoe("eve") == "behind", "Somebody lost has told Eve where Zoe lives.");
    }

    /// <summary>Whoever starts to mourn tells those around them, too. If they're on the way, they do so when they get there.</summary>
    private static void CheckAroundTheMourner(string directory)
    {
        foreach (string how in new[] { "ward", "loss", "ward on the way", "ward asleep" })
        {
            using var town = WithPal(directory, $"around-{how.Replace(' ', '-')}", null, ["bo", "kim", "zoe"], With("affect", "memory"), host: how != "ward on the way");
            var game = town.Game;
            Require(game.ReviseHabitat(new(++town.Map, "connect", "hub", "west", 40)), "Setup: a long road.");
            Stay(town, "kim", "west");
            Stay(town, "zoe", "north");
            if (how != "loss") game.RecordLifecycle(new("bo-came", 0, "bo", "arrive", Stage: "child", NeedsCare: true, CanWork: false, GuardianId: "pal"));
            else
            {
                game.DefineMoodCause(new("grief", -20, 50));
                game.SetMoodPolicy(new(0, LossSpread: new("grief", AcquaintanceWeightBps: 5_000, StrangerWeightBps: 5_000, MaxAffectedActors: 1)));
            }
            string nap = "";
            if (how == "ward on the way")
            {
                town.Join("bo", "hub");
                town.Send("bo", "west");
                Until(town, "Bo sets off", () => game.ReadAutonomy(new("bo")).Actor!.Step is { ActionId: null, Destination: "west" });
            }
            else if (how == "ward asleep")
            {
                game.DefineNeed(new("sleep", 100, 0));
                game.AddNeed(new("bo", "sleep", 10));
                game.EnrollActor(new("bo", "west", 80));
                game.DefineSustainedActivity(new("nap", 1, "west", 2, 2, 30, [new("sleep", 10)], CheckInterval: 2, StopThreshold: 90, SafeInterruptInterval: 2));
                Require(game.AdvanceAutonomy(new(0, 16, 1)).Events.Any(e => e.Kind == "sustainedStart"), "Setup: Bo is tired.");
                nap = game.ReadAutonomy(new("bo")).Actor!.Choice!.GoalId!;
                game.ReportSustainedActivity(new("news", "in", "bo", nap, "nap", "entered", 0));
            }
            else Stay(town, "bo", "west");
            string Know() => string.Join(" ", new[] { "bo", "kim", "zoe" }.Where(who => Heard(town, who) == "knows"));
            Happen(town, "death");
            bool later = nap != "" || how == "ward on the way";
            string expected = later ? "bo" : "bo kim";
            Require(Know() == expected, $"{how}: '{Know()}' know, not '{expected}'.");
            if (!later) continue;
            if (nap != "") game.ReportSustainedActivity(new("news", "out", "bo", nap, "nap", "released", 0, Elapsed: 0));
            else Until(town, "Bo gets there", () => Is(town, "bo", "west"));
            Require(Know() == "bo kim", $"{how}: afterwards '{Know()}' know.");
        }
    }

    /// <summary>Whoever mourns or inherits needn't have an opinion of the person. Those beside them hear it all the same, but nobody they meet later.</summary>
    private static void CheckStrangersMourn(string directory)
    {
        foreach (string how in new[] { "ward", "loss", "letter", "heir" })
        {
            using var town = WithPal(directory, $"stranger-{how}", null, ["bo", "kim", "zoe"], With("affect", "memory", "economy", "institutions"), host: true);
            var game = town.Game;
            if (how == "heir")
            {
                foreach (string who in new[] { "ada", "eve" }) game.BindActor(new(who, who, "worker"));
                foreach (string who in new[] { "ada", "eve", "pal" }) game.OpenAccount(new(who, "coin", 10));
                game.OpenAccount(new("fund", "coin", 0));
                game.RecordSocial(new("f", 0, "eve", "found", Subject: "guild"));
                foreach (string who in new[] { "pal", "ada" })
                {
                    game.RecordSocial(new($"join-{who}", 0, who, "join", Subject: "guild"));
                    game.RecordSocial(new($"vote-{who}", 0, who, "support", Subject: "guild", Other: "eve"));
                }
                game.Govern(new("g1", 0, "guild", "eve", "charter", Site: "south", Account: "fund"));
                game.Govern(new("g2", 0, "guild", "eve", "contribute", Amount: 2, Reference: "fund"));
                game.Govern(new("g3", 0, "guild", "eve", "volunteer"));
                game.Govern(new("g4", 0, "guild", "eve", "dependent", Other: "ada"));
                game.Govern(new("g5", 0, "guild", "pal", "nominate", Other: "ada"));
                game.Govern(new("g6", 0, "guild", "eve", "mature", Other: "ada"));
                game.Govern(new("g7", 0, "guild", "ada", "acceptEstate", Other: "pal", Reference: "g5"));
            }
            foreach (string who in new[] { "ada", "kim" }) Stay(town, who, "west");
            Stay(town, "zoe", "north");
            game.BindActor(new("ada", "ada", "worker", Capabilities: ["witness"], ExpectedRevision: 1));
            if (how == "ward") game.RecordLifecycle(new("ada-came", 0, "ada", "arrive", Stage: "child", NeedsCare: true, CanWork: false, GuardianId: "pal"));
            if (how == "loss")
            {
                game.DefineMoodCause(new("grief", -20, 50));
                game.SetMoodPolicy(new(0, LossSpread: new("grief", AcquaintanceWeightBps: 1_000, StrangerWeightBps: 5_000, MaxAffectedActors: 1)));
            }
            if (how == "heir")
                Require(game.Govern(new("g8", 0, "guild", "pal", "settleEstate", Other: "ada", Reference: "g5", Amount: 10)), "Setup: Ada inherits.");
            else Happen(town, "death");
            if (how == "letter")
            {
                Require(Heard(town, "kim") == "1 south", "Setup: nobody has told Kim.");
                game.Observe(new("letter", 0, "Pal is dead.", ["ada"], Subject: "pal"));
                Require(game.RecordAffect(new("grief", 0, "ada", "bereavement", "letter", OtherActorId: "pal")), "Setup: Ada mourns.");
            }
            Require((Heard(town, "kim"), Heard(town, "zoe")) == ("knows", "1 south"), $"{how}: Kim is beside Ada, Zoe isn't. Kim {Heard(town, "kim")}, Zoe {Heard(town, "zoe")}.");
            // Ada is alone now, and has no reason to tell Bo about Pal.
            Require(game.RetireActor(new("news", "kim-gone", "kim", 1, 0, town.Clock, "gone")), "Setup: Kim is gone.");
            Stay(town, "bo", "west");
            Require(Heard(town, "bo") == "1 south", $"{how}: Bo comes later: {Heard(town, "bo")}.");
        }
    }

    /// <summary>Eve hears of a lie or a crime of somebody she has never met. That doesn't tell her where they live now, so she can't tell anybody else.</summary>
    private static void CheckKnownFromAfar(string directory)
    {
        foreach (string how in new[] { "exposed", "breach" })
            foreach (string pal in new[] { "moved", "dead", "never moved", "moved, and Kim knows it", "moved, and Kim is away", "moved back", "a friend", "a friend who knows", "never moved, and Kim is away" })
            {
                // Nobody can hold anything against the dead.
                if (how == "breach" && pal == "dead") continue;
                string what = $"{how}, {pal}";
                using var town = new Town(directory, $"afar-{how}-{pal.Replace(", ", "-").Replace(' ', '-')}", Spokes, people: [], manifest: With("coalitions"), doors: true);
                var game = town.Game;
                foreach (string who in new[] { "bo", "eve", "kim", "pal" }) game.BindActor(new(who, who, "worker", Capabilities: ["witness"]));
                game.RecordLifecycle(new("start", 0, "pal", "arrive"));
                game.RecordSocial(new("help-kim", 0, "pal", "help", "kim"));
                if (pal.StartsWith("a friend")) game.RecordSocial(new("help-eve", 0, "pal", "help", "eve"));
                game.RecordSocial(new("pal-is", 0, "pal", "personality") { Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10) });
                game.RecordSocial(new("lie", 0, "pal", "lie", Other: "bo", Subject: "mill", Predicate: "state", Value: "open"));
                game.RecordSocial(new("told-eve", 0, "bo", "tell", Other: "eve", Reference: "lie"));
                game.RecordSocial(new("look", 0, "eve", "see", Subject: "mill", Predicate: "state", Value: "shut"));
                game.RecordSocial(new("theft", 0, "bo", "see", Subject: "pal", Predicate: "took", Value: "bread"));
                game.RecordSocial(new("told-theft", 0, "bo", "tell", Other: "eve", Reference: "theft"));
                game.DefineNorm(new("norm", 0, "no-theft", "conduct", 10, 8, 2, "Don't steal."));
                game.DefineRubric(new("near", 1) { Peers = -1_000 });
                game.DefineNeed(new("calm", 100, 0));
                void Live(string who, string site)
                {
                    game.AddNeed(new(who, "calm", 100));
                    game.EnrollActor(new(who, site, 80));
                }
                // The only place where everybody knows that somebody lives is the one where they were enrolled.
                Live("pal", "south");
                bool changed = !pal.StartsWith("never moved"), knows = pal == "moved, and Kim knows it", sees = pal == "a friend who knows";
                bool alone = pal.EndsWith("Kim is away");
                Live("kim", knows ? "south" : alone || sees ? "hub" : "west");
                if (sees) Live("eve", "north");
                game.SetCharacter(new("pal", 1));
                if (pal == "dead") Require(game.RecordLifecycle(new("end", 0, "pal", "death")), "Setup: Pal dies.");
                else if (changed) Require(game.ReportHome(new("pal", 1, 0, "north")), "Setup: Pal moves.");
                if (pal == "moved back") Require(game.ReportHome(new("pal", 2, 0, "south")), "Setup: Pal moves back.");
                if (!sees) Live("eve", knows ? "south" : "west");
                string friend = pal == "a friend" ? "1 south" : "knows";
                Require(Heard(town, "eve") == friend && Heard(town, "kim") == (changed && !knows ? "1 south" : "knows"), $"{what}: setup, {Heard(town, "eve")}, {Heard(town, "kim")}.");
                if (how == "exposed") Require(game.RecordSocial(new("exposed", 0, "eve", "expose", Other: "pal", Reference: "lie")), "Setup: Eve exposes Pal.");
                else Require(game.ReportNormBreach(new("breach", 0, "no-theft", "eve", "pal", "theft")), "Setup: Eve holds it against Pal.");
                // If Kim is there, all that Kim knows is the old home.
                string expected = !changed || knows || sees ? "knows" : alone && pal != "a friend" ? "0 south" : "1 south";
                Require(Heard(town, "eve") == expected, $"{what}: Eve '{Heard(town, "eve")}', not '{expected}'.");
                town.Reopen();
                Require(Heard(town, "eve") == expected, $"{what}: opened again.");
            }
        // Nobody is with Eve, so she knows nothing. She doesn't tell Kim anything either, and hears it from the next one who knows more.
        using (var town = WithPal(directory, "afar-alone", null, ["kim", "zoe"], With("coalitions")))
        {
            var game = town.Game;
            game.BindActor(new("eve", "eve", "worker"));
            game.BindActor(new("kim", "kim", "worker", Capabilities: ["witness"], ExpectedRevision: 1));
            game.RecordSocial(new("theft", 0, "kim", "see", Subject: "pal", Predicate: "took", Value: "bread"));
            game.RecordSocial(new("told-theft", 0, "kim", "tell", Other: "eve", Reference: "theft"));
            game.DefineNorm(new("norm", 0, "no-theft", "conduct", 10, 8, 2, "Don't steal."));
            game.ReportHome(new("pal", 2, 0, "north"));
            Require(game.ReportNormBreach(new("breach", 0, "no-theft", "eve", "pal", "theft")), "Setup: Eve holds it against Pal.");
            string Know() => $"{Heard(town, "eve")}, {Heard(town, "kim")}, {Heard(town, "zoe")}";
            Require(Know() == "0 left, 1 south, 1 south", $"Eve only knows the name: {Know()}.");
            town.Reopen();
            game = town.Game;
            Require(Know() == "0 left, 1 south, 1 south", $"Opened again: {Know()}.");
            foreach (var (version, left, gone) in new (int, bool?, bool?)[] { (-1, true, null), (0, null, null), (0, false, null), (0, null, true) })
                town.Edited("Invalid saved beliefs about homes.", save =>
                {
                    var b = save["behavior"]!["placeChoice"]!["beliefs"]![0]!.AsObject();
                    b["version"] = version;
                    if (left == null) b.Remove("left"); else b["left"] = left;
                    if (gone != null) b["gone"] = gone;
                });
            // Pal moves again. That's still the same to her.
            game.ReportHome(new("pal", 3, 0, "west"));
            Require(Know() == "0 left, 1 south, 1 south", $"Pal has moved again: {Know()}.");
            Talk(town, "t1", "eve", "kim");
            Require(Know() == "1 south, 1 south, 1 south", $"Eve and Kim have talked: {Know()}.");
            Talk(town, "t2", "pal", "zoe");
            Talk(town, "t3", "eve", "zoe");
            Require(Know() == "knows, 1 south, knows", $"Zoe knows it from Pal: {Know()}.");
        }
    }

    /// <summary>Eve finds out that a letter was right. So she thinks well of who wrote it, but doesn't know where they live now.</summary>
    private static void CheckKnownByLetter(string directory)
    {
        using var town = WithPal(directory, "letter", null, ["kim"], With("network"));
        var game = town.Game;
        game.BindActor(new("eve", "eve", "worker", Capabilities: ["witness"]));
        game.BindActor(new("pal", "pal", "worker", Capabilities: ["witness"], ExpectedRevision: 1));
        foreach (string place in new[] { "south", "west" }) game.DefineSettlement(new($"def-{place}", 0, place));
        game.DefineRoute(new("def-road", 0, "road", "south", "west", 1, 3));
        game.RecordSocial(new("shut", 0, "pal", "see", Subject: "mill", Predicate: "door", Value: "shut"));
        Require(game.SendDelayedMessage(new("letter", 0, "pal", "eve", "south", "west", "road", SourceEventId: "shut")), "Setup: Pal writes to Eve.");
        game.ReportHome(new("pal", 2, 0, "north"));
        town.Advance(1);
        Require(game.DeliverDelayedMessages(new("post", 1)).DeliveredMessageIds.Length == 1 && Heard(town, "eve") == "knows", "Setup: the letter gets there, and Eve has no opinion of Pal yet.");
        Require(game.RecordSocial(new("look", 1, "eve", "see", Subject: "mill", Predicate: "door", Value: "shut")), "Setup: Eve sees the mill.");
        Require(game.ReadSocial(new("eve")).Relationships.Any(r => r.Other == "pal"), "Setup: Eve thinks well of Pal.");
        Require(Heard(town, "eve") == "0 left", $"Eve has never been told where Pal lives: {Heard(town, "eve")}.");

        // Now Pal has died before the letter gets there. Nobody else knows them, so nobody has heard of it.
        using var last = WithPal(directory, "last-letter", null, [], With("network"));
        game = last.Game;
        game.BindActor(new("eve", "eve", "worker", Capabilities: ["witness"]));
        game.BindActor(new("pal", "pal", "worker", Capabilities: ["witness"], ExpectedRevision: 1));
        foreach (string place in new[] { "south", "west" }) game.DefineSettlement(new($"def-{place}", 0, place));
        game.DefineRoute(new("def-road", 0, "road", "south", "west", 1, 3));
        game.RecordSocial(new("shut", 0, "pal", "see", Subject: "mill", Predicate: "door", Value: "shut"));
        Require(game.SendDelayedMessage(new("letter", 0, "pal", "eve", "south", "west", "road", SourceEventId: "shut")), "Setup: Pal writes to Eve.");
        Require(game.RecordLifecycle(new("end", 0, "pal", "death")) && Beliefs(last) == null, "Setup: Pal dies, and nobody knows them.");
        last.Advance(1);
        Require(game.DeliverDelayedMessages(new("post", 1)).DeliveredMessageIds.Length == 1, "Setup: the letter gets there.");
        Require(game.RecordSocial(new("look", 1, "eve", "see", Subject: "mill", Predicate: "door", Value: "shut")), "Setup: Eve sees the mill.");
        Require(Heard(last, "eve") == "0 left", $"Eve doesn't know that Pal is dead: {Heard(last, "eve")}.");
    }

    /// <summary>Somebody dead can't meet anybody any more, so there's nothing to keep for them.</summary>
    private static void CheckTheDeadMeetNobody(string directory)
    {
        using var town = WithPal(directory, "dead-eve", null, ["kim"], With("coalitions"));
        var game = town.Game;
        foreach (string who in new[] { "bo", "eve" }) game.BindActor(new(who, who, "worker", Capabilities: ["witness"]));
        game.BindActor(new("pal", "pal", "worker", Capabilities: ["witness"], ExpectedRevision: 1));
        game.RecordSocial(new("pal-is", 0, "pal", "personality") { Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10) });
        game.RecordSocial(new("lie", 0, "pal", "lie", Other: "bo", Subject: "mill", Predicate: "state", Value: "open"));
        game.RecordSocial(new("told-eve", 0, "bo", "tell", Other: "eve", Reference: "lie"));
        game.RecordSocial(new("look", 0, "eve", "see", Subject: "mill", Predicate: "state", Value: "shut"));
        game.RecordSocial(new("seen", 0, "pal", "see", Subject: "mill", Predicate: "state", Value: "shut"));
        game.RecordSocial(new("theft", 0, "bo", "see", Subject: "pal", Predicate: "took", Value: "bread"));
        game.RecordSocial(new("told-theft", 0, "bo", "tell", Other: "eve", Reference: "theft"));
        game.DefineNorm(new("norm", 0, "no-theft", "conduct", 10, 8, 2, "Don't steal."));
        game.RecordLifecycle(new("eve-came", 0, "eve", "arrive"));
        game.RecordLifecycle(new("eve-died", 0, "eve", "death"));
        game.ReportHome(new("pal", 2, 0, "north"));
        void Refused(string what, Func<bool> call)
        {
            bool done;
            try { done = call(); }
            catch (ArgumentException) { return; }
            Require(!done, $"Somebody dead takes part: {what}.");
        }
        Refused("expose", () => game.RecordSocial(new("exposed", 0, "eve", "expose", Other: "pal", Reference: "lie")));
        Refused("breach", () => game.ReportNormBreach(new("breach", 0, "no-theft", "eve", "pal", "theft")));
        foreach (string kind in new[] { "help", "deception", "promise" }) Refused(kind, () => game.RecordSocial(new(kind, 0, "pal", kind, "eve")));
        Refused("tell", () => game.RecordSocial(new("tells", 0, "pal", "tell", Other: "eve", Reference: "seen")));
        Refused("lie", () => game.RecordSocial(new("lies", 0, "pal", "lie", Other: "eve", Subject: "well", Predicate: "state", Value: "open")));
        Require(Heard(town, "eve") == "knows" && Heard(town, "kim") == "1 south", "Nothing is kept for somebody dead.");
    }

    /// <summary>Eve and Pal are friends, and Eve has seen where Pal lives now. When she's somewhere else and holds a lie or a theft against Pal, she still knows it.</summary>
    private static void CheckFriendsHearNothing(string directory)
    {
        foreach (string how in new[] { "exposed", "breach" })
        {
            using var town = WithPal(directory, $"friends-{how}", null, ["eve", "bo"], With("coalitions"));
            var game = town.Game;
            foreach (string who in new[] { "eve", "bo" }) game.BindActor(new(who, who, "worker", Capabilities: ["witness"], ExpectedRevision: 1));
            game.RecordSocial(new("pal-is", 0, "pal", "personality") { Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10) });
            game.RecordSocial(new("lie", 0, "pal", "lie", Other: "eve", Subject: "mill", Predicate: "state", Value: "open"));
            game.RecordSocial(new("look", 0, "eve", "see", Subject: "mill", Predicate: "state", Value: "shut"));
            game.RecordSocial(new("theft", 0, "bo", "see", Subject: "pal", Predicate: "took", Value: "bread"));
            game.RecordSocial(new("told-theft", 0, "bo", "tell", Other: "eve", Reference: "theft"));
            game.DefineNorm(new("norm", 0, "no-theft", "conduct", 10, 8, 2, "Don't steal."));
            game.DefineNeed(new("calm", 100, 0));
            foreach (string need in new[] { "calm", "food" }) game.AddNeed(new("eve", need, 100));
            game.EnrollActor(new("eve", "north", 80));
            Happen(town, "move");
            town.Send("eve", "west");
            Until(town, "Eve in the west", () => Is(town, "eve", "west"));
            Require(Heard(town, "eve") == "knows", $"Setup: Eve has seen where Pal lives now: {Heard(town, "eve")}.");
            if (how == "exposed") Require(game.RecordSocial(new("exposed", town.Clock, "eve", "expose", Other: "pal", Reference: "lie")), "Setup: Eve exposes Pal.");
            else Require(game.ReportNormBreach(new("breach", town.Clock, "no-theft", "eve", "pal", "theft")), "Setup: Eve holds it against Pal.");
            Require(Heard(town, "eve") == "knows", $"{how}: Eve still knows where Pal lives, not '{Heard(town, "eve")}'.");
        }
    }

    /// <summary>Somebody writes that Pal is dead, and Eve mourns. But Pal has only moved, and she doesn't learn of that.</summary>
    private static void CheckMournedAlive(string directory)
    {
        using var town = WithPal(directory, "alive", null, ["eve", "kim"], With("affect", "memory"));
        var game = town.Game;
        Stay(town, "eve", "west");
        Stay(town, "kim", "west");
        Happen(town, "move");
        game.BindActor(new("eve", "eve", "worker", Capabilities: ["witness"], ExpectedRevision: 1));
        game.Observe(new("letter", 0, "Pal is dead.", ["eve"], Subject: "pal"));
        Require(game.RecordAffect(new("grief", 0, "eve", "bereavement", "letter", OtherActorId: "pal")), "Setup: Eve mourns.");
        Require((Heard(town, "eve"), Heard(town, "kim")) == ("1 south", "1 south"), $"A false letter doesn't say where Pal lives: {Heard(town, "eve")}, {Heard(town, "kim")}.");
    }

    /// <summary>What happens while no rubric asks for it, everybody knows who wasn't behind already.</summary>
    private static void CheckNobodyAsksForAWhile(string directory)
    {
        using var town = WithPal(directory, "a-while", null, ["eve", "kim"], With("coalitions"));
        var game = town.Game;
        Happen(town, "move");
        Talk(town, "t1", "pal", "eve");
        game.DefineRubric(new("near", 2) { Weights = [new("size", 10)] });
        game.ReportHome(new("pal", 3, town.Clock, "west"));
        // That's also true for whoever gets to know Pal meanwhile.
        foreach (string who in new[] { "bo", "zoe" }) game.BindActor(new(who, who, "worker", Capabilities: ["witness"]));
        game.RecordSocial(new("theft", town.Clock, "bo", "see", Subject: "pal", Predicate: "took", Value: "bread"));
        game.RecordSocial(new("told-theft", town.Clock, "bo", "tell", Other: "zoe", Reference: "theft"));
        game.DefineNorm(new("norm", town.Clock, "no-theft", "conduct", 10, 8, 2, "Don't steal."));
        Require(game.ReportNormBreach(new("breach", town.Clock, "no-theft", "zoe", "pal", "theft")), "Setup: Zoe holds it against Pal.");
        game.DefineRubric(new("near", 3) { Peers = 1_000 });
        Require((Heard(town, "eve"), Heard(town, "kim"), Heard(town, "zoe")) == ("knows", "1 south", "knows"), $"Eve '{Heard(town, "eve")}', Kim '{Heard(town, "kim")}', Zoe '{Heard(town, "zoe")}'.");
    }

    /// <summary>However often somebody moves, the save opens.</summary>
    private static void CheckManyMoves(string directory)
    {
        using var town = WithPal(directory, "many-moves", null, ["eve", "kim"]);
        Happen(town, "move");
        Talk(town, "t1", "pal", "kim");
        town.Game.Save();
        string again = Path.Combine(directory, "many-moves-again.sim");
        SaveEdits.Open(Manifest(), town.Slot, save => save["behavior"]!["placeChoice"]!["beliefs"]![0]!["version"] = int.MaxValue, game =>
        {
            for (int i = 3; i < 6; i++) Require(game.ReportHome(new("pal", i, 0, i % 2 == 0 ? "south" : "west")), "Setup: Pal moves.");
            game.Save();
            File.Copy(Directory.GetFiles(directory, Path.GetFileName(town.Slot) + ".*.edit.sim").Single(), again, true);
            using var reopened = EngineSession.Connect(Manifest(), again);
        });
    }

    /// <summary>A missing name is refused like before.</summary>
    private static void CheckMissingNames(string directory)
    {
        using var town = WithPal(directory, "missing", null, ["eve"], With("network", "coalitions"));
        var game = town.Game;
        void Refused(string what, string reason, Action call)
        {
            string got = "nothing";
            try { call(); }
            catch (ArgumentException e) { got = e.Message; }
            Require(got == reason, $"{what}: '{got}' instead of '{reason}'.");
        }
        Refused("a traveler", "Define both settlements before dispatching a caravan.", () => game.DispatchCaravan(new("leave", 0, "caravan", "road", "south", "north", "eve", MigrantIds: [null!])));
        Refused("a home", "Supply a nonblank ID of up to 256 characters. (Parameter 'actorId')", () => game.ReportHome(new(null!, 1, 0, "south")));
        Refused("an event", "Supply a nonblank ID of up to 256 characters. (Parameter 'caravanId')", () => game.ReportCaravanEvent(new("e", 0, null!, "abort", Reason: "snow")));
        Refused("an arrival", "Supply a nonblank ID of up to 256 characters. (Parameter 'caravanId')", () => game.ArriveCaravan(new("a", 0, null!)));
        Refused("a witness", "Supply a nonblank ID of up to 256 characters. (Parameter 'observerId')", () => game.ReportNormBreach(new("b1", 0, "no-theft", null!, "pal", "theft")));
        Refused("a thief", "Supply a nonblank ID of up to 256 characters. (Parameter 'offenderId')", () => game.ReportNormBreach(new("b2", 0, "no-theft", "eve", null!, "theft")));
    }
}
