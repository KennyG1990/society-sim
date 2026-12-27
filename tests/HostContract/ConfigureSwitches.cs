#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>Switching interdependent modules on while their dependencies go off in the same Configure call (#646).</summary>
internal static class ConfigureSwitchesContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string contains) where T : Exception
    {
        try { attempt(); }
        catch (T ex)
        {
            Require(ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase),
                $"Wrong exception '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name} containing '{contains}'.");
    }

    private static string MarketsJson(EngineSession s) =>
        JsonSerializer.Serialize(s.MarketStatus(new("world")), EngineSession.Json);

    private static string CoalitionsJson(EngineSession s) =>
        JsonSerializer.Serialize(s.CoalitionStatus(), EngineSession.Json);

    private static void CheckMarketsAndLawSwitches()
    {
        static HostManifest With(bool markets, bool law, bool memory)
        {
            var provides = new List<string> { "actorIds", "accountIds", "openingBalances" };
            var modules = new List<string> { "identity", "social", "economy", "commerce", "institutions" };
            if (markets) modules.Add("markets");
            if (law)
            {
                modules.Add("law");
                provides.AddRange(["incidentReports", "ruleDefinitions"]);
            }
            if (memory)
            {
                modules.Add("memory");
                provides.Add("witnesses");
            }
            return new(1, "cfg-mkt-law", [.. provides.Distinct(StringComparer.Ordinal)], [.. modules])
            {
                CheckpointEncoding = "br2",
                Compaction = new(1, 1, 1)
            };
        }

        byte[] save;
        string expectedMarkets;
        using (var s = EngineSession.Connect(With(markets: true, law: true, memory: true)))
        {
            foreach (string id in new[] { "mayor", "buyer", "seller" })
                s.BindActor(new(id, id, "person"));
            s.BindActor(new("watcher", "watcher", "person", Capabilities: ["witness"]));
            s.OpenAccount(new("buyer", "coin", 2_000));
            s.OpenAccount(new("seller", "coin", 500));
            s.OpenAccount(new("treasury", "coin", 0));

            s.RecordSocial(new("fnd", 0, "mayor", "found", Subject: "council"));
            foreach (string id in new[] { "buyer", "seller", "watcher" })
            {
                s.RecordSocial(new($"jn-{id}", 0, id, "join", Subject: "council"));
                s.RecordSocial(new($"vt-{id}", 0, id, "support", Subject: "council", Other: "mayor"));
            }
            s.Govern(new("chr", 0, "council", "mayor", "charter", Site: "hub", Account: "treasury"));

            s.ConfigureMarket(new("cfg-sp", 0, "hub", "spice", 100, 50, 200));
            s.SetTaxPolicy(new("tax-ban", 1, "council", "mayor", "hub", 2000, Good: "spice", Prohibited: true));
            s.Trade(new("lot-sp", "stock", "seller", 1, Site: "hub", Good: "spice", Units: 5));
            s.MarketTrade(new("cov-1", 1, "buyer", "seller", "hub", "spice", "lot-sp", 3, 50, Covert: true, Witnesses: ["watcher"]));

            s.Observe(new("obs-cov", 1, "Observed covert spice sale.", ["watcher"], Site: "hub", Kind: "smuggle", Subject: "seller"));
            s.Report(new("rep-hub", "watcher", "hub", "smuggle", 1, Subject: "seller"));
            s.Adjudicate(new("case-hub", "rep-hub", "mayor", 1, "upheld", ["obs-cov"]));
            Require(s.SeizeCovert(new("sz-1", 1, "council", "mayor", "cov-1", "case-hub", "seller", 75)),
                "Setup: seizeCovert failed.");

            save = s.ExportCheckpointBytes();
            expectedMarkets = MarketsJson(s);
        }

        // Direct #646 repro: open without markets (with law live), then turn markets ON while law goes OFF in the same Configure call.
        using (var exact = EngineSession.OpenFromBytes(With(markets: false, law: true, memory: true), save))
        {
            exact.Configure(With(markets: true, law: false, memory: true));
            Require(MarketsJson(exact) == expectedMarkets,
                "Markets ON + Law OFF Configure diverged from initial market state.");
        }

        // Exhaustive 8 x 8 matrix across (markets, law, memory) comparing Configure against direct OpenFromBytes.
        var combos = new (bool Markets, bool Law, bool Memory)[]
        {
            (false, false, false), (false, false, true), (false, true, false), (false, true, true),
            (true, false, false),  (true, false, true),  (true, true, false),  (true, true, true)
        };
        foreach (var to in combos)
        {
            string? directJson = null;
            if (to.Markets)
            {
                using var direct = EngineSession.OpenFromBytes(With(to.Markets, to.Law, to.Memory), save);
                directJson = MarketsJson(direct);
            }
            foreach (var from in combos)
            {
                using var g = EngineSession.OpenFromBytes(With(from.Markets, from.Law, from.Memory), save);
                g.Configure(With(to.Markets, to.Law, to.Memory));
                if (to.Markets)
                {
                    Require(MarketsJson(g) == directJson,
                        $"Switch {from} -> {to} diverged from direct OpenFromBytes.");
                }
            }
        }
    }

    private static void CheckCoalitionAndNetworkLiveFallbacks()
    {
        // 1. Coalitions ON + Behavior OFF parity after an actor retires with social exit recorded.
        static HostManifest CoalManifest(params string[] modules) =>
            new(1, "cfg-coal", ["actorIds", "witnesses", "opportunities", "actionOutcomes"], modules);

        byte[] coalSave;
        string expectedCoal;
        using (var s = EngineSession.Connect(CoalManifest("identity", "social", "behavior", "coalitions", "memory")))
        {
            s.DefineNeed(new("food", 100, 0));
            s.SetupAutonomy(new([new("home", [], [])], Execution: "host"));
            foreach (string who in new[] { "ann", "bob" })
            {
                s.BindActor(new(who, who, "person", Capabilities: ["witness"]));
                s.AddNeed(new(who, "food", 90));
                s.EnrollActor(new(who, "home"));
            }
            s.DefineNorm(new("n1", 0, "honesty", "conduct", 10, 8, 2, "Be honest."));
            s.FormCoalition(new("cl1", 0, "c1", "bob", "guild"));
            s.Observe(new("ev1", 0, "Breach.", ["bob"], Subject: "ann"));
            s.ReportNormBreach(new("br1", 0, "honesty", "bob", "ann", "ev1"));
            s.RetireActor(new("cfg-coal", "ret-ann", "ann", 1, 0, 0, "gone"));

            coalSave = s.ExportCheckpointBytes();
            expectedCoal = CoalitionsJson(s);
        }

        using (var cSwitch = EngineSession.OpenFromBytes(CoalManifest("identity", "social", "behavior", "memory"), coalSave))
        {
            cSwitch.Configure(CoalManifest("identity", "social", "coalitions", "memory"));
            Require(CoalitionsJson(cSwitch) == expectedCoal,
                "Coalitions ON + Behavior OFF diverged from initial retired-actor coalition state.");
        }

        // 2. Coalitions OFF + Behavior ON when live coalitions clock is ahead of initial behavior clock (0) must throw ArgumentException.
        using (var ahead = EngineSession.Connect(CoalManifest("identity", "social", "coalitions")))
        {
            ahead.BindActor(new("ann", "ann", "person"));
            ahead.FormCoalition(new("cl-5", 5, "c1", "ann", "guild"));
            Reject<ArgumentException>(() => ahead.Configure(CoalManifest("identity", "social", "behavior")), "ahead of behavior");
        }

        // 3. Economy vs Network switches: live caravan coin check + Economy ON / Network OFF when caravan is non-monetary.
        static HostManifest NetManifest(params string[] modules) =>
            new(1, "cfg-net", ["actorIds", "accountIds", "openingBalances"], modules);

        byte[] netCoinSave;
        using (var s = EngineSession.Connect(NetManifest("identity", "economy", "network")))
        {
            s.BindActor(new("lead", "lead", "person"));
            s.OpenAccount(new("lead", "coin", 100));
            s.DefineSettlement(new("s1", 0, "hub"));
            s.DefineSettlement(new("s2", 0, "mill"));
            s.DefineRoute(new("r1", 0, "road", "hub", "mill", 5, 1));
            s.DispatchCaravan(new("go-1", 0, "cv-1", "road", "hub", "mill", "lead", CoinEscrow: 25, CoinAccount: "lead"));
            netCoinSave = s.ExportCheckpointBytes();
        }

        Reject<InvalidDataException>(() => EngineSession.OpenFromBytes(NetManifest("identity", "network"), netCoinSave), "caravan coin");
        using (var gCoin = EngineSession.OpenFromBytes(NetManifest("identity", "economy", "network"), netCoinSave))
        {
            Reject<InvalidDataException>(() => gCoin.Configure(NetManifest("identity", "network")), "caravan coin");
        }
        using (var gEconLive = EngineSession.OpenFromBytes(NetManifest("identity", "economy", "network"), netCoinSave))
        {
            Reject<InvalidDataException>(() => gEconLive.Configure(new(1, "cfg-net", [], ["commerce"])), "market payments");
        }

        byte[] netSave;
        using (var s = EngineSession.Connect(NetManifest("identity", "economy", "network")))
        {
            s.BindActor(new("lead", "lead", "person"));
            s.OpenAccount(new("lead", "coin", 100));
            s.DefineSettlement(new("s1", 0, "hub"));
            s.DefineSettlement(new("s2", 0, "mill"));
            s.DefineRoute(new("r1", 0, "road", "hub", "mill", 5, 1));
            s.DispatchCaravan(new("go-1", 0, "cv-1", "road", "hub", "mill", "lead"));
            netSave = s.ExportCheckpointBytes();
        }

        // Parity check: Economy ON + Network OFF for a non-monetary caravan (networkForEconomy also preserves legacy br2 balancesOnly caravan ledgers).
        using (var g = EngineSession.OpenFromBytes(NetManifest("identity", "network"), netSave))
        {
            g.Configure(NetManifest("identity", "economy"));
            Require(g.Balance("lead").Amount == 100,
                $"Expected economy ON + network OFF to preserve account balance 100, got {g.Balance("lead").Amount}.");
        }

        // 4. Affect OFF + Behavior ON when live affect clock is ahead of initial behavior clock (0) must throw ArgumentException.
        using (var affAhead = EngineSession.Connect(CoalManifest("identity", "social", "memory", "affect")))
        {
            affAhead.BindActor(new("ann", "ann", "person", Capabilities: ["witness"]));
            affAhead.Observe(new("ev-h", 5, "Harsh winter.", ["ann"]));
            affAhead.RecordAffect(new("af-5", 5, "ann", "hardship", "ev-h"));
            Reject<ArgumentException>(() => affAhead.Configure(CoalManifest("identity", "social", "memory", "behavior")), "ahead of behavior");
        }

        // 5. Social OFF + Behavior ON (live social) and OpenFromBytes with parked social > 0 must both throw ArgumentException.
        byte[] socBytes;
        using (var socAhead = EngineSession.Connect(new(1, "cfg-soc", ["actorIds", "witnesses"], ["identity", "social"])))
        {
            socAhead.BindActor(new("ann", "ann", "person", Capabilities: ["witness"]));
            socAhead.RecordSocial(new("saw", 5, "ann", "see", Subject: "well", Predicate: "state", Value: "dry"));
            socBytes = socAhead.ExportCheckpointBytes();
            Reject<ArgumentException>(() => socAhead.Configure(
                new(1, "cfg-soc", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])),
                "ahead of behavior");
        }
        Reject<ArgumentException>(() => EngineSession.OpenFromBytes(
            new(1, "cfg-soc", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]),
            socBytes), "ahead of behavior");
    }

    public static void Check(string directory)
    {
        CheckMarketsAndLawSwitches();
        CheckCoalitionAndNetworkLiveFallbacks();
        Console.WriteLine("PASS: ConfigureSwitches (#646) live fallbacks across markets+law, commerce+economy, coalitions+behavior, affect+behavior, social+behavior, and economy+network.");
    }
}
