#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using SocietySim.Hosting;

/// <summary>Nobody knows of a move or a death before they get there, meet somebody who knows, or mourn (#525).</summary>
internal static partial class PlaceChoicesContract
{
    private static void CheckHomeNews(string directory)
    {
        foreach (string change in new[] { "move", "leave home", "death", "exit" })
            foreach (string? encoding in new[] { null, "br2" })
            {
                CheckGettingThere(directory, change, encoding);
                CheckHearing(directory, change, encoding);
            }
        CheckMovedTwice(directory);
        CheckMourning(directory);
        CheckAsleep(directory);
        CheckTravelers(directory);
        CheckCompany(directory);
        CheckExposed(directory);
        CheckRetired(directory);
        CheckWithoutMap(directory);
        CheckHeirs(directory);
        CheckNobodyAsks(directory);
        CheckBrokenBeliefs(directory);
        CheckRandomNews(directory);
    }

    private static readonly string[] Spokes = ["north", "south", "west"];

    /// <summary>Everybody named here likes Pal, who stays far away from all of them.</summary>
    private static Town WithPal(string directory, string name, string? encoding, string[] friends, HostManifest? manifest = null, bool host = false, bool rubric = true)
    {
        var town = new Town(directory, $"news-{name}", Spokes, encoding, people: [], manifest: manifest, host: host, doors: true);
        var game = town.Game;
        Require(game.ReviseHabitat(new(++town.Map, "add", "far")), "Setup: a place that nobody gets to.");
        foreach (string who in friends.Append("pal")) game.BindActor(new(who, who, "worker"));
        foreach (string who in friends) game.RecordSocial(new($"help-{who}", 0, "pal", "help", who));
        game.RecordLifecycle(new("start", 0, "pal", "arrive"));
        game.SetCharacter(new("pal", 1));
        // The map only sets where people are. Pal isn't on it, so only the home counts.
        game.ReportHome(new("pal", 1, 0, "south"));
        if (rubric) game.DefineRubric(new("near", 1) { Peers = 1_000 });
        return town;
    }

    private static void Stay(Town town, string who, string site)
    {
        town.Game.BindActor(new(who, who, "worker"));
        town.Game.DefineNeed(new("calm", 100, 0));
        town.Game.AddNeed(new(who, "calm", 100));
        town.Game.EnrollActor(new(who, site, 80));
    }

    private static void Event(Town town)
    {
        var done = town.Game.AdvanceAutonomy(new(town.Now, 1, town.Game.ReadAutonomy(new()).Batch + 1));
        if (done.CaughtUp) town.Now++;
    }

    private static bool Is(Town town, string who, string site)
    {
        var mind = town.Game.ReadAutonomy(new(who)).Actor!;
        return mind.Place == site && mind.Step is not { ActionId: null };
    }

    private static void Until(Town town, string what, Func<bool> done)
    {
        for (int i = 0; i < 2_000; i++)
        {
            if (done()) return;
            Event(town);
        }
        throw new Exception($"Setup: {what} never happened.");
    }

    /// <summary>Where this person would go for Pal: the place, or nothing.</summary>
    private static string Draw(Town town, string who, string peer = "pal") => string.Join(",", town.Game.ChoosePlace(new(who, "near") { Explain = true }).Places!.Where(p => p.Parts.Any(x => x.Id == peer)).Select(p => p.Id));

    /// <summary>Whether this person takes a table because Pal is said to be there.</summary>
    private static bool Counts(Town town, string who, string peer = "pal") => town.Game.ChoosePlace(new(who, "near") { Options = [new("a"), new("b") { Peers = [peer] }] }).Score > 0;

    private static void Happen(Town town, string change)
    {
        var game = town.Game;
        if (change == "death") Require(game.RecordLifecycle(new("end", town.Clock, "pal", "death")), "Setup: Pal dies.");
        else if (change == "exit") Require(game.RecordSocial(new("end", town.Clock, "pal", "exit")), "Setup: Pal leaves for good.");
        else Require(game.ReportHome(new("pal", 2, town.Clock, change switch { "move" => "north", "move-west" => "west", _ => null })), "Setup: Pal moves.");
    }

    private static bool Ends(string change) => change is "death" or "exit";

    private static JsonNode? Beliefs(Town town)
    {
        town.Game.Save();
        return SaveEdits.Read(town.Slot)["behavior"]!["placeChoice"]!["beliefs"];
    }

