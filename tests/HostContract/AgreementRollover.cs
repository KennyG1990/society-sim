#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>A full list of proposals forgets the agreement that ended longest ago, so a world can keep making offers (#332).</summary>
internal static class AgreementRolloverContract
{
    private const int Max = 4_096;
    private const string Full = "The limit 'agreements' is reached: 4096.", Ended = "Conflicting, expired or authorized proposal.";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(string? encoding = null) =>
        new(1, "deals", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };

    private static EngineSession Start(string slot, string execution = "host", string? encoding = null) =>
        Setup(EngineSession.Connect(Manifest(encoding), slot), execution);

    private static EngineSession Setup(EngineSession game, string execution, int beds = 0, int free = 0)
    {
        game.DefineNeed(new("pay", 100, 1));
        game.DefineNeed(new("access", 100, 1));
        game.DefineResource(new("slot", 1_000_000));
        game.DefineAction(new("shift", 1, "slot", 1, 1, [new("pay", 5)]) { AgreementOnly = true, Family = "work" });
        game.DefineAction(new("useLab", 1, "slot", 1, 1, [new("access", 5)]) { AgreementOnly = true, Family = "study" });
        game.SupplyTarget(new("bay", "slot", 1_000_000, 1));
        if (beds > 0)
        {
            game.DefineResource(new("bed", beds));
            game.DefineAction(new("rest", 1, "bed", 2, 6, [new("access", 60)]));
            game.SupplyTarget(new("cot", "bed", free, 1));
        }
        game.SetupAutonomy(new([new("home", [], beds > 0 ? ["bay", "cot"] : ["bay"])], Execution: execution));
        foreach (string who in new[] { "ada", "bob", "clerk" })
        {
            game.BindActor(new(who, who, "worker"));
            game.AddNeed(new(who, "pay", 40));
            game.AddNeed(new(who, "access", 40));
            game.EnrollActor(new(who, "home"));
        }
        return game;
    }

    private static EngineSession Reopen(EngineSession game, string slot, string? encoding = null)
    {
        game.Save();
        game.Dispose();
        return EngineSession.Connect(Manifest(encoding), slot);
    }

    private static long Now(EngineSession game) => game.ReadAutonomy(new()).Tick;

    private static void To(EngineSession game, long tick)
    {
        while (Now(game) < tick) game.AdvanceAutonomy(new(tick, 512, game.ReadAutonomy(new()).Batch + 1));
    }

    private static Proposal Shift(string id, long start, long end, long expires, string actor = "ada") =>
        new(id, 1, actor, actor == "ada" ? "bob" : "ada", "office", expires, [new("t", "shift", 1, "bay", start, end)]);

    private static ProposalRef Key(string id, string actor = "ada") => new(id, 1, actor, "office");

    private static void Agree(EngineSession game, Proposal offer)
    {
        Require(game.SubmitOffer(offer), $"Setup: {offer.ProposalId} was not submitted.");
        var answer = game.ConsiderOffer(Key(offer.ProposalId, offer.ActorId));
        Require(answer.Token != null && game.AuthorizeOffer(new(offer.ProposalId, 1, offer.ActorId, "office", answer.TermId!, answer.Token, true)),
            $"Setup: {offer.ProposalId} was not agreed ({answer.Decision}, {answer.Reason}).");
    }

    /// <summary>Offers to bob that nobody answers. They end in the next tick and can be dropped from the one after.</summary>
    private static void Flood(EngineSession game, int count, string name)
    {
        for (int i = 0; i < count; i++) Require(game.SubmitOffer(Shift($"{name}{i:D5}", Now(game), Now(game) + 4, Now(game) + 1, "bob")), "Setup: filler refused.");
    }

    private static string Status(EngineSession game, string id, string actor = "ada")
    {
        try { return game.OfferStatus(Key(id, actor)).Status; }
        catch (KeyNotFoundException) { return "unknown"; }
    }

