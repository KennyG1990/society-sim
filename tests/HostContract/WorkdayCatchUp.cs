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
        CheckInterrupted(root);
        CheckTravellers();
        CheckSignals();
        Console.WriteLine("PASS: #292 workday catch-up judges each shift by the rules of its tick, resumes across saves, and default settlement signals are current.");
    }

    // Reports every section instead of stopping at the first failure.
    public static int Diagnose(string root)
    {
        int failed = 0;
        foreach (var (name, check) in new (string, Action)[]
                 { ("rules", CheckRules), ("interrupted", () => CheckInterrupted(root)), ("travellers", CheckTravellers), ("signals", CheckSignals) })
            try { check(); Console.WriteLine($"ok   {name}"); }
            catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.GetType().Name}: {ex.Message}"); }
        return failed;
    }
}