    private static void CheckGettingThere(string directory, string change, string? encoding)
    {
        using var town = WithPal(directory, $"there-{change}", encoding, ["eve"]);
        town.Join("eve");
        Until(town, "Eve knows her way", () => town.Game.ChoosePlace(new("eve", "near")).Known == 4 && Is(town, "eve", "west"));
        Require(Draw(town, "eve") == "south" && Counts(town, "eve") && Beliefs(town) == null, $"{change}: Setup.");
        Happen(town, change);
        town.Send("eve", "south");
        bool south = false, north = false, sent = false;
        for (int i = 0; i < 200; i++)
        {
            south |= Is(town, "eve", "south");
            north |= Is(town, "eve", "north");
            string expected = change == "move" && north ? "north" : south ? "" : "south";
            foreach (bool reopened in new[] { false, true })
            {
                if (reopened) town.Reopen();
                Require(Draw(town, "eve") == expected, $"{change}, been south {south} and north {north}, opened again {reopened}: Eve goes to '{Draw(town, "eve")}' instead of '{expected}'.");
                // An empty house doesn't say that Pal is dead.
                Require(Counts(town, "eve"), $"{change}: nobody told Eve that Pal is dead.");
            }
            if (change == "move" && north) Require(Beliefs(town) == null, "Once everybody knows, there's nothing more to save.");
            if (south && !sent) town.Send("eve", "north");
            sent |= south;
            Event(town);
        }
        Require(south && north, $"Setup, {change}: Eve has been everywhere. South {south}, north {north}: {System.Text.Json.JsonSerializer.Serialize(town.Game.ReadAutonomy(new("eve")).Actor, EngineSession.Json)}");
    }

    private static void CheckHearing(string directory, string change, string? encoding)
    {
        using var town = WithPal(directory, $"told-{change}", encoding, ["eve", "kim", "bo"]);
        var game = town.Game;
        // Kim is where Pal lives, and Bo is somewhere else. Joe sees everything, but he doesn't know Pal.
        Stay(town, "kim", "south");
        Stay(town, "joe", "south");
        Stay(town, "bo", "west");
        Stay(town, "jim", "north");
        town.Join("eve");
        Until(town, "Eve knows her way", () => town.Game.ChoosePlace(new("eve", "near")).Known == 4 && Is(town, "eve", "hub"));
        string now = change == "move" ? "north" : "";
        Happen(town, change);
        Require(!Counts(town, "kim") == Ends(change), $"{change}: Kim is there and sees it.");
        Require(Draw(town, "eve") == "south" && Counts(town, "eve") && Counts(town, "bo"), $"{change}: Eve and Bo aren't there.");
        bool eve = false, bo = false, sent = false;
        town.Send("eve", "south");
        for (int i = 0; i < 200; i++)
        {
            eve |= Is(town, "eve", "south") || change == "move" && Is(town, "eve", "north");
            bo |= eve && Is(town, "eve", "west");
            Require(Draw(town, "eve") == (eve ? now : "south") && Counts(town, "eve") == !(eve && Ends(change)), $"{change}: Eve knows {eve}, and goes to '{Draw(town, "eve")}'.");
            Require(Counts(town, "bo") == !(bo && Ends(change)), $"{change}: Bo knows {bo}.");
            Require((Beliefs(town) == null) == (eve && bo), $"{change}: what's saved is who doesn't know. Eve {eve}, Bo {bo}.");
            if (i % 7 == 0) town.Reopen();
            if (eve && !sent) town.Send("eve", "west");
            sent |= eve;
            Event(town);
        }
        Require(eve && bo, "Setup: everybody has heard.");
    }

    /// <summary>What they last heard of Pal: nothing at all, or which change and where Pal lived after it.</summary>
    private static string Heard(Town town, string who)
    {
        var b = Beliefs(town)?.AsArray().SingleOrDefault(x => (string)x!["actorId"]! == who && (string)x["peerId"]! == "pal");
        return b == null ? "knows" : $"{b["version"]} {((bool?)b["gone"] == true ? "gone" : (bool?)b["left"] == true ? "left" : (string?)b["siteId"] ?? "nowhere")}";
    }

    private static void Talk(Town town, string id, string from, string to) => Require(town.Game.RecordSocial(new(id, town.Clock, from, "help", to)), "Setup: they talk.");

