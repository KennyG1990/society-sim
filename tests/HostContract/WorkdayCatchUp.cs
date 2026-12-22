#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

// #292: a workday left behind by network or coalition history must be able to catch up, and must judge
// each shift by the rules in force at that shift's tick.
internal static class WorkdayCatchUpContract
{
    private const long Behind = 3, Change = 11, End = 20;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string contains) where T : Exception
    {
        try { attempt(); }
        catch (T ex)
        {
            Require(ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase), $"Wrong exception '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name} containing '{contains}'.");
    }

    private static HostManifest Manifest(string world, params string[] extra) =>
        new(1, world, ["actorIds", "accountIds", "openingBalances", "placeIds", "goodIds", "witnesses"],
            ["identity", "social", "economy", "workday", .. extra]);

    private static EngineSession Found(HostManifest manifest, string? slot = null)
    {
        var s = EngineSession.Connect(manifest, slot);
        foreach (string id in new[] { "emp", "ann", "cy", "bo", "dan" })
        {
            s.BindActor(new(id, id, "person", Capabilities: ["paidWork", "witness"]));
            s.OpenAccount(new(id, "coin", 1_000));
        }
        s.SetUpWorkday(new(
            [new("ann", "mill", "ann"), new("cy", "mine", "cy")],
            [
                new("r-ann", "mill", "hub", "flour", "emp", 100, 1, 2, 1, 10) { Carrier = "ann" },
                new("r-cy", "mine", "hub", "ore", "emp", 100, 1, 3, 1, 5) { Carrier = "cy" },
            ]));
        return s;
    }

    private static void AdvanceTo(EngineSession s, long target)
    {
        for (int guard = 0; guard < 64; guard++)
            if (s.AdvanceWorkday(new(target)).Reached) return;
        throw new Exception($"Workday never reached tick {target}.");
    }

    private static string State(EngineSession s) => JsonSerializer.Serialize(new
    {
        work = s.ReadWorkday(),
        coin = new[] { "emp", "ann", "cy" }.Select(id => s.Balance(id).Amount),
    });

    private static long Trips(EngineSession s, string actor) => s.ReadWorkday().Workers.Single(w => w.Actor == actor).Trip;

    // The reference world records the change when the workday is already there. The other records it early
    // and catches up. Both must agree, and the trip count proves the change had an effect.
    private static void SameAsInStep(string name, string module, string clock, long annTrips,
        Action<EngineSession> opening, Action<EngineSession> change)
    {
        using var inStep = Found(Manifest("catch-up", module));
        opening(inStep);
        AdvanceTo(inStep, Change);
        change(inStep);
        AdvanceTo(inStep, End);
        Require(Trips(inStep, "ann") == annTrips, $"{name}: reference made {Trips(inStep, "ann")} trips, expected {annTrips}.");

        using var late = Found(Manifest("catch-up", module));
        opening(late);
        AdvanceTo(late, Behind);
        change(late);
        string before = State(late);
        Reject<ArgumentException>(() => late.AdvanceWorkday(new(Change - 1)), clock);
        Require(State(late) == before, $"{name}: refused advance changed the workday.");
        AdvanceTo(late, End);
        Require(State(late) == State(inStep), $"{name}: catch-up differs.\nin step: {State(inStep)}\ncaught up: {State(late)}");
    }

    private static void Union(EngineSession s, bool withAnn)
    {
        s.FormCoalition(new("form", 1, "union", "bo", "union"));
        if (withAnn) s.PledgeCoalition(new("join-early", 1, "union", "ann", "join"));
        s.DeclareCoalitionAction(new("strike", 1, "union", "bo", "walkout", "strike", TargetActor: "emp"));
    }

    private static void CheckRules()
    {
        SameAsInStep("network history", "network", "network", 6, _ => { },
            s => s.DefineSettlement(new("site", Change, "hub")));
        SameAsInStep("strike declared later", "coalitions", "coalition", 3,
            s => { s.FormCoalition(new("form", 1, "union", "bo", "union")); s.PledgeCoalition(new("join", 1, "union", "ann", "join")); },
            s => s.DeclareCoalitionAction(new("strike", Change, "union", "bo", "walkout", "strike", TargetActor: "emp")));
        SameAsInStep("joined a strike later", "coalitions", "coalition", 3, s => Union(s, withAnn: false),
            s => s.PledgeCoalition(new("join", Change, "union", "ann", "join")));
        SameAsInStep("left a strike later", "coalitions", "coalition", 4, s => Union(s, withAnn: true),
            s => s.PledgeCoalition(new("leave", Change, "union", "ann", "leave")));
        SameAsInStep("strike ended later", "coalitions", "coalition", 4, s => Union(s, withAnn: true),
            s => s.DeclareCoalitionAction(new("end", Change, "union", "bo", "walkout", "endStrike")));
        SameAsInStep("union dissolved later", "coalitions", "coalition", 4, s => Union(s, withAnn: true),
            s => s.PledgeCoalition(new("dissolve", Change, "union", "bo", "dissolve")));
        SameAsInStep("ostracized later", "coalitions", "coalition", 3,
            s => s.DefineNorm(new("norm", 1, "honest", "conduct", 5, 5, 1, "Deal fairly")),
            s =>
            {
                s.RecordSocial(new("saw", Change, "emp", "see", Subject: "ann", Predicate: "conduct", Value: "theft", Until: 100));
                s.ReportNormBreach(new("breach", Change, "honest", "emp", "ann", "saw"));
            });
    }

    // Expiry leaves no journal entry, so catch-up must find it whichever history is ahead.
    private static void CheckExpiry()
    {
        foreach (string kind in new[] { "strike", "boycott" })
            foreach (string ahead in new[] { "coalitions", "network" })
            {
                const long recorded = 15;
                void Expiring(EngineSession s)
                {
                    s.FormCoalition(new("form", 1, "union", "bo", "union"));
                    s.PledgeCoalition(new("join", 1, "union", "ann", "join"));
                    s.PledgeCoalition(new("join-cy", 1, "union", "cy", "join"));
                    s.DeclareCoalitionAction(new("stop", 1, "union", "bo", "walkout", kind, TargetActor: "emp", UntilTick: Change));
                }
                void Record(EngineSession s)
                {
                    if (ahead == "network") s.DefineSettlement(new("site", recorded, "hub"));
                    else s.FormCoalition(new("other", recorded, "guild", "dan", "guild"));
                }
                using var inStep = Found(Manifest("catch-up-expiry", "coalitions", "network"));
                Expiring(inStep);
                AdvanceTo(inStep, Change);
                AdvanceTo(inStep, recorded);
                Record(inStep);
                AdvanceTo(inStep, End);
                Require(Trips(inStep, "ann") > 1, $"{kind} expiry: reference never resumed work.");

                using var late = Found(Manifest("catch-up-expiry", "coalitions", "network"));
                Expiring(late);
                AdvanceTo(late, Behind);
                Record(late);
                AdvanceTo(late, End);
                Require(State(late) == State(inStep), $"{kind} expiry behind {ahead}: catch-up differs.\nin step: {State(inStep)}\ncaught up: {State(late)}");
            }
    }

    // Random rule changes: one world advances every tick, the other stops early and catches up in one target.
    private static void CheckRandomHistories()
    {
        int changes = 0, blocked = 0; long skipped = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            const long end = 60;
            using var stepped = Found(Manifest("catch-up-random", "coalitions", "network"));
            using var late = Found(Manifest("catch-up-random", "coalitions", "network"));
            var rng = new Random(seed);
            long stop = rng.Next(1, 30), known = 0;
            foreach (var s in new[] { stepped, late })
            {
                s.FormCoalition(new("form", 0, "union", "bo", "union"));
                s.DefineNorm(new("norm", 0, "honest", "conduct", 5, 5, 2, "Deal fairly"));
            }
            for (long t = 1; t <= end; t++)
            {
                int kind = rng.Next(12);
                string who = rng.Next(2) == 0 ? "ann" : "cy";
                long until = t + rng.Next(2, 12);
                bool open = rng.Next(3) == 0;
                bool first = true, applied = false;
                foreach (var s in new[] { stepped, late })
                {
                    bool ok = Try(() =>
                    {
                        if (kind == 0) s.PledgeCoalition(new($"p{t}", t, "union", who, "join"));
                        else if (kind == 1) s.PledgeCoalition(new($"p{t}", t, "union", who, "leave"));
                        else if (kind == 2) s.DeclareCoalitionAction(new($"a{t}", t, "union", "bo", $"x{t}", "strike", TargetActor: "emp", UntilTick: open ? null : until));
                        else if (kind == 3) s.DeclareCoalitionAction(new($"a{t}", t, "union", "bo", $"x{t}", "boycott", TargetActor: "emp", UntilTick: until));
                        else if (kind == 4) s.DeclareCoalitionAction(new($"e{t}", t, "union", "bo", $"x{t - 3}", "endStrike"));
                        else if (kind == 5 && t > 40)
                        {
                            s.RecordSocial(new($"see{t}", t, "emp", "see", Subject: who, Predicate: "conduct", Value: $"theft{t}", Until: t + 50));
                            s.ReportNormBreach(new($"b{t}", t, "honest", "emp", who, $"see{t}"));
                        }
                        else if (kind == 6) s.DefineSettlement(new($"s{t}", t, $"place{t}"));
                    });
                    Require(first || ok == applied, $"seed {seed}: worlds disagreed on the change at {t}.");
                    (first, applied) = (false, ok);
                }
                if (applied && (kind is >= 0 and <= 4 or 6 || kind == 5 && t > 40)) { changes++; known = t; }
                AdvanceTo(stepped, t);
                if (t <= stop) AdvanceTo(late, t);
            }
            // One target covers everything recorded. Past that the clock is no longer behind and the host paces it.
            if (known > stop) { AdvanceTo(late, known); skipped += known - stop; }
            for (long t = Math.Max(known, stop) + 1; t <= end; t++) AdvanceTo(late, t);
            if (Trips(stepped, "ann") + Trips(stepped, "cy") < 25) blocked++;
            Require(State(late) == State(stepped), $"seed {seed}, stopped at {stop}: catch-up differs.\nin step: {State(stepped)}\ncaught up: {State(late)}");
        }
        Require(changes > 500 && blocked > 5 && skipped > 1_500, $"Random histories are too quiet: {changes} changes, {blocked} worlds lost shifts, {skipped} ticks caught up.");
    }

    private static bool Try(Action attempt)
    {
        try { attempt(); return true; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return false; }
    }

    // Stopping, saving and reopening after every single step must land on the same checkpoint bytes.
    private static void CheckInterrupted(string root)
    {
        var manifest = Manifest("catch-up-saved", "coalitions", "network");
        string whole = Path.Combine(root, "catch-up-whole.sim"), parts = Path.Combine(root, "catch-up-parts.sim");
        foreach (string slot in new[] { whole, parts })
        {
            using var s = Found(manifest, slot);
            Union(s, withAnn: true);
            AdvanceTo(s, Behind);
            s.PledgeCoalition(new("leave", Change, "union", "ann", "leave"));
            s.DefineSettlement(new("site", Change + 1, "hub"));
            s.Save();
        }
        using (var s = EngineSession.Connect(manifest, whole))
        {
            AdvanceTo(s, End);
            s.Save();
        }
        int reopened = 0;
        for (bool reached = false; !reached; reopened++)
        {
            Require(reopened < 64, "Interrupted catch-up never finished.");
            using var s = EngineSession.Connect(manifest, parts);
            reached = s.AdvanceWorkday(new(End, 1)).Reached;
            s.Save();
        }
        Require(reopened > 5, "Interrupted catch-up was not interrupted.");
        Require(File.ReadAllBytes(whole).AsSpan().SequenceEqual(File.ReadAllBytes(parts)), "Interrupted catch-up produced a different checkpoint.");
    }

    // Catch-up is safe for travellers because a roster member can never have been one.
    private static void CheckTravellers()
    {
        using var s = Found(Manifest("catch-up-travel", "network"));
        s.DefineSettlement(new("a", 0, "hub"));
        s.DefineSettlement(new("b", 0, "far"));
        s.DefineRoute(new("road", 0, "road", "hub", "far", 1, 2));
        Reject<ArgumentException>(() => s.DispatchCaravan(new("go-ann", 5, "c-ann", "road", "hub", "far", "ann")), "schedule");

        using var t = EngineSession.Connect(Manifest("catch-up-roster", "network"));
        t.BindActor(new("dan", "dan", "person"));
        t.BindActor(new("emp", "emp", "person"));
        t.OpenAccount(new("dan", "coin", 0));
        t.OpenAccount(new("emp", "coin", 100));
        t.DefineSettlement(new("a", 0, "hub"));
        t.DefineSettlement(new("b", 0, "far"));
        t.DefineRoute(new("road", 0, "road", "hub", "far", 1, 2));
        Require(t.DispatchCaravan(new("go", 0, "c", "road", "hub", "far", "dan")), "Unscheduled traveller was refused.");
        var roster = new WorkdaySetup([new("dan", "hub", "dan")], [new("r", "hub", "far", "ore", "emp", 5, 1, 1, 1, 1)]);
        Reject<ArgumentException>(() => t.SetUpWorkday(roster), "timeline");
        t.ArriveCaravan(new("arrive", 2, "c"));
        Reject<ArgumentException>(() => t.SetUpWorkday(roster), "timeline");
    }

    // Only the workday looks back. Social choices read present-day coalition rules, which is sound because
    // these two gates never let behavior run behind coalition history.
    private static void CheckSocialClock(string root)
    {
        string[] provides = ["actorIds", "witnesses", "opportunities", "actionOutcomes"];
        string[] lives = ["identity", "social", "coalitions", "behavior"];
        string slot = Path.Combine(root, "catch-up-social.sim");
        using (var s = EngineSession.Connect(new(1, "catch-up-social", provides, lives)))
        {
            s.BindActor(new("bo", "bo", "resident"));
            Require(s.FormCoalition(new("form", 0, "guild", "bo", "guild")), "Control: coalition refused at the behavior tick.");
            Reject<ArgumentException>(() => s.FormCoalition(new("ahead", 10, "other", "bo", "guild")), "shared behavior tick");
        }
        using (var s = EngineSession.Connect(new(1, "catch-up-social", provides, ["identity", "social", "coalitions"]), slot))
        {
            s.BindActor(new("bo", "bo", "resident"));
            s.FormCoalition(new("form", 10, "guild", "bo", "guild"));
            s.Save();
        }
        Reject<ArgumentException>(() => EngineSession.Connect(new(1, "catch-up-social", provides, lives), slot).Dispose(), "ahead of behavior");
    }

    private static void CheckSignals()
    {
        using var s = Found(Manifest("catch-up-signals", "commerce", "institutions", "markets", "network"));
        s.DefineSettlement(new("site", 0, "hub"));
        s.ConfigureMarket(new("market", 0, "hub", "flour", 100, 50, 200, 1_000));
        for (int i = 1; i <= 13; i++) s.RecordMarketSignal(new($"short-{i}", i, "hub", "flour", "shortage", 1));
        var now = s.SettlementSignals();
        Require(now.AsOfTick == 13 && now.Tick == 0 && now.Settlements.Single().MarketStressScore == 100,
            $"Default signals are stale: asOf {now.AsOfTick}, stress {now.Settlements.Single().MarketStressScore}.");
        Require(s.SettlementSignals(new(AsOfTick: 13)).Settlements.SequenceEqual(now.Settlements), "Default signals differ from the newest tick.");
        Require(s.SettlementSignals(new(AsOfTick: 0)).Settlements.Single().MarketStressScore == 0, "Historical signals lost their history.");
        s.RecordLifecycle(new("seed", 15, "bo", "seed", HomeSite: "hub"));
        now = s.SettlementSignals();
        Require(now.AsOfTick == 15 && now.Settlements.Single().ActivePopulation == 1, "Default signals missed a newer resident.");
        Require(s.SettlementSignals(new(AsOfTick: 13)).Settlements.Single().ActivePopulation == 0, "Historical signals counted a later resident.");
    }

    public static void Check(string root)
    {
        CheckRules();
        CheckExpiry();
        CheckRandomHistories();
        CheckInterrupted(root);
        CheckTravellers();
        CheckSocialClock(root);
        CheckSignals();
        Console.WriteLine("PASS: #292 workday catch-up judges each shift by the rules of its tick, resumes across saves, and default settlement signals are current.");
    }

    // Reports every section instead of stopping at the first failure.
    public static int Diagnose(string root)
    {
        int failed = 0;
        foreach (var (name, check) in new (string, Action)[]
                 { ("rules", CheckRules), ("expiry", CheckExpiry), ("random", CheckRandomHistories), ("interrupted", () => CheckInterrupted(root)), ("travellers", CheckTravellers), ("social", () => CheckSocialClock(root)), ("signals", CheckSignals) })
            try { check(); Console.WriteLine($"ok   {name}"); }
            catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.GetType().Name}: {ex.Message}"); }
        return failed;
    }
}
