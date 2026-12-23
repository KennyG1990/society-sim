#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class DiplomacyContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Reject<T>(Action attempt, string? contains = null) where T : Exception
    {
        try { attempt(); }
        catch (T ex)
        {
            if (contains != null && !ex.Message.Contains(contains, StringComparison.OrdinalIgnoreCase))
                throw new Exception($"Wrong exception '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static HostManifest Manifest(
        string world,
        string[]? extraModules = null,
        string[]? extraProvides = null,
        string? encoding = null,
        bool includeDiplomacy = true)
    {
        string[] enable = includeDiplomacy
            ? ["identity", "diplomacy", .. (extraModules ?? [])]
            : ["identity", .. (extraModules ?? [])];
        string[] provides = ["actorIds", .. (extraProvides ?? [])];
        return new(1, world, provides, enable) { CheckpointEncoding = encoding };
    }

    private static JsonObject ReadCheckpointRoot(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        Require(nl > 0, "Invalid checkpoint header.");
        string header = Encoding.UTF8.GetString(raw, 0, nl + 1);
        byte[] body = raw[(nl + 1 + 32)..];
        string jsonText;
        if (header == "SocietySim.Host/1\n")
        {
            jsonText = Encoding.UTF8.GetString(body);
        }
        else
        {
            using var ms = new MemoryStream(body);
            using var br = new BrotliStream(ms, CompressionMode.Decompress);
            using var sr = new StreamReader(br, Encoding.UTF8);
            jsonText = sr.ReadToEnd();
        }
        return JsonNode.Parse(jsonText)!.AsObject();
    }

    private static void RecomputeInnerDigest(JsonObject root)
    {
        var dNode = root["diplomacy"]!.AsObject();
        var img = JsonSerializer.Deserialize<DiplomacyImage>(dNode.ToJsonString(), EngineSession.Json)!;
        dNode["stateDigest"] = DiplomacyBook.ComputeImageDigest(img);
    }

    private static void WriteTamperAndExpectReject(
        HostManifest mf,
        string slot,
        Action<JsonObject> mutate,
        bool recomputeInnerDigest = true,
        string? contains = null)
    {
        string badSlot = slot + "." + Guid.NewGuid().ToString("N")[..8] + ".tamper.sim";
        var root = ReadCheckpointRoot(slot);
        mutate(root);
        if (recomputeInnerDigest && root["diplomacy"] != null)
            RecomputeInnerDigest(root);
        byte[] plain = Encoding.UTF8.GetBytes(root.ToJsonString());
        byte[] payload;
        byte[] header;
        if (mf.CheckpointEncoding == "br2")
        {
            using var ms = new MemoryStream();
            using (var br = new BrotliStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                br.Write(plain, 0, plain.Length);
            payload = ms.ToArray();
            header = Encoding.UTF8.GetBytes("SocietySim.Host/E\n");
        }
        else if (mf.CheckpointEncoding == "br1")
        {
            using var ms = new MemoryStream();
            using (var br = new BrotliStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                br.Write(plain, 0, plain.Length);
            payload = ms.ToArray();
            header = Encoding.UTF8.GetBytes("SocietySim.Host/B\n");
        }
        else
        {
            payload = plain;
            header = Encoding.UTF8.GetBytes("SocietySim.Host/1\n");
        }
        byte[] digest = SHA256.HashData(payload);
        using (var fs = File.Create(badSlot))
        {
            fs.Write(header, 0, header.Length);
            fs.Write(digest, 0, digest.Length);
            fs.Write(payload, 0, payload.Length);
        }
        try
        {
            Reject<InvalidDataException>(() =>
            {
                using var _ = EngineSession.Connect(mf, badSlot);
            }, contains);
        }
        finally
        {
            File.Delete(badSlot);
            File.Delete(badSlot + ".lock");
        }
    }

    private static void AdvanceUntilActorDone(EngineSession s, long until, ref long batch)
    {
        for (int i = 0; i < 64; i++)
        {
            var res = s.AdvanceAutonomy(new(until, 128, ++batch));
            if (res.Tick >= until && res.CaughtUp) return;
        }
        throw new Exception($"Autonomy did not catch up to {until}.");
    }

    public static void Check(string root)
    {
        CheckCatalogMissingDepAndOptOutParity(root);
        CheckTreatiesPrecedenceAndAccess(root);
        CheckBreachesEncountersAndCohesion(root);
        CheckPostureRulesAndLiveSensorsSupplyCommand(root);
        CheckPovIsolationSparseDenseAndReplay(root);
        CheckRolloverAtomicityAndTransitionBudget(root);
        CheckWakeupsDeltaForkAndTamper(root);
        Console.WriteLine("PASS: Diplomacy (#264 V6-S6) multi-party treaties, breaches, encounters, posture rules, POV, rollover & tamper checks.");
    }

    private static void CheckCatalogMissingDepAndOptOutParity(string root)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps.TryGetValue("diplomacy", out var cap) && cap.Module == "diplomacy" && cap.Version == 1,
            "Missing diplomacy v1 capability.");
        var spec = ModuleCatalog.Describe().Single(m => m.Id == "diplomacy");
        Require(spec.RequiresModules!.SequenceEqual(["identity"]), "Unexpected diplomacy module dependencies.");
        Require(spec.Owns!.Order().SequenceEqual(["diplomaticTreaties", "encounters", "postureRules"]), "Unexpected diplomacy owned claims.");
        string[] expectedOps =
        [
            "advanceDiplomacy", "defineDiplomaticTreaty", "definePostureRule",
            "diplomacyStatus", "evaluateDiplomacyAccess", "evaluatePosture",
            "recordEncounter", "reportTreatyBreach", "setCohesionState"
        ];
        Require(spec.Operations!.Order().SequenceEqual(expectedOps), "Unexpected diplomacy operations catalog.");

        var planMissingDep = ModuleCatalog.Check(new(1, "w-dip-nodep", ["actorIds"], ["diplomacy"]));
        Require(!planMissingDep.Ready && planMissingDep.Problems.Any(p => p.Code == "missingModule"),
            "Expected missing dependency rejection without identity.");

        foreach (string? enc in new string?[] { null, "br1", "br2" })
        {
            string tag = enc ?? "plain";
            string slotOff1 = Path.Combine(root, $"dip-opt-off1-{tag}.sim");
            string slotOff2 = Path.Combine(root, $"dip-opt-off2-{tag}.sim");
            string slotOn = Path.Combine(root, $"dip-opt-on-{tag}.sim");
            var mfOff = Manifest($"w-dip-opt-{tag}", ["behavior"], ["opportunities", "actionOutcomes"], enc, includeDiplomacy: false);
            var mfOn = Manifest($"w-dip-opt-{tag}", ["behavior"], ["opportunities", "actionOutcomes"], enc, includeDiplomacy: true);

            foreach (var (mf, slot) in new[] { (mfOff, slotOff1), (mfOff, slotOff2), (mfOn, slotOn) })
            {
                using var s = EngineSession.Connect(mf, slot);
                s.DefineNeed(new("rest", 100, 2, 10));
                s.DefineResource(new("bunk", 100));
                s.DefineAction(new("sleep", 1, "bunk", 1, 1, [new("rest", 40)]));
                s.SupplyTarget(new("cot-1", "bunk", 20, 1));
                s.SetupAutonomy(new([new("camp", [], ["cot-1"])], Execution: "host"));
                s.BindActor(new("hk-1", "scout-1", "generic", Affiliations: ["guild-a"]));
                s.AddNeed(new("scout-1", "rest", 75));
                s.EnrollActor(new("scout-1", "camp"));
                long b = 0;
                AdvanceUntilActorDone(s, 10, ref b);
                s.Save();
            }

            Require(File.ReadAllBytes(slotOff1).SequenceEqual(File.ReadAllBytes(slotOff2)),
                $"Opt-out {tag} saves must be byte-identical.");
            var rootOff = ReadCheckpointRoot(slotOff1);
            var rootOn = ReadCheckpointRoot(slotOn);
            Require(!rootOff.ContainsKey("diplomacy"), "Opt-out checkpoint must omit diplomacy field.");
            Require(rootOff["behavior"]!.ToJsonString() == rootOn["behavior"]!.ToJsonString(),
                "Unused diplomacy altered behavior state.");

            using var sOff = EngineSession.Connect(mfOff, slotOff1);
            Reject<InvalidOperationException>(() => sOff.DiplomacyStatus(), "disabled");
        }
    }

    private static void CheckTreatiesPrecedenceAndAccess(string root)
    {
        string slot = Path.Combine(root, "dip-treaties.sim");
        var mf = Manifest("w-dip-tr");
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("hk-a", "envoy-a", "envoy", Affiliations: ["league-a"]));
        s.BindActor(new("hk-b", "envoy-b", "envoy", Affiliations: ["league-b"]));
        s.BindActor(new("hk-c", "envoy-c", "envoy", Affiliations: ["league-c"]));
        s.BindActor(new("hk-a2", "guard-a", "guard", Affiliations: ["league-a"]));

        // Same affiliation or self always allowed
        var sameAff = s.EvaluateDiplomacyAccess(new("envoy-a", "guard-a", "mutualDefense"));
        Require(sameAff.Allowed && sameAff.EffectiveRelation == "allied" && sameAff.Reason == "sameAffiliationOrSelf",
            "Same affiliation access failed.");

        // Neutral default with no treaties: transit & trade allowed; support/sharedAccess/mutualDefense denied
        Require(s.EvaluateDiplomacyAccess(new("league-a", "league-b", "transit")).Reason == "neutralDefault",
            "Neutral transit failed.");
        var defSup = s.EvaluateDiplomacyAccess(new("league-a", "league-b", "support"));
        Require(!defSup.Allowed && defSup.Reason == "noTreatyGrant", "Neutral support should deny.");

        // Multi-treaty precedence:
        // Truce (allowTrade=false) + Pact (allowTrade=true, allowSharedAccess=true) -> Allowed!
        Require(s.DefineDiplomaticTreaty(new("ev-t1", 0, "tr-truce", "establish", "truce", ["league-a", "league-b"])),
            "Establish truce failed.");
        var truceTrade = s.EvaluateDiplomacyAccess(new("league-a", "league-b", "trade"));
        Require(!truceTrade.Allowed && truceTrade.Reason == "blockedByTreaty" && truceTrade.BlockingTreatyIds.SequenceEqual(["tr-truce"]),
            "Solo restrictive truce should block trade.");

        Require(s.DefineDiplomaticTreaty(new("ev-t2", 0, "tr-pact", "establish", "pact", ["league-a", "league-b", "league-c"])),
            "Establish 3-party pact failed.");
        var multiTrade = s.EvaluateDiplomacyAccess(new("envoy-a", "envoy-b", "trade"));
        Require(multiTrade.Allowed && multiTrade.Reason == "allowedByTreaty" && multiTrade.GrantingTreatyIds.SequenceEqual(["tr-pact"]),
            "Permissive pact should override soft truce restriction on trade.");

        // Suspend pact -> suspended treaty is NOT enforced, falling back to restrictive truce!
        Require(s.DefineDiplomaticTreaty(new("ev-s1", 1, "tr-pact", "suspend")), "Suspend pact failed.");
        var suspTrade = s.EvaluateDiplomacyAccess(new("league-a", "league-b", "trade"));
        Require(!suspTrade.Allowed && suspTrade.BlockingTreatyIds.SequenceEqual(["tr-truce"]),
            "Suspended pact should not override truce.");
        var suspPosture = s.EvaluatePosture(new(AffiliationId: "league-a"));
        Require(!suspPosture.ActiveTreatyIds.Contains("tr-pact"), "Suspended treaty must not appear in ActiveTreatyIds.");

        // Resume pact, then give notice (noticeTicks=4 => ends at t=6), cancel notice, re-notice (noticeTicks=0 => immediate terminate)
        Require(s.DefineDiplomaticTreaty(new("ev-r1", 2, "tr-pact", "resume")), "Resume failed.");
        Require(s.DefineDiplomaticTreaty(new("ev-n1", 2, "tr-pact", "giveNotice", NoticeTicks: 4)), "Give notice failed.");
        Require(s.EvaluateDiplomacyAccess(new("league-a", "league-b", "sharedAccess", AsOfTick: 5)).Allowed,
            "Notice treaty must remain active before deadline.");
        Require(!s.EvaluateDiplomacyAccess(new("league-a", "league-b", "sharedAccess", AsOfTick: 6)).Allowed,
            "Notice treaty must project terminated at deadline.");
        Require(s.DiplomacyStatus(new(TreatyId: "tr-pact", AsOfTick: 6, IncludeInactive: true)).Treaties.Single().Status == "terminated",
            "Status asOfTick must project notice termination.");

        // Embargo hard-blocks even alongside an allied treaty!
        Require(s.DefineDiplomaticTreaty(new("ev-al", 3, "tr-allied", "establish", "allied", ["league-a", "league-c"])),
            "Establish allied failed.");
        Require(s.DefineDiplomaticTreaty(new("ev-em", 3, "tr-embargo", "establish", "embargoed", ["league-a", "league-c"], UntilTick: 10)),
            "Establish embargo failed.");
        var blockedByEmb = s.EvaluateDiplomacyAccess(new("league-a", "league-c", "trade"));
        Require(!blockedByEmb.Allowed && blockedByEmb.Reason == "blockedByTreaty" &&
                blockedByEmb.EffectiveRelation == "embargoed" &&
                blockedByEmb.BlockingTreatyIds.SequenceEqual(["tr-embargo"]),
            "Embargo must hard-block even when an allied treaty exists.");

        // Project Status past Both NoticeEndsTick (6) and UntilTick (10): tr-pact ends via notice at 6, tr-embargo expires at 10!
        var adv10 = s.AdvanceDiplomacy(new("ev-adv10", 10));
        Require(adv10.Applied && adv10.Transitions.Any(t => t.EntityId == "tr-pact" && t.Kind == "treatyTerminated" && t.Tick == 6) &&
                adv10.Transitions.Any(t => t.EntityId == "tr-embargo" && t.Kind == "treatyExpired" && t.Tick == 10),
            "Expected notice termination at 6 and embargo expiry at 10.");
        Require(s.EvaluateDiplomacyAccess(new("league-a", "league-c", "mutualDefense")).Allowed,
            "Allied mutualDefense must succeed once temporary embargo expires.");

        // Zero-tick immediate notice termination + M3/M4 guards (no giveNotice from suspended, no TreatyId reuse)
        Require(s.DefineDiplomaticTreaty(new("ev-nz", 10, "tr-allied", "giveNotice", NoticeTicks: 0)),
            "Zero-tick giveNotice failed.");
        Require(s.DiplomacyStatus(new(TreatyId: "tr-allied", IncludeInactive: true)).Treaties.Single().Status == "terminated",
            "Zero noticeTicks should terminate immediately.");
        Reject<ArgumentException>(() => s.DefineDiplomaticTreaty(new("ev-reuse", 10, "tr-allied", "establish", "pact", ["league-b", "league-c"])),
            "already exists");
        Require(s.DefineDiplomaticTreaty(new("ev-s2", 10, "tr-susp-test", "establish", "pact", ["league-a", "league-b"], NoticeTicks: 5)), "est susp");
        Require(s.DefineDiplomaticTreaty(new("ev-s3", 10, "tr-susp-test", "suspend")), "susp");
        Reject<ArgumentException>(() => s.DefineDiplomaticTreaty(new("ev-s4", 10, "tr-susp-test", "giveNotice")), "active");
    }

    private static void CheckBreachesEncountersAndCohesion(string root)
    {
        string slot = Path.Combine(root, "dip-encounters.sim");
        var mf = Manifest("w-dip-enc");
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("hk-a", "unit-a", "field", Affiliations: ["red"]));
        s.BindActor(new("hk-b", "unit-b", "field", Affiliations: ["blue"]));
        s.BindActor(new("hk-w", "observer-c", "observer", Affiliations: ["green"]));

        s.DefineDiplomaticTreaty(new("t-pact", 0, "tr-3p", "establish", "pact", ["red", "blue", "green"], BreachPolicy: "suspend"));
        s.DefineDiplomaticTreaty(new("t-truce", 0, "tr-bi", "establish", "truce", ["red", "blue"], BreachPolicy: "terminateToHostile"));

        // Encounter with unknown participant/witness must reject cleanly before mutating
        Reject<ArgumentException>(() => s.RecordEncounter(new("e-bad", 1, "enc-bad", "skirmish", "draw",
            [new("red", "draw", ParticipantActorIds: ["missing-actor"]), new("blue", "draw")])), "Unknown");

        // AutoDetectBreaches: blue initiates vs red => breaks tr-bi (terminateToHostile) + suspends tr-3p (suspend)
        Require(s.RecordEncounter(new("e-1", 2, "enc-1", "raid", "repelled",
            [
                new("red", "hold", AttritionBps: 3000, StrainDelta: 30, CohesionDelta: -45, MoraleDelta: -25, ParticipantActorIds: ["unit-a"]),
                new("blue", "repelled", AttritionBps: 2000, StrainDelta: 15, CohesionDelta: -15, MoraleDelta: -10, Initiator: true, ParticipantActorIds: ["unit-b"])
            ],
            SiteId: "border-pass", WitnessActorIds: ["observer-c"], AutoDetectBreaches: true)),
            "Encounter e-1 failed.");

        var st = s.DiplomacyStatus(new(IncludeInactive: true, IncludeHistory: true));
        Require(st.Treaties.Single(t => t.TreatyId == "tr-3p").Status == "suspended", "Expected tr-3p suspended on breach.");
        Require(st.Treaties.Single(t => t.TreatyId == "tr-bi").Status == "broken", "Expected tr-bi broken.");
        var synthetic = st.Treaties.Single(t => t.Relation == "hostile");
        Require(synthetic.MemberAffiliations.SequenceEqual(["blue", "red"]), "Synthetic hostile treaty pair mismatch.");
        var encView = st.Encounters.Single(e => e.EncounterId == "enc-1");
        Require(encView.DetectedBreachIds.Length == 2, "Expected 2 auto-detected breaches.");
        Require(string.CompareOrdinal(encView.DetectedBreachIds[0], encView.DetectedBreachIds[1]) < 0,
            "DetectedBreachIds must be canonically sorted.");

        // Linear cohesion projection verification
        s.SetCohesionState(new("c-rate", 2, "actor", "unit-a", RecoveryRatePerTick: 5, StrainDecayPerTick: 3, MoraleDecayPerTick: 2));
        var st4 = s.DiplomacyStatus(new(ObserverActorId: "unit-a", AsOfTick: 6));
        var ac = st4.CohesionStates.Single(c => c.Scope == "actor" && c.ScopeId == "unit-a");
        // Started at 100 - 45 = 55; after 4 ticks * 5 = 75; Strain 30 - 12 = 18; Morale -25 + 8 = -17
        Require(ac.Cohesion == 75 && ac.Strain == 18 && ac.Morale == -17,
            $"Unexpected projected cohesion state: {ac.Cohesion}/{ac.Morale}/{ac.Strain}.");

        // Manual breach on terminated treaty must fail
        Reject<ArgumentException>(() => s.ReportTreatyBreach(new("b-dead", 3, "br-dead", "tr-bi", "red", "blue")), "ended");

        // Codex P2 #1 regression: multi-victim terminateToHostile encounter must record breaches & hostile pairs for ALL victims
        s.BindActor(new("hk-al", "unit-al", "field", Affiliations: ["alpha"]));
        s.BindActor(new("hk-be", "unit-be", "field", Affiliations: ["beta"]));
        s.BindActor(new("hk-ga", "unit-ga", "field", Affiliations: ["gamma"]));
        s.DefineDiplomaticTreaty(new("t-tri", 3, "tr-tri", "establish", "allied", ["alpha", "beta", "gamma"], BreachPolicy: "terminateToHostile"));
        Require(s.RecordEncounter(new("e-tri", 4, "enc-tri", "raid", "repelled",
            [
                new("alpha", "repelled", Initiator: true, ParticipantActorIds: ["unit-al"]),
                new("beta", "hold", ParticipantActorIds: ["unit-be"]),
                new("gamma", "hold", ParticipantActorIds: ["unit-ga"])
            ],
            SiteId: "border-pass", AutoDetectBreaches: true)),
            "Multi-victim encounter e-tri failed.");
        var stTri = s.DiplomacyStatus(new(IncludeInactive: true, IncludeHistory: true));
        Require(stTri.Treaties.Single(t => t.TreatyId == "tr-tri").Status == "broken", "Expected tr-tri broken.");
        Require(stTri.RecentTransitions.Count(t => t.Kind == "treatyBroken" && t.EntityId == "tr-tri") == 1,
            "Expected exactly one treatyBroken transition for tr-tri.");
        var encTri = stTri.Encounters.Single(e => e.EncounterId == "enc-tri");
        Require(encTri.DetectedBreachIds.Length == 2,
            $"Expected 2 detected breaches on 3-party encounter, got {encTri.DetectedBreachIds.Length}.");
        var triBreaches = stTri.Breaches.Where(b => encTri.DetectedBreachIds.Contains(b.BreachId)).ToArray();
        Require(triBreaches.Select(b => b.VictimId).Order(StringComparer.Ordinal).SequenceEqual(["beta", "gamma"]),
            "Missing breach record for one of the initiated victims.");
        var hostTri = stTri.Treaties.Where(t => t.Relation == "hostile" && t.MemberAffiliations.Contains("alpha")).ToArray();
        Require(hostTri.Length == 2 &&
                hostTri.Any(t => t.MemberAffiliations.SequenceEqual(["alpha", "beta"])) &&
                hostTri.Any(t => t.MemberAffiliations.SequenceEqual(["alpha", "gamma"])),
            "Multi-victim terminateToHostile failed to escalate every offending/victim pair.");
        Require(!s.EvaluateDiplomacyAccess(new("alpha", "beta", "transit")).Allowed &&
                s.EvaluateDiplomacyAccess(new("alpha", "beta", "transit")).EffectiveRelation == "hostile" &&
                !s.EvaluateDiplomacyAccess(new("alpha", "gamma", "transit")).Allowed &&
                s.EvaluateDiplomacyAccess(new("alpha", "gamma", "transit")).EffectiveRelation == "hostile",
            "Hostile relation must block transit for both victim pairs.");

        // 4-party multi-initiator terminateToHostile: 2 initiators x 2 victims => 4 breaches, 4 hostile pairs, 1 treatyBroken
        s.BindActor(new("hk-p1", "unit-p1", "field", Affiliations: ["q-init1"]));
        s.BindActor(new("hk-p2", "unit-p2", "field", Affiliations: ["q-init2"]));
        s.BindActor(new("hk-p3", "unit-p3", "field", Affiliations: ["q-vic1"]));
        s.BindActor(new("hk-p4", "unit-p4", "field", Affiliations: ["q-vic2"]));
        s.DefineDiplomaticTreaty(new("t-quad", 4, "tr-quad", "establish", "allied",
            ["q-init1", "q-init2", "q-vic1", "q-vic2"], BreachPolicy: "terminateToHostile"));
        Require(s.RecordEncounter(new("e-quad", 5, "enc-quad", "raid", "repelled",
            [
                new("q-init1", "repelled", Initiator: true, ParticipantActorIds: ["unit-p1"]),
                new("q-init2", "repelled", Initiator: true, ParticipantActorIds: ["unit-p2"]),
                new("q-vic1", "hold", ParticipantActorIds: ["unit-p3"]),
                new("q-vic2", "hold", ParticipantActorIds: ["unit-p4"])
            ],
            SiteId: "border-pass", AutoDetectBreaches: true)),
            "4-party multi-initiator encounter e-quad failed.");
        var stQuad = s.DiplomacyStatus(new(IncludeInactive: true, IncludeHistory: true));
        Require(stQuad.Treaties.Single(t => t.TreatyId == "tr-quad").Status == "broken", "Expected tr-quad broken.");
        Require(stQuad.RecentTransitions.Count(t => t.Kind == "treatyBroken" && t.EntityId == "tr-quad") == 1,
            "Expected exactly one treatyBroken transition for tr-quad.");
        var encQuad = stQuad.Encounters.Single(e => e.EncounterId == "enc-quad");
        Require(encQuad.DetectedBreachIds.Length == 4,
            $"Expected 4 detected breaches on 4-party encounter, got {encQuad.DetectedBreachIds.Length}.");
        var quadBreaches = stQuad.Breaches.Where(b => encQuad.DetectedBreachIds.Contains(b.BreachId)).ToArray();
        foreach (string init in new[] { "q-init1", "q-init2" })
        {
            foreach (string vic in new[] { "q-vic1", "q-vic2" })
            {
                Require(quadBreaches.Any(b => b.OffenderId == init && b.VictimId == vic),
                    $"Missing breach record for ({init}, {vic}).");
                Require(!s.EvaluateDiplomacyAccess(new(init, vic, "transit")).Allowed &&
                        s.EvaluateDiplomacyAccess(new(init, vic, "transit")).EffectiveRelation == "hostile",
                    $"Expected hostile transit block for ({init}, {vic}).");
            }
        }
        Require(stQuad.Treaties.Count(t => t.Relation == "hostile" &&
                (t.MemberAffiliations.Contains("q-init1") || t.MemberAffiliations.Contains("q-init2"))) == 4,
            "Expected exactly 4 hostile pair treaties for 2x2 breach.");

        // 3-party multi-victim suspend breach policy: 1 initiator x 2 victims => 2 breaches, 1 treatySuspended
        s.BindActor(new("hk-s1", "unit-s1", "field", Affiliations: ["s-off"]));
        s.BindActor(new("hk-s2", "unit-s2", "field", Affiliations: ["s-vic1"]));
        s.BindActor(new("hk-s3", "unit-s3", "field", Affiliations: ["s-vic2"]));
        s.DefineDiplomaticTreaty(new("t-sus", 5, "tr-sus", "establish", "allied",
            ["s-off", "s-vic1", "s-vic2"], BreachPolicy: "suspend"));
        Require(s.RecordEncounter(new("e-sus", 6, "enc-sus", "raid", "repelled",
            [
                new("s-off", "repelled", Initiator: true, ParticipantActorIds: ["unit-s1"]),
                new("s-vic1", "hold", ParticipantActorIds: ["unit-s2"]),
                new("s-vic2", "hold", ParticipantActorIds: ["unit-s3"])
            ],
            SiteId: "border-pass", AutoDetectBreaches: true)),
            "3-party suspend encounter e-sus failed.");
        var stSus = s.DiplomacyStatus(new(IncludeInactive: true, IncludeHistory: true));
        Require(stSus.Treaties.Single(t => t.TreatyId == "tr-sus").Status == "suspended", "Expected tr-sus suspended.");
        Require(stSus.RecentTransitions.Count(t => t.Kind == "treatySuspended" && t.EntityId == "tr-sus") == 1,
            "Expected exactly one treatySuspended transition for tr-sus.");
        var encSus = stSus.Encounters.Single(e => e.EncounterId == "enc-sus");
        Require(encSus.DetectedBreachIds.Length == 2,
            $"Expected 2 detected breaches on 3-party suspend encounter, got {encSus.DetectedBreachIds.Length}.");
        var susBreaches = stSus.Breaches.Where(b => encSus.DetectedBreachIds.Contains(b.BreachId)).ToArray();
        Require(susBreaches.Select(b => b.VictimId).Order(StringComparer.Ordinal).SequenceEqual(["s-vic1", "s-vic2"]),
            "Missing suspend breach victim record.");
        Require(!s.EvaluateDiplomacyAccess(new("s-off", "s-vic1", "support")).Allowed &&
                s.EvaluateDiplomacyAccess(new("s-off", "s-vic1", "support")).EffectiveRelation == "neutral",
            "Suspended allied treaty must drop support access back to neutral.");
    }

    private static void CheckPostureRulesAndLiveSensorsSupplyCommand(string root)
    {
        string slot = Path.Combine(root, "dip-posture.sim");
        var mf = Manifest("w-dip-pos", ["behavior", "command", "regions", "sensors", "supply"], ["opportunities", "actionOutcomes"]);
        using var s = EngineSession.Connect(mf, slot);

        s.DefineNeed(new("stamina", 100, 1, 2));
        s.DefineResource(new("ration", 100));
        s.DefineAction(new("rest", 1, "ration", 1, 2, [new("stamina", 20)]));
        s.SupplyTarget(new("depot", "ration", 20, 1));
        s.SetupAutonomy(new([new("forward-base", ["rear-base"], ["depot"]), new("rear-base", ["forward-base"], [])], Execution: "host"));
        s.DefineRegion(new("reg-def", 0, "sector-north", SiteIds: ["forward-base"]));

        s.BindActor(new("hk-u1", "alpha-lead", "officer", Affiliations: ["coalition"]));
        s.BindActor(new("hk-u2", "alpha-mate", "crew", Affiliations: ["coalition"]));
        s.BindActor(new("hk-e1", "foe-unit", "scout", Affiliations: ["adversary"]));
        s.AddNeed(new("alpha-lead", "stamina", 80));
        s.EnrollActor(new("alpha-lead", "forward-base"));

        s.DefineCommandGroup(new("cg-root", 0, "a-corps", "alpha-lead", AffiliationId: "coalition",
            Members: [new("alpha-mate", "crew")], SiteId: "rear-base"));
        s.DefineCommandGroup(new("cg-1", 0, "squad-1", "alpha-lead", ParentGroupId: "a-corps", AffiliationId: "coalition",
            Members: [new("alpha-mate", "crew")], SiteId: "forward-base"));
        s.DefineSupplyNode(new("sn-1", 0, "node-1", "depot", "fuel", 0, AffiliationId: "coalition", SiteId: "forward-base"));
        s.RegisterSupplyConsumer(new("sc-aff", 0, "cons-aff", "node-1", "fuel", 0, 100, InitialBuffer: 90, TargetBuffer: 100,
            AffiliationId: "coalition"));
        s.RegisterSupplyConsumer(new("sc-grp", 0, "cons-grp", "node-1", "fuel", 25, 100, InitialBuffer: 70, TargetBuffer: 100,
            GroupId: "squad-1", AffiliationId: "coalition", SiteId: "forward-base"));
        // Rival site consumer with 0 buffer at shared forward-base must NOT pollute coalition (M2 #1)
        s.DefineSupplyNode(new("sn-rival", 0, "node-rival", "depot", "fuel", 0, AffiliationId: "adversary", SiteId: "forward-base"));
        s.RegisterSupplyConsumer(new("sc-rival", 0, "cons-rival", "node-rival", "fuel", 0, 100, InitialBuffer: 0, TargetBuffer: 100,
            AffiliationId: "adversary", SiteId: "forward-base"));
        // Large integer clamp regression test (M1): overflow guard when CurrentBuffer * 10_000 > int.MaxValue
        s.BindActor(new("hk-big", "big-unit", "heavy", Affiliations: ["mega-aff"]));
        s.DefineSupplyNode(new("sn-big", 0, "node-big", "depot", "fuel", 0, AffiliationId: "mega-aff"));
        s.RegisterSupplyConsumer(new("sc-big", 0, "cons-big", "node-big", "fuel", 0, 1_000_000_000, InitialBuffer: 1_000_000_000, TargetBuffer: 3_000,
            ActorId: "big-unit", AffiliationId: "mega-aff"));
        s.DefinePostureRule(new("pr-big", 0, "rule-big", "affiliation", "mega-aff", MinSupplyRatioBps: 5000, DefaultPosture: "patrol", DisengagePosture: "withdraw"));
        var bigEval = s.EvaluatePosture(new(ActorId: "big-unit"));
        Require(!bigEval.DisengageTriggered && bigEval.RecommendedPosture == "patrol", "Large supply buffer overflowed int ratio before clamp.");

        // Define rules across global / region / affiliation / group with priorities
        s.DefinePostureRule(new("pr-glob", 0, "rule-global", "global", Priority: 10, DefaultPosture: "standby", DisengagePosture: "evade"));
        s.DefinePostureRule(new("pr-reg", 0, "rule-region", "region", "sector-north", Priority: 100, DefaultPosture: "hold", DisengagePosture: "shelter"));
        s.DefinePostureRule(new("pr-grp", 0, "rule-group", "group", "squad-1", Priority: 150,
            DefaultPosture: "patrol", DisengagePosture: "withdraw", MinCohesion: 60, MaxAttritionBps: 3000,
            MinMorale: -30, MinSupplyRatioBps: 5000, HostileContactTrigger: true,
            RequiredReadinessTags: ["comms"], FallbackSiteId: "rear-base"));

        // Regions auto-resolution test (M2 #3): coalition affiliation actor at site forward-base (sector-north) matches region rule when RegionId omitted!
        s.BindActor(new("hk-reg", "reg-scout", "scout", Affiliations: ["coalition"]));
        s.AddNeed(new("reg-scout", "stamina", 80));
        s.EnrollActor(new("reg-scout", "forward-base"));
        var regEval = s.EvaluatePosture(new(ActorId: "reg-scout"));
        Require(regEval.WinningRuleId == "rule-region" && regEval.RecommendedPosture == "hold",
            $"Expected region rule from auto-resolved site region, got {regEval.WinningRuleId}");

        // Clean evaluation: resolves squad-1 (depth 1 beats a-corps depth 0!), coalition, forward-base, supply 70% (rival 0% ignored!) -> patrol!
        var okEval = s.EvaluatePosture(new(ActorId: "alpha-lead", ReadinessTags: ["comms"]));
        Require(okEval.WinningRuleId == "rule-group" && okEval.RecommendedPosture == "patrol" && !okEval.DisengageTriggered,
            "Expected normal patrol posture from live group/supply state.");

        // Establish hostile treaty with adversary and report identified foe sensor contact -> triggers live hostileContact!
        s.DefineDiplomaticTreaty(new("tr-war", 1, "tr-hostile", "establish", "hostile", ["coalition", "adversary"]));
        s.ReportSensorDetection(new("sd-1", 1, "trk-1", "coalition", "identified", 90,
            SiteId: "forward-base", SubjectId: "foe-unit", Category: "contact"));
        // Drain group consumer supply buffer to 20/100 (70 - 2*25 = 20 => 2000 < 5000) via AdvanceSupply -> triggers lowSupply!
        s.AdvanceSupply(new("sup-adv-2", 2));

        var trigEval = s.EvaluatePosture(new(ActorId: "alpha-mate", ReadinessTags: []));
        Require(trigEval.DisengageTriggered && trigEval.RecommendedPosture == "withdraw" && trigEval.FallbackSiteId == "rear-base",
            "Expected disengage due to live sensors/supply/readiness.");
        Require(trigEval.TriggeredReasons.Contains("lowSupply") &&
                trigEval.TriggeredReasons.Contains("hostileContact") &&
                trigEval.TriggeredReasons.Contains("missingReadiness"),
            $"Unexpected triggered reasons: {string.Join(',', trigEval.TriggeredReasons)}");

        // Explicit caller override supersedes live lookups cleanly
        var overrideEval = s.EvaluatePosture(new(ActorId: "alpha-mate", HostileContactCount: 0, SupplyRatioBps: 9000, ReadinessTags: ["comms"]));
        Require(!overrideEval.DisengageTriggered && overrideEval.RecommendedPosture == "patrol",
            "Explicit overrides must supersede live sensor/supply triggers.");

        // LOW-2(a): Supplying both ActorId and GroupId where group has AffiliationId == null still falls back to actor affiliation
        s.DefineCommandGroup(new("cg-noaff", 2, "detach-1", "alpha-lead", SiteId: "forward-base"));
        var bothEval = s.EvaluatePosture(new(ActorId: "alpha-lead", GroupId: "detach-1", HostileContactCount: 0, SupplyRatioBps: 9000));
        Require(bothEval.ActiveTreatyIds.Contains("tr-hostile"),
            "Actor+GroupId without group affiliation must fall back to actor affiliation.");

        // LOW-1: Reassigning scope/scopeId of an existing PostureRuleId must reject cleanly
        Reject<ArgumentException>(() => s.DefinePostureRule(new("pr-rebind", 2, "rule-global", "affiliation", "coalition")), "scope");

        // Finding #3 regression: IsHostilePairAt must treat observerAffiliationId strictly as affiliationId even when an ActorId collides
        s.BindActor(new("hk-adv-decoy", "adversary", "decoy", Affiliations: ["coalition"]));
        s.BindActor(new("hk-adv-ally", "adv-ally", "scout", Affiliations: ["adversary"]));
        s.DefinePostureRule(new("pr-adv", 2, "rule-adv", "affiliation", "adversary",
            Priority: 100, DefaultPosture: "patrol", DisengagePosture: "withdraw", HostileContactTrigger: true));
        s.ReportSensorDetection(new("sd-adv-ally", 2, "trk-adv-ally", "adversary", "identified", 90,
            SiteId: "rear-base", SubjectId: "adv-ally", Category: "contact"));
        var advAllyEval = s.EvaluatePosture(new(AffiliationId: "adversary", SiteId: "rear-base", SupplyRatioBps: 9000));
        Require(advAllyEval.WinningRuleId == "rule-adv" && !advAllyEval.DisengageTriggered,
            "ActorId matching affiliationId hijacked live hostile contact check against ally.");
        s.ReportSensorDetection(new("sd-adv-foe", 2, "trk-adv-foe", "adversary", "identified", 90,
            SiteId: "rear-base", SubjectId: "alpha-lead", Category: "contact"));
        var advFoeEval = s.EvaluatePosture(new(AffiliationId: "adversary", SiteId: "rear-base", SupplyRatioBps: 9000));
        Require(advFoeEval.DisengageTriggered && advFoeEval.TriggeredReasons.Contains("hostileContact"),
            "Expected hostileContact when adversary observed hostile coalition actor.");

        // Codex P2 #3 regression: >256 high-confidence friendly contacts must NOT truncate a lower-ranked stale hostile contact!
        string overflowSlot = Path.Combine(root, "dip-sensors-overflow.sim");
        var mfOverflow = Manifest("w-dip-sens-overflow", ["sensors"]);
        using (var so = EngineSession.Connect(mfOverflow, overflowSlot))
        {
            so.BindActor(new("hk-obs", "obs-lg", "scout", Affiliations: ["coalition-lg"]));
            so.BindActor(new("hk-foe", "foe-lg", "raider", Affiliations: ["raiders-lg"]));
            so.DefineDiplomaticTreaty(new("tr-ovf", 0, "tr-hostile-lg", "establish", "hostile", ["coalition-lg", "raiders-lg"]));
            so.ReportSensorDetection(new("sd-hostile", 0, "trk-hostile-tail", "coalition-lg", "identified", 65,
                SiteId: "sector-main", SubjectId: "foe-lg", Category: "contact"));
            so.AdvanceSensors(new("sa-10", 10));
            for (int i = 0; i < 265; i++)
            {
                so.BindActor(new($"hk-ally-{i}", $"ally-lg-{i:D3}", "patrol", Affiliations: ["coalition-lg"]));
                so.ReportSensorDetection(new($"sd-ally-{i}", 10, $"trk-ally-{i:D3}", "coalition-lg", "identified", 95,
                    SiteId: "sector-main", SubjectId: $"ally-lg-{i:D3}", Category: "contact"));
            }
            var truncatedView = so.QuerySensorContacts(new(AffiliationId: "coalition-lg", SiteId: "sector-main", IncludeLost: false, IncludeDisproven: false, Limit: 256));
            Require(truncatedView.Contacts.Length == 256 && truncatedView.Contacts.All(c => c.TrackId != "trk-hostile-tail"),
                "Test setup expected stale hostile track to sort beyond top 256 QuerySensors limit.");
            so.DefinePostureRule(new("pr-ovf", 10, "rule-ovf", "affiliation", "coalition-lg",
                DefaultPosture: "patrol", DisengagePosture: "withdraw", HostileContactTrigger: true));
            var ovfEval = so.EvaluatePosture(new(AffiliationId: "coalition-lg", SiteId: "sector-main", SupplyRatioBps: 9000));
            Require(ovfEval.DisengageTriggered && ovfEval.RecommendedPosture == "withdraw" && ovfEval.TriggeredReasons.Contains("hostileContact"),
                "EvaluatePosture missed hostile contact hidden beyond top 256 sensor contacts.");

            // Control: >256 friendly contacts with zero hostile contacts must NOT trigger hostileContact
            so.BindActor(new("hk-cln", "clean-obs", "scout", Affiliations: ["clean-lg"]));
            for (int i = 0; i < 265; i++)
            {
                so.ReportSensorDetection(new($"sd-cln-{i}", 10, $"trk-cln-{i:D3}", "clean-lg", "identified", 95,
                    SiteId: "sector-main", SubjectId: $"ally-lg-{i:D3}", Category: "contact"));
            }
            so.DefinePostureRule(new("pr-cln", 10, "rule-cln", "affiliation", "clean-lg",
                DefaultPosture: "patrol", DisengagePosture: "withdraw", HostileContactTrigger: true));
            var clnEval = so.EvaluatePosture(new(AffiliationId: "clean-lg", SiteId: "sector-main", SupplyRatioBps: 9000));
            Require(!clnEval.DisengageTriggered && clnEval.RecommendedPosture == "patrol",
                "Control >256 friendly contacts falsely triggered hostileContact.");
        }
    }

    private static void CheckPovIsolationSparseDenseAndReplay(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string sSp = Path.Combine(root, $"dip-sd-sp-{tag}.sim");
            string sDn = Path.Combine(root, $"dip-sd-dn-{tag}.sim");
            var mf = Manifest($"w-dip-sd-{tag}", encoding: enc);

            void Setup(EngineSession s)
            {
                s.BindActor(new("hk-1", "a-1", "agent", Affiliations: ["f-a"]));
                s.BindActor(new("hk-2", "b-1", "agent", Affiliations: ["f-b"]));
                s.BindActor(new("hk-3", "c-1", "agent", Affiliations: ["f-c"]));
                s.DefineDiplomaticTreaty(new("dt-1", 0, "tr-ab", "establish", "pact", ["f-a", "f-b"], NoticeTicks: 2, UntilTick: 18, BreachPolicy: "terminateToHostile"));
                s.DefineDiplomaticTreaty(new("dt-2", 0, "tr-bc", "establish", "allied", ["f-b", "f-c"], UntilTick: 12));
                s.DefinePostureRule(new("dr-a", 0, "rule-a", "affiliation", "f-a", DefaultPosture: "hold", UntilTick: 15));
                s.DefinePostureRule(new("dr-b", 0, "rule-b", "affiliation", "f-b", DefaultPosture: "advance"));
                s.RecordEncounter(new("de-1", 3, "enc-bc", "patrol", "draw",
                    [
                        new("f-b", "draw", CohesionDelta: -30, StrainDelta: 20, ParticipantActorIds: ["b-1"]),
                        new("f-c", "draw", CohesionDelta: -20, MoraleDelta: -10)
                    ],
                    AutoDetectBreaches: false));
                s.SetCohesionState(new("dc-b", 4, "affiliation", "f-b", RecoveryRatePerTick: 2, StrainDecayPerTick: 2));
                s.DefineDiplomaticTreaty(new("dt-not", 5, "tr-ab", "giveNotice", NoticeTicks: 5)); // ends at t=10
            }

            using (var sp = EngineSession.Connect(mf, sSp))
            {
                Setup(sp);
                sp.AdvanceDiplomacy(new("adv-20", 20));
                sp.Save();
            }
            using (var dn = EngineSession.Connect(mf, sDn))
            {
                Setup(dn);
                for (long t = 6; t <= 19; t++)
                    dn.AdvanceDiplomacy(new($"adv-step-{t}", t));
                dn.AdvanceDiplomacy(new("adv-20", 20));
                dn.Save();
            }

            using var rSp = EngineSession.Connect(mf, sSp);
            using var rDn = EngineSession.Connect(mf, sDn);
            var stSp = rSp.DiplomacyStatus(new(IncludeInactive: true, IncludeHistory: true));
            var stDn = rDn.DiplomacyStatus(new(IncludeInactive: true, IncludeHistory: true));
            Require(stSp.Tick == 20 && stSp.TransitionSequence == stDn.TransitionSequence, "Sequence diverged sparse vs dense.");
            Require(JsonSerializer.Serialize(stSp, EngineSession.Json) == JsonSerializer.Serialize(stDn, EngineSession.Json),
                $"Sparse vs dense DiplomacyStatus diverged for {tag}.");

            // Strict POV check for f-a: must NOT see tr-bc, rule-b, enc-bc, f-b cohesion, or f-b transitions
            var povA = rSp.DiplomacyStatus(new(ObserverActorId: "a-1", IncludeInactive: true, IncludeHistory: true));
            Require(povA.Treaties.All(t => t.TreatyId == "tr-ab"), "f-a leaked rival treaty.");
            Require(povA.PostureRules.All(r => r.RuleId == "rule-a"), "f-a leaked rival rule.");
            Require(povA.Encounters.Length == 0, "f-a leaked rival encounter.");
            Require(povA.CohesionStates.All(c => c.ScopeId is "f-a" or "a-1"), "f-a leaked rival cohesion.");
            Require(povA.RecentTransitions.All(tr => tr.EntityId is "tr-ab" or "rule-a"), "f-a leaked rival transitions.");
            // M4 #2/#3/#4: affiliation named "allied" sees nothing; actor whose ActorId == rival AffiliationId "f-b" sees zero of f-b; observer sequences re-index from 1!
            Require(povA.RecentTransitions.Select((tr, idx) => (tr, idx)).All(p => p.tr.Sequence == p.idx + 1L),
                "Observer RecentTransitions must be sequentially re-indexed from 1.");
            Require(rSp.DiplomacyStatus(new(ObserverAffiliationId: "allied", IncludeHistory: true)).RecentTransitions.Length == 0,
                "Relation string 'allied' must not match ObserverAffiliationId transitions.");
            rSp.BindActor(new("hk-col", "f-b", "decoy", Affiliations: ["f-a"]));
            Require(rSp.DiplomacyStatus(new(ObserverActorId: "f-b", IncludeInactive: true, IncludeHistory: true)).Encounters.Length == 0,
                "ActorId matching rival AffiliationId must not leak rival encounters.");
            // LOW-2(b): EvaluateDiplomacyAccess with ActorId "f-b" (bound to f-a) vs "b-1" (bound to f-b) must NOT self-match!
            var accCol = rSp.EvaluateDiplomacyAccess(new("f-b", "b-1", "mutualDefense"));
            Require(!accCol.Allowed && accCol.Reason != "sameAffiliationOrSelf",
                "ActorId matching another affiliationId must evaluate via actor's bound affiliations only.");
            // Also verify self-evaluation for a zero-affiliation bound actor still resolves as sameAffiliationOrSelf
            rSp.BindActor(new("hk-solo", "a-solo", "agent", Affiliations: []));
            var accSelf = rSp.EvaluateDiplomacyAccess(new("a-solo", "a-solo", "transit"));
            Require(accSelf.Allowed && accSelf.Reason == "sameAffiliationOrSelf",
                "Identical party IDs with zero affiliations must still match sameAffiliationOrSelf.");

            // L2 Defensive copy verification: mutating returned Status / Advance arrays does not corrupt stored state
            povA.Treaties[0].MemberAffiliations[0] = "corrupted";
            Require(rSp.DiplomacyStatus(new(TreatyId: "tr-ab", IncludeInactive: true)).Treaties[0].MemberAffiliations[0] == "f-a",
                "Mutating returned MemberAffiliations modified stored engine state.");

            // Replay idempotency after reload
            Require(!rSp.AdvanceDiplomacy(new("adv-20", 20)).Applied, "Replay advance must return applied=false.");
            Reject<ArgumentException>(() => rSp.AdvanceDiplomacy(new("adv-20", 21)), "Conflicting");
        }
    }

    private static void CheckRolloverAtomicityAndTransitionBudget(string root)
    {
        string slot = Path.Combine(root, "dip-rollover.sim");
        var mf = Manifest("w-dip-roll", encoding: "br2");
        long expectedFoldedEvents;
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("hk-1", "a-1", "agent", Affiliations: ["aff-1"]));
            s.BindActor(new("hk-2", "a-2", "agent", Affiliations: ["aff-2"]));

            // Rollover MaxTreaties (2_048): establish + terminate 2048 at t=1, then 1 more at t=2 => FoldedTreaties == 1
            for (int i = 0; i < DiplomacyBook.MaxTreaties; i++)
            {
                s.DefineDiplomaticTreaty(new($"tr-e-{i}", 1, $"t-{i}", "establish", "pact", ["aff-1", "aff-2"]));
                s.DefineDiplomaticTreaty(new($"tr-x-{i}", 1, $"t-{i}", "terminate"));
            }
            s.DefineDiplomaticTreaty(new("tr-e-over", 2, "t-over", "establish", "pact", ["aff-1", "aff-2"]));
            Require(s.DiplomacyStatus().FoldedTreaties == 1, "Expected treaty rollover at 2048.");

            // Rollover MaxPostureRules (2_048): define + deactivate 2048 at t=2, then 1 more at t=3 => FoldedPostureRules == 1
            for (int i = 0; i < DiplomacyBook.MaxPostureRules; i++)
                s.DefinePostureRule(new($"pr-d-{i}", 2, $"r-{i}", "global", Active: false));
            s.DefinePostureRule(new("pr-d-over", 3, "r-over", "global", Active: true));
            Require(s.DiplomacyStatus().FoldedPostureRules == 1, "Expected posture rule rollover at 2048.");

            // Rollover MaxEncounters (8_192) & MaxBreaches (8_192) & MaxCohesionStates (8_192) on same session:
            // Use t=3 for initial batch then t=4 to evict oldest
            for (int i = 0; i < DiplomacyBook.MaxCohesionStates; i++)
                s.SetCohesionState(new($"cs-r-{i}", 3, "affiliation", $"cs-aff-{i}", CohesionSet: 100));
            s.SetCohesionState(new("cs-r-over", 4, "affiliation", "cs-aff-over", CohesionSet: 100));
            Require(s.DiplomacyStatus().FoldedCohesionStates == 1, "Expected idle cohesion rollover at 8192.");

            for (int i = 0; i < DiplomacyBook.MaxEncounters; i++)
                s.RecordEncounter(new($"en-r-{i}", 4, $"enc-{i}", "patrol", "draw",
                    [new("aff-1", "draw"), new("aff-2", "draw")], AutoDetectBreaches: false));
            s.RecordEncounter(new("en-r-over", 5, "enc-over", "patrol", "draw",
                [new("aff-1", "draw"), new("aff-2", "draw")], AutoDetectBreaches: false));
            Require(s.DiplomacyStatus().FoldedEncounters == 1, "Expected encounter rollover at 8192.");

            for (int i = 0; i < DiplomacyBook.MaxBreaches - 1; i++)
                s.ReportTreatyBreach(new($"br-r-{i}", 5, $"b-{i}", "t-over", "aff-1", "aff-2"));

            // Atomic UndoLog rollback mid-encounter when breach #2 hits same-tick MaxBreaches capacity
            s.BindActor(new("hk-ca", "u-ca", "agent", Affiliations: ["cap-a"]));
            s.BindActor(new("hk-cb", "u-cb", "agent", Affiliations: ["cap-b"]));
            s.BindActor(new("hk-cc", "u-cc", "agent", Affiliations: ["cap-c"]));
            s.DefineDiplomaticTreaty(new("t-cap", 5, "tr-cap", "establish", "allied",
                ["cap-a", "cap-b", "cap-c"], BreachPolicy: "terminateToHostile"));
            var stBeforeCap = s.DiplomacyStatus(new(IncludeInactive: true, IncludeHistory: true));
            Reject<InvalidOperationException>(() => s.RecordEncounter(new("e-cap-fail", 5, "enc-cap-fail", "raid", "repelled",
                [
                    new("cap-a", "repelled", Initiator: true, ParticipantActorIds: ["u-ca"]),
                    new("cap-b", "hold", ParticipantActorIds: ["u-cb"]),
                    new("cap-c", "hold", ParticipantActorIds: ["u-cc"])
                ],
                AutoDetectBreaches: true)),
                "capacity");
            var stAfterCap = s.DiplomacyStatus(new(IncludeInactive: true, IncludeHistory: true));
            Require(stAfterCap.Treaties.Single(t => t.TreatyId == "tr-cap").Status == "active",
                "Rolled-back multi-victim encounter left tr-cap non-active.");
            Require(stAfterCap.Breaches.Length == DiplomacyBook.MaxBreaches - 1 &&
                    stAfterCap.TransitionSequence == stBeforeCap.TransitionSequence &&
                    stAfterCap.Encounters.All(e => e.EncounterId != "enc-cap-fail") &&
                    !stAfterCap.Treaties.Any(t => t.Relation == "hostile" && t.MemberAffiliations.Contains("cap-a")),
                "Mid-encounter MaxBreaches capacity failure leaked partial breaches, transitions, or hostile treaties.");

            s.ReportTreatyBreach(new($"br-r-{DiplomacyBook.MaxBreaches - 1}", 5, $"b-{DiplomacyBook.MaxBreaches - 1}", "t-over", "aff-1", "aff-2"));
            // Atomic rollback test: report same-tick duplicate breachId at capacity -> must preserve FoldedBreaches == 0
            Reject<ArgumentException>(() => s.ReportTreatyBreach(new("br-dup-check", 5, "b-0", "t-over", "aff-1", "aff-2")), "already exists");
            Require(s.DiplomacyStatus().FoldedBreaches == 0, "Failed same-tick breach must not evict prior breach.");

            s.ReportTreatyBreach(new("br-r-over", 6, "b-over", "t-over", "aff-1", "aff-2"));
            Require(s.DiplomacyStatus().FoldedBreaches == 1, "Expected breach rollover at 8192.");

            // Rollover MaxEvents (65_536) via fast advances: total events already ~4 + 4096 + 2049 + 8193*3 = ~30728, advance up to 65600
            long nextTick = 7;
            for (int k = 0; k < 36_000; k++)
            {
                s.AdvanceDiplomacy(new($"ev-adv-fill-{k}", nextTick++));
            }
            var finalSt = s.DiplomacyStatus(new(IncludeHistory: true));
            Require(finalSt.FoldedEvents > 0, $"Expected FoldedEvents > 0 after exceeding {DiplomacyBook.MaxEvents} events.");
            Require(finalSt.RecentTransitions.Length == DiplomacyBook.MaxTransitionHistory,
                "RecentTransitions should remain bounded at MaxTransitionHistory.");

            // Event older than clock / foldedThroughTick must reject safely, and observer POV zeroes folded counters
            Reject<ArgumentException>(() => s.DefinePostureRule(new("ev-too-old", 1, "r-bad", "global")), "nondecreasing");
            var povFolded = s.DiplomacyStatus(new(ObserverActorId: "a-1"));
            Require(povFolded.FoldedEvents == 0 && povFolded.FoldedTreaties == 0 && povFolded.FoldedBreaches == 0 &&
                    povFolded.FoldedEncounters == 0 && povFolded.FoldedPostureRules == 0 && povFolded.FoldedCohesionStates == 0,
                "Observer POV DiplomacyStatus must zero global folded counters.");

            // Rollback atomicity after AdvanceTo + ShiftedInitial wrapping across MaxTransitionHistory (1_024)
            s.DefineDiplomaticTreaty(new("tr-rb-set", nextTick, "tr-rb-exp", "establish", "pact", ["aff-1", "aff-2"], UntilTick: nextTick + 1));
            string preJson = JsonSerializer.Serialize(s.DiplomacyStatus(new(IncludeInactive: true, IncludeHistory: true)), EngineSession.Json);
            Reject<ArgumentException>(() => s.ReportTreatyBreach(new("br-rb-adv", nextTick + 1, "b-over", "t-over", "aff-1", "aff-2")), "already exists");
            Require(JsonSerializer.Serialize(s.DiplomacyStatus(new(IncludeInactive: true, IncludeHistory: true)), EngineSession.Json) == preJson,
                "Failed ReportTreatyBreach after AdvanceTo + ShiftedInitial wrap corrupted diplomacy state or indexes.");
            s.AdvanceDiplomacy(new("ev-rb-verify-exp", nextTick + 1));
            Require(s.DiplomacyStatus(new(TreatyId: "tr-rb-exp", IncludeInactive: true)).Treaties[0].Status == "expired",
                "Timed treaty index failed to expire tr-rb-exp after rolled-back AdvanceTo.");

            finalSt = s.DiplomacyStatus(new(IncludeHistory: true));
            expectedFoldedEvents = finalSt.FoldedEvents;
            s.Save();
        }
        using (var reloaded = EngineSession.Connect(mf, slot))
        {
            Require(reloaded.DiplomacyStatus().FoldedEvents == expectedFoldedEvents, "Reloaded foldedEvents mismatch.");
        }

        // LOW-1 & Finding #2: Evicted TreatyId & cross-scope PostureRuleId reuse must not leak transitions still present in recentTransitions
        string reuseSlot = Path.Combine(root, "dip-evict-reuse.sim");
        var mfReuse = Manifest("w-dip-reuse", encoding: "br2");
        using (var sr = EngineSession.Connect(mfReuse, reuseSlot))
        {
            sr.BindActor(new("hk-reuse", "aff-new1", "agent", Affiliations: ["aff-other"]));
            for (int i = 0; i < DiplomacyBook.MaxTreaties; i++)
            {
                string id = i == 1800 ? "aa-rt-0" : $"zz-rt-{i:D4}";
                string relA = i == 1800 ? "aff-x" : "aff-y";
                sr.DefineDiplomaticTreaty(new($"re-e-{i}", 1, id, "establish", "pact", [relA, "aff-z"]));
                sr.DefineDiplomaticTreaty(new($"re-t-{i}", 1, id, "terminate"));
            }
            sr.DefineDiplomaticTreaty(new("re-over", 2, "zz-rt-over", "establish", "pact", ["aff-y", "aff-z"]));
            sr.DefineDiplomaticTreaty(new("re-reuse-0", 3, "aa-rt-0", "establish", "pact", ["aff-new1", "aff-new2"]));
            var povNew = sr.DiplomacyStatus(new(ObserverAffiliationId: "aff-new1", IncludeInactive: true, IncludeHistory: true));
            var rt0Tr = povNew.RecentTransitions.Where(tr => tr.EntityId == "aa-rt-0").ToArray();
            Require(rt0Tr.Length == 1 && rt0Tr[0].Tick == 3,
                "Evicted TreatyId reuse leaked old transition from prior treaty.");

            for (int i = 0; i < DiplomacyBook.MaxPostureRules; i++)
            {
                bool target = i == 1600;
                string rid = target ? "aa-pr-0" : $"zz-pr-{i:D4}";
                string scope = target ? "actor" : "affiliation";
                string scopeId = target ? "aff-new1" : "aff-x";
                sr.DefinePostureRule(new($"rpr-d-{i}", 4, rid, scope, scopeId, Active: false));
            }
            sr.DefinePostureRule(new("rpr-over", 5, "zz-pr-over", "affiliation", "aff-x", Active: true));
            sr.DefinePostureRule(new("rpr-reuse-0", 6, "aa-pr-0", "affiliation", "aff-new1", Active: true));
            var povRuleNew = sr.DiplomacyStatus(new(ObserverAffiliationId: "aff-new1", IncludeInactive: true, IncludeHistory: true));
            var pr0Tr = povRuleNew.RecentTransitions.Where(tr => tr.EntityId == "aa-pr-0").ToArray();
            Require(pr0Tr.Length == 1 && pr0Tr[0].Tick == 6 && pr0Tr[0].SecondaryId == "aff-new1",
                "Evicted PostureRuleId reuse leaked prior cross-scope actor transition.");
        }

        // Finding #1 regression: RecordEncounter must protect its own touched idle scopes from eviction at MaxCohesionStates
        string protSlot = Path.Combine(root, "dip-enc-protect.sim");
        var mfProt = Manifest("w-dip-prot", encoding: "br2");
        using (var sp = EngineSession.Connect(mfProt, protSlot))
        {
            sp.SetCohesionState(new("cp-a", 1, "affiliation", "a-keep", CohesionSet: 100, RecoveryRatePerTick: 5));
            sp.SetCohesionState(new("cp-b", 1, "affiliation", "b-evict", CohesionSet: 100));
            sp.SetCohesionState(new("cp-c", 1, "affiliation", "c-keep-2", CohesionSet: 100, RecoveryRatePerTick: 4));
            for (int i = 0; i < DiplomacyBook.MaxCohesionStates - 3; i++)
                sp.SetCohesionState(new($"cp-z-{i}", 2, "affiliation", $"z-{i:D4}", CohesionSet: 100));

            sp.RecordEncounter(new("ep-ok", 2, "enc-p1", "patrol", "draw",
                [new("a-keep", "draw", CohesionDelta: -10), new("z-new-1", "draw")], AutoDetectBreaches: false));
            var stProt = sp.DiplomacyStatus(new(IncludeInactive: true));
            var keptA = stProt.CohesionStates.SingleOrDefault(c => c.Scope == "affiliation" && c.ScopeId == "a-keep");
            Require(stProt.CohesionStates.Length == DiplomacyBook.MaxCohesionStates && stProt.FoldedCohesionStates == 1 &&
                    keptA is { Cohesion: 90, RecoveryRatePerTick: 5 } &&
                    !stProt.CohesionStates.Any(c => c.ScopeId == "b-evict") &&
                    stProt.CohesionStates.Any(c => c.ScopeId == "z-new-1"),
                "RecordEncounter failed to protect touched scope or evict unprotected oldest idle scope.");

            Reject<InvalidOperationException>(() => sp.RecordEncounter(new("ep-fail", 2, "enc-p2", "patrol", "draw",
                [new("c-keep-2", "draw"), new("z-new-2", "draw")], AutoDetectBreaches: false)), "capacity");
            var stAfterFail = sp.DiplomacyStatus(new(IncludeInactive: true));
            Require(stAfterFail.CohesionStates.Length == DiplomacyBook.MaxCohesionStates && stAfterFail.FoldedCohesionStates == 1 &&
                    stAfterFail.CohesionStates.Single(c => c.ScopeId == "c-keep-2").RecoveryRatePerTick == 4,
                "Failed RecordEncounter at capacity corrupted protected scope state.");
            sp.Save();
        }
        using (var spReload = EngineSession.Connect(mfProt, protSlot))
        {
            Require(spReload.DiplomacyStatus().CohesionStates.Length == DiplomacyBook.MaxCohesionStates,
                "Protected encounter checkpoint failed reload cohesion count check.");
        }

        // Finding #4 regression: evicted synthetic hostile treaty ID must not collide while live breach history references it
        string synSlot = Path.Combine(root, "dip-synth-hostile.sim");
        var mfSyn = Manifest("w-dip-syn", encoding: "br2");
        using (var sh = EngineSession.Connect(mfSyn, synSlot))
        {
            sh.DefineDiplomaticTreaty(new("sy-keep-1", 1, "zz-keep-1", "establish", "pact", ["h-a", "h-x"]));
            sh.DefineDiplomaticTreaty(new("sy-e1", 1, "syn-base", "establish", "pact", ["h-a", "h-b"], BreachPolicy: "terminateToHostile"));
            sh.ReportTreatyBreach(new("sy-b1", 1, "b-sy-1", "syn-base", "h-a", "h-b"));
            string firstHostileId = sh.DiplomacyStatus().Treaties.Single(t => t.Relation == "hostile").TreatyId;
            sh.ReportTreatyBreach(new("sy-bpad", 2, "b-sy-pad", "zz-keep-1", "h-a", "h-x"));
            sh.ReportTreatyBreach(new("sy-bman", 3, "b-sy-man", firstHostileId, "h-a", "h-b"));
            sh.DefineDiplomaticTreaty(new("sy-term", 3, firstHostileId, "terminate"));

            for (int i = 0; i < DiplomacyBook.MaxTreaties - 3; i++)
            {
                sh.DefineDiplomaticTreaty(new($"sy-fe-{i}", 3, $"zz-f-{i:D4}", "establish", "pact", ["h-x", "h-y"]));
                sh.DefineDiplomaticTreaty(new($"sy-fx-{i}", 3, $"zz-f-{i:D4}", "terminate"));
            }
            sh.DefineDiplomaticTreaty(new("sy-keep-2", 4, "zz-keep-2", "establish", "pact", ["h-b", "h-x"]));

            for (int i = 0; i < DiplomacyBook.MaxBreaches - 3; i++)
                sh.ReportTreatyBreach(new($"sy-bf-{i}", 4, $"bf-{i:D4}", "zz-keep-1", "h-a", "h-x"));
            sh.ReportTreatyBreach(new("sy-bf-over", 4, "bf-over", "zz-keep-1", "h-a", "h-x"));

            sh.DefineDiplomaticTreaty(new("sy-e2", 4, "syn-base", "establish", "pact", ["h-a", "h-b"], BreachPolicy: "terminateToHostile"));
            sh.ReportTreatyBreach(new("sy-b2", 4, "b-sy-2", "syn-base", "h-a", "h-b"));
            string secondHostileId = sh.DiplomacyStatus().Treaties.Single(t => t.Relation == "hostile").TreatyId;
            Require(secondHostileId != firstHostileId &&
                    sh.DiplomacyStatus(new(TreatyId: secondHostileId)).Breaches.Length == 0,
                "Synthetic hostile treaty ID collided with evicted treaty whose breach still existed.");
        }

        // Round 4 Low regression: inactive rule updated on tick T must not evict on tick T, and tick T+1 reuse must not bleed tick-T transition
        string stRuleSlot = Path.Combine(root, "dip-rule-sametick.sim");
        var mfStRule = Manifest("w-dip-strule", encoding: "br2");
        using (var st = EngineSession.Connect(mfStRule, stRuleSlot))
        {
            st.DefinePostureRule(new("st-r0", 1, "r-0", "affiliation", "aff-s", Active: false));
            for (int i = 0; i < DiplomacyBook.MaxPostureRules - 1; i++)
                st.DefinePostureRule(new($"st-z-{i}", 3, $"zz-s-{i:D4}", "affiliation", "aff-s", Active: false));
            st.DefinePostureRule(new("st-r0-upd", 3, "r-0", "affiliation", "aff-s", DefaultPosture: "shelter", Active: false));
            Reject<InvalidOperationException>(() => st.DefinePostureRule(new("st-fail", 3, "zz-fail", "global", Active: true)), "capacity");

            st.DefinePostureRule(new("st-ok", 4, "zz-ok", "global", Active: true));
            Require(st.DiplomacyStatus().FoldedPostureRules == 1 &&
                    st.DiplomacyStatus(new(PostureRuleId: "r-0", IncludeInactive: true)).PostureRules.Length == 0,
                "Expected updated inactive rule r-0 to wait until tick 4 for eviction.");

            st.DefinePostureRule(new("st-reuse", 4, "r-0", "affiliation", "aff-s", Active: true));
            var r0Tr = st.DiplomacyStatus(new(ObserverAffiliationId: "aff-s", IncludeHistory: true)).RecentTransitions
                .Where(tr => tr.EntityId == "r-0")
                .ToArray();
            Require(r0Tr.Length == 1 && r0Tr[0].Tick == 4,
                "Evicted rule r-0 reuse exposed prior tick-3 inactive update transition.");
        }
    }

    private static void CheckWakeupsDeltaForkAndTamper(string root)
    {
        string slot = Path.Combine(root, "dip-wake-fork.sim");
        var mf = Manifest("w-dip-wk", ["behavior"], ["opportunities", "actionOutcomes"], encoding: null);
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BeginDeltaFeed(new DeltaFeedOptions(128, Categories: ["diplomacy"]));
            s.DefineNeed(new("focus", 100, 1, 2));
            s.DefineResource(new("desk", 100));
            s.DefineAction(new("plan", 1, "desk", 1, 2, [new("focus", 20)]));
            s.SupplyTarget(new("term-1", "desk", 10, 1));
            s.SetupAutonomy(new([new("hub-a", ["hub-b"], ["term-1"]), new("hub-b", ["hub-a"], [])], Execution: "host"));
            s.BindActor(new("hk-1", "act-1", "agent", Affiliations: ["blue"]));
            s.BindActor(new("hk-idle", "act-idle", "agent", Affiliations: ["green"]));
            s.AddNeed(new("act-1", "focus", 95));
            s.AddNeed(new("act-idle", "focus", 95));
            s.EnrollActor(new("act-1", "hub-a", Threshold: 50));
            s.EnrollActor(new("act-idle", "hub-b", Threshold: 50));

            long batch = 0;
            AdvanceUntilActorDone(s, 1, ref batch);
            long dueBeforeBlue = s.ReadAutonomy(new("act-1")).Actor!.Due;
            long dueBeforeGreen = s.ReadAutonomy(new("act-idle")).Actor!.Due;
            Require(dueBeforeBlue > 10 && dueBeforeGreen > 10, "Actors must sleep past tick 10 before diplomacy wakeup.");

            // Establishing treaty for blue wakes act-1 while leaving green act-idle sleeping!
            s.DefineDiplomaticTreaty(new("ev-wk", 2, "tr-blue", "establish", "pact", ["blue", "yellow"]));
            Require(s.ReadAutonomy(new("act-1")).Actor!.Due == 2, "Expected act-1 to wake for blue treaty.");
            Require(s.ReadAutonomy(new("act-idle")).Actor!.Due == dueBeforeGreen, "Green actor had spurious diplomacy wakeup.");

            var deltas = s.PollDeltas().Entries;
            Require(deltas.Any(d => d.Category == "diplomacy" && d.Kind == "treatyEstablished" && d.ReferenceId == "tr-blue"),
                "Expected treatyEstablished in DeltaFeed.");

            // Codex P2 #2 regression: global, group, and region posture rules (create & expire) and group/region cohesion wake sleeping actors
            string scopeWakeSlot = Path.Combine(root, "dip-wake-scopes.sim");
            var mfScope = Manifest("w-dip-wk-sc", ["behavior", "command", "regions"], ["opportunities", "actionOutcomes"], encoding: null);
            using (var sw = EngineSession.Connect(mfScope, scopeWakeSlot))
            {
                sw.DefineNeed(new("focus", 100, 1, 2));
                sw.DefineResource(new("desk", 100));
                sw.DefineAction(new("plan", 1, "desk", 1, 2, [new("focus", 20)]));
                sw.SupplyTarget(new("term-1", "desk", 10, 1));
                sw.SetupAutonomy(new([new("hub-a", ["hub-b"], ["term-1"]), new("hub-b", ["hub-a"], [])], Execution: "host"));
                sw.DefineRegion(new("reg-sc", 0, "region-a", SiteIds: ["hub-a"]));

                sw.BindActor(new("hk-gl", "g-lead", "officer", Affiliations: ["blue"]));
                sw.BindActor(new("hk-gm", "g-mem", "crew", Affiliations: ["green"]));
                sw.BindActor(new("hk-ro", "reg-only", "scout", Affiliations: ["amber"]));
                sw.BindActor(new("hk-by", "bystander", "civilian", Affiliations: ["green"]));
                foreach (var (aid, site) in new[] { ("g-lead", "hub-a"), ("g-mem", "hub-b"), ("reg-only", "hub-a"), ("bystander", "hub-b") })
                {
                    sw.AddNeed(new(aid, "focus", 95));
                    sw.EnrollActor(new(aid, site, Threshold: 50));
                }
                sw.DefineCommandGroup(new("cg-wk", 0, "grp-wk", "g-lead", AffiliationId: "blue",
                    Members: [new("g-mem", "crew")], SiteId: "hub-a"));

                long scBatch = 0;
                AdvanceUntilActorDone(sw, 1, ref scBatch);
                long[] allIdsDue = [
                    sw.ReadAutonomy(new("g-lead")).Actor!.Due,
                    sw.ReadAutonomy(new("g-mem")).Actor!.Due,
                    sw.ReadAutonomy(new("reg-only")).Actor!.Due,
                    sw.ReadAutonomy(new("bystander")).Actor!.Due
                ];
                Require(allIdsDue.All(d => d > 12), "Expected all four actors to sleep past tick 12.");

                // 1) Group rule create (tick 2) & expiry (tick 4) + group cohesion update (tick 5)
                long roDue = sw.ReadAutonomy(new("reg-only")).Actor!.Due;
                long byDue = sw.ReadAutonomy(new("bystander")).Actor!.Due;
                sw.DefinePostureRule(new("pr-sc-grp", 2, "rule-sc-grp", "group", "grp-wk", UntilTick: 4));
                Require(sw.ReadAutonomy(new("g-lead")).Actor!.Due == 2 && sw.ReadAutonomy(new("g-mem")).Actor!.Due == 2,
                    "Group posture rule creation failed to wake group leader/member.");
                Require(sw.ReadAutonomy(new("reg-only")).Actor!.Due == roDue && sw.ReadAutonomy(new("bystander")).Actor!.Due == byDue,
                    "Group posture rule creation spuriously woke non-members.");

                AdvanceUntilActorDone(sw, 2, ref scBatch);
                roDue = sw.ReadAutonomy(new("reg-only")).Actor!.Due;
                byDue = sw.ReadAutonomy(new("bystander")).Actor!.Due;
                Require(roDue > 12 && byDue > 12, "Non-members woke unexpectedly before tick 4.");
                sw.AdvanceDiplomacy(new("adv-sc-4", 4));
                Require(sw.ReadAutonomy(new("g-lead")).Actor!.Due == 4 && sw.ReadAutonomy(new("g-mem")).Actor!.Due == 4,
                    "Group posture rule expiry failed to wake group leader/member.");
                Require(sw.ReadAutonomy(new("reg-only")).Actor!.Due == roDue && sw.ReadAutonomy(new("bystander")).Actor!.Due == byDue,
                    "Group posture rule expiry spuriously woke non-members.");

                AdvanceUntilActorDone(sw, 4, ref scBatch);
                roDue = sw.ReadAutonomy(new("reg-only")).Actor!.Due;
                byDue = sw.ReadAutonomy(new("bystander")).Actor!.Due;
                Require(roDue > 12 && byDue > 12, "Non-members woke unexpectedly before tick 5.");
                sw.SetCohesionState(new("cs-sc-grp", 5, "group", "grp-wk", CohesionDelta: -10, RecoveryRatePerTick: 0));
                Require(sw.ReadAutonomy(new("g-lead")).Actor!.Due == 5 && sw.ReadAutonomy(new("g-mem")).Actor!.Due == 5,
                    "Group cohesion update failed to wake group leader/member.");
                Require(sw.ReadAutonomy(new("reg-only")).Actor!.Due == roDue && sw.ReadAutonomy(new("bystander")).Actor!.Due == byDue,
                    "Group cohesion update spuriously woke non-members.");

                // 2) Region rule create (tick 6) & expiry (tick 8) + region cohesion update (tick 9)
                AdvanceUntilActorDone(sw, 5, ref scBatch);
                long gmDue = sw.ReadAutonomy(new("g-mem")).Actor!.Due;
                byDue = sw.ReadAutonomy(new("bystander")).Actor!.Due;
                Require(gmDue > 12 && byDue > 12, "Outside-region actors woke unexpectedly before tick 6.");
                sw.DefinePostureRule(new("pr-sc-reg", 6, "rule-sc-reg", "region", "region-a", UntilTick: 8));
                Require(sw.ReadAutonomy(new("g-lead")).Actor!.Due == 6 && sw.ReadAutonomy(new("reg-only")).Actor!.Due == 6,
                    "Region posture rule creation failed to wake actors in region-a.");
                Require(sw.ReadAutonomy(new("g-mem")).Actor!.Due == gmDue && sw.ReadAutonomy(new("bystander")).Actor!.Due == byDue,
                    "Region posture rule creation spuriously woke actors outside region-a.");
                Require(sw.EvaluatePosture(new(ActorId: "g-mem")).WinningRuleId != "rule-sc-reg" &&
                        sw.EvaluatePosture(new(ActorId: "reg-only")).WinningRuleId == "rule-sc-reg",
                    "EvaluatePosture must follow physical actor site rather than group SiteId for region posture rules.");

                AdvanceUntilActorDone(sw, 6, ref scBatch);
                gmDue = sw.ReadAutonomy(new("g-mem")).Actor!.Due;
                byDue = sw.ReadAutonomy(new("bystander")).Actor!.Due;
                Require(gmDue > 12 && byDue > 12, "Outside-region actors woke unexpectedly before tick 8.");
                sw.AdvanceDiplomacy(new("adv-sc-8", 8));
                Require(sw.ReadAutonomy(new("g-lead")).Actor!.Due == 8 && sw.ReadAutonomy(new("reg-only")).Actor!.Due == 8,
                    "Region posture rule expiry failed to wake actors in region-a.");
                Require(sw.ReadAutonomy(new("g-mem")).Actor!.Due == gmDue && sw.ReadAutonomy(new("bystander")).Actor!.Due == byDue,
                    "Region posture rule expiry spuriously woke actors outside region-a.");

                AdvanceUntilActorDone(sw, 8, ref scBatch);
                gmDue = sw.ReadAutonomy(new("g-mem")).Actor!.Due;
                byDue = sw.ReadAutonomy(new("bystander")).Actor!.Due;
                Require(gmDue > 12 && byDue > 12, "Outside-region actors woke unexpectedly before tick 9.");
                sw.SetCohesionState(new("cs-sc-reg", 9, "region", "region-a", CohesionDelta: -10, RecoveryRatePerTick: 0));
                Require(sw.ReadAutonomy(new("g-lead")).Actor!.Due == 9 && sw.ReadAutonomy(new("reg-only")).Actor!.Due == 9,
                    "Region cohesion update failed to wake actors in region-a.");
                Require(sw.ReadAutonomy(new("g-mem")).Actor!.Due == gmDue && sw.ReadAutonomy(new("bystander")).Actor!.Due == byDue,
                    "Region cohesion update spuriously woke actors outside region-a.");

                // 3) Global rule create (tick 10) & expiry (tick 12)
                AdvanceUntilActorDone(sw, 9, ref scBatch);
                sw.DefinePostureRule(new("pr-sc-glob", 10, "rule-sc-glob", "global", DefaultPosture: "evade", UntilTick: 12));
                Require(new[] { "g-lead", "g-mem", "reg-only", "bystander" }.All(aid => sw.ReadAutonomy(new(aid)).Actor!.Due == 10),
                    "Global posture rule creation failed to wake all sleeping actors.");

                AdvanceUntilActorDone(sw, 10, ref scBatch);
                sw.AdvanceDiplomacy(new("adv-sc-12", 12));
                Require(new[] { "g-lead", "g-mem", "reg-only", "bystander" }.All(aid => sw.ReadAutonomy(new(aid)).Actor!.Due == 12),
                    "Global posture rule expiry failed to wake all sleeping actors.");

                // 4) activeCohesion (RecoveryRatePerTick: 1) projection wakeup for group (tick 14) and region (tick 16)
                AdvanceUntilActorDone(sw, 12, ref scBatch);
                sw.SetCohesionState(new("cs-sc-grp-rec", 13, "group", "grp-wk", CohesionSet: 99, RecoveryRatePerTick: 1));
                AdvanceUntilActorDone(sw, 13, ref scBatch);
                roDue = sw.ReadAutonomy(new("reg-only")).Actor!.Due;
                byDue = sw.ReadAutonomy(new("bystander")).Actor!.Due;
                Require(roDue > 16 && byDue > 16, "Non-members woke unexpectedly before tick 14.");
                sw.AdvanceDiplomacy(new("adv-sc-coh-grp", 14));
                Require(sw.ReadAutonomy(new("g-lead")).Actor!.Due == 14 && sw.ReadAutonomy(new("g-mem")).Actor!.Due == 14,
                    "Active group cohesion recovery failed to wake group leader/member.");
                Require(sw.ReadAutonomy(new("reg-only")).Actor!.Due == roDue && sw.ReadAutonomy(new("bystander")).Actor!.Due == byDue,
                    "Active group cohesion recovery spuriously woke non-members.");

                AdvanceUntilActorDone(sw, 14, ref scBatch);
                sw.SetCohesionState(new("cs-sc-reg-rec", 15, "region", "region-a", CohesionSet: 99, RecoveryRatePerTick: 1));
                AdvanceUntilActorDone(sw, 15, ref scBatch);
                gmDue = sw.ReadAutonomy(new("g-mem")).Actor!.Due;
                byDue = sw.ReadAutonomy(new("bystander")).Actor!.Due;
                Require(gmDue > 18 && byDue > 18, "Outside-region actors woke unexpectedly before tick 16.");
                sw.AdvanceDiplomacy(new("adv-sc-coh-reg", 16));
                Require(sw.ReadAutonomy(new("g-lead")).Actor!.Due == 16 && sw.ReadAutonomy(new("reg-only")).Actor!.Due == 16,
                    "Active region cohesion recovery failed to wake actors in region-a.");
                Require(sw.ReadAutonomy(new("g-mem")).Actor!.Due == gmDue && sw.ReadAutonomy(new("bystander")).Actor!.Due == byDue,
                    "Active region cohesion recovery spuriously woke actors outside region-a.");
            }

            // Sustained-activity group-member wakeup + Option A EvaluatePosture affiliation precedence & affiliationless fallback wakeups
            string susWakeSlot = Path.Combine(root, "dip-wake-sus.sim");
            var mfSus = Manifest("w-dip-wk-sus", ["behavior", "command", "regions"], ["opportunities", "actionOutcomes"], encoding: null);
            using (var ws = EngineSession.Connect(mfSus, susWakeSlot))
            {
                ws.DefineNeed(new("focus", 100, 1, 2));
                ws.SetupAutonomy(new([new("hub-a", ["hub-b"], []), new("hub-b", ["hub-a"], [])], Execution: "host"));
                ws.DefineRegion(new("reg-s", 0, "region-a", SiteIds: ["hub-a"]));

                ws.BindActor(new("hk-sl", "sus-lead", "officer", Affiliations: ["bronze"]));
                ws.BindActor(new("hk-sm", "sus-mem", "crew"));
                ws.BindActor(new("hk-al", "af-lead", "officer", Affiliations: ["indigo"]));
                ws.BindActor(new("hk-af", "affless", "crew"));
                ws.BindActor(new("hk-om", "ov-mem", "crew", Affiliations: ["silver"]));

                ws.AddNeed(new("sus-lead", "focus", 95));
                ws.EnrollActor(new("sus-lead", "hub-a", Threshold: 50));
                ws.AddNeed(new("af-lead", "focus", 95));
                ws.EnrollActor(new("af-lead", "hub-a", Threshold: 50));
                ws.AddNeed(new("sus-mem", "focus", 30));
                ws.EnrollActor(new("sus-mem", "hub-b", Threshold: 80));
                ws.AddNeed(new("affless", "focus", 95));
                ws.EnrollActor(new("affless", "hub-b", Threshold: 50));
                ws.AddNeed(new("ov-mem", "focus", 95));
                ws.EnrollActor(new("ov-mem", "hub-b", Threshold: 50));

                ws.DefineSustainedActivity(new("watch", 1, "hub-b", IntervalTicks: 10, MinDuration: 10, MaxDuration: 40,
                    [new("focus", 10)], WindowStart: 0, WindowEnd: 100, CheckInterval: 10, StopThreshold: 90));
                ws.DefineCommandGroup(new("cg-s1", 0, "grp-sus-1", "sus-lead", AffiliationId: "bronze",
                    Members: [new("sus-mem", "crew")], SiteId: "hub-a"));
                ws.DefineCommandGroup(new("cg-s2", 0, "grp-sus-2", "af-lead", AffiliationId: "indigo",
                    Members: [new("affless", "crew"), new("ov-mem", "crew")], SiteId: "hub-a"));

                var ev0 = ws.AdvanceAutonomy(new(0, 16, 1)).Events;
                Require(ev0.Any(e => e.ActorId == "sus-mem" && e.Kind == "sustainedStart"),
                    "Expected sus-mem to start sustained watch at tick 0.");
                string occId = ws.ReadAutonomy(new("sus-mem")).Actor!.Choice!.GoalId!;
                Require(ws.ReportSustainedActivity(new("w-dip-wk-sus", "en-sm", "sus-mem", occId, "watch", "entered", 0)).State == "occupied",
                    "Expected sus-mem to enter sustained watch.");

                long afDue0 = ws.ReadAutonomy(new("affless")).Actor!.Due;
                long omDue0 = ws.ReadAutonomy(new("ov-mem")).Actor!.Due;
                Require(ws.ReadAutonomy(new("sus-mem")).Actor!.Due > 5 && afDue0 > 12 && omDue0 > 12,
                    "Expected occupied sus-mem (>5) and sleeping hub-b actors (>12) before diplomacy triggers.");

                // 1) Group rule wakes occupied sustained-activity member
                ws.DefinePostureRule(new("pr-sus-grp", 1, "rule-sus-grp", "group", "grp-sus-1", DefaultPosture: "evade"));
                Require(ws.ReadAutonomy(new("sus-mem")).Actor!.Due == 1,
                    "Group posture rule failed to wake sustained-activity group member.");
                Require(ws.ReadAutonomy(new("affless")).Actor!.Due == afDue0 && ws.ReadAutonomy(new("ov-mem")).Actor!.Due == omDue0,
                    "grp-sus-1 posture rule spuriously woke non-members.");

                // 2) Region rule does not wake actors physically at hub-b even when grp-sus-2.SiteId is hub-a
                ws.DefinePostureRule(new("pr-sus-reg", 2, "rule-sus-reg", "region", "region-a", DefaultPosture: "evade"));
                Require(ws.ReadAutonomy(new("affless")).Actor!.Due == afDue0 && ws.ReadAutonomy(new("ov-mem")).Actor!.Due == omDue0,
                    "Region rule spuriously woke group members physically at hub-b.");
                Require(ws.EvaluatePosture(new(ActorId: "affless")).WinningRuleId != "rule-sus-reg" &&
                        ws.EvaluatePosture(new(ActorId: "ov-mem")).WinningRuleId != "rule-sus-reg",
                    "EvaluatePosture must follow physical site hub-b rather than grp-sus-2 SiteId hub-a.");

                // 3) Affiliation rule wakes affiliationless group member inheriting grp-sus-2 AffiliationId, not explicit silver member
                ws.DefinePostureRule(new("pr-sus-aff", 3, "rule-sus-aff", "affiliation", "indigo", DefaultPosture: "evade"));
                Require(ws.ReadAutonomy(new("affless")).Actor!.Due == 3,
                    "Affiliation rule failed to wake affiliationless group member inheriting grp-sus-2 AffiliationId.");
                Require(ws.ReadAutonomy(new("ov-mem")).Actor!.Due == omDue0,
                    "Affiliation rule spuriously woke group member with explicit silver identity.");
                Require(ws.EvaluatePosture(new(ActorId: "affless")).WinningRuleId == "rule-sus-aff",
                    "Affiliationless group member must fall back to group AffiliationId in EvaluatePosture.");
                Require(ws.EvaluatePosture(new(ActorId: "ov-mem")).WinningRuleId != "rule-sus-aff",
                    "Explicit identity affiliation must override group AffiliationId in EvaluatePosture.");
            }

            // Fork isolation
            long preTick = s.DiplomacyStatus().Tick;
            var fk = s.OpenFork(new ForkOptions(MaxOperations: 6, MaxTickAdvance: 20));
            var fkSess = s.RequireFork(fk.ForkId);
            fkSess.DefinePostureRule(new("fk-r", preTick + 1, "rule-fork", "global", DefaultPosture: "evade"));
            fkSess.AdvanceDiplomacy(new("fk-adv", preTick + 2));
            Require(fkSess.EvaluatePosture(new(ActorId: "act-1")).WinningRuleId == "rule-fork", "Fork posture failed.");
            s.CloseFork(fk.ForkId);
            Require(s.DiplomacyStatus(new(IncludeInactive: true)).PostureRules.All(r => r.RuleId != "rule-fork") &&
                    s.DiplomacyStatus().Tick == preTick,
                "Fork leaked into parent session.");

            // Populate all structures before tamper checks so every Restore branch is exercised
            s.DefineDiplomaticTreaty(new("ev-not", 3, "tr-blue", "giveNotice", NoticeTicks: 4));
            s.DefineDiplomaticTreaty(new("ev-exp", 3, "tr-temp", "establish", "truce", ["blue", "green"], UntilTick: 5));
            s.DefinePostureRule(new("ev-pr", 3, "pr-1", "actor", "act-1", UntilTick: 8));
            s.RecordEncounter(new("ev-en", 4, "enc-1", "skirmish", "draw",
                [new("blue", "draw"), new("green", "draw")], AutoDetectBreaches: true));
            s.AdvanceDiplomacy(new("ev-adv5", 5));
            s.Save();
        }

        // 1) Digest mismatch tamper check
        WriteTamperAndExpectReject(mf, slot, root => root["diplomacy"]!["tick"] = 999, recomputeInnerDigest: false, "digest mismatch");

        // 2) Structural tamper checks with recomputed inner digest:
        WriteTamperAndExpectReject(mf, slot, root =>
        {
            var trs = root["diplomacy"]!["treaties"]!.AsArray();
            var activeTr = trs.First(t => t!["status"]!.GetValue<string>() == "notice")!.AsObject();
            activeTr["noticeEndsTick"] = null;
        }, recomputeInnerDigest: true, "notice");

        WriteTamperAndExpectReject(mf, slot, root =>
        {
            var trs = root["diplomacy"]!["treaties"]!.AsArray();
            var expTr = trs.First(t => t!["status"]!.GetValue<string>() == "expired")!.AsObject();
            expTr["endedTick"] = 4;
        }, recomputeInnerDigest: true, "Expired");

        WriteTamperAndExpectReject(mf, slot, root =>
        {
            var prs = root["diplomacy"]!["postureRules"]!.AsArray();
            prs[0]!["endedTick"] = 1;
        }, recomputeInnerDigest: true, "lifecycle");

        WriteTamperAndExpectReject(mf, slot, root =>
        {
            var prs = root["diplomacy"]!["postureRules"]!.AsArray();
            prs[0]!["createdTick"] = 99;
        }, recomputeInnerDigest: true, "Invalid posture rule");

        WriteTamperAndExpectReject(mf, slot, root =>
        {
            var trans = root["diplomacy"]!["recentTransitions"]!.AsArray();
            trans[0]!["kind"] = "forgedKind";
        }, recomputeInnerDigest: true, "transition");

        WriteTamperAndExpectReject(mf, slot, root =>
        {
            var evs = root["diplomacy"]!["events"]!.AsArray();
            var advEv = evs.First(e => e!["kind"]!.GetValue<string>() == "advance")!.AsObject();
            advEv["advanceResult"]!["transitionsCount"] = 999;
        }, recomputeInnerDigest: true, "advance event");

        WriteTamperAndExpectReject(mf, slot, root =>
        {
            root["diplomacy"]!["foldedEvents"] = 1;
            root["diplomacy"]!["foldedThroughTick"] = -1;
        }, recomputeInnerDigest: true, "header");

        WriteTamperAndExpectReject(mf, slot, root =>
        {
            var encs = root["diplomacy"]!["encounters"]!.AsArray();
            var sides = encs[0]!["sides"]!.AsArray();
            sides[0]!["participantActorIds"] = new JsonArray("act-1");
            sides[1]!["participantActorIds"] = new JsonArray("act-1");
        }, recomputeInnerDigest: true, "Duplicate encounter participant");

        WriteTamperAndExpectReject(mf, slot, root => root["identities"] = null, recomputeInnerDigest: false, "Missing identity");

        // Exercise br1 and br2 checkpoint headers in tamper rejection as well
        foreach (string enc in new[] { "br1", "br2" })
        {
            string encSlot = Path.Combine(root, $"dip-tamper-{enc}.sim");
            var mfEnc = Manifest($"w-dip-t-{enc}", encoding: enc);
            using (var se = EngineSession.Connect(mfEnc, encSlot))
            {
                se.BindActor(new("hk-t", "act-t", "agent", Affiliations: ["blue"]));
                se.DefineDiplomaticTreaty(new("et-1", 1, "tr-t", "establish", "pact", ["blue", "green"]));
                se.Save();
            }
            WriteTamperAndExpectReject(mfEnc, encSlot, root => root["diplomacy"]!["tick"] = 777, recomputeInnerDigest: false, "digest mismatch");
        }
    }
}