    /// <summary>The newest news wins, whoever brings it, and an empty house tells more than an old address.</summary>
    private static void CheckMovedTwice(string directory)
    {
        using var town = WithPal(directory, "twice", null, ["eve", "kim", "bo", "zoe", "ivy"]);
        var game = town.Game;
        void Know(string step, string eve, string kim, string bo, string zoe)
        {
            foreach (bool reopened in new[] { false, true })
            {
                if (reopened) { town.Reopen(); game = town.Game; }
                string got = string.Join(", ", new[] { "eve", "kim", "bo", "zoe" }.Select(who => Heard(town, who)));
                Require(got == $"{eve}, {kim}, {bo}, {zoe}", $"{step}, opened again {reopened}: {got}.");
            }
        }
        Know("At first", "knows", "knows", "knows", "knows");
        game.ReportHome(new("pal", 2, 0, "west"));
        Know("Pal moved to the west", "1 south", "1 south", "1 south", "1 south");
        Stay(town, "joe", "south");
        Stay(town, "eve", "south");
        Know("Eve came to the old home", "1 left", "1 south", "1 south", "1 south");
        Require(Heard(town, "joe") == "knows", "Joe is there, too, but he doesn't know Pal. Nothing about him needs to be saved.");
        Stay(town, "bo", "west");
        Know("Bo came to the new home", "1 left", "1 south", "knows", "1 south");
        Talk(town, "t1", "pal", "kim");
        Know("Pal told Kim", "1 left", "knows", "knows", "1 south");
        game.ReportHome(new("pal", 3, 0, "north"));
        Know("Pal moved to the north, and Bo saw it", "1 left", "2 west", "knows", "1 south");
        Talk(town, "t2", "zoe", "kim");
        Know("Kim's news is newer than Zoe's, but not the newest", "1 left", "2 west", "knows", "2 west");
        // Kim comes to the west. There's nobody but Bo, and he knows it all.
        Stay(town, "kim", "west");
        Know("Bo told Kim", "1 left", "knows", "knows", "2 west");
        game.ReportHome(new("pal", 4, 0));
        Know("Nobody saw Pal give up the house in the north", "1 left", "3 north", "3 north", "2 west");
        Require(Counts(town, "bo"), "Without a home isn't dead.");
        Talk(town, "t3", "pal", "ivy");
        Stay(town, "ivy", "north");
        Know("Ivy is somewhere else", "1 left", "3 north", "3 north", "2 west");
        game.ReportHome(new("pal", 5, 0, "west"));
        Know("Pal is back in the west, where Kim and Bo are", "1 left", "knows", "knows", "2 west");
        game.RecordLifecycle(new("end", 0, "pal", "death"));
        Know("Pal died in the west", "1 left", "knows", "knows", "2 west");
        Require(!Counts(town, "kim") && !Counts(town, "bo") && Counts(town, "eve") && Counts(town, "zoe"), "Only those who saw it know.");
        Stay(town, "zoe", "west");
        Know("Kim and Bo told Zoe", "1 left", "knows", "knows", "knows");
        // Whoever is gone for good hears nothing more, and nobody saves what they thought.
        foreach (string who in new[] { "eve", "ivy" })
        {
            Require(Heard(town, who) != "knows", $"Setup: {who} is behind.");
            game.RecordLifecycle(new($"{who}-came", 0, who, "arrive"));
            game.RecordLifecycle(new($"{who}-end", 0, who, "death"));
        }
        Know("Eve and Ivy died", "knows", "knows", "knows", "knows");
        Require(Beliefs(town) == null, "Nothing is left to save.");
    }

    private static HostManifest With(params string[] more) => new(1, "news", ["actorIds", "witnesses", "opportunities", "actionOutcomes", "accountIds", "openingBalances"], ["identity", "behavior", "social", .. more]) { Judgment = "exact" };

    /// <summary>Whoever mourns knows, and so does everybody around them.</summary>
    private static void CheckMourning(string directory)
    {
        foreach (string how in new[] { "ward", "loss", "host", "nobody" })
        {
            using var town = WithPal(directory, $"mourn-{how}", null, ["eve", "kim", "bo"], With("affect", "memory"));
            var game = town.Game;
            if (how != "ward") Stay(town, "eve", "west");
            Stay(town, "kim", "west");
            // Those in somebody's care mourn at once.
            if (how == "ward") game.RecordLifecycle(new("eve-came", 0, "eve", "arrive", Stage: "child", NeedsCare: true, CanWork: false, GuardianId: "pal"));
            if (how == "loss")
            {
                game.DefineMoodCause(new("grief", -20, 50));
                // Only one of them is moved, the first by name among those who like Pal as much.
                game.SetMoodPolicy(new(0, LossSpread: new("grief", AcquaintanceWeightBps: 5_000, StrangerWeightBps: 5_000, MaxAffectedActors: 1)));
            }
            Happen(town, "death");
            if (how == "host")
            {
                Require(Counts(town, "eve") && Counts(town, "kim"), "Setup: nobody has told them.");
                game.BindActor(new("eve", "eve", "worker", Capabilities: ["witness"], ExpectedRevision: 1));
                game.Observe(new("letter", 0, "Pal is dead.", ["eve"], Subject: "pal"));
                Require(Counts(town, "eve"), "A letter about Pal can say anything.");
                game.RecordAffect(new("grief", 0, "eve", "bereavement", "letter", OtherActorId: "pal"));
            }
            string got = string.Join(" ", new[] { "eve", "kim", "bo" }.Where(who => !Counts(town, who)));
            string expected = how switch { "ward" => "eve", "loss" => "bo", "host" => "eve kim", _ => "" };
            Require(got == expected, $"{how}: '{got}' know, not '{expected}'.");
            town.Reopen();
            Require(string.Join(" ", new[] { "eve", "kim", "bo" }.Where(who => !Counts(town, who))) == expected, $"{how}: opened again, others know.");
        }
    }