    private static string Refusal(Action call)
    {
        try { call(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException) { return ex.Message; }
        return "accepted";
    }

    private static JsonObject Behavior(string slot) => JsonNode.Parse(RuntimeLongevityContract.ExtractJsonPayload(slot))!["behavior"]!.AsObject();

    private static int Kept(string slot) => Behavior(slot)["autonomy"]!["agreements"]!["entries"]!.AsArray().Count;

    private static string MindOf(EngineSession game, string actor = "ada") => JsonSerializer.Serialize(game.ReadAutonomy(new(actor)).Actor);

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("long run", LongRun), ("nothing to drop", NothingToDrop), ("duty under way", DutyUnderWay), ("right under way", RightUnderWay),
        ("missed duty", MissedDuty), ("help again", HelpAgain), ("help over", HelpOver), ("last duty", LastDuty), ("job under way", JobUnderWay), ("ended early", EndedEarly), ("permitted again", PermittedAgain), ("copies", Copies),
        ("two duties", TwoDuties), ("lost actor", LostActor), ("reopened", Reopened)
    ];

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        foreach (var (_, run) in Sections) run(root);
        Console.WriteLine("PASS: AgreementRollover (#332) a full list forgets the agreement that ended longest ago, never one still in use.");
    }

    // Offers of every kind, twice as many as a world could take before.
    private static void LongRun(string root)
    {
        string slot = Path.Combine(root, "deals-long.sim");
        var game = Start(slot, "sim", "br2");
        var results = new Dictionary<string, int>();
        var order = new List<(string Id, long End, string Status)>();
        try
        {
            void Add(string id, long end) => order.Add((id, end, Status(game, id)));
            for (int i = 0; i < 2 * Max; i++)
            {
                if (i % 24 == 0) To(game, i / 24 + 1);
                long now = Now(game), end = now + 2;
                string id = $"p{i:D5}";
                var offer = Shift(id, now, now + 4, end);
                if (i % 24 == 1)
                {
                    Require(game.ReportEntitlement(new("deals", "lab", "office", now, now, now + 9, true, SiteId: "home", TargetId: "bay")) || now == 0, "Setup: entitlement.");
                    offer = offer with { Terms = [new("t") { Rights = [new("r", "lab", now, now + 2, false, "useLab", 1, "bay")], ValidUntil = now + 3 }] };
                }
                else if (i % 24 == 2) offer = offer with { Terms = [new("t") { Duties = [new("d", "shift", 1, "bay", now, now + 3)], ValidUntil = now + 3 }] };
                Require(game.SubmitOffer(offer), $"Offer {i} was refused.");
                if (i % 24 < 6)
                {
                    var answer = game.ConsiderOffer(Key(id));
                    results[answer.Decision] = results.GetValueOrDefault(answer.Decision) + 1;
                    bool approve = i % 24 != 0;
                    if (answer.Token != null && Refusal(() => game.AuthorizeOffer(new(id, 1, "ada", "office", answer.TermId!, answer.Token, approve))) == "accepted")
                    {
                        string kind = approve ? "agreed" : "vetoed";
                        results[kind] = results.GetValueOrDefault(kind) + 1;
                        if (approve) end = i % 24 is 1 or 2 ? now + 3 : now + 4;
                    }
                }
                else if (i % 24 == 7) Require(game.WithdrawOffer(Key(id)), "Setup: withdrawal.");
                Add(id, end);
            }
            Require(results.GetValueOrDefault("agreed") > 200 && results.GetValueOrDefault("vetoed") > 50 && results.GetValueOrDefault("defer") > 100,
                $"Setup: too few of some kind: {string.Join(", ", results)}.");
            foreach (bool reopened in new[] { false, true })
            {
                if (reopened) game = Reopen(game, slot, "br2");
                // Ended longest ago first, ties by ID. ada's last duty and what is still in force stay.
                var known = order.Where(o => Status(game, o.Id) != "unknown").Select(o => o.Id).ToHashSet();
                Require(known.Count == Max, $"Expected {Max} proposals, got {known.Count}.");
                var gone = order.OrderBy(o => o.End).ThenBy(o => o.Id, StringComparer.Ordinal).Take(order.Count - Max).Select(o => o.Id).ToHashSet();
                Require(!gone.Overlaps(known), "The wrong proposals were dropped.");
            }
            Require(Kept(slot) == Max && new FileInfo(slot).Length < 100_000, "The save must hold the kept proposals only.");
            Require(game.ReadBehavior(new(TargetId: "bay")).Stock!.Units < 1_000_000 - 150, "Setup: agreed duties must have been done.");
        }
        finally { game.Dispose(); }
    }

    private static void NothingToDrop(string root)
    {
        string slot = Path.Combine(root, "deals-live.sim");
        var game = Start(slot);
        try
        {
            for (int i = 0; i < Max; i++) Require(game.SubmitOffer(Shift($"p{i:D5}", 0, 90, i < 3 ? 10 : 50)), "Setup.");
            Require(game.WithdrawOffer(Key("p00001")), "Setup: withdrawal.");
            string before;
            void Refused(string when)
            {
                game.Save();
                before = Behavior(slot).ToJsonString();
                LimitProbe.Room(game, "agreements", 0);
                Require(Refusal(() => game.SubmitOffer(Shift("extra", Now(game), 90, 60))) == Full, when + " A new offer must be refused.");
                Require(!game.SubmitOffer(Shift("p00003", 0, 90, 50)), when + " A repeated offer must still be recognised.");
                game.Save();
                Require(Behavior(slot).ToJsonString() == before, when + " A refusal must change nothing.");
            }
            Refused("All open.");
            To(game, 10);
            Refused("Ended in this tick.");
            Require(game.SubmitOffer(Shift("p00005", 0, 90, 50) with { Revision = 2 }), "A full list must still take a new revision.");
            To(game, 11);
            LimitProbe.Room(game, "agreements", 3);
            Require(Refusal(() => game.SubmitOffer(Shift("late", 11, 90, 11))) == Ended && Status(game, "p00000") == "expired", "An offer that can't be taken must drop nothing.");
            Require(game.SubmitOffer(Shift("new", 11, 90, 60)) && Status(game, "p00000") == "unknown" && Status(game, "p00001") == "withdrawn", "The oldest must go, ties by ID.");
            Require(Refusal(() => game.SubmitOffer(Shift("p00000", 0, 90, 10))) == Ended, "A dropped offer can't be submitted again.");
            // The ID is free, also after reopening. Taking it drops the next one.
            game = Reopen(game, slot);
            LimitProbe.Room(game, "agreements", 2);
            Require(game.SubmitOffer(Shift("p00000", 11, 90, 60)) && Status(game, "p00000") == "open" && Status(game, "p00001") == "unknown", "The ID of a dropped offer must be free.");
            Require(game.SubmitOffer(Shift("new2", 11, 90, 60)) && Status(game, "p00002") == "unknown", "The last ended one must go.");
            Refused("All open again.");
        }
        finally { game.Dispose(); }
    }

    // The same story in a world whose list fills up and in one whose list doesn't. ada must live the same life in both.
    private static void Compare(string root, string name, Action<EngineSession> before, Func<EngineSession, string> after, string[] used)
    {
        var lives = new List<string>();
        foreach (bool full in new[] { false, true })
        {
            string slot = Path.Combine(root, $"deals-{name}-{full}.sim");
            var game = Start(slot);
            try
            {
                before(game);
                long now = Now(game);
                Flood(game, full ? Max - 20 : 10, "a");
                To(game, now + 2);
                Flood(game, 40, "b");
                foreach (string id in used) Require(Status(game, id) != "unknown", $"{name}: {id} was dropped while in use.");
                Require(!full || Status(game, "a00000", "bob") == "unknown", $"{name}: the list never filled up.");
                game = Reopen(game, slot);
                lives.Add(MindOf(game) + after(game) + MindOf(game));
                // Long enough for ada to wake and close what has ended.
                To(game, Now(game) + 18);
                if (full) Flood(game, used.Length + 1, "c");
                foreach (string id in used) Require((Status(game, id) == "unknown") == full, $"{name}: {id} must go once it is no longer used.");
                Reopen(game, slot).Dispose();
            }
            finally { game.Dispose(); }
        }
        Require(lives[0] == lives[1], $"{name}: a full list changed ada's life.\n{lives[0]}\n{lives[1]}");
    }

    /// <summary>An actor's last duty is held back anyway. With a second one, only the rule under test can hold the first.</summary>
    private static void SecondDuty(EngineSession game) => Agree(game, Shift("later", 90, 94, 2));

    private static PendingStep StepOf(EngineSession game) =>
        game.ReadAutonomy(new("ada")).Actor!.Step ?? throw new Exception("Setup: ada has no step.");

    // The host answers long after the duty ended. What ada learns depends on the duty.
    private static void DutyUnderWay(string root) => Compare(root, "duty", game =>
        {
            Agree(game, Shift("old", 0, 3, 2) with { Terms = [new("t", "shift", 1, "bay", 0, 3) { Family = "night" }] });
            SecondDuty(game);
            To(game, 1);
            Require(StepOf(game).ActionId == "shift", "Setup: the duty must be under way.");
            To(game, 6);
        },
        game =>
        {
            string token = StepOf(game).Token;
            string late = Refusal(() => game.RespondAutonomy(new("ada", token, true)));
            Require(late.StartsWith("Outside the authorized window", StringComparison.Ordinal), $"Setup: a late success must be refused, got '{late}'.");
            string kind = game.RespondAutonomy(new("ada", token, false)).Kind;
            return late + kind;
        }, ["old"]);

    private static void RightUnderWay(string root) => Compare(root, "right", game =>
        {
            Require(game.ReportEntitlement(new("deals", "lab", "office", 1, 0, 9, true, SiteId: "home", TargetId: "bay")), "Setup: entitlement.");
            Agree(game, Shift("old", 0, 0, 2) with { Terms = [new("t") { Rights = [new("r", "lab", 0, 3, false, "useLab", 1, "bay") { Family = "night" }], ValidUntil = 3 }] });
            To(game, 1);
            Require(StepOf(game).RightProposalId == "old", "Setup: the right must be in use.");
            To(game, 6);
        },
        game =>
        {
            string token = StepOf(game).Token;
            string late = Refusal(() => game.RespondAutonomy(new("ada", token, true)));
            Require(late.StartsWith("Entitlement is no longer active", StringComparison.Ordinal), $"Setup: a late success must be refused, got '{late}'.");
            return late + game.RespondAutonomy(new("ada", token, false)).Kind;
        }, ["old"]);

    /// <summary>ada agrees to a duty for ticks 4 to 6. The host reports a failure every time, so it ends undone.</summary>
    private static void LeaveUndone(EngineSession game, Action<string> goal)
    {
        Agree(game, Shift("old", 4, 6, 2));
        SecondDuty(game);
        goal(game.OfferStatus(Key("old")).GoalId!);
        FailUntil(game, 8);
    }

    private static void FailUntil(EngineSession game, long end)
    {
        for (long tick = Now(game) + 1; tick <= end; tick++)
        {
            To(game, tick);
            if (game.ReadAutonomy(new("ada")).Actor is { Waiting: true, Step: { } step }) game.RespondAutonomy(new("ada", step.Token, false));
        }
    }

    // A duty that ended undone can be why ada asks for help.
    private static void MissedDuty(string root) => Compare(root, "missed", game =>
            LeaveUndone(game, goal => game.SetHelpConcern(new("ada", "undone", 1, 0, 20, 1, "assist", [new("bob", "assist", true)], GoalId: goal))),
        game =>
        {
            string asks = JsonSerializer.Serialize(game.ReadHelpIntent(new("ada")));
            Require(asks.Contains("missedDuty", StringComparison.Ordinal), $"Setup: ada must ask for help, got {asks}.");
            To(game, 21);
            Require(game.ReadHelpIntent(new("ada")) == null, "Setup: the concern must have ended.");
            return asks;
        }, ["old"]);

    // Help that ended because the need rose starts again when it falls, and still depends on the duty.
    private static void HelpAgain(string root)
    {
        foreach (bool policy in new[] { false, true })
            Compare(root, policy ? "again-policy" : "again", game =>
            {
                HelpContact[] bob = [new("bob", "assist", true)];
                LeaveUndone(game, goal =>
                {
                    if (policy) game.SetHelpPolicy(new("ada", 1, 0, 40, "pay", 30, 1, "assist", bob, GoalId: goal));
                    else game.SetHelpConcern(new("ada", "low", 1, 0, 40, 1, "assist", bob, NeedId: "pay", Below: 30, GoalId: goal));
                });
                To(game, 13);
                Require(game.ReadHelpIntent(new("ada")) != null, "Setup: ada must ask for help.");
                Require(game.ReportNeedDelta(new("deals", "gift", "ada", "pay", 10, 13, "host", "gift")), "Setup: gift.");
                To(game, 14);
                var ada = game.ReadAutonomy(new("ada")).Actor!;
                Require((policy ? ada.Help!.State : ada.HelpConcerns!.Single().State) == "resolved", "Setup: the gift must end the request.");
            },
            game =>
            {
                Require(game.ReadHelpIntent(new("ada")) == null, "Setup: ada must not need help yet.");
                To(game, 28);
                string asks = JsonSerializer.Serialize(game.ReadHelpIntent(new("ada")));
                Require(asks.Contains("missedDuty", StringComparison.Ordinal), $"ada must ask for help again, got {asks}.");
                To(game, 41);
                return asks;
            }, ["old"]);
    }

    // A duty leaves the agenda with its agreement, and the host's directions for it go too. The other duty keeps both.
    private static void TwoDuties(string root)
    {
        string slot = Path.Combine(root, "deals-two.sim");
        var game = Start(slot);
        try
        {
            Agree(game, Shift("one", 0, 2, 1));
            Agree(game, Shift("two", 3, 5, 2));
            string two = game.OfferStatus(Key("two")).GoalId!;
            foreach (string goal in new[] { game.OfferStatus(Key("one")).GoalId!, two })
                Require(game.ReportDirection(new("ada", goal, 1, 1, 0, 90, "home", "bay", "map", "reported")), "Setup: direction.");
            FailUntil(game, 7);
            for (int i = 0; i < Max - 2; i++) Require(game.SubmitOffer(Shift($"live{i:D5}", 7, 90, 80, "bob")), "Setup.");
            Require(game.SubmitOffer(Shift("new", 7, 90, 80, "bob")) && Status(game, "one") == "unknown", "The first duty must go.");
            var ada = game.ReadAutonomy(new("ada")).Actor!;
            Require(ada.Goals!.Single().Rule.GoalId == two && ada.Directions!.Single().Report.GoalId == two, "ada must keep the second duty and its direction.");
            game = Reopen(game, slot);
            To(game, 25);
            Require(game.SubmitOffer(Shift("new2", 25, 90, 80, "bob")) && Status(game, "two") == "unknown", "The second duty must go when nothing else can.");
            ada = game.ReadAutonomy(new("ada")).Actor!;
            Require(ada.Goals == null && ada.Directions == null, "ada's agenda must be empty.");
            game = Reopen(game, slot);
            To(game, 45);
        }
        finally { game.Dispose(); }
    }

    private static void LostActor(string root)
    {
        string slot = Path.Combine(root, "deals-lost.sim");
        var game = Start(slot);
        try
        {
            LeaveUndone(game, goal => game.SetHelpConcern(new("ada", "undone", 1, 0, 9_000, 1, "assist", [new("bob", "assist", true)], GoalId: goal)));
            if (game.ReadAutonomy(new("ada")).Actor!.Step != null) throw new Exception("Setup: ada must be free.");
            Require(game.RetireActor(new("deals", "gone", "ada", 1, 0, Now(game), "left")), "Setup: ada must leave.");
            for (int i = 0; i < Max - 2; i++) Require(game.SubmitOffer(Shift($"live{i:D5}", 8, 90, 80, "bob") with { Other = "clerk" }), "Setup.");
            Require(game.SubmitOffer(Shift("new", 8, 90, 80, "bob") with { Other = "clerk" }) && Status(game, "old") == "unknown", "A lost actor must not hold its agreements.");
            Reopen(game, slot).Dispose();
        }
        finally { game.Dispose(); }
    }

    // Help that can't start again holds nothing, and open help holds only the duty it names.
    private static void HelpOver(string root)
    {
        using var game = Start(Path.Combine(root, "deals-over.sim"));
        Agree(game, Shift("one", 4, 6, 2));
        Agree(game, Shift("two", 8, 10, 2));
        SecondDuty(game);
        HelpContact[] bob = [new("bob", "assist", true)];
        string Goal(string id) => game.OfferStatus(Key(id)).GoalId!;
        var stopped = new HelpConcern("ada", "stopped", 1, 0, 9_000, 1, "assist", bob, GoalId: Goal("two"));
        game.SetHelpConcern(stopped);
        game.SetHelpConcern(new("ada", "met", 1, 0, 20, 1, "assist", bob, NeedId: "pay", Below: 30, GoalId: Goal("one")));
        game.SetHelpConcern(new("ada", "open", 1, 0, 9_000, 1, "assist", bob, GoalId: Goal("later")));
        FailUntil(game, 13);
        Require(game.ReportNeedDelta(new("deals", "gift", "ada", "pay", 12, 13, "host", "gift")), "Setup: gift.");
        Require(game.SetHelpConcern(stopped with { Revision = 2, Tick = 13, Active = false }), "Setup: stop asking.");
        string States() => string.Join(",", game.ReadAutonomy(new("ada")).Actor!.HelpConcerns!.Select(c => c.State));
        To(game, 14);
        for (int i = 0; i < Max - 3; i++) Require(game.SubmitOffer(Shift($"live{i:D5}", 14, 90, 80, "bob")), "Setup.");
        Require(States() == "resolved,watching,withdrawn", $"Setup: wrong states {States()}.");
        LimitProbe.Room(game, "agreements", 1);
        Require(game.SubmitOffer(Shift("new", 14, 90, 80, "bob")) && Status(game, "one") == "authorized" && Status(game, "two") == "unknown", "Help that was stopped must not hold its duty.");
        LimitProbe.Room(game, "agreements", 0);
        Require(Refusal(() => game.SubmitOffer(Shift("new2", 14, 90, 80, "bob"))) == Full, "Help that can start again must hold its duty.");
        To(game, 20);
        Require(States() == "resolved,watching,withdrawn", $"Setup: wrong states {States()}.");
        LimitProbe.Room(game, "agreements", 1);
        Require(game.SubmitOffer(Shift("new2", 20, 90, 80, "bob")) && Status(game, "one") == "unknown", "Help that has run out must not hold its duty.");
        Require(Status(game, "later") == "authorized", "A duty still to come must stay.");
    }

    // Without an agenda an actor can do several jobs in one tick, so clean-up empties one only when nothing else can go.
    private static void LastDuty(string root)
    {
        string slot = Path.Combine(root, "deals-last.sim");
        var game = Start(slot);
        try
        {
            Agree(game, Shift("only", 0, 2, 1));
            To(game, 1);
            game.RespondAutonomy(new("ada", StepOf(game).Token, true));
            To(game, 3);
            Flood(game, 10, "a");
            for (int i = 0; i < Max - 11; i++) Require(game.SubmitOffer(Shift($"live{i:D5}", 0, 90, 80)), "Setup.");
            To(game, 5);
            for (int i = 0; i < 10; i++)
            {
                LimitProbe.Room(game, "agreements", 11 - i);
                Require(game.SubmitOffer(Shift($"more{i}", 5, 90, 80)) && Status(game, $"a{i:D5}", "bob") == "unknown", "Another ended offer must go first.");
                Require(Status(game, "only") == "authorized" && game.ReadAutonomy(new("ada")).Actor!.Goals!.Length == 1, "ada must keep the last duty.");
            }
            game = Reopen(game, slot);
            string busy = slot + ".busy";
            RuntimeLongevityContract.WriteTamperedCheckpoint(busy, null, slot, save =>
                save["behavior"]!["autonomy"]!["minds"]!.AsArray().Single(m => (string?)m!["profile"]!["actorId"] == "ada")!["busyAt"] = 5);
            using (var worked = EngineSession.Connect(Manifest(), busy))
            {
                LimitProbe.Room(worked, "agreements", 0);
                Require(Refusal(() => worked.SubmitOffer(Shift("new", 5, 90, 80))) == Full && Status(worked, "only") == "authorized", "An actor that worked in this tick must keep the last duty.");
                To(worked, 6);
                LimitProbe.Room(worked, "agreements", 1);
                Require(worked.SubmitOffer(Shift("new", 6, 90, 80)), "The last duty must be free to go in the next tick.");
            }
            LimitProbe.Room(game, "agreements", 1);
            Require(game.SubmitOffer(Shift("new", 5, 90, 80)) && Status(game, "only") == "unknown", "The last duty must go when nothing else can.");
            Require(game.ReadAutonomy(new("ada")).Actor!.Goals == null, "The duty must leave the agenda with its agreement.");
            game = Reopen(game, slot);
            Require(Refusal(() => game.SubmitOffer(Shift("new2", 5, 90, 80))) == Full, "Nothing is left to drop.");
        }
        finally { game.Dispose(); }
    }

    // An actor with a duty is refused a second job while its step runs. Forgetting that duty must not lift the refusal.
    private static void JobUnderWay(string root)
    {
        string slot = Path.Combine(root, "deals-job.sim");
        var jobs = Manifest() with { Provides = ["actorIds", "opportunities", "actionOutcomes", "placeIds", "goodIds"], Enable = ["identity", "behavior", "commerce"] };
        var game = Setup(EngineSession.Connect(jobs, slot), "host", beds: 2, free: 1);
        try
        {
            string Job(string id) => Refusal(() => game.Trade(new(id, "produce", "bob", Now(game), "wool", "ada", Good: "cloth", Units: 1)));
            void Kept(string why) => Require(LimitProbe.Row(game, "agreements").Used == Max && Refusal(() => game.SubmitOffer(Shift("new", Now(game), 90, 80))) == Full && Status(game, "only") == "authorized", why);
            Require(game.Trade(new("wool", "stock", "bob", 0, Site: "home", Good: "wool", Units: 9)), "Setup: stock.");
            Agree(game, Shift("only", 0, 2, 1));
            for (int i = 0; i < Max - 1; i++) Require(game.SubmitOffer(Shift($"live{i:D5}", 0, 90, 80)), "Setup.");
            To(game, 1);
            game.RespondAutonomy(new("ada", StepOf(game).Token, true));
            game.SupplyTarget(new("cot", "bed", 1, 2));
            To(game, 5);
            for (int pass = 0; pass < 2; pass++)
            {
                Require(StepOf(game) is { ActionId: "rest", RightProposalId: null }, "Setup: ada must be busy with an ordinary action.");
                Require(Job("cloth") == "Conflicting timeline work.", "A busy actor must be refused a second job.");
                Kept("An actor with a step under way must keep the last duty.");
                game.Save();
                game.Dispose();
                game = EngineSession.Connect(jobs, slot);
            }
            To(game, 12);
            game.RespondAutonomy(new("ada", StepOf(game).Token, true));
            To(game, Now(game) + 1);
            Require(game.ReadAutonomy(new("ada")).Actor!.Step == null, "Setup: ada must be idle.");
            Require(Job("cloth") == "accepted" && Job("more") == "Conflicting timeline work.", "One job in a tick must be enough.");
            Kept("An actor that worked in this tick must keep the last duty.");
            To(game, Now(game) + 1);
            Require(game.SubmitOffer(Shift("new", Now(game), 90, 80)) && Status(game, "only") == "unknown", "The last duty of an idle actor must be free to go.");
        }
        finally { game.Dispose(); }
    }

    // Withdrawn and terminated bundles end long before they would have, and go in the order they really ended.
    private static void EndedEarly(string root)
    {
        string slot = Path.Combine(root, "deals-early.sim");
        var game = Start(slot);
        try
        {
            Proposal Bundle(string id, long start) => Shift(id, 0, 0, 1) with { Terms = [new("t")
            {
                Duties = [new("d", "shift", 1, "bay", start, start + 5)],
                Rights = [new("r", id == "z-lost" ? "gate" : "lab", 0, 60, false, "useLab", 1, "bay")],
                ValidUntil = 60, Withdrawal = new(NoticeTicks: 1, TerminateOnEntitlementLoss: true)
            }] };
            EntitlementReport Access(string id, long revision, bool open) => new("deals", id, "office", revision, Now(game), 90, open, SiteId: "home", TargetId: "bay");
            Require(game.ReportEntitlement(Access("lab", 1, true)) && game.ReportEntitlement(Access("gate", 1, true)), "Setup: entitlements.");
            Agree(game, Bundle("z-lost", 20));
            Agree(game, Bundle("a-quit", 30));
            Agree(game, Bundle("b-kept", 40));
            FailUntil(game, 1);
            Require(game.ReportEntitlement(Access("gate", 2, false)), "Setup: lost access.");
            Flood(game, 1, "m");
            FailUntil(game, 2);
            Require(game.WithdrawAgreement(new("deals", "a-quit", 1, "ada", "office", "bob", 2, "enough")), "Setup: withdrawal.");
            for (int i = 0; i < Max - 4; i++) Require(game.SubmitOffer(Shift($"live{i:D5}", 2, 90, 80, "bob")), "Setup.");
            FailUntil(game, 3);
            string[] Left() => new[] { "z-lost", "m00000", "a-quit", "b-kept" }.Where(id => Status(game, id, id[0] == 'm' ? "bob" : "ada") != "unknown").ToArray();
            int Agenda() => game.ReadAutonomy(new("ada")).Actor!.Goals!.Length;
            void Next(int number, string[] left, int agenda)
            {
                Require(game.SubmitOffer(Shift($"new{number}", Now(game), 90, 80, "bob")), $"Offer {number} must be taken.");
                Require(Left().SequenceEqual(left) && Agenda() == agenda, $"After offer {number}: left {string.Join(", ", Left())}, agenda {Agenda()}.");
            }
            LimitProbe.Room(game, "agreements", 2);
            Next(1, ["m00000", "a-quit", "b-kept"], 2);
            Next(2, ["a-quit", "b-kept"], 2);
            LimitProbe.Room(game, "agreements", 0);
            Require(Refusal(() => game.SubmitOffer(Shift("new3", 3, 90, 80, "bob"))) == Full, "A bundle in its notice period must stay.");
            FailUntil(game, 4);
            game = Reopen(game, slot);
            LimitProbe.Room(game, "agreements", 1);
            Next(3, ["b-kept"], 1);
            FailUntil(game, 5);
            LimitProbe.Room(game, "agreements", 0);
            Require(Refusal(() => game.SubmitOffer(Shift("new4", 5, 90, 80, "bob"))) == Full, "A bundle in force must stay.");
        }
        finally { game.Dispose(); }
    }

    // The game numbers its permissions per offer ID. A dropped offer doesn't restart them, so an old permission can't come back.
    private static void PermittedAgain(string root)
    {
        string slot = Path.Combine(root, "deals-permit.sim");
        var game = Start(slot);
        try
        {
            game.BindActor(new("outside", "guest", "visitor"));
            Proposal Visit(long now) => Shift("visit", now, now + 4, now + 2) with { Other = "guest", IdentityRevision = 1 };
            OfferPermit Permit(long now, long revision) => new("deals", Visit(now), revision, now, now + 2, true);
            Require(game.PermitOffer(Permit(0, 1)) && game.SubmitOffer(Visit(0)), "Setup: permitted offer.");
            for (int i = 0; i < Max - 1; i++) Require(game.SubmitOffer(Shift($"live{i:D5}", 0, 90, i == 0 ? 3 : 80)), "Setup.");
            To(game, 5);
            Require(game.SubmitOffer(Shift("new", 5, 90, 80)) && Status(game, "visit") == "unknown", "The permitted offer must go first.");
            game = Reopen(game, slot);
            Require(Refusal(() => game.SubmitOffer(Visit(5))) != "accepted", "The old permission must not cover a new offer.");
            Require(Refusal(() => game.PermitOffer(Permit(5, 1))) != "accepted", "Permission revisions must carry on.");
            Require(game.PermitOffer(Permit(5, 2)) && game.SubmitOffer(Visit(5)), "The next revision must permit a new offer under the old ID.");
            Require(Status(game, "visit") == "open" && Status(game, "live00000") == "unknown", "The new offer must take the next free place.");
        }
        finally { game.Dispose(); }
    }

    // A fork, a compressed save and the running world drop the same agreement.
    private static void Copies(string root)
    {
        string slot = Path.Combine(root, "deals-copies.sim");
        var game = Start(slot, encoding: "br1");
        try
        {
            for (int i = 0; i < Max; i++) Require(game.SubmitOffer(Shift($"p{i:D5}", 0, 90, i == 7 ? 1 : i == 3 ? 2 : 80)), "Setup.");
            To(game, 4);
            void Drops(EngineSession world, string who)
            {
                LimitProbe.Room(world, "agreements", 2);
                foreach (string id in new[] { "p00007", "p00003" })
                    Require(Status(world, id) == "expired" && world.SubmitOffer(Shift("new-" + id, 4, 90, 80)) && Status(world, id) == "unknown", $"{who} must drop {id}.");
                Require(Refusal(() => world.SubmitOffer(Shift("late", 4, 90, 80))) == Full, $"{who} must have nothing left to drop.");
            }
            using (var fork = game.Fork()) Drops(fork, "A fork");
            Require(Status(game, "p00007") == "expired", "A fork must not touch the world it came from.");
            game.Save();
            File.Copy(slot, slot + ".copy");
            using (var copy = EngineSession.Connect(Manifest("br1"), slot + ".copy")) Drops(copy, "A reopened world");
            Drops(game, "The running world");
        }
        finally { game.Dispose(); }
    }

    internal static int Seed = 601;
    internal static (int Dropped, int Held, int Resting) Seen;

    // One world is saved and reopened all the time, the other never. The host must not be able to tell,
    // and both must drop what a separate, simpler model says.
    private static void Reopened(string root)
    {
        string slotA = Path.Combine(root, "deals-steady.sim"), slotB = Path.Combine(root, "deals-reopened.sim");
        EngineSession World(string slot) => Setup(EngineSession.Connect(Manifest(), slot), "sim", beds: 1_000, free: 1);
        using var steady = World(slotA);
        var reopened = World(slotB);
        try
        {
            var random = new Random(Seed);
            var model = new Dictionary<string, (long End, string? Goal)>();
            string Both(Func<EngineSession, string> call, int step)
            {
                string a = call(steady), b = call(reopened);
                Require(a == b, $"Step {step}: '{a}' while running, '{b}' after reopening.");
                return a;
            }
            // All but a few places stay taken, so that often only one agreement can go, or none.
            for (int i = 0; i < Max - 6; i++)
            {
                var filler = Shift($"f{i:D5}", 0, 900, 800, "bob");
                Both(g => $"{g.SubmitOffer(filler)}", -1);
                model.Add(filler.ProposalId, (filler.Expires, null));
            }
            To(steady, 2);
            To(reopened, 2);
            var offers = new Dictionary<string, Proposal>();
            int dropped = 0, held = 0, resting = 0, beds = 1;
            string? Oldest()
            {
                var ada = steady.ReadAutonomy(new("ada")).Actor!;
                var agenda = (ada.Goals ?? []).Select(g => g.Rule.GoalId).ToHashSet();
                bool Agenda(string? goal) => goal != null && agenda.Contains(goal);
                var ended = model.Where(p => p.Value.End < Now(steady)).ToArray();
                // A duty step may depend on any duty. An ordinary one only keeps ada from losing the last.
                bool rest = ada.Step?.ActionId == "rest";
                bool Held(string? goal) => Agenda(goal) && ada.Step != null && (!rest || agenda.Count == 1);
                if (rest) resting += ended.Count(p => Held(p.Value.Goal));
                else held += ended.Count(p => Held(p.Value.Goal));
                return ended.Where(p => !Held(p.Value.Goal))
                    .OrderBy(p => Agenda(p.Value.Goal) && agenda.Count == 1).ThenBy(p => p.Value.End).ThenBy(p => p.Key, StringComparer.Ordinal)
                    .Select(p => p.Key).FirstOrDefault();
            }
            for (int i = 0; i < 800; i++)
            {
                int roll = random.Next(100);
                long now = Now(steady);
                if (roll < 15) { long next = now + random.Next(1, 4); To(steady, next); To(reopened, next); }
                else if (roll < 19) reopened = Reopen(reopened, slotB);
                else if (roll < 25)
                {
                    beds++;
                    Both(g => $"{g.SupplyTarget(new("cot", "bed", 1, beds))}", i);
                }
                else if (roll < 60)
                {
                    string id = offers.Count > 0 && random.Next(5) == 0 ? offers.Keys.ElementAt(random.Next(offers.Count)) : $"p{i}";
                    long start = now + random.Next(3), end = start + random.Next(1, 6);
                    var offer = Shift(id, start, end, Math.Min(end, now + random.Next(1, 4)));
                    string? oldest = !model.ContainsKey(id) && model.Count == Max ? Oldest() : null;
                    if (Both(g => Refusal(() => g.SubmitOffer(offer)), i) == "accepted" && !model.ContainsKey(id))
                    {
                        if (model.Count == Max)
                        {
                            Require(oldest != null && Status(steady, oldest) == "unknown", $"Step {i}: {oldest ?? "nothing"} must go.");
                            model.Remove(oldest!);
                            dropped++;
                        }
                        model[id] = (offer.Expires, null);
                        offers[id] = offer;
                    }
                    if (random.Next(3) > 0)
                        Both(g => Refusal(() =>
                        {
                            var answer = g.ConsiderOffer(Key(id));
                            if (answer.Token != null) g.AuthorizeOffer(new(id, 1, "ada", "office", answer.TermId!, answer.Token, i % 5 != 0));
                        }), i);
                    if (Status(steady, id) == "authorized")
                        model[id] = (Math.Max(offers[id].Expires, offers[id].Terms[0].End), steady.OfferStatus(Key(id)).GoalId);
                }
                else if (offers.Count > 0)
                {
                    string id = offers.Keys.ElementAt(random.Next(offers.Count));
                    if (roll < 70) Both(g => Refusal(() => g.WithdrawOffer(Key(id))), i);
                    else Require(Both(g => Status(g, id), i) == "unknown" == !model.ContainsKey(id), $"Step {i}: wrong answer about {id}.");
                }
            }
            Seen = (dropped, held, resting);
            Require(Seed != 601 || dropped > 60 && held > 0 && resting > 0, $"Setup: {dropped} dropped, {held} held back by a duty, {resting} by a rest.");
            Both(g => MindOf(g), -1);
            steady.Save();
            reopened.Save();
            var saved = Behavior(slotA);
            Require(saved.ToJsonString() == Behavior(slotB).ToJsonString(), "The two saves differ.");
            Require(saved["autonomy"]!["agreements"]!["entries"]!.AsArray().Select(e => (string)e!["terms"]!["proposalId"]!).ToHashSet().SetEquals(model.Keys), "The save must hold what the model holds.");
        }
        finally { reopened.Dispose(); }
    }
}
