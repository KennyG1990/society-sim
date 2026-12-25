#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>An actor with 32 commitments forgets the ones that ended longest ago, so it can always take new ones (#367).</summary>
internal static class CommitmentRolloverContract
{
    private const int Max = 32;
    private const string Full = "The limit 'commitments' of actor 'ada' is reached: 32.", Over = "The window of this commitment is already over.",
        Unknown = "Unknown commitment. A new one starts at revision 1.";
    private static readonly string?[] Formats = [null, "br1", "br2"];

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(string? encoding = null) =>
        new(1, "wishes", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };

    /// <summary>"shut" and the stalls are at no place, so commitments there never start a step.</summary>
    private static EngineSession Start(string slot, string? encoding = null, int fun = 50, int targets = 0)
    {
        var game = EngineSession.Connect(Manifest(encoding), slot);
        game.DefineNeed(new("fun", 100, 0));
        game.DefineNeed(new("pay", 100, 0));
        game.DefineResource(new("slot", 100_000));
        game.DefineResource(new("far", 1_000));
        game.DefineAction(new("chat", 1, "slot", 1, 1, [new("fun", 1)]) { Family = "talk" });
        game.DefineAction(new("read", 1, "slot", 1, 1, [new("fun", 1)]));
        game.DefineAction(new("craft", 1, "slot", 1, 6, [new("fun", 1)]));
        game.DefineAction(new("feast", 1, "far", 1, 1, [new("fun", 40)]));
        game.DefineAction(new("shift", 1, "slot", 1, 1, [new("pay", 5)]) { AgreementOnly = true });
        game.SupplyTarget(new("bench", "slot", 90_000, 1));
        game.SupplyTarget(new("table", "far", 500, 1));
        game.SupplyTarget(new("shut", "far", 1, 1));
        var more = Enumerable.Range(0, targets).Select(i => $"stall{i:D2}").ToArray();
        foreach (string id in more) game.SupplyTarget(new(id, "far", 1, 1));
        game.SetupAutonomy(new([new("home", ["park"], ["bench"]), new("park", ["home"], ["table"])], Execution: "sim"));
        foreach (string who in new[] { "ada", "bob" })
        {
            game.BindActor(new(who, who, "person"));
            game.AddNeed(new(who, "fun", fun));
            game.AddNeed(new(who, "pay", 40));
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

    private static Mind Ada(EngineSession game) => game.ReadAutonomy(new("ada")).Actor!;

    private static GoalState[] Goals(EngineSession game) => Ada(game).Goals ?? [];

    private static string Names(EngineSession game) => string.Join(" ", Goals(game).Select(g => g.Rule.GoalId));

    private static bool Has(EngineSession game, string goal) => Goals(game).Any(g => g.Rule.GoalId == goal);

    private static Commitment Once(string id, long start, long end, string action = "feast", string? target = "shut") =>
        new("ada", id, "game", 1, action, start, end, 100, target);

    private static Commitment Always(string id, string action = "feast", string? target = "shut") =>
        new("ada", id, "game", 1, action, 0, 5, 100, target, Period: 10);

    private static Commitment Revoked(Commitment c) => c with { Revision = c.Revision + 1, Active = false };

    private static string Try(Func<object> call)
    {
        try { return JsonSerializer.Serialize(call()); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return ex.Message; }
    }

    private static string Set(EngineSession game, Commitment c) => Try(() => game.SetCommitment(c));

    private static void Accept(EngineSession game, Commitment c)
    {
        string answer = Set(game, c);
        Require(answer == "true", $"Setup: {c.GoalId} at tick {Now(game)}: {answer}");
    }

    /// <summary>Commitments that never end by themselves.</summary>
    private static void Fill(EngineSession game, int count)
    {
        for (int i = 0; i < count; i++) Accept(game, Always($"live{i:D2}"));
    }

    /// <summary>Commitments for much later, which don't overlap an offer.</summary>
    private static void FillLater(EngineSession game, int count)
    {
        for (int i = 0; i < count; i++) Accept(game, Once($"live{i:D2}", 5_000, 5_001));
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("long run", LongRun), ("all live", AllLive), ("this tick", ThisTick), ("order", Order), ("free choice", FreeChoice),
        ("step past the window", StepPastTheWindow), ("on the way", OnTheWay), ("open help", OpenHelp),
        ("help over", HelpOver), ("help again", HelpAgain), ("walk home", WalkHome), ("directions", Directions),
        ("late repeats", LateRepeats), ("agreements", Agreements), ("revoked again", RevokedAgain), ("older saves", OlderSaves), ("random play", RandomPlay)
    ];

    public static void Check(string directory)
    {
        System.Threading.Tasks.Parallel.ForEach(Sections, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, section =>
        {
            string root = Path.Combine(directory, "commitments-" + section.Name.Replace(' ', '-'));
            Directory.CreateDirectory(root);
            section.Run(root);
        });
        Console.WriteLine("PASS: CommitmentRollover (#367)");
    }

    private static void LongRun(string root)
    {
        foreach (string? format in Formats)
        {
            string slot = Path.Combine(root, $"long-{format}.sim");
            var game = Start(slot, format, fun: 100); // Nothing to do but the wishes.
            int done = 0;
            for (int i = 0; i < 1_000; i++)
            {
                long now = Now(game);
                string id = $"wish{i}";
                switch (i % 4)
                {
                    case 0: Accept(game, Once(id, now, now + 4, "chat", "bench")); break;
                    case 1: Accept(game, Once(id, now, now + 4)); break;
                    case 2: Accept(game, Once(id, now, now + 90_000)); Accept(game, Revoked(Once(id, now, now + 90_000))); break;
                    default: Accept(game, Always(id)); Accept(game, Revoked(Always(id))); break;
                }
                To(game, now + (i % 4 == 0 ? 5 : 1));
                Require(Goals(game).Length == Math.Min(i + 1, Max) && Has(game, id), $"{format}: after {i + 1} wishes: {Names(game)}");
                if (i % 4 == 0 && Goals(game).Single(g => g.Rule.GoalId == id).Fulfilled == now) done++;
                if (i % 90 == 89) game = Reopen(game, slot, format);
            }
            Require(done == 250, $"{format}: the actor carried out {done} of 250 wishes.");
            game = Reopen(game, slot, format);
            Require(Goals(game).Length == Max && Has(game, "wish999"), "The last save must open.");
            game.Dispose();
        }
    }

    private static void AllLive(string root)
    {
        foreach (string? format in new[] { null, "br1" })
        {
            string slot = Path.Combine(root, $"live-{format}.sim");
            using var game = Start(slot, format);
            Fill(game, Max - 1);
            Accept(game, Once("later", 400, 500));
            To(game, 300);
            game.Save();
            byte[] before = File.ReadAllBytes(slot);
            string mind = JsonSerializer.Serialize(Ada(game));
            foreach (var c in new[] { Always("more"), Once("more", 300, 310) })
                Require(Set(game, c) == Full, $"32 live commitments: {Set(game, c)}");
            Require(JsonSerializer.Serialize(Ada(game)) == mind, "A refusal must change nothing.");
            game.Save();
            Require(before.AsSpan().SequenceEqual(File.ReadAllBytes(slot)), "A refusal must leave the save as it was.");
            To(game, 500);
            Require(Set(game, Always("more")) == Full, "A window still counts in its last tick.");
            To(game, 501);
            Require(Set(game, Always("more")) == "true" && !Has(game, "later") && Goals(game).Length == Max, "Its place is free one tick after the window.");
        }
    }

    private static void ThisTick(string root)
    {
        using var game = Start(Path.Combine(root, "tick.sim"));
        Fill(game, Max);
        To(game, 20);
        var gone = Revoked(Always("live07"));
        Accept(game, gone);
        Require(Set(game, Always("more")) == Full && Set(game, gone) == "false", "One revoked in this tick stays, and a repeat is still recognized.");
        Require(Goals(game).Single(g => g.Rule.GoalId == "live07").RevokedAt == 20, "The tick must be on record.");
        To(game, 21);
        Require(Set(game, Always("more")) == "true" && !Has(game, "live07") && Goals(game).Length == Max, "In the next tick it can go.");
        Require(Set(game, Always("even more")) == Full, "Only one place was free.");
    }

    private static void Order(string root)
    {
        using var game = Start(Path.Combine(root, "order.sim"));
        Fill(game, Max - 6);
        Accept(game, Once("c", 0, 9));
        Accept(game, Once("b", 0, 12));
        Accept(game, Once("a", 0, 12));
        Accept(game, Always("d"));
        Accept(game, Always("e"));
        // The only one for its action, and the one that ended first of all.
        Accept(game, Once("only", 0, 7, "read", "shut"));
        To(game, 10);
        Accept(game, Revoked(Always("d")));
        To(game, 14);
        Accept(game, Revoked(Always("e")));
        To(game, 20);
        string gone = "";
        for (int i = 0; i < 6; i++)
        {
            string before = Names(game);
            Accept(game, Always($"new{i}"));
            gone += string.Concat(before.Split(' ').Except(Names(game).Split(' '))) + " ";
        }
        Require(gone == "c d a b e only ", $"Order: {gone}");
        Require(Set(game, Always("new6")) == Full, "Nothing else ended.");
    }

    /// <summary>A commitment keeps its action out of free choice, also after it ended.</summary>
    private static void FreeChoice(string root)
    {
        using var game = Start(Path.Combine(root, "choice.sim"), fun: 5);
        Accept(game, Once("guarded", 0, 3, "feast", null) with { Importance = 1, EstimatedCost = 1_000_000 });
        for (int i = 0; i < 100; i++)
        {
            long now = Now(game);
            Accept(game, Once($"wish{i}", now, now + 2, "craft", "bench"));
            To(game, now + 3);
        }
        Require(Has(game, "guarded") && game.ReadBehavior(new BehaviorQuery(TargetId: "table")).Stock!.Units == 500, "The feast must stay out of free choice.");

        // With a different target for each, even the last one for a target has to go.
        using var other = Start(Path.Combine(root, "targets.sim"), targets: 40);
        for (int i = 0; i < 40; i++)
        {
            long now = Now(other);
            Accept(other, Once($"stall{i:D2}", now, now + 1, "feast", $"stall{i:D2}"));
            To(other, now + 2);
        }
        Require(Names(other) == string.Join(" ", Enumerable.Range(8, Max).Select(i => $"stall{i:D2}")), $"Different targets: {Names(other)}");
        // A new one for any target covers them all, so the oldest goes first again.
        Accept(other, Once("any", 90, 99, "feast", null));
        Require(!Has(other, "stall08") && Has(other, "stall09"), "A new commitment without a target covers every target.");

        using var third = Start(Path.Combine(root, "covered.sim"));
        for (int i = 0; i < Max - 3; i++) Accept(third, Always($"live{i:D2}", "craft"));
        Accept(third, Always("any", "chat", null));
        Accept(third, Once("only", 0, 1, "read"));
        To(third, 2);
        Accept(third, Once("covered", 2, 3, "chat"));
        To(third, 5);
        Accept(third, Always("next", "craft"));
        Require(Has(third, "only") && !Has(third, "covered"), $"One without a target covers every target: {Names(third)}");
    }

    /// <summary>With host execution a step stays open until the host reports back.</summary>
    private static EngineSession HostWorld(string slot, string place)
    {
        var game = EngineSession.Connect(Manifest(), slot);
        game.DefineNeed(new("fun", 100, 0));
        game.DefineResource(new("slot", 1_000));
        game.DefineAction(new("chat", 1, "slot", 1, 2, [new("fun", 1)]) { Family = "talk" });
        game.DefineAction(new("read", 1, "slot", 1, 1, [new("fun", 1)]));
        game.SupplyTarget(new("bench", "slot", 900, 1));
        game.SupplyTarget(new("shelf", "slot", 1, 1)); // At no place.
        game.SetupAutonomy(new([new("home", ["park"], place == "home" ? ["bench"] : []), new("park", ["home"], place == "park" ? ["bench"] : [])], Execution: "host"));
        game.BindActor(new("ada", "ada", "person"));
        game.AddNeed(new("ada", "fun", 90));
        game.EnrollActor(new("ada", "home"));
        return game;
    }

    private static void OnTheWay(string root)
    {
        string slot = Path.Combine(root, "way.sim");
        var game = HostWorld(slot, "park");
        for (int i = 0; i < Max - 1; i++) Accept(game, Once($"live{i:D2}", 5_000, 5_005, "read", "bench"));
        Accept(game, Once("trip", 0, 9, "chat", "bench"));
        Require(game.ReportDirection(new("ada", "trip", 1, 1, 0, 100, "park", "bench", "office", "reported")), "Setup: direction.");
        To(game, 1);
        Require(Ada(game) is { Step: { ActionId: null, Destination: "park" }, Choice: { Reason: "investigate", GoalId: "trip" } }, $"Setup: {JsonSerializer.Serialize(Ada(game))}");
        To(game, 20);
        game = Reopen(game, slot);
        Require(Set(game, Always("next", "read")) == Full && Has(game, "trip"), "The walk is still for this commitment.");
        Require(game.RespondAutonomy(new("ada", Ada(game).Step!.Token, true)) != null, "Setup: arrival.");
        Require(Set(game, Always("next", "read")) == "true" && !Has(game, "trip"), $"After the walk: {Names(game)}");
        game.Dispose();
    }

    private static void StepPastTheWindow(string root)
    {
        string slot = Path.Combine(root, "past.sim");
        var game = HostWorld(slot, "home");
        Commitment Chat(string id, long start, long end) => Once(id, start, end, "chat", "bench") with { Family = "talk", Importance = 1 };
        for (int i = 0; i < Max - 12; i++) Accept(game, Once($"live{i:D2}", 5_000, 5_005, "read", "bench"));
        Accept(game, Chat("too short", 0, 1)); // Over before the step begins.
        Accept(game, Chat("done", 0, 9) with { Importance = 100 });
        To(game, 1);
        Require(Ada(game) is { Step.ActionId: "chat", Choice.GoalId: "done" }, $"Setup: {JsonSerializer.Serialize(Ada(game))}");
        To(game, 3);
        Require(game.RespondAutonomy(new("ada", Ada(game).Step!.Token, true)) != null && Goals(game).Single(g => g.Rule.GoalId == "done").Fulfilled == 0, "Setup: done.");
        Accept(game, Once("open", 5, 9, "chat", "bench"));
        Accept(game, Chat("beside", 5, 9) with { TargetId = null, Family = "company" });
        Accept(game, Chat("no family", 5, 9) with { Family = null });
        Accept(game, Chat("taken back", 5, 9));
        Accept(game, Chat("not yet", 7, 9));
        Accept(game, Chat("elsewhere", 5, 9) with { ActionId = "read" });
        Accept(game, Chat("given up", 5, 9));
        Accept(game, Revoked(Chat("given up", 5, 9)));
        To(game, 6);
        Require(Ada(game) is { Step.ActionId: "chat", Choice.GoalId: "open" }, $"Setup: {JsonSerializer.Serialize(Ada(game))}");
        Accept(game, Revoked(Chat("taken back", 5, 9)));
        for (int i = 0; i < 3; i++) Accept(game, Chat($"too late {i}", 5, 9)); // The step began without them.
        To(game, 14);
        game = Reopen(game, slot);
        Require(Goals(game).Length == Max, $"Setup: {Goals(game).Length} commitments.");
        string[] idle = ["too short", "done", "no family", "taken back", "not yet", "elsewhere", "given up", "too late 0", "too late 1", "too late 2"];
        for (int i = 0; i < idle.Length; i++)
            Require(Set(game, Once($"instead {i}", 5_000, 5_005, "read", "bench")) == "true", $"The step can't change anything about {string.Join(", ", idle.Where(id => Has(game, id)))}.");
        Require(!idle.Any(id => Has(game, id)), $"Dropped the wrong ones: {Names(game)}");
        Require(Set(game, Always("next", "read")) == Full && Has(game, "open") && Has(game, "beside"), "The step may still count for both.");
        // Without the commitment it was started for, a failure counts for the family of the other one.
        Accept(game, Revoked(Once("open", 5, 9, "chat", "bench")));
        Require(Set(game, Always("next", "read")) == Full, "The step still names its commitment.");
        Require(game.RespondAutonomy(new("ada", Ada(game).Step!.Token, false)) != null, "Setup: the step fails.");
        string felt = JsonSerializer.Serialize(game.InclinationStatus(new("ada", "company")));
        Require(felt.Contains("\"ExperienceLosses\":1"), $"The failure must count for the family: {felt}");
        Require(Set(game, Always("next", "read")) == "true" && Has(game, "open") != Has(game, "beside"), $"After the step: {Names(game)}");
        game.Dispose();
    }

    private static void OpenHelp(string root)
    {
        foreach (bool legacy in new[] { false, true })
        {
            string slot = Path.Combine(root, $"help-{legacy}.sim");
            var game = Start(slot);
            Fill(game, Max - 1);
            Accept(game, Once("missed", 0, 5));
            HelpContact[] bob = [new("bob", "assist", true)];
            if (legacy) game.SetHelpPolicy(new("ada", 1, 0, 60, "fun", 10, 1, "assist", bob, GoalId: "missed"));
            else game.SetHelpConcern(new("ada", "undone", 1, 0, 60, 1, "assist", bob, GoalId: "missed"));
            To(game, 30);
            game = Reopen(game, slot);
            Require(Set(game, Always("next")) == Full && Has(game, "missed"), $"Open help must keep its commitment (policy: {legacy}).");
            To(game, 61);
            Require(Set(game, Always("next")) == "true" && !Has(game, "missed"), $"Once the help is over it can go (policy: {legacy}).");
            game = Reopen(game, slot);
            To(game, 80);
            game.Dispose();
        }
    }

    // Help that can't ask any more holds nothing, even if the actor is too busy to notice.
    private static void HelpOver(string root)
    {
        foreach (bool legacy in new[] { false, true })
        foreach (string way in new[] { "time is up", "switched off", "revoked", "resolved" })
        {
            string name = $"{way}, policy: {legacy}";
            string slot = Path.Combine(root, $"over-{legacy}-{way.Replace(' ', '-')}.sim");
            var game = HostWorld(slot, "home");
            bool timed = way is "time is up" or "switched off";
            string duty = timed ? "missed" : "habit";
            for (int i = 0; i < Max - 2; i++) Accept(game, Once($"live{i:D2}", 5_000, 5_005, "read", "bench"));
            Accept(game, Once("busy", 0, 9_000, "chat", "bench"));
            Accept(game, (timed ? Once(duty, 0, 5, "read", "bench") : Always(duty, "read", "bench")) with { Importance = 1 });
            void Help(int revision, bool active = true)
            {
                long until = timed ? 20 : 9_000;
                if (legacy) game.SetHelpPolicy(new("ada", revision, Now(game), until, "fun", 95, 1, "assist", [], GoalId: duty, Active: active));
                else game.SetHelpConcern(new("ada", "ask", revision, Now(game), until, 1, "assist", [], NeedId: "fun", Below: 95, GoalId: duty, Active: active));
            }
            string State() => legacy ? Ada(game).Help!.State : Ada(game).HelpConcerns!.Single().State;
            Help(1);
            To(game, 10);
            Require(Ada(game).Step is { ActionId: "chat" } && State() is "watching" or "busy" or "noListener", $"Setup: {State()} ({name}).");
            if (way == "resolved")
            {
                Require(game.ReportNeedDelta(new("wishes", "treat", "ada", "fun", 9, 10, "host", "treat")) && State() == "resolved", $"Setup: {State()} ({name}).");
                To(game, 12);
            }
            if (timed)
            {
                To(game, 19);
                Require(Set(game, Always("next", "read")) == Full && Has(game, duty), $"The help can still ask ({name}).");
                if (way == "switched off") Help(2, false);
                else To(game, 20);
            }
            else
            {
                Accept(game, Revoked(Always(duty, "read", "bench") with { Importance = 1 }));
                Require(Set(game, Always("next", "read")) == Full && Has(game, duty), $"Revoked in this tick ({name}).");
                To(game, Now(game) + 1);
            }
            game = Reopen(game, slot);
            Require(way == "switched off" || State() is not ("withdrawn" or "expired"), $"Setup: the actor must not have noticed: {State()} ({name}).");
            Require(Set(game, Always("next", "read")) == "true" && !Has(game, duty), $"The help can't ask about it any more: {Names(game)} ({name}).");
            Accept(game, Revoked(Always("next", "read")));
            To(game, Now(game) + 1);
            string again = Set(game, Always(duty, "read", "bench"));
            if (timed) Require(again == "true", $"Help that is over names nothing: {again} ({name}).");
            else
            {
                Require(again == "Help for an earlier commitment with this ID is still on. Switch that help off first." && !Has(game, duty), $"Old help must not start for a new commitment: {again} ({name}).");
                Help(2, false);
                Require(Set(game, Always(duty, "read", "bench")) == "true", $"With the help switched off it's free again ({name}).");
            }
            game = Reopen(game, slot);
            Require(Has(game, duty), $"After opening the save: {Names(game)} ({name}).");
            game.Dispose();
        }
    }

    // With room in the list, revoking a commitment only pauses its help.
    private static void HelpAgain(string root)
    {
        using var game = Start(Path.Combine(root, "again.sim"));
        var duty = Always("duty", "craft", "shut");
        Accept(game, duty);
        game.SetHelpConcern(new("ada", "ask", 1, 0, 9_000, 1, "assist", [new("bob", "assist", true)], NeedId: "pay", Below: 60, GoalId: "duty"));
        To(game, 3);
        Require(game.ReportNeedDelta(new("wishes", "gift", "ada", "pay", 50, 3, "host", "gift")) && Ada(game).HelpConcerns is [{ State: "resolved" }], "Setup: resolved.");
        Accept(game, Revoked(duty));
        To(game, 8);
        Accept(game, duty with { Revision = 3 });
        Require(game.ReportNeedDelta(new("wishes", "bill", "ada", "pay", -60, 8, "host", "bill")), "Setup: bill.");
        To(game, 12);
        Require(Ada(game).HelpConcerns is [{ Since: >= 8, State: not ("resolved" or "withdrawn") }], $"The help must start again: {JsonSerializer.Serialize(Ada(game).HelpConcerns)}");
    }

    // The last choice can name a lead that didn't work out. The walk home isn't for that commitment.
    private static void WalkHome(string root)
    {
        using var game = HostWorld(Path.Combine(root, "home.sim"), "park");
        for (int i = 0; i < Max - 2; i++) Accept(game, Once($"live{i:D2}", 5_000, 5_005, "read", "bench"));
        Accept(game, Once("trip", 0, 9, "chat", "bench"));
        Require(game.ReportDirection(new("ada", "trip", 1, 1, 0, 100, "park", "bench", "office", "reported")), "Setup: direction.");
        To(game, 1);
        Require(game.RespondAutonomy(new("ada", Ada(game).Step!.Token, true)) != null, "Setup: arrival.");
        To(game, 3);
        Require(Ada(game).Step is { ActionId: "chat" }, $"Setup: {JsonSerializer.Serialize(Ada(game))}");
        To(game, 5);
        Require(game.RespondAutonomy(new("ada", Ada(game).Step!.Token, true)) != null, "Setup: chat.");
        long now = Now(game);
        Accept(game, Once("rumour", now, now + 2, "chat", "shelf"));
        Require(game.ReportDirection(new("ada", "rumour", 1, 1, now, 100, "home", "shelf", "office", "reported")), "Setup: rumour.");
        To(game, now + 1);
        Require(Ada(game) is { Step: { Purpose: "return" }, Choice: { Reason: "leadInfeasible", GoalId: "rumour" } }, $"Setup: {JsonSerializer.Serialize(Ada(game))}");
        To(game, now + 9);
        Require(Set(game, Always("next", "read")) == "true" && Set(game, Always("next2", "read")) == "true" && !Has(game, "rumour"), $"The walk home must not hold the rumour: {Names(game)}");
    }

    private static void Directions(string root)
    {
        string slot = Path.Combine(root, "directions.sim");
        var game = Start(slot);
        Fill(game, Max - 2);
        foreach (string id in new[] { "lead", "other" })
        {
            Accept(game, id == "lead" ? Once(id, 0, 5) : Always(id));
            Require(game.ReportDirection(new("ada", id, 1, 1, 0, 100_000, "park", "shut", "office", "reported")), "Setup: direction.");
        }
        To(game, 6);
        Require(Ada(game).Directions?.Length == 2, "Setup: two directions.");
        Accept(game, Always("next"));
        Require(!Has(game, "lead") && Ada(game).Directions is [{ Report.GoalId: "other" }], "The direction leaves with its commitment.");
        game = Reopen(game, slot);
        Require(!Has(game, "lead") && Ada(game).Directions is [{ Report.GoalId: "other" }], "The save must open.");
        To(game, 40);
        game.Dispose();
    }

    private static void LateRepeats(string root)
    {
        using var game = Start(Path.Combine(root, "late.sim"));
        var first = Once("first", 0, 5);
        Accept(game, first);
        To(game, 5);
        Require(Set(game, first) == "false", "A repeat of a kept commitment is recognized, also when its window is over.");
        Require(Set(game, Once("late", 0, 5)) == Over && Set(game, Once("late", 0, 6)) == "true", "A new one needs a window that is still open.");
        Require(Set(game, Always("late too")) == "true", "A recurring one is never over.");
        To(game, 8);
        Require(Set(game, Revoked(first)) == "true" && Set(game, first with { Revision = 3 }) == "true", "A kept one can still be revised after its window.");
        Fill(game, Max - 3);
        To(game, 20);
        Accept(game, Always("next"));
        Accept(game, Always("last"));
        Require(!Has(game, "first") && !Has(game, "late"), "Setup: both must be gone.");
        string before = JsonSerializer.Serialize(Ada(game));
        Require(Set(game, first) == Over && Set(game, first with { Revision = 3 }) == Unknown && Set(game, first with { Revision = 4, Active = false }) == Unknown,
            "No late repeat brings a dropped commitment back.");
        Require(JsonSerializer.Serialize(Ada(game)) == before, "The refusals must change nothing.");
    }

    private static void Agreements(string root)
    {
        static ProposalRef Key(string id) => new(id, 1, "ada", "office");
        static OfferDecision Offer(EngineSession game, string id, params OfferTerm[] terms)
        {
            Require(game.SubmitOffer(new(id, 1, "ada", "bob", "office", Now(game) + 2, terms)), "Setup: offer.");
            return game.ConsiderOffer(Key(id));
        }
        static OfferTerm Linked(long now, int duties) => new("t")
        {
            ValidUntil = now + 40,
            Duties = [.. Enumerable.Range(0, duties).Select(i => new LinkedDuty($"d{i}", "shift", 1, "bench", now + 2 + 10 * i, now + 8 + 10 * i, 50))]
        };
        void Agree(EngineSession game, string id, OfferTerm term, string[] gone)
        {
            string before = Names(game);
            var answer = Offer(game, id, term);
            Require(answer.Token != null, $"{id}: {answer.Decision}, {answer.Reason}");
            Require(Names(game) == before, "Considering an offer must not drop anything.");
            Require(game.AuthorizeOffer(new(id, 1, "ada", "office", answer.TermId!, answer.Token!, true)), "Setup: agreed.");
            Require(before.Split(' ').Except(Names(game).Split(' ')).SequenceEqual(gone), $"{id}: {before} became {Names(game)}");
            Require(Goals(game).Length == Max, $"{id}: {Goals(game).Length} commitments.");
        }

        string slot = Path.Combine(root, "single.sim");
        var game = Start(slot, fun: 100); // Without a need, ada stays free for offers.
        FillLater(game, Max - 4);
        for (int i = 0; i < 4; i++) Accept(game, Once($"old{i}", 0, 2 + i));
        To(game, 4);
        long now = Now(game);
        Agree(game, "single", new("t", "shift", 1, "bench", now + 1, now + 9), ["old0"]);
        To(game, 30);
        // The single agreement has ended by itself. It makes room first, then the commitments.
        now = Now(game);
        string all = Names(game);
        var linked = Offer(game, "linked", Linked(now, 3));
        Require(linked.Token != null, $"linked: {linked.Decision}, {linked.Reason}");
        Require(game.AuthorizeOffer(new("linked", 1, "ada", "office", linked.TermId!, linked.Token!, true)), "Setup: linked.");
        Require(all.Split(' ').Except(Names(game).Split(' ')).Count(id => id.StartsWith("old", StringComparison.Ordinal)) == 2 && Has(game, "old3") && Goals(game).Length == Max,
            $"Three duties need the ended agreement's place and two more: {Names(game)}");
        game = Reopen(game, slot);
        Require(Goals(game).Length == Max, "The save must open.");
        game.Dispose();

        using var tight = Start(Path.Combine(root, "tight.sim"), fun: 100);
        FillLater(tight, Max - 1);
        Accept(tight, Once("old", 0, 2));
        To(tight, 5);
        string mind = JsonSerializer.Serialize(Ada(tight));
        var two = Offer(tight, "two", Linked(5, 2));
        Require(two is { Token: null, Decision: "defer" } && JsonSerializer.Serialize(Ada(tight)) == mind, $"One place is not enough for two duties: {two.Decision}");
        Agree(tight, "one", Linked(5, 1), ["old"]);

        using var live = Start(Path.Combine(root, "busy.sim"), fun: 100);
        FillLater(live, Max);
        To(live, 5);
        Require(Offer(live, "none", new OfferTerm("t", "shift", 1, "bench", 6, 14)) is { Token: null, Decision: "defer" }, "32 live commitments leave no room for an agreement.");
    }

    private static void RevokedAgain(string root)
    {
        using var game = Start(Path.Combine(root, "again.sim"));
        long? At() => Goals(game).Single(g => g.Rule.GoalId == "x").RevokedAt;
        var c = Always("x");
        Accept(game, c);
        Require(At() == null, "A live one has no such tick.");
        To(game, 4);
        Accept(game, Revoked(c));
        To(game, 7);
        Accept(game, c with { Revision = 3, Active = false, Importance = 5 });
        Require(At() == 4, "A change to a revoked one keeps the tick.");
        Accept(game, c with { Revision = 4 });
        Require(At() == null, "Taking it up again clears the tick.");
        Fill(game, Max - 1);
        To(game, 9);
        Require(Set(game, Always("next")) == Full && Has(game, "x"), "It counts as live again.");
        Accept(game, c with { Revision = 5, Active = false });
        Require(At() == 9, "Revoking it once more sets the tick again.");
    }

    private static void OlderSaves(string root)
    {
        static JsonObject Goal(JsonObject save, string id) => save["behavior"]!["autonomy"]!["minds"]!.AsArray()
            .Single(m => (string)m!["profile"]!["actorId"]! == "ada")!["goals"]!.AsArray().Single(g => (string)g!["rule"]!["goalId"]! == id)!.AsObject();
        foreach (string? format in Formats)
        {
            string slot = Path.Combine(root, $"older-{format}.sim");
            using (var game = Start(slot, format))
            {
                Fill(game, Max - 3);
                Accept(game, Once("ended", 0, 2));
                foreach (string id in new[] { "early", "late" }) Accept(game, Always(id));
                To(game, 5);
                Accept(game, Revoked(Always("early")));
                To(game, 8);
                Accept(game, Revoked(Always("late")));
                To(game, 10);
                game.Save();
            }
            // An older engine saved no tick. Those go before all others.
            SaveEdits.Open(Manifest(format), slot, save => Goal(save, "late").Remove("revokedAt"), game =>
            {
                Accept(game, Always("next"));
                Require(!Has(game, "late") && Has(game, "early") && Has(game, "ended"), $"Without a tick: {Names(game)}");
                Accept(game, Always("next too"));
                Require(!Has(game, "ended") && Has(game, "early"), $"Then by date: {Names(game)}");
            });
            const string Refused = "Invalid commitment revocation.";
            SaveEdits.Refuse(Manifest(format), slot, Refused, save => Goal(save, "late")["revokedAt"] = 11);
            SaveEdits.Refuse(Manifest(format), slot, Refused, save => Goal(save, "late")["revokedAt"] = -1);
            SaveEdits.Refuse(Manifest(format), slot, Refused, save => Goal(save, "live00")["revokedAt"] = 3);
            SaveEdits.Open(Manifest(format), slot, save => Goal(save, "late")["revokedAt"] = 10);
        }
    }

    internal static int Seed = 1;
    internal static (int Dropped, int Refused, int Accepted, int Last) Seen;

    /// <summary>The rule once more, written separately: what an actor's list must hold after each call.</summary>
    private sealed class Model
    {
        private sealed class Row
        {
            public required Commitment Now;
            public long? Revoked;
        }

        private readonly SortedDictionary<string, Row> rows = new(StringComparer.Ordinal);
        public long Tick;
        public int Dropped, Last;

        public string List => string.Join(" ", rows.Select(r => $"{r.Key}:{r.Value.Now.Revision}:{r.Value.Revoked}"));

        public string Set(Commitment c)
        {
            if (rows.TryGetValue(c.GoalId, out var row))
            {
                if (row.Now == c) return "false";
                if (c.Revision != row.Now.Revision + 1) return "Wrong owner, definition or revision.";
                if (!c.Active && row.Now.Active) row.Revoked = Tick;
                if (c.Active) row.Revoked = null;
                row.Now = c;
                return "true";
            }
            if (c.Revision > 1) return Unknown;
            if (c.Period == 0 && Tick >= c.End) return Over;
            if (rows.Count == Max && !Drop(c)) return Full;
            rows[c.GoalId] = new() { Now = c };
            return "true";
        }

        private bool Drop(Commitment next)
        {
            string? best = null;
            (bool Alone, long Ended) rank = default;
            foreach (var (id, row) in rows)
            {
                long ended = row.Revoked ?? (row.Now.Period > 0 ? long.MaxValue : row.Now.End);
                if (ended >= Tick) continue;
                bool alone = true;
                foreach (var by in rows.Where(r => r.Key != id).Select(r => r.Value.Now).Append(next))
                    if (by.ActionId == row.Now.ActionId && (by.TargetId is null || by.TargetId == row.Now.TargetId)) alone = false;
                if (best != null && (alone, ended).CompareTo(rank) >= 0) continue;
                best = id;
                rank = (alone, ended);
            }
            if (best == null) return false;
            rows.Remove(best);
            Dropped++;
            if (rank.Alone) Last++;
            return true;
        }
    }

    private static void RandomPlay(string root)
    {
        var random = new Random(Seed);
        string slot = Path.Combine(root, $"random-{Seed}.sim");
        string? format = Formats[Seed % 3];
        using var steady = Start(Path.Combine(root, $"steady-{Seed}.sim"), format, targets: 12);
        var moved = Start(slot, format, targets: 12);
        var model = new Model();
        var said = new List<Commitment>();
        int refused = 0, accepted = 0, made = 0;
        for (int call = 0; call < 700; call++)
        {
            Commitment c;
            int roll = random.Next(100);
            if (roll < 45 || said.Count == 0)
            {
                // Only targets out of reach, so the actor never starts a step.
                string? target = random.Next(6) == 0 ? null : $"stall{random.Next(12):D2}";
                c = random.Next(4) == 0 ? Always($"g{made++ % 90}", "feast", target ?? "shut") : Once($"g{made++ % 90}", model.Tick - random.Next(3) is var s && s < 0 ? 0 : s, model.Tick + random.Next(1, 9), "feast", target ?? "shut");
            }
            else
            {
                var old = said[random.Next(Math.Max(0, said.Count - 60), said.Count)];
                c = roll < 60 ? old : old with { Revision = old.Revision + 1, Active = roll >= 85, Importance = random.Next(1, 101) };
            }
            // A different window under a known ID is refused before anything this test is about.
            if (said.LastOrDefault(x => x.GoalId == c.GoalId) is { } known && (known.Start, known.End, known.Period, known.TargetId) != (c.Start, c.End, c.Period, c.TargetId) && model.List.Split(' ').Any(x => x.StartsWith(c.GoalId + ":", StringComparison.Ordinal))) continue;
            bool fresh = !model.List.Split(' ').Any(x => x.StartsWith(c.GoalId + ":", StringComparison.Ordinal));
            LimitUse[] rows = [LimitProbe.Row(steady, "commitments"), LimitProbe.Row(moved, "commitments")];
            string expected = model.Set(c), one = Set(steady, c), two = Set(moved, c);
            if (fresh && expected is "true" or Full)
                Require(rows.All(r => r.OwnerId == "ada" && r.Used < Max == (expected == "true")), $"Seed {Seed}, call {call}, tick {model.Tick}, {c.GoalId}: {expected}, but the overview was {rows[0]} and {rows[1]}.");
            Require(one == expected && two == expected, $"Seed {Seed}, call {call}, tick {model.Tick}, {c.GoalId}: expected {expected}, got {one} and {two}.");
            if (expected == "true") { accepted++; said.Add(c); } else if (expected != "false") refused++;
            foreach (var game in new[] { steady, moved })
            {
                string list = string.Join(" ", Goals(game).Select(g => $"{g.Rule.GoalId}:{g.Rule.Revision}:{g.RevokedAt}"));
                Require(list == model.List, $"Seed {Seed}, call {call}, tick {model.Tick}: expected {model.List}, got {list}.");
            }
            if (random.Next(3) == 0)
            {
                model.Tick += random.Next(1, 4);
                To(steady, model.Tick);
                To(moved, model.Tick);
            }
            if (random.Next(40) == 0) moved = Reopen(moved, slot, format);
        }
        Require(JsonSerializer.Serialize(Ada(steady)) == JsonSerializer.Serialize(Ada(moved)), $"Seed {Seed}: reopening must make no difference.");
        moved.Dispose();
        Require(model.Dropped > 20, $"Seed {Seed}: only {model.Dropped} dropped.");
        Seen = (model.Dropped, refused, accepted, model.Last);
    }
}