    private static void CheckAsleep(string directory)
    {
        using var town = WithPal(directory, "asleep", null, ["eve", "kim"], host: true);
        var game = town.Game;
        game.DefineNeed(new("sleep", 100, 0));
        game.AddNeed(new("eve", "sleep", 10));
        game.EnrollActor(new("eve", "west", 80));
        game.DefineSustainedActivity(new("nap", 1, "west", 2, 2, 30, [new("sleep", 10)], CheckInterval: 2, StopThreshold: 90, SafeInterruptInterval: 2));
        Require(game.AdvanceAutonomy(new(0, 16, 1)).Events.Any(e => e.Kind == "sustainedStart"), "Setup: Eve is tired.");
        string nap = game.ReadAutonomy(new("eve")).Actor!.Choice!.GoalId!;
        game.ReportSustainedActivity(new("places", "in", "eve", nap, "nap", "entered", 0));
        Happen(town, "move");
        Talk(town, "t1", "pal", "kim");
        Require((Heard(town, "kim"), Heard(town, "eve")) == ("knows", "1 south"), "Setup: Pal told Kim.");
        Stay(town, "kim", "west");
        Require(Heard(town, "eve") == "1 south", "Eve is asleep and hears nothing.");
        game.ReportSustainedActivity(new("places", "out", "eve", nap, "nap", "released", 0, Elapsed: 0));
        Require(Heard(town, "eve") == "knows", "Kim is still there when she wakes up.");
    }

    /// <summary>Whoever leaves with a caravan is gone for those who see it, and lives where they arrive.</summary>
    private static void CheckTravelers(string directory)
    {
        foreach (bool arrives in new[] { true, false })
        foreach (bool everybodyKnows in new[] { false, true })
        {
            using var town = WithPal(directory, $"caravan-{arrives}-{everybodyKnows}", null, ["eve", "kim", "zoe"], With("network"), rubric: !everybodyKnows);
            var game = town.Game;
            foreach (string place in new[] { "south", "north" }) game.DefineSettlement(new($"def-{place}", 0, place));
            game.DefineRoute(new("def-road", 0, "road", "south", "north", 1, 3));
            foreach (string who in new[] { "eve", "kim", "zoe" }) game.RecordLifecycle(new($"{who}-came", 0, who, "arrive"));
            // Kim sees them leave, Zoe leads them, and Eve is elsewhere.
            Stay(town, "kim", "south");
            Stay(town, "eve", "west");
            // Whoever is on the way can't be asked where to go.
            string Know(bool away = false) => string.Join(", ", new[] { "eve", "kim", "zoe" }.Select(who => $"{who} {Heard(town, who)}{(away && who == "zoe" ? "" : $" {Counts(town, who)}")}"));
            Require(game.DispatchCaravan(new("leave", 0, "caravan", "road", "south", "north", "zoe", MigrantIds: ["pal"])), "Setup: they leave.");
            // What happened before the first rubric that asks for it, everybody knows.
            if (everybodyKnows) game.DefineRubric(new("near", 1) { Peers = 1_000 });
            string got = Know(away: true);
            Require(got == $"eve {(everybodyKnows ? "knows False" : "1 south True")}, kim knows False, zoe knows", $"They left, everybody knows {everybodyKnows}: {got}.");
            while (town.Now < 3) { game.AdvanceAutonomy(new(++town.Now, 512, game.ReadAutonomy(new()).Batch + 1)); }
            if (arrives) Require(game.ArriveCaravan(new("there", 3, "caravan")), "Setup: they arrive.");
            else Require(game.ReportCaravanEvent(new("back", 3, "caravan", "abort", Reason: "snow")), "Setup: they turn back.");
            got = Know();
            // Pal still has the house in the south, where Kim is. Whoever knew that Pal had left goes on believing it.
            Require(got == $"eve {(everybodyKnows ? "1 gone False" : "1 south True")}, kim knows True, zoe knows True", $"Arrived {arrives}, everybody knew {everybodyKnows}: {got}.");
            town.Reopen();
            Require(Know() == got, $"Arrived {arrives}, opened again: {Know()}.");
        }
    }

