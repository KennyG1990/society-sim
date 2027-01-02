#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>#668: somebody goes along with somebody they like. They set out together, wait for each other and come back together.</summary>
internal static class CompanyContract
{
    private const string Ada = "ada", Ben = "ben";

    internal static void Check(string directory)
    {
        foreach (var scene in new[] { ToTheWell, WithWhom, HowLongTheyWait, TheHungryOne, NotSoHungry, TooLate, Cooldown, NoLongerFriends, HowMuchItCounts, BackInTime, FarAway, FromAVisit, SlowCompany, OnlyOneMayPass, AnyStep, WhateverTheirNames, FirstOneThenTheOther, WhatTheyWanted, WhileTheyreBusy, WhereTheyDontGo, TheirTurn, TheLastOne, FriendsGoFirst, WhoTheyWaitFor, WhomTheyLike, WhatTheyHear, WhatTheyLearn, SomethingToDoAfterAll, WhateverHappens, WhoGoesFirst, WhenTheHostLeaves, WhenSheHasToGo, WhileVisiting, LeavingEarly, WhoLikesWhom, OnTheWayToAGathering, InTheSameTick, SwitchedOff, ManyAtOnce, FriendsAndStrangers, Lives, BrokenSaves }) scene(directory);
        Console.WriteLine("PASS: #668 going along with somebody they like");
    }