    /// <summary>Whoever is away with a caravan hears nothing from home. On the way they tell each other what they know, and once they're back, everybody around them.</summary>
    private static void CheckCompany(string directory)
    {
        foreach (bool told in new[] { false, true })
        {
            using var town = WithPal(directory, $"company-{told}", null, ["kim", "zoe", "bo"], With("network"));
            var game = town.Game;
            foreach (string place in new[] { "south", "north" }) game.DefineSettlement(new($"def-{place}", 0, place));
            game.DefineRoute(new("def-road", 0, "road", "north", "south", 1, 3));
            foreach (string who in new[] { "kim", "zoe", "bo" }) game.RecordLifecycle(new($"{who}-came", 0, who, "arrive"));
            void Know(string step, string kim, string zoe, string bo)
            {
                string got = $"{Heard(town, "kim")}, {Heard(town, "zoe")}, {Heard(town, "bo")}";
                Require(got == $"{kim}, {zoe}, {bo}", $"Told before {told}, {step}: {got}.");
            }
            void Leave() => Require(game.DispatchCaravan(new("leave", 0, "caravan", "road", "north", "south", "zoe", EscortIds: ["bo"])), "Setup: Zoe leads, and Bo goes with her.");
            Stay(town, "zoe", "north");
            if (told)
            {
                Happen(town, "move-west");
                Talk(town, "t1", "pal", "bo");
                Stay(town, "kim", "north");
                Know("before they leave", "1 south", "1 south", "knows");
                Leave();
            }
            else
            {
                Leave();
                Happen(town, "move-west");
                Talk(town, "t1", "pal", "kim");
                Stay(town, "kim", "north");
                Know("Kim comes to where Zoe left from", "knows", "1 south", "1 south");
            }
            while (town.Now < 3) game.AdvanceAutonomy(new(++town.Now, 512, game.ReadAutonomy(new()).Batch + 1));
            Know("on the way", told ? "1 south" : "knows", "1 south", told ? "knows" : "1 south");
            Require(game.ReportCaravanEvent(new("back", 3, "caravan", "abort", Reason: "snow")), "Setup: they turn back.");
            Know("back home", "knows", "knows", told ? "knows" : "1 south");
        }
    }

    /// <summary>Whoever is exposed as a liar isn't there to talk.</summary>
    private static void CheckExposed(string directory)
    {
        using var town = WithPal(directory, "exposed", null, ["eve", "bo"]);
        var game = town.Game;
        game.RecordSocial(new("bo-is", 0, "bo", "personality") { Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10) });
        game.RecordSocial(new("lie", 0, "bo", "lie", Other: "eve", Subject: "mill", Predicate: "state", Value: "open", Until: 30));
        game.BindActor(new("eve", "eve", "worker", Capabilities: ["witness"], ExpectedRevision: 1));
        game.RecordSocial(new("look", 0, "eve", "see", Subject: "mill", Predicate: "state", Value: "shut"));
        Happen(town, "move");
        Talk(town, "t1", "pal", "bo");
        Require((Heard(town, "eve"), Heard(town, "bo")) == ("1 south", "knows"), "Setup: Pal told Bo.");
        Require(game.RecordSocial(new("exposed", 0, "eve", "expose", Other: "bo", Reference: "lie")), "Setup: Eve tells everybody that Bo lied.");
        Require(Heard(town, "eve") == "1 south", "Bo didn't tell Eve anything new.");
        Talk(town, "t2", "eve", "bo");
        Require(Heard(town, "eve") == "knows", "Now they've talked.");
    }

    /// <summary>What somebody believed isn't kept once they've left the world for good.</summary>
    private static void CheckRetired(string directory)
    {
        using var town = WithPal(directory, "retired", null, ["eve"], With(), host: true);
        var game = town.Game;
        Stay(town, "eve", "west");
        Happen(town, "move");
        Require(Heard(town, "eve") == "1 south", "Setup: Eve isn't there.");
        Require(game.RetireActor(new("news", "loss", "eve", 1, 0, town.Clock, "gone")), "Setup: Eve is gone.");
        Require(Beliefs(town) == null, "Eve's belief is still saved.");
        game.ReportHome(new("pal", 3, town.Clock, "south"));
        Require(Beliefs(town) == null, "Eve is gone, and doesn't miss anything.");
    }

    /// <summary>Without a map there's nobody to see anything. News only travels by word of mouth.</summary>
    private static void CheckWithoutMap(string directory)
    {
        using var game = People(directory, "news-nomap", ["eve", "kim", "pal"]);
        game.DefineRubric(new("near", 1) { Peers = 1_000 });
        foreach (string who in new[] { "eve", "kim" }) game.RecordSocial(new($"help-{who}", 0, "pal", "help", who));
        game.RecordLifecycle(new("start", 0, "pal", "arrive"));
        bool Counts(string who) => game.ChoosePlace(new(who, "near") { Options = [new("a"), new("b") { Peers = ["pal"] }] }).Score > 0;
        Require(Counts("eve") && Counts("kim"), "Setup.");
        game.RecordLifecycle(new("end", 0, "pal", "death"));
        Require(Counts("eve") && Counts("kim"), "Nobody has told them.");
        // Pal's friend who comes later knows how it is.
        game.BindActor(new("bo", "bo", "worker"));
        game.RecordSocial(new("t1", 0, "bo", "help", "kim"));
        Require(Counts("kim"), "Bo doesn't know Pal.");
    }

    /// <summary>Whoever inherits hears of it.</summary>
    private static void CheckHeirs(string directory)
    {
        using var town = WithPal(directory, "heirs", null, ["eve", "kim"], With("economy", "institutions"));
        var game = town.Game;
        foreach (string who in new[] { "eve", "kim", "pal" }) game.OpenAccount(new(who, "coin", 10));
        game.OpenAccount(new("fund", "coin", 0));
        game.RecordSocial(new("f", 0, "eve", "found", Subject: "guild"));
        foreach (string who in new[] { "pal", "kim" })
        {
            game.RecordSocial(new($"join-{who}", 0, who, "join", Subject: "guild"));
            game.RecordSocial(new($"vote-{who}", 0, who, "support", Subject: "guild", Other: "eve"));
        }
        game.Govern(new("g1", 0, "guild", "eve", "charter", Site: "south", Account: "fund"));
        game.Govern(new("g2", 0, "guild", "eve", "contribute", Amount: 2, Reference: "fund"));
        game.Govern(new("g3", 0, "guild", "eve", "volunteer"));
        game.Govern(new("g4", 0, "guild", "eve", "dependent", Other: "kim"));
        game.Govern(new("g5", 0, "guild", "pal", "nominate", Other: "kim"));
        game.Govern(new("g6", 0, "guild", "eve", "mature", Other: "kim"));
        game.Govern(new("g7", 0, "guild", "kim", "acceptEstate", Other: "pal", Reference: "g5"));
        Require(Counts(town, "eve") && Counts(town, "kim"), "Setup: Pal lives.");
        Require(game.Govern(new("g8", 0, "guild", "pal", "settleEstate", Other: "kim", Reference: "g5", Amount: 10)), "Setup: Kim inherits.");
        Require(Counts(town, "eve") && !Counts(town, "kim"), $"Eve still counts on Pal: {Counts(town, "eve")}, and Kim, who inherits: {Counts(town, "kim")}.");
    }

    /// <summary>As long as no rubric asks who lives where, nothing is kept.</summary>
    private static void CheckNobodyAsks(string directory)
    {
        using var town = new Town(directory, "news-nobody", Spokes, people: []);
        var game = town.Game;
        foreach (string who in new[] { "eve", "pal" }) game.BindActor(new(who, who, "worker"));
        game.RecordSocial(new("help", 0, "pal", "help", "eve"));
        game.SetCharacter(new("pal", 1));
        game.ReportHome(new("pal", 1, 0, "south"));
        game.DefineRubric(new("size", 1) { Weights = [new("size", 10)] });
        game.ReportHome(new("pal", 2, 0, "west"));
        Require(Beliefs(town) == null, "Something about homes was saved, although no rubric asks for it.");
        game.DefineRubric(new("near", 1) { Peers = 1_000 });
        Require(Beliefs(town) == null, "What happened before doesn't count.");
        // The same home again is no news. Neither is anything about somebody nobody knows.
        game.ReportHome(new("pal", 3, 0, "west"));
        game.BindActor(new("loner", "loner", "worker"));
        game.SetCharacter(new("loner", 1));
        game.ReportHome(new("loner", 1, 0, "west"));
        Require(Beliefs(town) == null, "Something was saved, although nobody is behind.");
        game.ReportHome(new("pal", 4, 0, "south"));
        Require(Heard(town, "eve") == "1 west", $"Now it matters: {Heard(town, "eve")}.");
    }

    private static void CheckBrokenBeliefs(string directory)
    {
        using var town = WithPal(directory, "broken", null, ["bo", "eve", "kim"]);
        var game = town.Game;
        game.ReportHome(new("pal", 2, 0, "west"));
        Stay(town, "kim", "south");
        Require((Heard(town, "bo"), Heard(town, "eve"), Heard(town, "kim")) == ("1 south", "1 south", "1 left"), "Setup.");
        void Edited(Action<JsonArray> edit, string reason = "Invalid saved beliefs about homes.") => town.Edited(reason, save => edit(save["behavior"]!["placeChoice"]!["beliefs"]!.AsArray()));
        Edited(b => b.Clear());
        Edited(b => { var first = b[0]; b.RemoveAt(0); b.Add(first); });
        Edited(b => b.Insert(0, b[0]!.DeepClone()));
        Edited(b => b[0]!["actorId"] = "nobody");
        // Nobody comes after Kim, so the order stays right.
        Edited(b => b[2]!["actorId"] = "nobody");
        Edited(b => b[0]!["peerId"] = "nobody");
        Edited(b => b[0]!["peerId"] = "bo");
        Edited(b => b[0]!["siteId"] = "nowhere");
        Edited(b => b[0]!["version"] = -1);
        foreach (string flag in new[] { "gone", "left" })
        {
            Edited(b => b[0]![flag] = true);
            Edited(b => { b[0]!.AsObject().Remove("siteId"); b[0]![flag] = false; });
        }
        Edited(b => b[2]!["gone"] = true);
    }

    /// <summary>
    /// People wander, talk, move and die at random, and hear bad things about somebody they have never met. A second, much simpler account of who has been where and with whom has to say the same
    /// about where each of them would look for each other.
    /// </summary>
    private static void CheckRandomNews(string directory)
    {
        int moved = 0, died = 0, empty = 0, late = 0, afar = 0;
        Parallel.For(0, int.Parse(Environment.GetEnvironmentVariable("NEWS") ?? "40"), seed =>
        {
            var random = new Random(seed);
            string[] places = ["east", "north", "south", "west"], sites = ["hub", .. places], walkers = ["w0", "w1", "w2", "w3", "w4"], all = [.. walkers, "p0", "p1", "p2"];
            using var town = new Town(directory, $"news-random-{seed}", places, people: [], manifest: With("coalitions") with { CheckpointEncoding = seed % 3 == 0 ? "br2" : null }, doors: true);
            var game = town.Game;
            game.DefineRubric(new("near", 1) { Peers = 1_000 });
            game.DefineNorm(new("norm", 0, "no-theft", "conduct", 10, 8, 2, "Don't steal."));
            foreach (string who in all) game.BindActor(new(who, who, "worker"));
            var met = new HashSet<(string Who, string Peer)>();
            foreach (string who in all)
                foreach (string other in all)
                    if (who != other && random.Next(4) > 0)
                    {
                        game.RecordSocial(new($"help-{who}-{other}", 0, who, "help", other));
                        met.Add((other, who));
                    }
            foreach (string who in all)
            {
                if (walkers.Contains(who)) town.Join(who, sites[random.Next(5)]);
                game.RecordLifecycle(new($"{who}-came", 0, who, "arrive"));
                game.SetCharacter(new(who, 1));
                game.BindActor(new(who, who, "worker", Capabilities: ["witness"], ExpectedRevision: 1));
                foreach (string other in all) if (other != who) game.RecordSocial(new($"theft-{other}-{who}", 0, who, "see", Subject: other, Predicate: "took", Value: "bread"));
            }
            // How it was after each change, and up to which of them everybody knows, -1 for no more than everybody does. Whoever has seen an empty house knows a little more.
            var history = all.ToDictionary(w => w, w => new List<(string? Home, bool Gone)> { (walkers.Contains(w) ? game.ReadAutonomy(new(w)).Actor!.Profile.Home : null, false) });
            var upTo = all.SelectMany(w => all, (w, p) => (Who: w, Peer: p)).Where(k => k.Who != k.Peer).ToDictionary(k => k, _ => 0);
            var sawEmpty = new HashSet<(string, string)>();
            var revisions = all.ToDictionary(w => w, _ => 0);
            var dead = new HashSet<string>();
            string? At(string who) => !walkers.Contains(who) || dead.Contains(who) ? null : game.ReadAutonomy(new(who)).Actor is { Step: not { ActionId: null } } m ? m.Place : null;
            (string? Home, bool Gone) Then(string peer, int change) => history[peer][Math.Max(change, 0)];
            void Together(string[] people, string? site)
            {
                foreach (string peer in all)
                {
                    var them = people.Where(p => met.Contains((p, peer))).ToArray();
                    if (them.Length == 0) continue;
                    var past = history[peer];
                    int newest = people.Contains(peer) || site != null && past[^1].Home == site ? past.Count - 1 : them.Max(p => upTo[(p, peer)]);
                    bool gap = newest < past.Count - 1 && (site != null && Then(peer, newest).Home == site || them.Any(p => upTo[(p, peer)] == newest && sawEmpty.Contains((p, peer))));
                    foreach (string p in them)
                    {
                        upTo[(p, peer)] = newest;
                        if (gap) sawEmpty.Add((p, peer)); else sawEmpty.Remove((p, peer));
                    }
                }
            }
            void Everywhere()
            {
                foreach (var here in walkers.Where(w => At(w) != null).GroupBy(At).ToArray()) Together([.. here], here.Key);
            }
            void Changed(string peer, string? home, bool gone)
            {
                var past = history[peer];
                if (past[^1] == (home, gone)) return;
                string?[] seen = [At(peer), past[^1].Home];
                var witnesses = walkers.Where(w => w != peer && At(w) is { } at && seen.Contains(at)).ToArray();
                past.Add((home, gone));
                foreach (string w in witnesses) { upTo[(w, peer)] = past.Count - 1; sawEmpty.Remove((w, peer)); }
            }
            string story = "";
            for (int step = 0; step < 350; step++)
            {
                string who = all[random.Next(all.Length)], other = all[random.Next(all.Length)], did = "walk";
                switch (random.Next(12))
                {
                    case 0 or 1 when !dead.Contains(who):
                        string? home = random.Next(6) == 0 ? null : sites[random.Next(5)];
                        did = $"{who} moves to {home}";
                        game.ReportHome(new(who, ++revisions[who], town.Clock, home));
                        Changed(who, home, false);
                        Interlocked.Increment(ref moved);
                        break;
                    case 2 when who != other && !dead.Contains(who) && !dead.Contains(other) && walkers.Contains(who) == walkers.Contains(other) && At(who) == At(other) && walkers.Contains(who) == (At(who) != null):
                        did = $"{who} talks to {other}";
                        game.RecordSocial(new($"talk{step}", town.Clock, who, "help", other));
                        met.Add((other, who));
                        Together([who, other], null);
                        break;
                    case 3 when random.Next(6) == 0 && dead.Count < 3 && !dead.Contains(who):
                        did = $"{who} dies";
                        // Not in the middle of a step.
                        try { game.RecordLifecycle(new($"end{step}", town.Clock, who, "death")); }
                        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { did += ", but not now"; break; }
                        Changed(who, null, true);
                        dead.Add(who);
                        Interlocked.Increment(ref died);
                        break;
                    case 4 when walkers.Contains(who) && !dead.Contains(who):
                        string site = sites[random.Next(5)];
                        did = $"{who} is sent to {site}";
                        town.Send(who, site);
                        break;
                    case 5 or 6 when who != other && !dead.Contains(who) && !dead.Contains(other) && !met.Contains((who, other)):
                        did = $"{who} thinks badly of {other}";
                        Require(game.ReportNormBreach(new($"breach{step}", town.Clock, "no-theft", who, other, $"theft-{other}-{who}")), "Setup: a crime.");
                        met.Add((who, other));
                        sawEmpty.Remove((who, other));
                        // Everybody knows where people were enrolled.
                        int last = history[other].Count - 1;
                        upTo[(who, other)] = history[other][last] == history[other][0] && met.All(k => k.Peer != other || k.Who == who || dead.Contains(k.Who) || upTo[k] == last) ? last : -1;
                        if (upTo[(who, other)] < 0) Interlocked.Increment(ref afar);
                        break;
                    default:
                        Event(town);
                        break;
                }
                story = $"{story[Math.Max(0, story.Length - 600)..]}; {did}";
                Everywhere();
                if (step % 40 == 39) { town.Reopen(); game = town.Game; }
                foreach (string w in all.Where(w => !dead.Contains(w)))
                {
                    var places2 = walkers.Contains(w) ? game.ChoosePlace(new(w, "near") { Explain = true }).Places : null;
                    foreach (string peer in all.Where(p => p != w))
                    {
                        if (!met.Contains((w, peer))) continue;
                        var (believed, gone) = Then(peer, upTo[(w, peer)]);
                        if (sawEmpty.Contains((w, peer))) (believed, empty) = (null, empty + 1);
                        if (upTo[(w, peer)] < history[peer].Count - 1) late++;
                        string what = $"World {seed}, step {step}: {w} about {peer}, up to {upTo[(w, peer)]} of {history[peer].Count - 1}. {story}";
                        foreach (var p in places2 ?? []) Require(p.Parts.Any(x => x.Id == peer) == (p.Id == believed), $"{what}\n{p.Id} instead of {believed}");
                        bool counts = game.ChoosePlace(new(w, "near") { Options = [new("b") { Peers = [peer] }] }).Score != 0;
                        Require(counts == !gone, $"{what}\nThey think that {peer} is gone: {!counts}, not {gone}.");
                    }
                }
            }
            Require((Beliefs(town)?.AsArray().Count ?? 0) == upTo.Count(k => met.Contains(k.Key) && !dead.Contains(k.Key.Who) && k.Value < history[k.Key.Peer].Count - 1), $"World {seed}: what's saved is who doesn't know.");
        });
        Require(moved > 1_000 && died > 20 && empty > 1_000 && late > 10_000 && afar > 100, $"Setup: {moved} moves, {died} deaths, {empty} empty houses, {late} times somebody was behind, {afar} got to know somebody from afar.");
    }
}