    private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    private static string Text(object? value) => JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });

    /// <summary>Ada and Ben live at home. The well is three ticks away, and only Ada gets thirsty. Ben has nothing to do.</summary>
    private sealed class Village : IDisposable
    {
        internal readonly HostManifest Manifest;
        internal readonly EngineSession Game;
        private readonly long[] batch = [0];
        internal readonly List<string> Seen = [];
        internal long Now => Game.ReadAutonomy(new()).Tick;

        private readonly bool cleo; private readonly string execution;
        internal Village(string slot, int? likes = 60, int? likedBack = 0, int? weight = 100, int thirst = 2, int hunger = 0, int dwell = 2, int drink = 3, bool lake = false, int visits = 0, string execution = "sim", int? adaWaits = null, string? encoding = null, bool cleo = false, params string[] more)
        {
            this.cleo = cleo; this.execution = execution;
            Manifest = new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social", .. more]) { Judgment = "exact", CheckpointEncoding = encoding };
            Game = EngineSession.Connect(Manifest, slot);
            Game.DefineNeed(new("water", 100, thirst)); Game.DefineNeed(new("food", 100, hunger)); Game.DefineNeed(new("fun", 100, 0));
            foreach (string what in new[] { "water", "bread" }) Game.DefineResource(new(what, 100_000));
            Game.DefineAction(new("drink", 1, "water", 1, drink, [new("water", 60)])); Game.DefineAction(new("eat", 1, "bread", 1, 2, [new("food", 60)]));
            Game.SupplyTarget(new("spring", "water", 90_000, 1)); Game.SupplyTarget(new("shelf", "bread", 90_000, 1));
            Game.DefineResource(new("toy", 100_000)); Game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 1)])); Game.SupplyTarget(new("game", "toy", 90_000, 1));
            // With a lake the water is there, two ticks behind the well.
            Game.SetupAutonomy(new([new("home", ["well"], ["shelf", "game"]), new("well", lake ? ["home", "lake"] : ["home"], lake ? [] : ["spring"]), .. lake ? new Site[] { new("lake", ["well"], ["spring"]) } : []], Retention: 5_000, Execution: execution));
            int map = 0; foreach (var (a, b, ticks) in new[] { ("home", "well", 3), ("well", "home", 3), ("well", "lake", 2), ("lake", "well", 2) }.Take(lake ? 4 : 2)) Game.ReviseHabitat(new(++map, "connect", a, b, ticks));
            foreach (string who in new[] { Ada, Ben }.Concat(cleo ? ["cleo"] : [])) Game.BindActor(new(who, who, "person"));
            Game.AddNeed(new(Ada, "water", 70)); Game.AddNeed(new(Ben, hunger > 0 ? "food" : "fun", 100));
            DiscretionaryPolicy Free(int stays, int visit, int? along) => new(true, SocialWeight: visit, GatheringWeight: 0, SelfMaintenanceWeight: 0, DwellTicks: stays) { CompanyWeight = along };
            Game.EnrollActor(new(Ada, "home") { Discretionary = adaWaits is { } waits ? Free(waits, 0, null) : null }); Game.EnrollActor(new(Ben, "home") { Discretionary = Free(dwell, visits, weight) });
            if (cleo) { Game.AddNeed(new("cleo", "fun", 100)); Game.EnrollActor(new("cleo", "home") { Discretionary = Free(dwell, 0, weight) }); Require(Game.RecordSocial(new("cleo", 0, "cleo", "bond", Ben) { Affinity = 40 }), "Setup: Cleo likes Ben."); }
            if (likes is { } much) Require(Game.RecordSocial(new("likes", 0, Ben, "bond", Ada) { Affinity = much }), "Setup: Ben likes Ada.");
            if (likedBack is { } back and not 0) Require(Game.RecordSocial(new("back", 0, Ada, "bond", Ben) { Affinity = back }), "Setup: what Ada thinks of Ben.");
        }

        /// <summary>When somebody has finished something.</summary>
        internal readonly List<(string Who, string What, long Tick)> Done = [];
        internal long[] Did(string who, string what) => [.. Done.Where(d => d.Who == who && d.What == what).Select(d => d.Tick)];
        /// <summary>So many ticks later than planned the game says that Ben has arrived. Only if it moves people itself.</summary>
        internal int Late;
        private void Answer()
        {
            foreach (string who in new[] { Ada, Ben })
                if (Game.ReadAutonomy(new(who)).Actor is { Waiting: true, Step: { } step } && Now >= step.DueTick + (who == Ben && step.ActionId == null && step.Destination == "well" ? Late : 0)) Game.RespondAutonomy(new(who, step.Token, true));
        }
        internal string At(string who) => Game.ReadAutonomy(new(who)).Actor!.Step is { ActionId: null } step ? $"{Game.ReadAutonomy(new(who)).Actor!.Place}>{step.Destination}@{step.DueTick}" : Game.ReadAutonomy(new(who)).Actor!.Place;
        internal Village To(long until) { while (Now < until) { long t = Now + 1; for (AdvanceResult step; ;) { step = Game.AdvanceAutonomy(new(t, 512, ++batch[0])); Done.AddRange(step.Events.Where(e => e is { Kind: "completed", Step.ActionId: not null }).Select(e => (e.ActorId, e.Step!.ActionId!, e.Tick))); if (step.CaughtUp || execution == "host") break; } if (execution == "host") Answer(); Seen.Add($"{t} {At(Ada)} {At(Ben)}" + (cleo ? " " + At("cleo") : "")); } return this; }
        public void Dispose() => Game.Dispose();
    }

    // They set out in the same tick, Ben waits until Ada has drunk, and they're back at the same time. Then he stays at home until she leaves again.
    private static void ToTheWell(string directory)
    {
        using var v = new Village(Path.Combine(directory, "well.sim"));
        v.To(18);
        Require(v.Seen.SequenceEqual(["1 home>well@3 home>well@3", "2 home>well@3 home>well@3", "3 well well", "4 well well", "5 well well", "6 well>home@9 well>home@9", "7 well>home@9 well>home@9", "8 well>home@9 well>home@9",
            .. Enumerable.Range(9, 10).Select(t => $"{t} home home")]), "Side by side: " + string.Join(", ", v.Seen));
        var ben = v.Game.DiscretionaryStatus(new(Ben)).Actors.Single();
        Require(ben is { Active: null, LastDiscretionaryTick: 11 } && ben.Preferences is [{ Kind: "peer", Key: Ada, Wins: 1, Losses: 0 }], $"It's over once she has stayed for as long as a visit: {Text(ben)}");
        v.To(27); ben = v.Game.DiscretionaryStatus(new(Ben)).Actors.Single();
        Require(ben.Active is { Kind: "goAlong", TargetSiteId: "home", PeerActorId: Ada, StartedTick: 19, Together: true, DwellUntil: null }, $"With whom, and since when: {Text(ben)}");
        Require(v.To(200).Seen.All(row => row.Split(' ') is [_, var one, var two] && one == two), "Always side by side: " + string.Join(", ", v.Seen));
    }

    // Only with somebody they like, only if that one doesn't dislike them, and only if the game wants it.
    private static void WithWhom(string directory)
    {
        var went = new List<string>();
        foreach (var (name, likes, back, weight) in new (string, int?, int?, int?)[] { ("likes her", 1, null, 10), ("stranger", null, null, 200), ("no feelings", 0, null, 200), ("dislikes her", -5, null, 200), ("she likes him", null, 60, 200), ("she dislikes him", 60, -1, 200), ("both", 60, 60, 100), ("weight 0", 60, null, 0), ("no weight", 60, null, null) })
        {
            using var v = new Village(Path.Combine(directory, $"whom-{went.Count}.sim"), likes, back, weight);
            v.To(100);
            went.Add($"{name}: {v.Seen.Count(row => row.EndsWith("well", StringComparison.Ordinal) && row.Contains(" well well", StringComparison.Ordinal)) > 0}");
        }
        // She doesn't mind him, but he's her rival, or her people have cast him out.
        foreach (string what in new[] { "nothing", "rival", "outcast" })
        {
            using var v = new Village(Path.Combine(directory, $"whom-{what}.sim"), 60, null, 200, more: ["coalitions"]);
            foreach (string who in new[] { Ada, Ben }) Require(v.Game.BindActor(new(who, who, "person", Capabilities: ["witness"], ExpectedRevision: 1)), "Setup: they may say what they see.");
            if (what == "rival")
                foreach (var e in new SocialEvent[] { new("f", 0, Ada, "found", Subject: "club"), new("j", 0, Ben, "join", Subject: "club"), new("c", 0, Ada, "contest", Other: Ben, Subject: "club"), new("r", 0, Ada, "rival", Other: Ben, Subject: "club", Reference: "c") })
                    Require(v.Game.RecordSocial(e), "Setup: her rival.");
            if (what == "outcast")
            {
                Require(v.Game.RecordSocial(new("saw", 0, Ada, "see", Subject: Ben, Predicate: "conduct", Value: "breach")), "Setup: she has seen it.");
                v.Game.DefineNorm(new("n", 0, "norm", "conduct", 1, 0, 1, "Nobody does that.")); v.Game.ReportNormBreach(new("b", 0, "norm", Ada, Ben, "saw"));
            }
            var her = v.Game.ReadSocial(new(Ada)).Relationships.SingleOrDefault(x => x.Other == Ben);
            Require((her?.Affinity ?? 0) >= 0, $"Setup: she doesn't dislike him. {Text(her)}");
            v.To(10); went.Add($"{what}: {v.Seen[0].EndsWith(">well@3", StringComparison.Ordinal)}");
        }
        Require(went.SequenceEqual(["likes her: True", "stranger: False", "no feelings: False", "dislikes her: False", "she likes him: False", "she dislikes him: False", "both: True", "weight 0: False", "no weight: False", "nothing: True", "rival: False", "outcast: False"]), string.Join(", ", went));
    }

    // Ben waits as long as Ada is busy with something short, and then for as long as he'd stay on a visit. If it takes longer, he goes home.
    private static void HowLongTheyWait(string directory)
    {
        var left = new List<string>();
        foreach (var (drink, dwell) in new[] { (20, 2), (30, 2), (31, 2), (22, 10), (23, 10), (60, 5) })
        {
            using var v = new Village(Path.Combine(directory, $"wait-{drink}-{dwell}.sim"), thirst: 1, drink: drink, dwell: dwell);
            v.To(80);
            string? Goes(int who) => v.Seen.Select(row => row.Split(' ')).FirstOrDefault(row => row[who].StartsWith("well>home", StringComparison.Ordinal))?[0];
            left.Add($"{drink}, {dwell}: Ada {Goes(1)}, Ben {Goes(2)}");
        }
        Require(left.SequenceEqual(["20, 2: Ada 23, Ben 23", "30, 2: Ada 33, Ben 33", "31, 2: Ada 34, Ben 5", "22, 10: Ada 25, Ben 25", "23, 10: Ada 26, Ben 13", "60, 5: Ada , Ben 8"]), string.Join("; ", left));
    }

    // Ben gets hungry while he waits for Ada. He goes home to eat, and she comes home alone later.
    private static void TheHungryOne(string directory)
    {
        using var v = new Village(Path.Combine(directory, "hungry.sim"), thirst: 1, hunger: 3, drink: 25);
        v.To(40);
        var ben = v.Game.DiscretionaryStatus(new(Ben)).Actors.Single();
        Require(v.Seen[2] == "3 well well" && v.Seen.Contains("9 well well>home@12") && v.Seen.Contains("28 well>home@31 home") && ben is { Active: null, LastPreemptReason: "need" } && v.Did(Ben, "eat") is [14, ..], $"He leaves alone, and she comes home alone: {string.Join(", ", v.Seen)} {Text(ben)} {string.Join(" ", v.Did(Ben, "eat"))}");
    }

    // To the well and back it's six ticks, and he'd stay there for two. If he'd be hungry by then, he doesn't go.
    private static void NotSoHungry(string directory)
    {
        var went = new List<string>();
        foreach (int hunger in new[] { 3, 4 }) { using var v = new Village(Path.Combine(directory, $"nearly-{hunger}.sim"), hunger: hunger); v.To(1); went.Add($"{hunger}: {v.At(Ben)}"); }
        // The road back takes nine. By the second time he's been there, so he knows that.
        foreach (int snack in new[] { 14, 5 })
        {
            using var v = new Village(Path.Combine(directory, $"nearly-back-{snack}.sim"), hunger: 1);
            v.Game.ReviseHabitat(new(3, "connect", "well", "home", 9));
            Require(v.Game.SetDiscretionaryPolicy(new(Ben, 1, new(true, Cooldown: 1, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 0, DwellTicks: 2) { CompanyWeight = 100 })), "Setup: he's soon ready again.");
            v.To(18);
            Require(v.Game.ReportNeedDelta(new("camp", "snack", Ben, "food", snack, 18, "host", "snack")), "Setup: a snack.");
            v.To(19); went.Add($"{v.Game.ReadBehavior(new(Ben)).Levels!.Single(l => l.NeedId == "food").Level} and nine back: {v.At(Ben)}");
        }
        Require(went.SequenceEqual(["3: home>well@3", "4: home", "95 and nine back: home>well@22", "86 and nine back: home"]), string.Join("; ", went));
    }

    // He's busy when Ada sets off, and a tick later he isn't. By then he can't catch up any more, so he stays. The same if something begins on the way for which he'd have to look for a place first.
    private static void TooLate(string directory)
    {
        foreach (string what in new[] { "busy", "somewhere" })
        {
            using var v = new Village(Path.Combine(directory, $"late-{what}.sim"));
            Require(v.Game.SetCommitment(what == "busy" ? new(Ben, "watch", "guild", 1, "play", 0, 1, 50, "game") : new(Ben, "fetch", "guild", 1, "drink", 2, 9, 50, "spring")), "Setup: something to do.");
            v.To(3);
            Require(what == "busy" ? v.Did(Ben, "play") is [1] && v.Seen.SequenceEqual(["1 home>well@3 home", "2 home>well@3 home", "3 well home"]) : v.Seen[0] == "1 home>well@3 home", $"{what}: {string.Join(", ", v.Seen)}");
        }
    }

    // After a walk he wants to be left alone for a while. When she leaves again before that's over, he stays.
    private static void Cooldown(string directory)
    {
        foreach (var (cooldown, goes) in new[] { (4, true), (8, true), (9, false), (60, false) })
        {
            using var v = new Village(Path.Combine(directory, $"cooldown-{cooldown}.sim"));
            Require(v.Game.SetDiscretionaryPolicy(new(Ben, 1, new(true, Cooldown: cooldown, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 0, DwellTicks: 2) { CompanyWeight = 100 })), "Setup: how long.");
            v.To(20);
            Require(v.Seen[0] == "1 home>well@3 home>well@3" && v.Seen[^1].Split(' ')[1].StartsWith("home>well", StringComparison.Ordinal) && v.At(Ben).StartsWith("home>well", StringComparison.Ordinal) == goes, $"{cooldown}: {string.Join(", ", v.Seen)}");
        }
    }

    // While they're both at the well, he stops liking her. She goes home and is busy there for long. He only waits for as long as he'd stay on a visit.
    private static void NoLongerFriends(string directory)
    {
        using var v = new Village(Path.Combine(directory, "over.sim"), likes: 20);
        Require(v.Game.SetDiscretionaryPolicy(new(Ben, 1, new(true, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 0, DwellTicks: 10, MinPeerTrust: 0) { CompanyWeight = 100 })), "Setup: he doesn't keep away from her because of that.");
        v.Game.DefineAction(new("nap", 1, "toy", 1, 12, [new("fun", 1)])); v.Game.AddNeed(new(Ada, "fun", 100));
        Require(v.Game.SetCommitment(new(Ada, "nap", "guild", 1, "nap", 10, 23, 50, "game")), "Setup: a long nap at home.");
        v.To(4); Require(v.At(Ben) == "well" && v.Game.RecordSocial(new("lie", 4, Ada, "deception", Other: Ben)) && v.Game.ReadSocial(new(Ben)).Relationships.Single(x => x.Other == Ada).Affinity is < 0 and > -10, "Setup: she deceives him, and he no longer likes her.");
        v.To(40);
        string left = v.Seen.First(row => row.Split(' ')[2].StartsWith("well>home", StringComparison.Ordinal)).Split(' ')[0];
        Require(v.Did(Ada, "nap") is [22] && left == "16", $"He leaves at {left}: {string.Join(", ", v.Seen)}");
    }

    // How much it's worth to him: more with a higher weight, and more the more he likes her.
    private static void HowMuchItCounts(string directory)
    {
        long Score(int likes, int weight) { using var v = new Village(Path.Combine(directory, $"score-{likes}-{weight}.sim"), likes, weight: weight); v.To(1); return v.Game.DiscretionaryStatus(new(Ben)).Actors.Single().Active!.Score; }
        long[] scores = [Score(60, 50), Score(60, 100), Score(60, 200), Score(20, 100), Score(90, 100)];
        Require(scores[0] < scores[1] && scores[1] < scores[2] && scores[3] < scores[1] && scores[1] < scores[4], string.Join(" ", scores));
    }

    // He's promised to be at home at some point. If he can't be back by then, he stays.
    private static void BackInTime(string directory)
    {
        var went = new List<string>();
        foreach (int start in new[] { 5, 6, 7, 12 })
        {
            using var v = new Village(Path.Combine(directory, $"back-{start}.sim"), drink: 8);
            Require(v.Game.SetCommitment(new(Ben, "watch", "guild", 1, "play", start, start + 1, 50, "game")), "Setup: a promise.");
            v.To(30);
            went.Add($"{start}: {v.Seen.Any(row => row.Contains(" home>well", StringComparison.Ordinal) && row.EndsWith(">well@3", StringComparison.Ordinal))}, {string.Join(" ", v.Did(Ben, "play"))}");
        }
        Require(went.SequenceEqual(["5: False, 6", "6: True, 7", "7: True, 8", "12: True, 13"]), string.Join("; ", went));
    }

    // The way leads over several places, and Ben has never been behind the well.
    private static void FarAway(string directory)
    {
        using var v = new Village(Path.Combine(directory, "far.sim"), thirst: 1, lake: true, cleo: true);
        Require(v.Game.SetRelationRules(new(1) { Together = new(2, 1) }), "Setup: time together counts.");
        v.To(60);
        Require(v.Seen.All(row => row.Split(' ') is [_, var ada, var ben, var cleo] && ada == ben && ben == cleo) && v.Seen.Contains("3 well>lake@5 well>lake@5 well>lake@5") && v.Seen.Count(row => row.Contains(" lake ", StringComparison.Ordinal)) == 6, "Three in a row, all the way: " + string.Join(", ", v.Seen));
        Require(v.Game.ReadSocial(new(Ben)).Relationships.Single(x => x.Other == Ada).Together is { Times: 2, LastTick: 37 }, "Two ways, however many places there were on them.");
    }

    // Ben is just visiting Ada when she leaves. He goes with her, and the visit is over.
    private static void FromAVisit(string directory)
    {
        using var v = new Village(Path.Combine(directory, "visit.sim"), visits: 100, dwell: 12, thirst: 1);
        v.To(27);
        v.Game.BeginDeltaFeed();
        int Good() => v.Game.DiscretionaryStatus(new(Ben)).Actors.Single().Preferences.SingleOrDefault(x => x is { Kind: "peer", Key: Ada })?.Wins ?? 0;
        v.To(31); int before = Good(); v.To(32); int after = Good();
        v.To(45);
        string[] told = [.. v.Game.PollDeltas(new(0, 128)).Entries.Where(d => d.Kind.StartsWith("discretionary", StringComparison.Ordinal) && d.Tick <= 32).Select(d => $"{d.Tick} {d.Kind} {d.SubjectId} {d.ReferenceId} {d.SiteId}")];
        Require(after == before + 1, $"The visit was a good one, even if it ended early: {before}, then {after}.");
        Require(v.Seen.Contains("32 home>well@35 home>well@35") && told is ["32 discretionaryCompleted socialVisit ada home", "32 discretionaryStarted goAlong ada well"], $"{string.Join(", ", told)}; {string.Join(", ", v.Seen)}");
    }

    // The game moves them itself, and Ben takes longer. Ada waits for him before she goes back, but not longer than she'd stay on a visit.
    private static void SlowCompany(string directory)
    {
        foreach (var (late, waits, together) in new (int, int?, string)[] { (5, 5, "9 well>home@11 well>home@11"), (9, 5, "11 well>home@14 home>well@3"), (5, null, "7 well>home@9 home>well@3") })
        {
            using var v = new Village(Path.Combine(directory, $"slow-{late}-{waits}.sim"), execution: "host", adaWaits: waits, dwell: 6) { Late = late };
            for (int t = 1; t < 9; t++) { v.To(t); if (t == 7 && waits != null) Require(v.Game.ReadAutonomy(new(Ada)).Actor!.Choice is { Reason: "company", GoalId: Ben, WindowEnd: 11 }, "What she's waiting for."); }
            v.To(18);
            string left = v.Seen.First(row => row.Contains(" well>home", StringComparison.Ordinal) && row.Split(' ')[1].StartsWith("well>home", StringComparison.Ordinal));
            Require(left == together && v.At(Ben) == "home", $"{left} {v.At(Ben)}: Ben {late} ticks late, Ada waits {waits}: {string.Join(", ", v.Seen)}");
        }
        // She's promised to be at home at some point. She leaves in time for that, even if he isn't here by then.
        var leaves = new List<string>();
        foreach (int start in new[] { 9, 10, 11, 12, 13 })
        {
            using var busy = new Village(Path.Combine(directory, $"slow-promise-{start}.sim"), execution: "host", adaWaits: 5, dwell: 6) { Late = 9 };
            busy.Game.AddNeed(new(Ada, "fun", 100));
            Require(busy.Game.SetCommitment(new(Ada, "watch", "guild", 1, "play", start, start + 1, 50, "game")), "Setup: a promise.");
            busy.To(20);
            leaves.Add($"{start}: {busy.Seen.First(row => row.Split(' ')[1].StartsWith("well>home", StringComparison.Ordinal)).Split(' ')[1]}");
        }
        Require(leaves.SequenceEqual(["9: well>home@9", "10: well>home@10", "11: well>home@11", "12: well>home@12", "13: well>home@13"]), string.Join("; ", leaves));
    }

    // There's a border around the well, and Ben isn't let through.
    private static void OnlyOneMayPass(string directory)
    {
        foreach (string gate in new[] { "all", "road", "next door", "none", "later" })
        {
            // All of the land, or only the way in, also if it's right next door, or that only after they've been there once.
            bool closed = gate is "all" or "road" or "next door";
            using var v = new Village(Path.Combine(directory, $"border-{gate}.sim"), more: ["coalitions", "regions"]);
            Require(v.Game.BindActor(new(Ada, Ada, "person", Affiliations: ["guild"], ExpectedRevision: 1)), "Setup: Ada is in the guild.");
            if (gate == "next door") { v.Game.ReviseHabitat(new(3, "connect", "home", "well", 1)); v.Game.ReviseHabitat(new(4, "connect", "well", "home", 1)); }
            v.Game.DefineRegion(new("def", 0, "well land", SiteIds: ["well"], AllowedAffiliations: ["guild"]));
            v.Game.SetRegionPolicy(new("pol", 0, "well land", GateTransit: closed, GateOperations: gate == "all", GateFacilities: gate == "all", AllowNeutralAccess: false));
            if (gate == "later")
            {
                v.To(12);
                v.Game.SetRegionPolicy(new("shut", 12, "well land", GateTransit: true));
                v.To(40);
                Require(v.Seen[0] == "1 home>well@3 home>well@3" && v.Seen[12..].Any(row => row.Split(' ')[1] == "well") && v.Seen[12..].All(row => row.EndsWith(" home", StringComparison.Ordinal)), $"Closed later: {string.Join(", ", v.Seen)}");
                continue;
            }
            v.To(20);
            Require(v.Seen[0].StartsWith(gate == "next door" ? "1 well " : "1 home>well@3", StringComparison.Ordinal) && v.Seen.Any(row => row.EndsWith(" well", StringComparison.Ordinal)) != closed && (v.Game.DiscretionaryStatus(new(Ben)).Actors.Single() is { Active: null, LastDiscretionaryTick: null } && v.Seen.All(row => row.EndsWith(" home", StringComparison.Ordinal))) == closed, $"Closed {gate}: {string.Join(", ", v.Seen)}");
        }
    }

    // The same for every step size and budget, and with saving in the middle, also on the way and while one waits for the other.
    private static void AnyStep(string directory)
    {
        string? expected = null;
        foreach (var (step, budget, encoding, reopen) in new (int, int, string?, bool)[] { (200, 512, null, false), (1, 512, null, false), (7, 1, "br2", false), (13, 2, "br1", true), (1, 1, null, true) })
        {
            string slot = Path.Combine(directory, $"step{step}-{budget}-{encoding}-{reopen}.sim");
            var v = new Village(slot, visits: 80, dwell: 9, thirst: 1, hunger: 1, lake: true, cleo: true, encoding: encoding);
            var game = v.Game; long batch = 0; int along = 0;
            for (long at = 0; at < 200;)
            {
                at = Math.Min(at + step, 200);
                for (bool done = false; !done;)
                {
                    done = game.AdvanceAutonomy(new(at, budget, ++batch)).CaughtUp;
                    if (!reopen) continue;
                    if (game.DiscretionaryStatus(new(Ben)).Actors.Single().Active?.Kind == "goAlong") along++;
                    game.Save(); game.Dispose(); game = EngineSession.Connect(v.Manifest, slot);
                }
            }
            string all = string.Join("\n", new[] { Ada, Ben, "cleo" }.Select(who => Text(game.ReadAutonomy(new(who)).Actor) + Text(game.DiscretionaryStatus(new(who))) + Text(game.ReadSocial(new(who)))));
            expected ??= all;
            Require(all == expected && all.Contains("\"wins\":", StringComparison.Ordinal) && (!reopen || along > 20), $"Steps of {step}, budget {budget}, {encoding}, saved {reopen}, {along} times on the way: something else came of it.\n{expected}\n{all}");
            game.Dispose();
        }
    }

    // Twelve people in one village, in pairs who like each other. They have to go to the well and to the field, sleep at home, and have free time in between, a little or a lot.
    // How often is the friend on the same way, in all, and of the times when the friend was at the same place with nothing to do? And how often is each of the others?
    private static void FriendsAndStrangers(string directory)
    {
        foreach (var (name, room, weight) in new (string, int, int?)[] { ("busy", 1, 100), ("busy", 1, null), ("quiet", 4, 100), ("quiet", 4, null) })
        {
            long friends = 0, others = 0, trips = 0, could = 0, hungry = 0, strangers = 0;
            foreach (int seed in new[] { 1, 2, 3 })
            {
                var dice = new Random(seed);
                using var game = EngineSession.Connect(new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]) { Judgment = "exact" }, Path.Combine(directory, $"pairs-{name}-{weight}-{seed}.sim"));
                (string Need, string Act, string What, string At, int Gives, int Takes)[] ways = [("water", "drink", "spring", "well", 60, 3), ("food", "eat", "corn", "field", 70, 4), ("rest", "nap", "bed", "home", 80, 12)];
                foreach (var w in ways) { game.DefineNeed(new(w.Need, 200 * room, 1)); game.DefineResource(new(w.What, 1_000_000)); game.DefineAction(new(w.Act, 1, w.What, 1, w.Takes, [new(w.Need, w.Gives * room)])); game.SupplyTarget(new($"{w.What}-1", w.What, 900_000, 1)); }
                game.SetupAutonomy(new([.. new[] { "home", "well", "field" }.Select(at => new Site(at, at == "home" ? ["field", "well"] : ["home"], [.. ways.Where(w => w.At == at).Select(w => $"{w.What}-1")]))], Retention: 5_000));
                int map = 0; foreach (var (to, far) in new[] { ("well", 4), ("field", 6) }) { game.ReviseHabitat(new(++map, "connect", "home", to, far)); game.ReviseHabitat(new(++map, "connect", to, "home", far)); }
                string[] people = [.. Enumerable.Range(0, 12).Select(i => $"p{i:00}")];
                foreach (string who in people) { game.BindActor(new(who, who, "person")); foreach (var w in ways) game.AddNeed(new(who, w.Need, dice.Next(120, 200) * room)); game.EnrollActor(new(who, "home") { Discretionary = new(true, SocialWeight: 50, GatheringWeight: 0, SelfMaintenanceWeight: 0, DwellTicks: 6) { CompanyWeight = weight } }); }
                for (int i = 0; i < 12; i++) game.RecordSocial(new($"b{i}", 0, people[i], "bond", people[i ^ 1]) { Affinity = 40 });
                long batch = 0; Dictionary<string, Mind> before = [];
                for (long t = 1; t <= 1_500; t++)
                {
                    game.AdvanceAutonomy(new(t, 512, ++batch));
                    var now = people.ToDictionary(who => who, who => game.ReadAutonomy(new(who)).Actor!, StringComparer.Ordinal);
                    string? Way(string who) => now[who].Step is { ActionId: null } step ? $"{now[who].Place}>{step.Destination}@{step.DueTick}" : null;
                    foreach (string who in people)
                    {
                        if (now[who].Discretionary?.Active is { Kind: "goAlong" } active && active.PeerActorId != people[Array.IndexOf(people, who) ^ 1]) strangers++;
                        if (Way(who) is not { } way || before.GetValueOrDefault(who)?.Step?.Token == now[who].Step!.Token) continue;
                        string friend = people[Array.IndexOf(people, who) ^ 1]; trips++;
                        bool same = Way(friend) == way; if (same) friends++;
                        // Whoever is in front was at the same place too, so it doesn't matter who of the two that is.
                        if (same || now[friend].Place == now[who].Place && now[friend].Step == null) could++;
                        others += people.Count(o => o != who && o != friend && Way(o) == way);
                    }
                    before = now;
                    hungry += people.Count(who => game.ReadBehavior(new(who)).Levels!.Any(n => n.Level == 0));
                }
            }
            string what = $"{name}, {weight}: {trips} ways, with the friend {friends * 100 / trips} %, of those possible {friends * 100 / Math.Max(1, could)} %, with each of the others {others * 1000 / trips / 10} per thousand, along with others {strangers}, hungry {hungry}";
            Require(strangers == 0 && hungry == 0 && others * 20 / 10 <= trips && (weight == null ? friends * 20 <= trips : name == "quiet" ? friends * 2 >= trips : friends * 4 >= could), what);
        }
    }

    /// <summary>Whoever and whatever a scene needs. Roads go both ways. At each place there's something to play with, which nobody needs unless they've promised to.</summary>
    private sealed class Town : IDisposable
    {
        internal readonly EngineSession Game;
        internal readonly List<string> Seen = [];
        internal readonly Dictionary<string, int> Late = [];
        internal int Events;
        private readonly HostManifest manifest; private readonly string slot; private readonly bool host; private readonly List<string> people = []; private long batch; private int map;
        internal long Now => Game.ReadAutonomy(new()).Tick;

        internal Town(string slot, (string A, string B, int Ticks)[] roads, bool host = false, int plays = 1, params string[] more)
        {
            (this.slot, this.host) = (slot, host);
            manifest = new(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social", .. more]) { Judgment = "exact" };
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("fun", 100, 0)); Game.DefineNeed(new("water", 100, 1)); Game.DefineResource(new("toy", 100_000)); Game.DefineAction(new("play", 1, "toy", 1, plays, [new("fun", 1)]));
            string[] places = [.. roads.SelectMany(r => new[] { r.A, r.B }).Distinct().Order(StringComparer.Ordinal)];
            foreach (string place in places) Game.SupplyTarget(new("toy-" + place, "toy", 90_000, 1));
            Game.SetupAutonomy(new([.. places.Select(p => new Site(p, [.. roads.Where(r => r.A == p || r.B == p).Select(r => r.A == p ? r.B : r.A).Order(StringComparer.Ordinal)], ["toy-" + p]))], Retention: 5_000, Execution: host ? "host" : "sim"));
            foreach (var (a, b, ticks) in roads) { Road(a, b, ticks); Road(b, a, ticks); }
        }

        internal void Road(string from, string to, int ticks) => Game.ReviseHabitat(new(++map, "connect", from, to, ticks));
        internal void Close(string from, string to) => Game.ReviseHabitat(new(++map, "disconnect", from, to));
        internal void Person(string who, string home, DiscretionaryPolicy? free = null, int importance = 0)
        {
            Game.BindActor(new(who, who, "person", Capabilities: ["witness"])); Game.AddNeed(new(who, "fun", 100)); Game.EnrollActor(new(who, home, Importance: importance) { Discretionary = free });
            people.Add(who);
        }
        internal static DiscretionaryPolicy Free(int stays = 2, int? along = null, int visits = 0, int gathers = 0, bool explores = false, int rests = 4) =>
            new(true, rests, stays, visits, gathers, 0, AllowExplore: explores) { CompanyWeight = along };
        internal void Likes(string who, string other, int much) => Require(Game.RecordSocial(new($"{who}-{other}-{Now}", Now, who, "bond", other) { Affinity = much }), "Setup: who likes whom.");
        internal void Promises(string who, string place, int start, int end) => Require(Game.SetCommitment(new(who, $"{place}-{start}", "guild", 1, "play", start, end, 50, "toy-" + place)), "Setup: a promise.");
        internal Mind Of(string who) => Game.ReadAutonomy(new(who)).Actor!;
        internal string At(string who) => Of(who) is { Step: { ActionId: null } step } mind && step.Destination != mind.Place ? $"{mind.Place}>{step.Destination}" : Of(who).Place;
        internal Town To(long until)
        {
            while (Now < until)
            {
                long t = Now + 1;
                for (AdvanceResult moved; ;) { moved = Game.AdvanceAutonomy(new(t, 512, ++batch)); Events += moved.Events.Length; if (moved.CaughtUp || host) break; }
                if (host) foreach (string who in people) if (Of(who) is { Waiting: true, Step: { } step } && Now >= step.DueTick + (step.ActionId == null ? Late.GetValueOrDefault(who) : 0)) Game.RespondAutonomy(new(who, step.Token, true) { Work = step.Work is { } w ? new(w.OrderId, w.SubjectId, w.Quantity, w.Output, Of(who).Place, "guild") : null });
                Seen.Add($"{t} " + string.Join(" ", people.Select(At)));
            }
            return this;
        }
        /// <summary>In how many ticks two of them were on the same way.</summary>
        internal int Together(string one, string other, string way) => Seen.Count(row => row.Split(' ')[1 + people.IndexOf(one)] == way && row.Split(' ')[1 + people.IndexOf(other)] == way);
        /// <summary>Saves, closes and opens it again.</summary>
        internal EngineSession Again() { Game.Save(); Game.Dispose(); return EngineSession.Connect(manifest, slot); }
        public void Dispose() => Game.Dispose();
    }

    // Two are at the square until the same tick, because one visits somebody there and the other one came along. Then they go home together, whatever their names are. So do three in a row.
    private static void WhateverTheirNames(string directory)
    {
        string? first = null;
        foreach (var (front, along, last) in new[] { ("ada", "zoe", "cleo"), ("zoe", "ada", "cleo"), ("mia", "zoe", "abe"), ("mia", "abe", "zoe"), ("zoe", "mia", "abe"), ("abe", "mia", "zoe") })
        {
            using var town = new Town(Path.Combine(directory, $"names-{front}-{along}-{last}.sim"), [("home", "square", 2)]);
            town.Person("host", "square"); town.Person(front, "home", Town.Free(4, visits: 100, rests: 8)); town.Person(along, "home", Town.Free(4, along: 100)); town.Person(last, "home", Town.Free(4, along: 100));
            town.Likes(front, "host", 90); town.Likes(along, front, 60); town.Likes(last, along, 60);
            town.Promises(front, "square", 1, 12);
            town.To(120);
            int there = town.Together(front, along, "home>square"), back = town.Together(front, along, "square>home"), all = town.Together(front, last, "square>home");
            string ways = string.Join(", ", town.Seen); first ??= ways;
            Require(there >= 10 && back == there && all == town.Together(front, last, "home>square") && all >= 10 && ways == first, $"{front}, {along} and {last}: {there} ticks there together, {back} back, {all} with all three. {ways}");
        }
    }

    // Two leave in the same tick for different places. Whoever has nothing to do goes with the one they like better, whatever they're called.
    private static void FirstOneThenTheOther(string directory)
    {
        foreach (string idle in new[] { "aaa", "ben", "zoe" }) foreach (var (best, other) in new[] { ("mia", "ada"), ("ada", "mia") })
        {
            using var town = new Town(Path.Combine(directory, $"both-{idle}-{best}.sim"), [("home", "well", 4), ("home", "hill", 4)]);
            town.Person("ada", "home"); town.Person("mia", "home"); town.Person(idle, "home", Town.Free(along: 100));
            town.Likes(idle, best, 90); town.Likes(idle, other, 5);
            foreach (string who in new[] { idle, "ada", "mia" }) { town.Promises(who, "well", 1, 40); town.Promises(who, "hill", 41, 80); }
            town.Promises("ada", "well", 120, 124); town.Promises("mia", "hill", 120, 124);
            town.To(130); if (Environment.GetEnvironmentVariable("SHOW") != null) Console.WriteLine(string.Join(", ", town.Seen) + Text(town.Of("ada")));
            Require(town.Together(idle, best, best == "ada" ? "home>well" : "home>hill") >= 4 && town.Seen.Skip(100).All(row => row.Split(' ') is var at && at[3] is not ("home>well" or "home>hill") || at[3] == at[best == "ada" ? 1 : 2]), $"{idle} likes {best} better: {string.Join(", ", town.Seen.Skip(110))}");
        }
    }

    // Somebody is late. The one in front waits, and then does what they wanted to do anyway. Whoever goes along with somebody themselves doesn't wait for a third one.
    private static void WhatTheyWanted(string directory)
    {
        foreach (int late in new[] { 0, 1, 3 })
        {
            using var town = new Town(Path.Combine(directory, $"wanted-{late}.sim"), [("home", "well", 3), ("well", "hill", 3)], host: true);
            town.Person("ada", "home", Town.Free(4, explores: true, rests: 2)); town.Person("ben", "home", Town.Free(6, along: 100));
            town.Likes("ben", "ada", 60); town.Late["ben"] = late; town.Promises("ada", "well", 1, 9);
            town.To(40);
            Require(town.Seen.Any(row => row.Split(' ')[1] == "hill"), $"Ben is {late} late, and Ada wants to see the hill: {string.Join(", ", town.Seen)}");
        }
        foreach (int late in new[] { 0, 1, 2 })
        {
            using var town = new Town(Path.Combine(directory, $"three-{late}.sim"), [("home", "well", 3), ("well", "lake", 3)], host: true);
            foreach (string who in new[] { "ada", "ben", "cleo" }) town.Person(who, "home", who == "ada" ? null : Town.Free(4, along: 100));
            foreach (string who in new[] { "ada", "ben", "cleo" }) { town.Promises(who, "well", 1, 9); town.Promises(who, "lake", 10, 20); }
            town.Likes("ben", "ada", 60); town.Likes("cleo", "ben", 60); town.Promises("ada", "lake", 60, 80);
            town.To(50).Late["cleo"] = late;
            town.To(75);
            Require(town.Seen.Skip(50).Any(row => row.Split(' ') is [_, "lake", "lake", ..]), $"Cleo is {late} late, and Ben stays with Ada: {string.Join(", ", town.Seen.Skip(50))}");
        }
    }

    // Ada works at the square, sits there for a long time or waits for Cleo herself. Ben stays until she's done, although two ticks are enough for him, and they go home together. When she lies down for a nap, he only stays for as long as he always does.
    private static void WhileTheyreBusy(string directory)
    {
        foreach (string what in new[] { "work", "visit", "waits", "nap" })
        {
            using var town = new Town(Path.Combine(directory, $"busy-{what}.sim"), [("home", "square", 2)], host: what is "work" or "waits");
            town.Person("ada", "home", Town.Free(what is "visit" or "waits" ? 9 : 2, visits: what == "visit" ? 100 : 0)); town.Person("ben", "home", Town.Free(2, along: 100)); town.Person("host", "square"); town.Person("cleo", "home", Town.Free(2, along: 100));
            town.Likes("ben", "ada", 60); if (what == "visit") town.Likes("ada", "host", 90);
            town.Promises("ada", "square", 1, 8);
            town.To(20);
            if (what == "work") { town.Game.DefineProcedure(new("mending", 1, [new("sew", "torn", "whole", 10)])); town.Game.ReportFacility(new("ada", "square", "guild", 1, town.Now, true, true, [])); Require(town.Game.OpenOrder(new("coat", "ada", "coat", 1, "torn", "mending", 1, "whole", "square", "guild", 900, Importance: 30)), "Setup: an order."); }
            if (what == "waits") { town.Likes("cleo", "ada", 60); town.Late["cleo"] = 6; town.Promises("ada", "square", 40, 50); }
            if (what == "nap") { town.Game.AddNeed(new("ada", "water", 50)); town.Game.DefineSustainedActivity(new("nap", 1, "square", 1, 8, 8, [new("water", 9)], StopThreshold: 100)); town.Promises("ada", "square", 40, 50); }
            town.To(70);
            string all = string.Join(", ", town.Seen.Skip(20));
            int there = town.Together("ada", "ben", "home>square"), back = town.Together("ada", "ben", "square>home"), stays = town.Seen.Skip(20).Count(row => row.Split(' ') is var at && at[1] == "square" && at[2] == "square"), alone = town.Seen.Skip(20).Count(row => row.Split(' ') is var at && (at[1] == "square>home") != (at[2] == "square>home"));
            Require(there > 2 && back > 1 && (what == "nap" ? alone > 0 && stays < 4 : alone == 0 && stays > 6), $"{what}: {there} ticks there together, {back} back, {alone} alone, {stays} both at the square. {all}");
        }
    }

    // Ben doesn't follow Ada to where it burns. If the road closes while they're on it, they're both still at home, and the world can be saved and opened again.
    private static void WhereTheyDontGo(string directory)
    {
        foreach (bool burns in new[] { false, true })
        {
            using var v = new Village(Path.Combine(directory, $"fire-{burns}.sim"));
            v.To(24);
            if (burns) Require(v.Game.ReportHazard(new("fire", "site", 1, "fire", v.Now, 1, "watch", ["well"])), "Setup: a fire.");
            int before = v.Seen.Count; v.To(60);
            var ways = v.Seen.Skip(before).Select(row => row.Split(' ')).Where(at => at[1].StartsWith("home>well", StringComparison.Ordinal)).ToArray();
            Require(ways.Length > 0 && ways.All(at => (at[2] == at[1]) != burns), $"A fire {burns}: {string.Join(", ", v.Seen.Skip(before))}");
        }
        using var town = new Town(Path.Combine(directory, "closed.sim"), [("home", "well", 4)]);
        town.Person("ada", "home"); town.Person("ben", "home", Town.Free(along: 100)); town.Likes("ben", "ada", 60);
        town.Promises("ada", "well", 1, 12); town.To(30); town.Promises("ada", "well", 40, 50);
        while (town.At("ben") != "home>well" && town.Now < 50) town.To(town.Now + 1);
        town.Close("home", "well"); town.To(town.Now + 6);
        string seen = $"{town.At("ada")} {town.At("ben")} {Text(town.Game.DiscretionaryStatus(new("ben")).Actors.Single())}";
        Require(town.At("ada") == "home" && town.At("ben") == "home" && town.Game.DiscretionaryStatus(new("ben")).Actors.Single() is { Active: null, Preferences: [{ Kind: "peer", Key: "ada", Wins: 1, Losses: 1 }] }, seen);
        using var again = town.Again();
        Require($"{again.ReadAutonomy(new("ada")).Actor!.Place} {again.ReadAutonomy(new("ben")).Actor!.Place} {Text(again.DiscretionaryStatus(new("ben")).Actors.Single())}" == seen, "The same after opening it again.");
    }

    // There's one left of something, and both have promised to use it, need it or have an order for which they need it. Whoever is more important gets it, whether they like company or not.
    private static void TheirTurn(string directory)
    {
        foreach (string why in new[] { "promise", "need", "order" }) foreach (int? along in new int?[] { null, 100 }) foreach (var (first, other) in new[] { ("ada", "zoe"), ("zoe", "ada") })
        {
            using var town = new Town(Path.Combine(directory, $"turn-{why}-{first}-{along}.sim"), [("home", "well", 4)], host: why == "order");
            town.Game.DefineResource(new("cup", 1_000)); town.Game.DefineAction(new("drink", 1, "cup", 1, 1, [new("water", 20)]));
            town.Game.SupplyTarget(new("last", "cup", 1, 1)); town.Game.ReviseHabitat(new(3, "attach", "home", "last"));
            if (why == "order") town.Game.DefineProcedure(new("filling", 1, [new("fill", "empty", "full", 2, Resource: "cup", Units: 1)]));
            town.Person(first, "home", Town.Free(along: along), importance: 50); town.Person(other, "home");
            foreach (string who in new[] { first, other })
            {
                town.Game.AddNeed(new(who, "water", why == "need" ? 78 : 100));
                if (why == "promise") Require(town.Game.SetCommitment(new(who, "last", "guild", 1, "drink", 10, 12, 50, "last")), "Setup: a promise.");
                if (why == "order") { town.Game.ReportFacility(new(who, "home", "guild", 1, town.Now, true, true, [], ["cup"])); Require(town.Game.OpenOrder(new("jug-" + who, who, "jug-" + who, 1, "empty", "filling", 1, "full", "home", "guild", 900, Importance: 30)), "Setup: an order."); }
            }
            town.To(20);
            string got = why == "order" ? $"{town.Game.OrderStatus(new("jug-" + first)).Status} {town.Game.OrderStatus(new("jug-" + other)).Status}" : string.Join(" ", new[] { first, other }.Select(who => town.Of(who).Experience.Any(e => e.ActionId == "drink")));
            Require(got == (why == "order" ? "delivered blocked" : "True False"), $"{first} is more important, {why}, company {along}: {got}");
        }
    }

    // There's only one left of something that two people want: a cup that they'd like to drink in their free time, or an order that somebody has to do. The more important one gets it, whoever of them likes company, and whatever they're called.
    private static void TheLastOne(string directory)
    {
        foreach (string what in new[] { "cup", "order" }) foreach (var (first, other) in new[] { ("ada", "zoe"), ("zoe", "ada") }) foreach (int? mine in new int?[] { null, 100 }) foreach (int? theirs in new int?[] { null, 100 })
        {
            using var town = new Town(Path.Combine(directory, $"{what}-{first}-{mine}-{theirs}.sim"), [("home", "well", 4)], host: what == "order");
            town.Game.DefineResource(new("cup", 1_000)); town.Game.DefineAction(new("drink", 1, "cup", 1, 1, [new("water", 20)]) { Discretionary = true }); town.Game.SupplyTarget(new("last", "cup", 1, 1));
            foreach (var (who, along) in new[] { (other, theirs), (first, mine) })
            {
                town.Person(who, "home", new(true, 0, 2, 0, 0, 100) { CompanyWeight = along }, importance: who == first ? 50 : 0); town.Game.AddNeed(new(who, "water", 100));
                if (what == "order") town.Game.ReportFacility(new(who, "home", "guild", 1, town.Now, true, true, []));
            }
            if (what == "order") town.Game.DefineProcedure(new("filling", 1, [new("fill", "empty", "full", 2)]));
            town.To(5); if (what == "cup") town.Game.ReviseHabitat(new(3, "attach", "home", "last"));
            else Require(town.Game.PostShortageOrder(new("ticket", "jug", "jug", 1, "empty", "filling", 1, "full", "home", "guild", 60, Importance: 60, ShortageTargetId: "last", ShortageThreshold: 5)), "Setup: an order.");
            var got = new HashSet<string>(StringComparer.Ordinal);
            while (town.Now < 40) { town.To(town.Now + 1); foreach (string who in new[] { first, other }) if (town.Of(who).Step is { ActionId: "drink" } or { Work: not null }) got.Add(who); }
            Require(got.SetEquals([first]), $"{first} is more important, {what}, company {mine} and {theirs}: {string.Join(" ", got)}");
        }
    }

    // One of two who want the last cup is on a visit. They want it because they've promised to drink it or because they're thirsty, so the visit doesn't matter.
    private static void FriendsGoFirst(string directory)
    {
        // a is the most important one, then b, then c. Everybody wants the last cup in their free time, and whoever likes company lets those they like go first.
        // Of several friends, the most important one goes first (1). Somebody without company lets nobody go first (2, 3). Of those who wait for each other it's the most important one, whoever of them was asked first (4). Nobody waits for a friend who's somewhere else.
        foreach (var (likes, without, gets, away) in new[] { ("a>b a>c", "", 'b'), ("a>c a>b", "", 'b'), ("a>c c>b", "c", 'c'), ("a>b", "b", 'b'), ("a>c b>c c>b", "", 'b'), ("a>b b>c", "", 'c'), ("", "a", 'a'), ("", "b", 'a'), ("", "a b", 'a') }.Select(c => (c.Item1, c.Item2, c.Item3, "")).Append(("a>b b>c", "", 'a', "b")))
            foreach (string[] names in new[] { new[] { "ada", "mia", "zoe" }, ["ada", "zoe", "mia"], ["mia", "ada", "zoe"], ["mia", "zoe", "ada"], ["zoe", "ada", "mia"], ["zoe", "mia", "ada"] }) foreach (string[] others in new[] { [], new[] { "bob", "kim", "yan" } })
            {
                string slot = $"first-{others.Length}-{away}-{likes.Replace('>', '-').Replace(' ', '_')}-{without.Replace(' ', '_')}-{string.Join("-", names)}.sim";
                string Name(char who) => names[who - 'a'];
                using var town = new Town(Path.Combine(directory, slot), [("home", "well", 4)]);
                town.Game.DefineResource(new("cup", 1_000)); town.Game.DefineAction(new("drink", 1, "cup", 1, 1, [new("water", 20)]) { Discretionary = true }); town.Game.SupplyTarget(new("last", "cup", 1, 1));
                foreach (string who in names.Order(StringComparer.Ordinal))
                {
                    char part = (char)('a' + Array.IndexOf(names, who));
                    town.Person(who, away.Contains(part) ? "well" : "home", new(true, 0, 2, 0, 0, 100) { CompanyWeight = without.Contains(part) ? null : 100 }, importance: 100 - 40 * (part - 'a')); town.Game.AddNeed(new(who, "water", 100));
                }
                // Others who are there, like nobody and don't drink change nothing.
                foreach (string who in others) town.Person(who, "home", new(true, 0, 2, 0, 0, 100) { CompanyWeight = 100 });
                foreach (string pair in likes.Split(' ', StringSplitOptions.RemoveEmptyEntries)) town.Likes(Name(pair[0]), Name(pair[2]), 60);
                town.To(5); town.Game.ReviseHabitat(new(3, "attach", "home", "last"));
                var got = new List<string>();
                while (town.Now < 40) { town.To(town.Now + 1); got.AddRange(names.Where(who => town.Of(who).Step is { ActionId: "drink" } && !got.Contains(who))); }
                Require(got.SequenceEqual([Name(gets)]), $"{likes}, without company {without}, away {away}, {string.Join(" ", names)} and {others.Length} others: {string.Join(" ", got)} instead of {Name(gets)}");
            }
    }

    // Somebody lets those they like go first, the most important one before the others, and so on. In a ring in which everybody waits for each other, the most important one goes first. This goes through random crowds and says each time who has to be next.
    private static void WhoTheyWaitFor(string directory)
    {
        int asked = 0, few = 0, rings = 0;
        for (int seed = 0; seed < 200; seed++)
        {
            var dice = new Random(seed); int many = dice.Next(3, 13); double share = dice.Next(1, 4) / (double)many;
            using var game = EngineSession.Connect(new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]) { Judgment = "exact" }, Path.Combine(directory, $"wait-{seed}.sim"));
            game.DefineNeed(new("fun", 100, 0)); game.SetupAutonomy(new([new("home", ["yard"], []), new("yard", ["home"], [])], Retention: 5_000));
            string[] who = [.. Enumerable.Range(0, many).Select(i => $"p{dice.Next(1_000):000}-{i}").Order(StringComparer.Ordinal)];
            var alone = who.Where(_ => dice.Next(6) == 0).ToHashSet(StringComparer.Ordinal); var likes = who.ToDictionary(a => a, a => who.Where(b => a != b && dice.NextDouble() < share).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
            foreach (string p in who) { game.BindActor(new(p, p, "person")); game.AddNeed(new(p, "fun", 100)); game.EnrollActor(new(p, dice.Next(8) == 0 ? "yard" : "home", Importance: dice.Next(3) * 20) { Discretionary = new(true, SocialWeight: 1, GatheringWeight: 0, SelfMaintenanceWeight: 0, DwellTicks: dice.Next(1, 4)) { CompanyWeight = alone.Contains(p) ? null : 100 } }); }
            foreach (string a in who) foreach (string b in likes[a]) game.RecordSocial(new($"{a}-{b}", 0, a, "bond", b) { Affinity = 60 });
            for (int i = 1, now = 0; now < 12; i++)
            {
                var minds = who.Select(p => game.ReadAutonomy(new(p)).Actor!).Where(m => !m.Waiting).ToArray();
                var first = minds.OrderBy(m => m.Due).ThenBy(m => m.Step != null ? 0 : m.Priority < 0 ? 2 : 1).ThenByDescending(m => m.Priority).ThenBy(m => m.Profile.ActorId, StringComparer.Ordinal).First();
                string? next = null;
                if (first.Step == null && first.Priority < 0 && first.Due == now)
                {
                    string[] here = [.. minds.Where(m => m.Step == null && m.Priority < 0 && m.Due == now && m.Place == first.Place).OrderByDescending(m => m.Priority).ThenBy(m => m.Profile.ActorId, StringComparer.Ordinal).Select(m => m.Profile.ActorId)];
                    string[] For(string p) => alone.Contains(p) ? [] : [.. here.Where(likes[p].Contains)];
                    HashSet<string> All(string p) { var all = new HashSet<string>(StringComparer.Ordinal) { p }; var ask = new Stack<string>(all); while (ask.TryPop(out var at)) foreach (string f in For(at)) if (all.Add(f)) ask.Push(f); return all; }
                    var been = new HashSet<string>(StringComparer.Ordinal);
                    string? Go(string p)
                    {
                        been.Add(p); foreach (string f in For(p)) if (!been.Contains(f) && Go(f) is { } found) return found;
                        var ring = All(p); return ring.All(o => All(o).Contains(p)) ? here.First(ring.Contains) : null;
                    }
                    next = Go(first.Profile.ActorId); asked++; if (For(first.Profile.ActorId).Length is > 0 and < 3 && here.Length > 5) few++; if (All(next!).Count > 1) rings++;
                }
                var turns = minds.ToDictionary(m => m.Profile.ActorId, m => m.Turns, StringComparer.Ordinal); bool done = game.AdvanceAutonomy(new(now, 1, i)).CaughtUp;
                string went = string.Join(" ", who.Where(p => turns.TryGetValue(p, out var before) && game.ReadAutonomy(new(p)).Actor!.Turns != before));
                Require(next == null || went == next, $"Crowd {seed}, tick {now}: {first.Profile.ActorId} is asked, {next} has to be next, and it's {went}."); if (done) now++;
            }
        }
        Require(asked > 1_000 && few > 100 && rings > 100, $"Setup: {asked} times somebody was asked, {few} times with few friends in a crowd, and {rings} times there was a ring.");
    }

    // Whom somebody likes is kept for a tick. It has to be right again as soon as something happens between two people, when they've spent time together, when liking fades, and when a group turns against somebody.
    private static void WhomTheyLike(string directory)
    {
        using var game = EngineSession.Connect(new(1, "camp", ["actorIds"], ["identity", "social"]) { Judgment = "exact" }, Path.Combine(directory, "whom.sim"));
        foreach (string who in new[] { "ada", "ben", "cleo", "dora" }) game.BindActor(new(who, who, "person"));
        var social = (Social)typeof(EngineSession).GetField("social", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(game)!;
        void Liked(string by, long at, string whom) => Require(string.Join(" ", social.LikedBy(by, at)) == whom, $"{by} likes {string.Join(" ", social.LikedBy(by, at))} at {at}, not {whom}");
        Require(game.SetRelationRules(new(1) { Fade = 40, Together = new(10, 2, 60) }), "Setup: rules.");
        Liked("ada", 0, ""); game.RecordSocial(new("b1", 0, "ada", "bond", "ben") { Affinity = 10 }); Liked("ada", 0, "ben"); Liked("ben", 0, "");
        game.RecordSocial(new("b2", 0, "ada", "bond", "cleo") { Affinity = 20 }); Liked("ada", 0, "ben cleo"); Liked("dora", 0, "");
        game.RecordTogether(new(["ada", "dora"])); Liked("dora", 0, "ada"); Liked("ada", 0, "ben cleo dora");
        Liked("ada", 500, "cleo"); Liked("ada", 2_000, "");
        int turned = 0; social.NormImpact = (who, other) => (0, other == "ben" ? turned : 0, false);
        Liked("ada", 0, "ben cleo dora"); turned = 50; Liked("ada", 0, "cleo dora"); turned = 0; Liked("ada", 0, "ben cleo dora");
    }

    // Twelve people stand around and tell each other what they've seen. Whoever likes company decides later in a tick, but hears no more and no less than before, and gets around to everybody.
    private static void WhatTheyHear(string directory)
    {
        string? before = null;
        foreach (int? along in new int?[] { null, 100 })
        {
            using var town = new Town(Path.Combine(directory, $"hear-{along}.sim"), [("home", "well", 4)]);
            string[] people = [.. Enumerable.Range(0, 12).Select(i => $"p{i:00}")];
            foreach (string who in people)
            {
                town.Person(who, "home", Town.Free(along: along)); Require(town.Game.RecordSocial(new("talk-" + who, 0, who, "talk", Value: "on")), "Setup: they talk.");
                for (int i = 0; i < 2; i++) Require(town.Game.RecordSocial(new($"saw-{who}-{i}", 0, who, "see", Subject: $"{who}-{i}", Predicate: "bird", Value: "there")), "Setup: what they've seen.");
            }
            var heard = new List<string>(); var last = people.ToDictionary(who => who, _ => 2);
            while (town.Now < 400)
            {
                town.To(town.Now + 1);
                foreach (string who in people)
                {
                    int now = town.Game.ReadSocial(new(who)).Reports.Length; Require(now - last[who] is 0 or 1, $"{who} hears {now - last[who]} things in tick {town.Now}, company {along}."); last[who] = now;
                }
                heard.Add(string.Join(" ", last.Values));
            }
            Require(last.Values.All(n => n == 24), $"Company {along}, in the end they've heard {heard[^1]}.");
            string all = string.Join("\n", heard); before ??= all; Require(all == before, "They hear it at another time than without company.");
        }
    }

    // Tess has found out how to work the clay, and Pia is there with nothing to do. She learns it from Tess once, and that's how she remembers it, also if Tess leaves in the same tick.
    private static void WhatTheyLearn(string directory)
    {
        foreach (var (there, leaves) in new[] { (false, false), (true, false), (true, true) }) foreach (int? along in new int?[] { null, 100 }) foreach (var (tess, pia) in new[] { ("tess", "pia"), ("pia", "tess") })
        {
            using var game = EngineSession.Connect(new(1, "pit", ["actorIds", "opportunities", "actionOutcomes", "witnesses"], ["identity", "behavior", "social", "memory"]) { Judgment = "exact" }, Path.Combine(directory, $"learn-{there}-{leaves}-{along}-{tess}.sim"));
            game.DefineNeed(new("use", 100, 0)); game.DefineResource(new("clay", 100_000)); game.DefineResource(new("toy", 100_000)); game.DefineAction(new("dig", 1, "clay", 1, 1, [new("use", 1)])); game.DefineAction(new("play", 1, "toy", 1, 1, [new("use", 1)]));
            game.SupplyTarget(new("pit", "clay", 90_000, 1)); game.SupplyTarget(new("toy", "toy", 90_000, 1));
            game.SetupAutonomy(new([new("home", ["yard"], []), new("yard", ["home"], ["pit", "toy"])], [new TrialLaw("clay", 37, 1)], Retention: 5_000)); game.ReviseHabitat(new(1, "connect", "home", "yard", 30)); game.ReviseHabitat(new(2, "connect", "yard", "home", 30));
            void Person(string who, string place, int importance, DiscretionaryPolicy? free) { game.BindActor(new(who, who, "person", Capabilities: ["witness"])); game.AddNeed(new(who, "use", 100)); game.EnrollActor(new(who, place, Importance: importance) { Discretionary = free }); }
            Person(tess, leaves ? "home" : "yard", 0, null); Person("zz", "home", 0, Town.Free(along: along));
            long now = 0, batch = 0; void To(long until) { while (now < until) { now++; while (!game.AdvanceAutonomy(new(now, 512, ++batch)).CaughtUp) { } } }
            game.SetCommitment(new(tess, "dig", "guild", 1, "dig", 1, 40, 50, "pit"));
            // If she leaves, that's as soon as she's done, in the same tick. Before she sets off, Pia comes in.
            if (leaves) while (game.ReadAutonomy(new(tess)).Actor is not { Step: null, Techniques: [{ Setting: 37 }] }) if (game.AdvanceAutonomy(new(now + 1, 1, ++batch)).CaughtUp) now++;
            if (!leaves) To(40); Require(game.ReadAutonomy(new(tess)).Actor!.Techniques.Single().Setting == 37, "Setup: she finds it out.");
            // If she's in the yard from the start, she has nothing to do right away, and that's when she sees Tess for the first time.
            Person(pia, there ? "yard" : "home", 50, Town.Free()); if (!there) game.SetCommitment(new(pia, "come", "guild", 1, "play", 41, 90, 50, "toy"));
            // Pia comes to the yard in tick 71 and is done in tick 72. That's when she has nothing to do.
            long done = now; if (leaves) { To(now + 2); Require(game.ReadAutonomy(new(tess)).Actor is { Step: { Destination: "home" } step } && step.DueTick == done + 31, $"Setup: she goes home right away. {done} {Text(game.ReadAutonomy(new(tess)).Actor!.Step)}"); }
            To(200);
            var mind = game.ReadAutonomy(new(pia)).Actor!; var lessons = game.Recall(pia, 256).Where(r => r.Kind == "lesson").ToArray();
            Require(lessons.Length == 1 && mind.Techniques.SingleOrDefault() is { Setting: 37 } known && known.Teacher == tess && known.LearnedAt == lessons[0].Tick && (!leaves || known.LearnedAt == done + 1), $"Pia there {there}, Tess leaves {leaves}, company {along}, {pia} remembers {lessons.Length} lessons and knows {Text(mind.Techniques)}. {Text(lessons)}");
        }
    }

    // Ada has only found out so far that she has nothing to do, and the tick isn't over. Then the game gives both of them the same to do. She's more important, so she still goes first.
    private static void SomethingToDoAfterAll(string directory)
    {
        foreach (string what in new[] { "promise", "need" }) foreach (int? along in new int?[] { null, 100 }) foreach (bool reopen in new[] { false, true }) foreach (var (first, other) in new[] { ("ada", "zoe"), ("zoe", "ada") })
        {
            string slot = Path.Combine(directory, $"after-{what}-{along}-{reopen}-{first}.sim"); var manifest = new HostManifest(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]) { Judgment = "exact" }; var game = EngineSession.Connect(manifest, slot);
            game.DefineNeed(new("water", 100, 0)); game.DefineResource(new("cup", 1_000)); game.DefineAction(new("drink", 1, "cup", 1, 1, [new("water", 20)])); game.SupplyTarget(new("last", "cup", 1, 1)); game.SetupAutonomy(new([new("home", [], ["last"])]));
            foreach (string who in new[] { other, first }) { game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "water", 100)); game.EnrollActor(new(who, "home", Importance: who == first ? 50 : 0) { Discretionary = who == first ? Town.Free(along: along) : null }); }
            void Give() { foreach (string who in new[] { other, first }) if (what == "need") game.ReportNeedDelta(new("town", "thirst-" + who, who, "water", -80, 0, "test", "test")); else game.SetCommitment(new(who, "sip", "guild", 1, "drink", 0, 3, 50, "last")); }
            game.AdvanceAutonomy(new(0, 1, 1)); if (reopen) { game.Save(); game.Dispose(); game = EngineSession.Connect(manifest, slot); }
            Require(along == null || game.ReadAutonomy(new(first)).Actor!.Priority < 0, "Setup: she's been put back."); Give(); for (int i = 2; !game.AdvanceAutonomy(new(9, 1, i)).CaughtUp; i++) { }
            string got = string.Join(" ", new[] { first, other }.Where(who => game.ReadAutonomy(new(who)).Actor!.Experience.Any(e => e.ActionId == "drink"))); Require(got == first, $"{first} is more important, {what}, company {along}, opened again {reopen}: {got}"); game.Dispose();
        }
    }

    // Whatever gets somebody up who'd have decided later also puts them back in the usual order if they've only been put back so far.
    private static void WhateverHappens(string directory)
    {
        var all = new (string What, bool Host, Action<EngineSession>? Before, Action<EngineSession, long> Then)[]
        {
            ("promise", false, null, (g, now) => g.SetCommitment(new("ada", "sip", "guild", 1, "play", now, now + 3, 50, "toy"))),
            ("free time", false, null, (g, now) => g.SetDiscretionaryPolicy(new("ada", 1, Town.Free(3, along: 100)))),
            ("fire", false, null, (g, now) => g.ReportHazard(new("fire", "site", 30, "fire", now, 1, "watch", ["home"]))),
            ("fire on the way", false, g => g.SetCommitment(new("ada", "later", "guild", 1, "play", 90, 99, 50)), (g, now) => g.ReportHazard(new("fire", "site", 30, "fire", now, 1, "watch", ["yard"]))),
            ("region", false, g => g.DefineRegion(new("def", 0, "land", SiteIds: ["home"])), (g, now) => g.SetRegionPolicy(new("shut", now, "land", GateTransit: true, AllowNeutralAccess: false, AllowedAffiliations: ["crown"]))),
            ("direction", false, g => g.SetCommitment(new("ada", "later", "guild", 1, "play", 90, 99, 50, "toy")), (g, now) => g.ReportDirection(new("ada", "later", 1, 1, now, 99, "yard", "toy", "scout", "observed"))),
            ("loan", true, null, (g, now) => Require(g.BorrowAsset(new("ball", "tool", "zoe", "zoe", "ada", "home", "lent", now, "home", "good", now + 20, [new("home")], ["zoe"])), "Setup: she borrows it.")),
            ("order", true, g => { g.DefineProcedure(new("filling", 1, [new("fill", "empty", "full", 2)])); g.ReportFacility(new("ada", "home", "guild", 1, 0, true, true, [])); }, (g, now) => g.OpenOrder(new("jug", "ada", "jug", 1, "empty", "filling", 1, "full", "home", "guild", 900, Importance: 30))),
            ("ticket", true, g => { g.DefineProcedure(new("filling", 1, [new("fill", "empty", "full", 2)])); g.ReportFacility(new("ada", "home", "guild", 1, 0, true, true, [])); }, (g, now) => g.PostShortageOrder(new("ticket", "jug", "jug", 1, "empty", "filling", 1, "full", "home", "guild", 60, Importance: 60, ShortageTargetId: "toy", ShortageThreshold: 5)))
        };
        foreach (var (what, host, before, then) in all) foreach (bool reopen in new[] { false, true })
        {
            string slot = Path.Combine(directory, $"happens-{what.Replace(' ', '-')}-{reopen}.sim"); var manifest = new HostManifest(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social", "regions"]) { Judgment = "exact" }; var game = EngineSession.Connect(manifest, slot);
            game.DefineNeed(new("fun", 100, 0)); game.DefineResource(new("toy", 1_000)); game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 1)])); game.SupplyTarget(new("toy", "toy", 1, 1)); game.SetupAutonomy(new([new("home", ["yard"], ["toy"]), new("yard", ["home"], [])], Execution: host ? "host" : "sim"));
            foreach (string who in new[] { "ada", "zoe" }) { game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "fun", 100)); game.EnrollActor(new(who, "home", Importance: who == "ada" ? 50 : 0) { Discretionary = who == "ada" ? Town.Free(along: 100) : null }); }
            before?.Invoke(game); long now = 0; int batch = 0; Mind Ada() => game.ReadAutonomy(new("ada")).Actor!; for (; now < 60 && Ada() is not { Priority: < 0, Turns: > 0 }; ) if (game.AdvanceAutonomy(new(now, 1, ++batch)).CaughtUp) now++;
            if (reopen) { game.Save(); game.Dispose(); game = EngineSession.Connect(manifest, slot); }
            Require(Ada() is { Priority: < 0 } && Ada().Due == now, $"Setup, {what}: she's been put back. {Text(Ada())}"); then(game, now);
            Require(Ada().Priority >= 0 && Ada().Due == now, $"{what}, opened again {reopen}: {Text(Ada())}"); for (int i = 0; !host && !game.AdvanceAutonomy(new(now + 9, 1, ++batch)).CaughtUp; i++) Require(i < 200, $"{what}: it never ends."); game.Dispose();
        }
    }

    // Two who like each other are equally important, and only one of them has something to do. Whoever that is goes, and the other one goes along, whatever they're called.
    private static void WhoGoesFirst(string directory)
    {
        string? before = null;
        foreach (var (busy, free) in new[] { ("ada", "zoe"), ("zoe", "ada") })
        {
            using var town = new Town(Path.Combine(directory, $"who-{busy}.sim"), [("home", "well", 4)]); town.Person(busy, "home", Town.Free(along: 100)); town.Person(free, "home", Town.Free(along: 100)); town.Likes(busy, free, 60); town.Likes(free, busy, 60);
            foreach (int at in new[] { 10, 40, 70 }) town.Promises(busy, "well", at, at + 5); town.To(100); string ways = string.Join(", ", town.Seen); before ??= ways;
            Require(town.Together(busy, free, "home>well") >= 10 && ways == before, $"{busy} has something to do: {ways}");
        }
    }

    // Somebody visits Mia without liking her much. If she leaves in the tick in which the visit is over, they see that and don't start another one, whatever they're called and however important they are.
    private static void WhenTheHostLeaves(string directory)
    {
        int saw = 0, free = 0;
        for (int late = 0; late < 8; late++) for (int stays = 1; stays < 7; stays++)
            foreach (var (visitor, importance) in new[] { ("ada", 0), ("zoe", 0), ("ada", 50), ("zoe", 50) })
            {
                using var town = new Town(Path.Combine(directory, $"host-{late}-{stays}-{visitor}-{importance}.sim"), [("hill", "lake", 3)]);
                town.Person(visitor, "lake", Town.Free(along: 100, visits: 100, stays: stays, rests: 0), importance); town.Person("mia", "lake", Town.Free(along: 100, visits: 100, stays: 5, rests: 0)); town.Person("hal", "hill");
                town.Likes(visitor, "mia", -9); town.Likes("mia", "hal", 90); town.Promises("mia", "hill", 5, 15); town.Promises("mia", "lake", 24 + late, 25 + late);
                for (bool visits = false, there = true; town.Now < 80;)
                {
                    long turns = town.Of(visitor).Turns; town.To(town.Now + 1); bool leaves = there && town.At("mia") == "lake>hill"; var now = town.Of(visitor).Discretionary!.Active;
                    if (visits && leaves && town.Of(visitor).Turns > turns) { saw++; if (town.Of("mia").Discretionary!.Active is { PeerActorId: "hal" }) free++; Require(now == null, $"{visitor}, {importance}, {late}, {stays}: Mia leaves in tick {town.Now}, and they start {Text(now)}."); }
                    (visits, there) = (now is { Kind: "socialVisit", PeerActorId: "mia" }, town.At("mia") == "lake");
                }
            }
        Require(saw >= 8 && free >= 8, $"Setup: {saw} times Mia left just when a visit was over, {free} of them to see Hal.");
    }

    // Mia sets off for something that she has promised. Somebody more important doesn't start a visit to her in the same tick.
    private static void WhenSheHasToGo(string directory)
    {
        foreach (string visitor in new[] { "ada", "zoe" }) foreach (bool goes in new[] { false, true })
        {
            using var town = new Town(Path.Combine(directory, $"go-{visitor}-{goes}.sim"), [("home", "lake", 3)]);
            town.Person(visitor, "home", Town.Free(along: 100, visits: 100, stays: 5, rests: 0), importance: 50); town.Person("mia", "home", Town.Free());
            town.Likes(visitor, "mia", 0); foreach (string who in new[] { visitor, "mia" }) town.Promises(who, "home", 30, 31);
            town.Promises("mia", "lake", 5, 12); if (goes) town.Promises("mia", "lake", 34, 35);
            town.To(31);
            string sees = $"{town.Seen[^1]} {town.Of(visitor).Discretionary!.Active?.PeerActorId}".Trim();
            Require(sees == (goes ? "31 home home>lake" : "31 home home mia"), $"{visitor}, Mia goes {goes}: {sees}");
        }
    }

    private static void WhileVisiting(string directory)
    {
        foreach (string why in new[] { "promise", "thirst" }) foreach (int? along in new int?[] { null, 100 }) foreach (var (visitor, other) in new[] { ("ada", "zoe"), ("zoe", "ada") })
        {
            using var town = new Town(Path.Combine(directory, $"visit-{why}-{visitor}-{along}.sim"), [("home", "well", 4)]);
            town.Game.DefineResource(new("cup", 1_000)); town.Game.DefineAction(new("drink", 1, "cup", 1, 1, [new("water", 40)])); town.Game.SupplyTarget(new("last", "cup", 1, 1)); town.Game.ReviseHabitat(new(3, "attach", "home", "last"));
            town.Person("mia", "home"); town.Person(visitor, "home", Town.Free(20, along: along, visits: 100), importance: 50); town.Person(other, "home"); town.Likes(visitor, "mia", 90);
            foreach (string who in new[] { visitor, other })
            {
                town.Game.AddNeed(new(who, "water", why == "thirst" ? 79 : 100));
                if (why == "promise") Require(town.Game.SetCommitment(new(who, "last", "guild", 1, "drink", 10, 12, 50, "last")), "Setup: a promise.");
            }
            town.To(8); Require(town.Of(visitor).Discretionary!.Active is { Kind: "socialVisit", PeerActorId: "mia" }, $"Setup: {visitor} visits Mia. {Text(town.Of(visitor))}");
            town.To(20);
            string got = string.Join(" ", new[] { visitor, other }.Where(who => town.Of(who).Experience.Any(e => e.ActionId == "drink")));
            Require(got == visitor, $"{visitor} is more important and visits Mia, {why}, company {along}: {got} drinks.");
        }
    }

    // The one in front leaves at 41 for something they've promised for 45. In the same tick the other one has nothing to do any more, likes them and lives somewhere else.
    private static void LeavingEarly(string directory)
    {
        foreach (var (front, idle) in new[] { ("ada", "zoe"), ("zoe", "ada") }) foreach (int? along in new int?[] { null, 0, 100 })
        {
            using var town = new Town(Path.Combine(directory, $"early-{front}-{along}.sim"), [("home", "square", 2), ("square", "hill", 4)]);
            town.Person(front, "square", along == null ? null : Town.Free(along: along)); town.Person(idle, "home", Town.Free(along: 100)); town.Likes(idle, front, 60);
            foreach (string who in new[] { front, idle }) { town.Promises(who, "hill", 1, 20); town.Promises(who, "square", 40, 41); }
            town.Promises(front, "hill", 45, 45 + 1);
            town.To(46);
            Require(town.Together(front, idle, "square>hill") >= 3, $"{front} leaves, company {along}: {string.Join(", ", town.Seen.Skip(36))}");
        }
    }

    // Three are done at the square in the same tick, and each of them lives somewhere else. One likes another one, who likes the third. So the third goes home, and the others go along.
    // Or nobody goes along with anybody they don't like, or two like each other, and the more important one is in front.
    private static void WhoLikesWhom(string directory)
    {
        foreach (string likes in new[] { "a>b b>c", "a>b", "b>c a>c", "a>b b>a", "a>b b>c c>a", "a>b b>a c>a" })
        {
            string? first = null;
            foreach (string[] names in new[] { new[] { "ada", "mia", "zoe" }, ["ada", "zoe", "mia"], ["mia", "ada", "zoe"], ["mia", "zoe", "ada"], ["zoe", "ada", "mia"], ["zoe", "mia", "ada"] })
            {
                using var town = new Town(Path.Combine(directory, $"likes-{likes.Replace('>', '-')}-{string.Join("-", names)}.sim"), [("home", "square", 3), ("lake", "square", 3), ("square", "hill", 3)]);
                for (int i = 0; i < 3; i++) town.Person(names[i], ((string[])["home", "lake", "hill"])[i], Town.Free(along: 100), importance: 30 - 10 * i);
                foreach (string pair in likes.Split(' ')) town.Likes(names[pair[0] - 'a'], names[pair[2] - 'a'], 60);
                foreach (string who in names) town.Promises(who, "square", 30, 34);
                town.To(60);
                string ways = string.Join(", ", town.Seen.Skip(24)); first ??= ways;
                Require(ways == first, $"{likes}, {string.Join(" ", names)}: {ways}\ninstead of {first}");
                string leave = town.Seen.First(row => row.Contains("square>", StringComparison.Ordinal));
                Require(leave[(leave.IndexOf(' ') + 1)..] == likes switch
                {
                    "a>b b>c" or "b>c a>c" => "square>hill square>hill square>hill",
                    "a>b" => "square>lake square>lake square>hill",
                    "a>b b>a" => "square>home square>home square>hill",
                    _ => "square>home square>home square>home"
                }, $"{likes}, {string.Join(" ", names)}: {leave}");
            }
        }
    }

    // Ada wants to go to the hill, where everybody meets, and that's behind the well. Ben comes along and is late at the well. She waits for him there, but not for longer than she'd stay anywhere.
    private static void OnTheWayToAGathering(string directory)
    {
        foreach (int late in new[] { 0, 1, 2, 9 })
        {
            using var town = new Town(Path.Combine(directory, $"gathering-{late}.sim"), [("home", "well", 3), ("well", "hill", 3)], host: true);
            town.Game.ReviseHabitat(new(5, "tag", "hill", "plaza"));
            town.Person("ada", "home", new(true, 4, 3, 0, 100, 0, GatheringTags: ["plaza"])); town.Person("ben", "home", Town.Free(6, along: 100)); town.Likes("ben", "ada", 60);
            town.Promises("ada", "hill", 1, 12); town.Promises("ben", "hill", 1, 12);
            town.To(33); town.Late["ben"] = late; town.To(60);
            var there = town.Seen.Skip(32).Select(row => row.Split(' ')).ToArray(); int comes = Array.FindIndex(there, at => at[1] == "well"), leaves = Array.FindIndex(there, comes, at => at[1] != "well");
            Require(leaves - comes == Math.Clamp(late + 1, 1, 3) && there[leaves][1] == "well>hill" && (late > 2 || there[leaves][2] == "well>hill"), $"Ben is {late} late: {string.Join(", ", town.Seen.Skip(32))}");
        }
    }

    // Somebody lives at the square and leaves at some point. That can be in the very tick in which a visit ends, or a wait for the one with whom somebody has come along. What happens then doesn't depend on what they're called.
    private static void InTheSameTick(string directory)
    {
        int together = 0;
        for (int start = 30; start < 54; start++)
        {
            string? first = null;
            foreach (var (front, visitor, last) in new[] { ("ada", "mia", "zoe"), ("ada", "zoe", "mia"), ("mia", "ada", "zoe"), ("mia", "zoe", "ada"), ("zoe", "ada", "mia"), ("zoe", "mia", "ada") })
            {
                using var town = new Town(Path.Combine(directory, $"tick-{start}-{front}-{visitor}.sim"), [("home", "square", 3), ("square", "hill", 2)]);
                town.Person(front, "square"); town.Person(visitor, "home", Town.Free(4, along: 100, visits: 100, rests: 8)); town.Person(last, "home", Town.Free(4, along: 100));
                town.Likes(visitor, front, 90); town.Likes(last, visitor, 60);
                town.Promises(front, "hill", 1, 12); town.Promises(visitor, "square", 1, 12); town.Promises(front, "hill", start, start + 4); town.Promises(front, "hill", start + 11, start + 15);
                town.To(start + 25);
                string ways = string.Join(", ", town.Seen); first ??= ways; together += town.Together(front, visitor, "square>hill");
                Require(ways == first, $"{front} leaves at {start - 2}, {visitor} visits them, and {last} has come along: {ways}\ninstead of {first}");
            }
        }
        Require(together > 100, $"Setup: they go together, {together} ticks.");
    }

    // Ben's free time is switched off in the very tick in which he'd think about whether he goes on with Ada. The world goes on, and it's the same after opening it again.
    private static void SwitchedOff(string directory)
    {
        foreach (bool reopen in new[] { false, true })
        {
            using var v = new Village(Path.Combine(directory, $"off-{reopen}.sim"));
            long batch = 0; Mind Of() => v.Game.ReadAutonomy(new(Ben)).Actor!;
            for (int i = 0; i < 200 && !(Of() is { Step: null, Discretionary.Active: not null } ben && ben.Due == v.Now); i++) v.Game.AdvanceAutonomy(new(20, 1, ++batch));
            Require(Of() is { Step: null, Discretionary.Active: not null } due && due.Due == v.Now, "Setup: he's about to think.");
            Require(v.Game.SetDiscretionaryPolicy(new(Ben, 1, Of().Discretionary!.Policy with { Enabled = false })), "Setup: switched off.");
            Require(v.Game.ReportNeedDelta(new("camp", "bored", Ben, "fun", -60, v.Now, "watch", "bored")), "Setup: he needs something.");
            var game = v.Game; EngineSession? again = null;
            if (reopen) { game.Save(); game.Dispose(); game = again = EngineSession.Connect(v.Manifest, Path.Combine(directory, $"off-{reopen}.sim")); }
            for (bool done = false; !done;) done = game.AdvanceAutonomy(new(30, 512, ++batch)).CaughtUp;
            var now = game.ReadAutonomy(new(Ben)).Actor!; again?.Dispose();
            Require(now is { Place: "home", Discretionary.Active: null } && now.LastResult is { Kind: "completed", Step.ActionId: "play" }, $"He plays at home from now on, opened again {reopen}: {Text(now)}");
        }
    }

    // Many leave a place in the same tick, and many would like to go along. Each of them thinks about it once, whether they can go or not.
    private static void ManyAtOnce(string directory)
    {
        foreach (bool can in new[] { true, false })
        {
            const int Many = 60;
            using var town = new Town(Path.Combine(directory, $"many-{can}.sim"), [("home", "square", 4)]);
            string[] leave = [.. Enumerable.Range(0, Many).Select(i => $"l{i:00}")], idle = [.. Enumerable.Range(0, Many).Select(i => $"i{i:00}")];
            foreach (string who in leave) town.Person(who, "home"); foreach (string who in idle) { town.Person(who, "home", Town.Free(along: 100)); if (!can) town.Game.AddNeed(new(who, "water", 85)); }
            foreach (string who in idle) foreach (string other in leave) town.Likes(who, other, 60);
            foreach (string who in leave) town.Promises(who, "square", 2, 12);
            int most = 0; for (int before = 0; town.Now < 4; most = Math.Max(most, town.Events - before)) { before = town.Events; town.To(town.Now + 1); }
            int with = idle.Count(who => town.At(who) == "home>square");
            Require(most <= 3 * Many && with == (can ? Many : 0), $"{can}: {most} decisions in one tick, {with} go along.");
        }
    }

    /// <summary>A random village: four to seven people, four places, some who like each other and some who don't, needs, things they've promised, a fire in some of them, and different ways of dividing up their free time.</summary>
    private static (string All, int Kept, int Empty, int Along) Life(string slot, int seed, bool company, int step = 50, int budget = 512, string? encoding = null, bool reopen = false)
    {
        var dice = new Random(seed);
        HostManifest manifest = new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]) { Judgment = "exact", CheckpointEncoding = encoding };
        var game = EngineSession.Connect(manifest, slot);
        string[] places = ["home", "well", "field", "hill"], people = [.. Enumerable.Range(0, dice.Next(4, 8)).Select(i => $"p{i}")];
        (string Need, string Act, string What, string At, int Fades, int Gives, int Takes)[] ways = [("water", "drink", "spring", "well", 2, 300, 2), ("food", "eat", "corn", "field", 1, 300, 3), ("rest", "nap", "bed", "home", 1, 350, 9), ("calm", "guard", "post", "hill", 0, 1, dice.Next(1, 6))];
        foreach (var w in ways) { game.DefineNeed(new(w.Need, 600, w.Fades)); game.DefineResource(new(w.What, 1_000_000)); game.DefineAction(new(w.Act, 1, w.What, 1, w.Takes, [new(w.Need, w.Gives)])); game.SupplyTarget(new($"{w.What}-1", w.What, 900_000, 1)); }
        // A line, a star or a ring.
        int shape = dice.Next(3); var roads = shape == 0 ? new[] { (0, 1), (1, 2), (2, 3) } : shape == 1 ? [(0, 1), (0, 2), (0, 3)] : [(0, 1), (1, 2), (2, 3), (3, 0)];
        string[] Next(int i) => [.. roads.Where(r => r.Item1 == i || r.Item2 == i).Select(r => places[r.Item1 == i ? r.Item2 : r.Item1]).Order(StringComparer.Ordinal)];
        game.SetupAutonomy(new([.. places.Select((at, i) => new Site(at, Next(i), [.. ways.Where(w => w.At == at).Select(w => $"{w.What}-1")]))], Retention: 5_000));
        int map = 0; foreach (var (a, b) in roads) { int far = dice.Next(1, 8); game.ReviseHabitat(new(++map, "connect", places[a], places[b], far)); game.ReviseHabitat(new(++map, "connect", places[b], places[a], dice.Next(4) == 0 ? dice.Next(1, 8) : far)); }
        foreach (string who in people)
        {
            game.BindActor(new(who, who, "person")); foreach (var w in ways) game.AddNeed(new(who, w.Need, dice.Next(300, 600)));
            int? weight = dice.Next(4) == 0 ? null : dice.Next(20, 201);
            game.EnrollActor(new(who, places[dice.Next(2)], dice.Next(20, 60)) { Discretionary = new(true, dice.Next(1, 12), dice.Next(1, 9), dice.Next(0, 120), 0, 0, AllowExplore: dice.Next(3) == 0) { CompanyWeight = company ? weight : null } });
            // Everybody has been everywhere once.
            for (int i = 0; i < places.Length; i++) game.SetCommitment(new(who, $"look-{i}", "camp", 1, ways.Single(w => w.At == places[i]).Act, 1, 120, 100));
            int start = 150; for (int i = 0; i < 6; i++) { start += dice.Next(5, 90); int act = dice.Next(ways.Length); game.SetCommitment(new(who, $"word-{i}", "camp", 1, ways[act].Act, start, start + ways[act].Takes + dice.Next(0, 25), dice.Next(20, 90))); }
        }
        foreach (string who in people) foreach (string other in people.Where(o => o != who && dice.Next(3) > 0)) game.RecordSocial(new($"{who}-{other}", 0, who, "bond", other) { Affinity = dice.Next(-15, 90) });
        long batch = 0; int kept = 0, empty = 0, along = 0; var all = new System.Text.StringBuilder();
        for (long at = 0; at < 700;)
        {
            // In every third village it burns somewhere from 200 to 400.
            if (seed % 3 == 0 && at is (200 or 400)) Require(game.ReportHazard(new("fire", "site", 30, "fire", at, at / 200, "watch", [places[1 + seed % 2]], Active: at == 200)), "Setup: a fire.");
            at = Math.Min(at + step, at < 200 ? 200 : at < 400 ? 400 : 700);
            for (bool done = false; !done;)
            {
                var moved = game.AdvanceAutonomy(new(at, budget, ++batch)); done = moved.CaughtUp;
                foreach (var ev in moved.Events) all.Append($"{ev.Tick} {ev.ActorId} {ev.Kind} {ev.Step?.ActionId ?? ev.Step?.Destination}\n");
                if (reopen && batch % 5 == 0) { game.Save(); game.Dispose(); game = EngineSession.Connect(manifest, slot); }
            }
            if (step != 1) continue;
            foreach (string who in people)
            {
                empty += game.ReadBehavior(new(who)).Levels!.Count(l => l.Level == 0);
                if (game.DiscretionaryStatus(new(who)).Actors.Single().Active?.Kind == "goAlong") along++;
            }
        }
        foreach (string who in people)
        {
            var mind = game.ReadAutonomy(new(who)).Actor!; kept += mind.Goals!.Count(g => g.Rule.GoalId.StartsWith("word", StringComparison.Ordinal) && g.Fulfilled != null);
            all.Append(Text(mind with { Turns = 0 })).Append(Text(game.DiscretionaryStatus(new(who)))).Append(Text(game.ReadBehavior(new(who)).Levels!));
        }
        game.Dispose();
        return (all.ToString(), kept, empty, along);
    }

    // They keep as much of what they've promised as without company, and go without no more often. And it's the same life for every step size, budget and encoding, and with saving in between.
    private static void Lives(string directory)
    {
        var (from, to) = (Environment.GetEnvironmentVariable("COMPANY") ?? "1-6").Split('-') is [var a, var b] ? (int.Parse(a), int.Parse(b)) : (1, 6);
        int with = 0, without = 0, hungry = 0, alone = 0, along = 0, better = 0; var worse = new List<string>();
        for (int seed = from; seed <= to; seed++)
        {
            var one = Life(Path.Combine(directory, $"life-{seed}.sim"), seed, true, 1);
            var plain = Life(Path.Combine(directory, $"plain-{seed}.sim"), seed, false, 1);
            (with, without, hungry, alone, along) = (with + one.Kept, without + plain.Kept, hungry + one.Empty, alone + plain.Empty, along + one.Along);
            if (one.Kept > plain.Kept || one.Empty < plain.Empty) better++;
            if (one.Kept < plain.Kept || one.Empty > plain.Empty) worse.Add($"{seed}: {one.Kept} kept instead of {plain.Kept}, {one.Empty} times at nothing instead of {plain.Empty}");
            foreach (var (step, budget, encoding, reopen) in new (int, int, string?, bool)[] { (50, 512, null, false), (7, 1, "br2", true), (13, 3, "br1", false) })
                Require(Life(Path.Combine(directory, $"life-{seed}-{step}.sim"), seed, true, step, budget, encoding, reopen).All == one.All, $"Seed {seed}: another life with steps of {step}, budget {budget}, {encoding}, saved {reopen}.");
        }
        string all = $"{with} kept with company, {without} without; {hungry} times at nothing, {alone} without; {along} ticks going along. {better} villages better, {worse.Count} worse: {string.Join("; ", worse)}";
        // A walk shifts when they get thirsty, and that can go either way. In the few villages of the test it's never worse, and in many it evens out.
        if (to - from >= 20) Console.WriteLine(all);
        Require(along > 100 && (to - from < 20 ? worse.Count == 0 : worse.Count <= better + (to - from) / 20), all);
    }

    // Saves that couldn't have come about.
    private static void BrokenSaves(string directory)
    {
        string slot = Path.Combine(directory, "save.sim"); HostManifest manifest;
        using (var v = new Village(slot)) { v.To(4); manifest = v.Manifest; v.Game.Save(); }
        static System.Text.Json.Nodes.JsonObject Free(System.Text.Json.Nodes.JsonObject save) => save["behavior"]!["autonomy"]!["minds"]!.AsArray().Single(m => (string?)m!["profile"]!["actorId"] == Ben)!["discretionary"]!.AsObject();
        foreach (var (_, edit) in new (string What, Action<System.Text.Json.Nodes.JsonObject> Edit)[]
        {
            ("nobody", d => d["active"]!["peerActorId"] = null), ("himself", d => d["active"]!["peerActorId"] = Ben), ("somebody unknown", d => d["active"]!["peerActorId"] = "zoe"),
            ("not together", d => d["active"]!["together"] = false), ("together on a visit", d => d["active"]!["kind"] = "socialVisit"), ("an action", d => d["active"]!["actionId"] = "drink"),
            ("the weight", d => d["policy"]!["companyWeight"] = 201), ("less than nothing", d => d["policy"]!["companyWeight"] = -1)
        }) SaveEdits.Refuse(manifest, slot, "Invalid ", save => edit(Free(save)));
    }
}
