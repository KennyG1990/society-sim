#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using SocietySim.Hosting;

internal static class ProcedureProgressContract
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

    private static HostManifest MakeManifest(string world, string? encoding = null) =>
        new(1, world, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = encoding
        };

    private static AdvanceResult AdvanceTo(EngineSession s, long until, string? sessionId = null) =>
        s.AdvanceAutonomy(new(until, 16, s.ReadAutonomy(new()).Batch + 1) { SessionId = sessionId });

    private static PendingStep StepToAwaiting(EngineSession session, string actorId, long maxUntil, string? sessionId = null)
    {
        long batch = session.ReadAutonomy(new()).Batch;
        for (long target = session.ReadAutonomy(new()).Tick; target <= maxUntil;)
        {
            var cur = session.ReadAutonomy(new(actorId));
            if (cur.Actor?.Waiting == true && cur.Actor.Step != null)
                return cur.Actor.Step;
            long until = Math.Min(maxUntil, Math.Max(cur.Tick + 1, cur.NextTick ?? maxUntil));
            var page = session.AdvanceAutonomy(new(until, 64, ++batch) { SessionId = sessionId });
            var updated = session.ReadAutonomy(new(actorId));
            if (updated.Actor?.Waiting == true && updated.Actor.Step != null)
                return updated.Actor.Step;
            target = page.Tick + 1;
        }
        throw new Exception($"Actor '{actorId}' did not reach an awaiting step by tick {maxUntil}.");
    }

    private static PendingStep StepToPurpose(EngineSession session, string actorId, string purpose, long maxUntil, string? sessionId = null)
    {
        long batch = session.ReadAutonomy(new()).Batch;
        for (int guard = 0; guard < 64; guard++)
        {
            var cur = session.ReadAutonomy(new(actorId));
            if (cur.Actor?.Step is { } st && st.Purpose == purpose)
                return st;
            if (cur.Tick >= maxUntil) break;
            long until = cur.Tick + 1;
            session.AdvanceAutonomy(new(until, 64, ++batch) { SessionId = sessionId });
        }
        throw new Exception($"Actor '{actorId}' did not enter step purpose '{purpose}' by tick {maxUntil}.");
    }

    private static void ConfirmStep(EngineSession s, string actorId, string condition, bool success = true,
        string? failure = null, string source = "supervisor", string? witness = null)
    {
        var mind = s.ReadAutonomy(new(actorId)).Actor!;
        if (!mind.Waiting || mind.Step?.Work is not { } w)
            throw new Exception($"Expected waiting work step for '{actorId}'.");
        var proof = new WorkProof(w.OrderId, w.SubjectId, w.Quantity, condition, mind.Place, source, failure, witness);
        s.RespondAutonomy(new(actorId, mind.Step.Token, success) { Work = proof });
    }

    private static void DriveToCompletion(EngineSession session, string actorId, string orderId, long maxUntil, string? witness = null)
    {
        for (int guard = 0; guard < 32; guard++)
        {
            var view = session.OrderStatus(new(orderId));
            if (view.Status == "delivered") return;
            var step = StepToAwaiting(session, actorId, maxUntil);
            var cur = session.ReadAutonomy(new(actorId)).Actor!;
            if (step.Work == null && step.ActionId == null)
            {
                session.RespondAutonomy(new(actorId, step.Token, true) { Elapsed = step.TravelTicks });
            }
            else if (step.Purpose is "deliver" or "operate" or "collect")
            {
                var w = step.Work!;
                session.RespondAutonomy(new(actorId, step.Token, true)
                {
                    Work = new(w.OrderId, w.SubjectId, w.Quantity, w.Output, cur.Place, w.Source, Witness: witness)
                });
                if (step.Purpose == "deliver") return;
            }
            else if (step.ActionId != null)
            {
                session.RespondAutonomy(new(actorId, step.Token, true));
            }
        }
        throw new Exception($"Order '{orderId}' failed to complete within step budget.");
    }

    private static readonly JsonSerializerOptions DigestJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static string ComputeTestWorkDigest(JsonObject root, JsonObject work)
    {
        var imageClone = work.DeepClone().AsObject();
        imageClone["digest"] = "";
        var receipts = new JsonArray();
        if (root["behavior"]?["autonomy"]?["minds"] is JsonArray minds)
        {
            foreach (var mind in minds.OfType<JsonObject>()
                .OrderBy(x => x["profile"]?["actorId"]?.GetValue<string>(), StringComparer.Ordinal))
            {
                bool hasWork = mind["lastReceipt"]?["work"] != null;
                string? resKind = mind["lastResult"]?["kind"]?.GetValue<string>();
                if (!hasWork && resKind is not ("cancelled" or "checkpointed")) continue;
                var rec = new JsonObject();
                if (mind["lastReceipt"] is { } lr) rec["lastReceipt"] = lr.DeepClone();
                if (mind["lastResult"] is { } res) rec["lastResult"] = res.DeepClone();
                receipts.Add(rec);
            }
        }
        var payload = new JsonObject
        {
            ["world"] = root["world"]!.DeepClone(),
            ["image"] = imageClone,
            ["receipts"] = receipts
        };
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, DigestJson);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static void TamperWorkAndExpectReject(HostManifest manifest, string slot, Action<JsonObject> mutate, string expectedError)
    {
        byte[] original = File.ReadAllBytes(slot);
        try
        {
            int nl = Array.IndexOf(original, (byte)'\n');
            Require(nl > 0, "Invalid checkpoint header.");
            string header = Encoding.UTF8.GetString(original, 0, nl + 1);
            byte[] body = original[(nl + 1 + 32)..];
            string jsonText;
            bool compressed = header != "SocietySim.Host/1\n";
            if (!compressed)
                jsonText = Encoding.UTF8.GetString(body);
            else
            {
                using var ms = new MemoryStream(body);
                using var br = new BrotliStream(ms, CompressionMode.Decompress);
                using var sr = new StreamReader(br, Encoding.UTF8);
                jsonText = sr.ReadToEnd();
            }

            var root = JsonNode.Parse(jsonText)!.AsObject();
            var work = root["behavior"]!["autonomy"]!["work"]!.AsObject();
            string origWorkDigest = work["digest"]!.GetValue<string>();
            string recomputedOrig = ComputeTestWorkDigest(root, work);
            Require(recomputedOrig == origWorkDigest,
                $"Test WorkDigest recomputation mismatch before tamper: {recomputedOrig} != {origWorkDigest}");

            mutate(work);
            work["digest"] = ComputeTestWorkDigest(root, work);

            byte[] nextPayload;
            if (!compressed)
                nextPayload = Encoding.UTF8.GetBytes(root.ToJsonString());
            else
            {
                using var ms = new MemoryStream();
                using (var br = new BrotliStream(ms, CompressionMode.Compress, leaveOpen: true))
                    br.Write(Encoding.UTF8.GetBytes(root.ToJsonString()));
                nextPayload = ms.ToArray();
            }
            byte[] digest = SHA256.HashData(nextPayload);
            byte[] framed = new byte[nl + 1 + 32 + nextPayload.Length];
            Encoding.UTF8.GetBytes(header, framed.AsSpan(0, nl + 1));
            digest.CopyTo(framed, nl + 1);
            nextPayload.CopyTo(framed, nl + 1 + 32);
            File.WriteAllBytes(slot, framed);

            string hexDigest = Convert.ToHexStringLower(digest);
            try
            {
                using var s = EngineSession.OpenVerified(manifest, slot, hexDigest);
            }
            catch (InvalidDataException ex)
            {
                string detail = ex.InnerException?.Message ?? ex.Message;
                Require(detail.Contains(expectedError, StringComparison.OrdinalIgnoreCase),
                    $"Wrong tamper inner rejection '{detail}', expected '{expectedError}' (outer='{ex.Message}').");
                return;
            }
            throw new Exception($"Expected InvalidDataException containing '{expectedError}'.");
        }
        finally
        {
            File.WriteAllBytes(slot, original);
        }
    }

    private static string CheckpointDigestHex(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        return Convert.ToHexStringLower(raw.AsSpan(nl + 1, 32));
    }

    public static void Check(string root)
    {
        TestOptOutParityAndDefinitionValidation(root);
        TestLabDisproofSaveReopenRestResumeAndReplay(root);
        TestFabricationMultiPassBomAndFinalSeal(root);
        TestAtDueCheckpointAndUnknownOutcomeGuards(root);
        TestResumedRefusalAndCancellationPreservesConsumed(root);
        TestNegativeGuardsAndMixedSessionExecution(root);
        TestAbandonmentReturnOrderAndSalvage(root);
        TestCapacityReleaseTransferOrderAndMidWalkCargo(root);
        TestStationaryCustodyAndShortageClaimPause(root);
        TestPassiveChangeInvalidatesActiveOperationProgress(root);
        TestPassiveToFinalAfterAbandonDeliveryCleanup(root);
        TestResumableSalvageAfterAbandon(root);
        TestPrefixShorterAlternativeAndShortageFamilyScore(root);
        TestTamperedProgressAndViewCloning(root);
        Console.WriteLine("PASS: C# resumable procedure progress, BOM/effect deltas, recovery, and replay contracts.");
    }

    private static void TestOptOutParityAndDefinitionValidation(string root)
    {
        string slot = Path.Combine(root, "pp-optout.sim");
        using var s = EngineSession.Connect(MakeManifest("pp-opt"), slot);
        s.DefineNeed(new("energy", 100, 0));
        s.DefineResource(new("reagent", 20));
        s.SupplyTarget(new("bin-r", "reagent", 10, 1));
        s.SetupAutonomy(new([new("lab", [], ["bin-r"])], Execution: "host"));
        s.BindActor(new("hk-a", "a", "tech", [], [], [], []));
        s.AddNeed(new("a", "energy", 100));
        s.EnrollActor(new("a", "lab", 90));
        s.ReportFacility(new("a", "lab", "supervisor", 1, 0, true, true, []));

        // Resumable == true with Duration < 2 rejected
        Reject<ArgumentException>(() => s.DefineProcedure(new("bad-short", 1,
            [new("prep", "raw", "prepped", 1, Resource: "reagent", Units: 2) { Resumable = true }])),
            "at least 2");

        // Standard non-resumable procedure keeps opt-out parity
        s.DefineProcedure(new("atomic", 1,
            [new("prep", "raw", "prepped", 3, Resource: "reagent", Units: 2)]));
        s.OpenOrder(new("ord-atom", "a", "sub-1", 1, "raw", "atomic", 1, "prepped", "lab", "supervisor", 30, Source: "supervisor"));

        var step = StepToPurpose(s, "a", "operate", 5);
        long curTick = s.ReadAutonomy(new()).Tick;
        long idRev = s.ResolveActor(new(ActorId: "a"))!.Revision;
        Reject<ArgumentException>(() => s.CheckpointOperation(new(
            "a", "ord-atom", "sub-1", "supervisor", 0, idRev, step.Token, "cp-opt",
            curTick, "lab", "supervisor", "atomic", 1, "prep", 50, 2, "extracted", "pause",
            ConsumedUnits: 1, RemainingUnits: 1)),
            "does not support partial checkpoints");

        var st = s.OrderStatus(new("ord-atom"));
        Require(st.OperationProgress == null, "Opt-out order must expose null operation progress.");

        DriveToCompletion(s, "a", "ord-atom", 15);
        Require(s.OrderStatus(new("ord-atom")).Status == "delivered" &&
            s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 8, Reserved: 0 },
            "Non-resumable order execution altered.");
    }

    private static void TestLabDisproofSaveReopenRestResumeAndReplay(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"pp-lab-{tag}.sim");
            var mf = MakeManifest($"pp-lab-{tag}", enc);
            string cpToken;
            long idRev;
            OperationCheckpoint cpReq;
            LifeEvent cpEv;

            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineNeed(new("energy", 100, 0));
                s.DefineResource(new("reagent", 30));
                s.DefineResource(new("ration", 20));
                s.SupplyTarget(new("bin-reagent", "reagent", 10, 1));
                s.SupplyTarget(new("bin-ration", "ration", 5, 1));
                s.DefineAction(new("rest", 1, "ration", 1, 1, [new("energy", 50)]));
                s.SetupAutonomy(new([new("lab", [], ["bin-reagent", "bin-ration"])], Execution: "host", Retention: 100));
                s.BindActor(new("hk-a", "a", "tech", Capabilities: ["witness"]));
                s.AddNeed(new("a", "energy", 30));
                s.EnrollActor(new("a", "lab", Threshold: 75, Importance: 0));
                s.ReportFacility(new("a", "lab", "supervisor", 1, 0, true, true, []));
                s.DefineProcedure(new("lab-prep", 1,
                [
                    new("prep", "raw", "prepped", 5, Resource: "reagent", Units: 4) { Resumable = true }
                ]));
                s.OpenOrder(new("ord-lab", "a", "sample-1", 1, "raw", "lab-prep", 1, "prepped",
                    "lab", "supervisor", 40, Importance: 90, Source: "supervisor"));

                var step = StepToPurpose(s, "a", "operate", 5);
                cpToken = step.Token;
                Require(s.ReadBehavior(new(TargetId: "bin-reagent")).Stock is { Units: 10, Reserved: 4 },
                    $"[{tag}] Initial reservation missing.");

                // Advance to tick 2 (< DueTick 5) and checkpoint 3 of 4 units
                AdvanceTo(s, 2);
                idRev = s.ResolveActor(new(ActorId: "a"))!.Revision;
                cpReq = new(
                    "a", "ord-lab", "sample-1", "supervisor", 0, idRev, cpToken, "cp-lab-1",
                    2, "lab", "supervisor", "lab-prep", 1, "prep", 50, 3, "extracted", "restBreak",
                    ConsumedUnits: 3, RemainingUnits: 1);
                cpEv = s.CheckpointOperation(cpReq);
                Require(cpEv.Kind == "checkpointed" && cpEv.Step?.Token == cpToken,
                    $"[{tag}] Expected checkpointed event.");

                // Exact replay immunity
                Require(s.CheckpointOperation(cpReq) == cpEv, $"[{tag}] Checkpoint replay did not return identical event.");

                // Verify immediate delta debit & reservation release
                Require(s.ReadBehavior(new(TargetId: "bin-reagent")).Stock is { Units: 7, Reserved: 0 },
                    $"[{tag}] Expected 3 units debited and reservation cleared.");
                var st = s.OrderStatus(new("ord-lab"));
                Require(st.Status == "blocked" && st.Condition == "extracted" &&
                    st.Blocker == "paused" && st.Recovery == "resumeOrAbandon" &&
                    st.OperationProgress is
                    {
                        OperationId: "prep", CheckpointId: "cp-lab-1", Progress: 50, RemainingDuration: 3,
                        IntermediateCondition: "extracted", State: "paused", ConsumedUnits: 3, RemainingUnits: 1
                    },
                    $"[{tag}] OrderStatus mismatch after checkpoint: {st}.");
                s.Save();
            }

            // Reopen verified mid-pause: check persistence, replay immunity, rest while paused, resume, single completion + deliver
            string sha = CheckpointDigestHex(slot);
            using (var s = EngineSession.OpenVerified(mf, slot, sha))
            {
                var st = s.OrderStatus(new("ord-lab"));
                Require(st.Status == "blocked" && st.Blocker == "paused" &&
                    st.OperationProgress?.CheckpointId == "cp-lab-1" &&
                    s.ReadBehavior(new(TargetId: "bin-reagent")).Stock is { Units: 7, Reserved: 0 },
                    $"[{tag}] State did not survive verified reopen.");

                // Replay still idempotent after reopen
                Require(s.CheckpointOperation(cpReq) == cpEv,
                    $"[{tag}] Checkpoint replay failed after reopen.");

                // Actor satisfies low energy via rest while order stays paused
                var restStep = StepToAwaiting(s, "a", 10);
                Require(restStep.ActionId == "rest", $"[{tag}] Expected rest action while order paused, got {restStep.Purpose}/{restStep.ActionId}.");
                s.RespondAutonomy(new("a", restStep.Token, true));
                Require(s.ReadBehavior(new(ActorId: "a")).Levels!.Single(l => l.NeedId == "energy").Level == 80,
                    $"[{tag}] Rest did not raise energy to 80.");
                Require(s.ReadBehavior(new(TargetId: "bin-ration")).Stock is { Units: 4, Reserved: 0 },
                    $"[{tag}] Rest ration mismatch.");
                Require(s.OrderStatus(new("ord-lab")) is { Status: "blocked", Blocker: "paused" },
                    $"[{tag}] Order should still be paused after rest.");

                // Continue -> resume (plus replay immunity)
                long tCur = s.ReadAutonomy(new()).Tick;
                var contReq = new OperationContinuation("a", "ord-lab", "supervisor", 0, "cp-lab-1", "resume", tCur);
                Require(s.ContinueOperation(contReq), $"[{tag}] ContinueOperation resume failed.");
                Require(!s.ContinueOperation(contReq), $"[{tag}] Duplicate ContinueOperation should return false.");

                var resumedStep = StepToPurpose(s, "a", "operate", tCur + 5);
                var rw = resumedStep.Work!;
                Require(rw.CheckpointId == "cp-lab-1" && rw.Units == 1 && resumedStep.DueTick == rw.Started + 3,
                    $"[{tag}] Resumed work step did not apply remaining duration/units.");
                Require(s.ReadBehavior(new(TargetId: "bin-reagent")).Stock is { Units: 7, Reserved: 1 },
                    $"[{tag}] Resumed work reserved wrong units.");

                StepToAwaiting(s, "a", s.ReadAutonomy(new()).Tick + 5);
                ConfirmStep(s, "a", "prepped", witness: "a");
                Require(s.ReadBehavior(new(TargetId: "bin-reagent")).Stock is { Units: 6, Reserved: 0 },
                    $"[{tag}] Total consumed units must equal 4 (10 -> 6), got {s.ReadBehavior(new(TargetId: "bin-reagent")).Stock}.");

                // Complete explicit deliver step with witness "a"
                DriveToCompletion(s, "a", "ord-lab", s.ReadAutonomy(new()).Tick + 10, witness: "a");
                var done = s.OrderStatus(new("ord-lab"));
                var fact = s.OrderFact(new("ord-lab", "a"));
                Require(done.Status == "delivered" && done.Condition == "prepped" &&
                    done.OperationProgress == null && done.Completed == 1 &&
                    fact is { Condition: "prepped", ActorId: "a", Witness: "a" },
                    $"[{tag}] Completion verification failed.");

                // Open a second order and verify duplicate checkpointId "cp-lab-1" is still rejected globally after save/reopen
                s.OpenOrder(new("ord-lab-2", "a", "sample-2", 1, "raw", "lab-prep", 1, "prepped",
                    "lab", "supervisor", 40, Importance: 90, Source: "supervisor"));
                var dupStep = StepToPurpose(s, "a", "operate", s.ReadAutonomy(new()).Tick + 5);
                long tDup = s.ReadAutonomy(new()).Tick;
                Reject<ArgumentException>(() => s.CheckpointOperation(new(
                    "a", "ord-lab-2", "sample-2", "supervisor", 0, idRev, dupStep.Token, "cp-lab-1",
                    tDup, "lab", "supervisor", "lab-prep", 1, "prep", 50, 3, "extracted", "dupTest",
                    ConsumedUnits: 1, RemainingUnits: 3)),
                    "Conflicting or duplicate operation checkpoint");
            }
        }
    }

    private static void TestFabricationMultiPassBomAndFinalSeal(string root)
    {
        string slot = Path.Combine(root, "pp-fab-bom.sim");
        using var s = EngineSession.Connect(MakeManifest("pp-fab"), slot);
        s.DefineNeed(new("stamina", 100, 0));
        s.DefineResource(new("alloy", 30));
        s.DefineResource(new("coolant", 30));
        s.SupplyTarget(new("bin-alloy", "alloy", 10, 1));
        s.SupplyTarget(new("bin-coolant", "coolant", 10, 1));
        s.SetupAutonomy(new([new("bay", [], ["bin-alloy", "bin-coolant"])], Execution: "host"));
        s.BindActor(new("hk-w1", "w1", "fab", [], [], [], []));
        s.AddNeed(new("w1", "stamina", 100));
        s.EnrollActor(new("w1", "bay", 90));
        s.ReportFacility(new("w1", "bay", "ops", 1, 0, true, true, []));

        s.DefineProcedure(new("fab", 1,
        [
            new("milling", "ingot", "milled", 6)
            {
                Inputs = [new("alloy", 2), new("coolant", 1)],
                Effects = [new("stamina", -20)],
                Resumable = true
            },
            new("seal", "milled", "finished", 2)
        ]));
        s.OpenOrder(new("ord-fab", "w1", "housing-1", 2, "ingot", "fab", 1, "finished",
            "bay", "ops", 50, Source: "ops"));

        long idRev = s.ResolveActor(new(ActorId: "w1"))!.Revision;

        // Pass 1: consume [alloy: 3, coolant: 0], effects [stamina: -10]
        var st1 = StepToPurpose(s, "w1", "operate", 5);
        Require(st1.Work!.EffectProof != null &&
            s.ReadBehavior(new(TargetId: "bin-alloy")).Stock!.Reserved == 4 &&
            s.ReadBehavior(new(TargetId: "bin-coolant")).Stock!.Reserved == 2,
            "Initial BOM reservations missing.");
        AdvanceTo(s, 2);
        s.CheckpointOperation(new(
            "w1", "ord-fab", "housing-1", "ops", 0, idRev, st1.Token, "cp-fab-1",
            2, "bay", "ops", "fab", 1, "milling", 35, 4, "roughCut", "coolOff",
            ConsumedInputs: [new("alloy", 3), new("coolant", 0)],
            RemainingInputs: [new("alloy", 1), new("coolant", 2)],
            AppliedEffects: [new("stamina", -10)],
            RemainingEffects: [new("stamina", -10)]));

        Require(s.ReadBehavior(new(TargetId: "bin-alloy")).Stock is { Units: 7, Reserved: 0 } &&
            s.ReadBehavior(new(TargetId: "bin-coolant")).Stock is { Units: 10, Reserved: 0 } &&
            s.ReadBehavior(new(ActorId: "w1")).Levels!.Single(l => l.NeedId == "stamina").Level == 90,
            "Pass 1 BOM/effect delta failed.");

        Require(s.ContinueOperation(new("w1", "ord-fab", "ops", 0, "cp-fab-1", "resume", 2)),
            "Pass 1 resume failed.");
        var st2 = StepToPurpose(s, "w1", "operate", 5);
        Require(st2.Work!.EffectProof != null &&
            st2.Work.InputReservations!.Select(r => (r.ResourceId, r.Units)).SequenceEqual(
            [("alloy", 1), ("coolant", 2)]), "Pass 2 reservations mismatch.");

        // Pass 2: exhaust alloy completely ([alloy: 4, coolant: 1]) & finish effect (-20), omit RemainingEffects to test inference
        AdvanceTo(s, 4);
        s.CheckpointOperation(new(
            "w1", "ord-fab", "housing-1", "ops", 0, idRev, st2.Token, "cp-fab-2",
            4, "bay", "ops", "fab", 1, "milling", 80, 2, "fineCut", "toolSwap",
            ConsumedInputs: [new("alloy", 4), new("coolant", 1)],
            RemainingInputs: [new("alloy", 0), new("coolant", 1)],
            AppliedEffects: [new("stamina", -20)]));

        Require(s.ReadBehavior(new(TargetId: "bin-alloy")).Stock is { Units: 6, Reserved: 0 } &&
            s.ReadBehavior(new(TargetId: "bin-coolant")).Stock is { Units: 9, Reserved: 0 } &&
            s.ReadBehavior(new(ActorId: "w1")).Levels!.Single(l => l.NeedId == "stamina").Level == 80 &&
            s.OrderStatus(new("ord-fab")).OperationProgress is { RemainingEffects: null },
            "Pass 2 deltas or normalized null RemainingEffects failed.");

        Require(s.ContinueOperation(new("w1", "ord-fab", "ops", 0, "cp-fab-2", "resume", 4)),
            "Pass 2 resume failed.");
        var st3 = StepToPurpose(s, "w1", "operate", 8);
        // Zero-unit remainder ("alloy": 0) must be filtered cleanly; Effects exhausted -> EffectProof == null
        Require(st3.Work!.InputReservations!.Select(r => (r.ResourceId, r.Units)).SequenceEqual([("coolant", 1)]) &&
            st3.Work.EffectProof == null &&
            st3.DueTick == 4 + 2,
            "Zero-unit BOM remainder or exhausted EffectProof filter failed.");

        // Complete milling then proceed through final non-resumable seal + deliver
        StepToAwaiting(s, "w1", 10);
        ConfirmStep(s, "w1", "milled", source: "ops");
        Require(s.ReadBehavior(new(TargetId: "bin-alloy")).Stock is { Units: 6, Reserved: 0 } &&
            s.ReadBehavior(new(TargetId: "bin-coolant")).Stock is { Units: 8, Reserved: 0 } &&
            s.ReadBehavior(new(ActorId: "w1")).Levels!.Single(l => l.NeedId == "stamina").Level == 80,
            "Final milling completion double-charged BOM or stamina.");

        var sealStep = StepToAwaiting(s, "w1", 15);
        Require(sealStep.Work!.Operation == "seal" && sealStep.Work.CheckpointId == null,
            "Second operation 'seal' did not start cleanly.");
        ConfirmStep(s, "w1", "finished", source: "ops");
        DriveToCompletion(s, "w1", "ord-fab", 20);

        var done = s.OrderStatus(new("ord-fab"));
        Require(done.Status == "delivered" && done.OperationProgress == null && done.Completed == 2,
            "Final fabrication order state mismatch.");
    }

    private static void TestAtDueCheckpointAndUnknownOutcomeGuards(string root)
    {
        string slot = Path.Combine(root, "pp-atdue.sim");
        using var s = EngineSession.Connect(MakeManifest("pp-atdue"), slot);
        s.DefineNeed(new("energy", 100, 0));
        s.DefineResource(new("reagent", 20));
        s.SupplyTarget(new("bin-r", "reagent", 10, 1));
        s.SetupAutonomy(new([new("lab", [], ["bin-r"])], Execution: "host"));
        s.BindActor(new("hk-a", "a", "tech", [], [], [], []));
        s.AddNeed(new("a", "energy", 100));
        s.EnrollActor(new("a", "lab", 90));
        s.ReportFacility(new("a", "lab", "ops", 1, 0, true, true, []));
        s.DefineProcedure(new("p", 1,
            [new("prep", "raw", "prepped", 3, Resource: "reagent", Units: 2) { Resumable = true }]));
        s.OpenOrder(new("ord-due", "a", "s1", 1, "raw", "p", 1, "prepped", "lab", "ops", 30, Source: "ops"));

        long idRev = s.ResolveActor(new(ActorId: "a"))!.Revision;
        var st = StepToAwaiting(s, "a", 10);
        long dueTick = s.ReadAutonomy(new()).Tick;
        Require(s.ReadAutonomy(new("a")).Actor!.Waiting && dueTick == st.DueTick, "Expected Waiting == true at DueTick.");

        // Checkpoint while Waiting == true at DueTick succeeds
        var ev = s.CheckpointOperation(new(
            "a", "ord-due", "s1", "ops", 0, idRev, st.Token, "cp-due",
            dueTick, "lab", "ops", "p", 1, "prep", 60, 2, "halfway", "atDuePause",
            ConsumedUnits: 1, RemainingUnits: 1));
        Require(ev.Kind == "checkpointed" && !s.ReadAutonomy(new("a")).Actor!.Waiting,
            "At-due checkpoint should succeed and clear Waiting.");

        // Resume, advance to next DueTick so Waiting == true (unknown physical outcome!)
        Require(s.ContinueOperation(new("a", "ord-due", "ops", 0, "cp-due", "resume", dueTick)), "Resume failed.");
        var waitStep = StepToAwaiting(s, "a", dueTick + 10);
        long unknownTick = s.ReadAutonomy(new()).Tick;
        Require(s.ReadAutonomy(new("a")).Actor!.Waiting, "Expected Waiting == true.");

        // Unknown physical outcome blocks ContinueOperation, ReturnOrder; AdvanceAutonomy cannot forge completion
        Reject<ArgumentException>(() => s.ContinueOperation(new("a", "ord-due", "ops", 0, "cp-due", "abandon", unknownTick)),
            "pending physical outcome");
        Reject<ArgumentException>(() => s.ReturnOrder(new("ord-due", "a", "ops", 0, "lab", "s1", 1, "halfway")));
        AdvanceTo(s, unknownTick + 3);
        Require(s.ReadAutonomy(new("a")).Actor is { Waiting: true, Step.Token: var tok } && tok == waitStep.Token &&
            s.OrderStatus(new("ord-due")) is { Status: "pending", Condition: "halfway", OperationProgress.State: "ready" },
            "Engine forged completion past unknown awaiting physical outcome!");

        ConfirmStep(s, "a", "prepped", source: "ops");
        DriveToCompletion(s, "a", "ord-due", unknownTick + 10);
        Require(s.OrderStatus(new("ord-due")).Status == "delivered" &&
            s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 8, Reserved: 0 },
            "Completion after due-tick pause failed.");
    }

    private static void TestResumedRefusalAndCancellationPreservesConsumed(string root)
    {
        // Refusal ("unavailable") keeps setup consumption; "changed" rollback rejected on resumed step; CancelOperation preserves prior consumption
        string slot = Path.Combine(root, "pp-refuse-cancel.sim");
        using var s = EngineSession.Connect(MakeManifest("pp-rc"), slot);
        s.DefineNeed(new("energy", 100, 0));
        s.DefineResource(new("reagent", 30));
        s.SupplyTarget(new("bin-r", "reagent", 10, 1));
        s.SetupAutonomy(new([new("lab", [], ["bin-r"])], Execution: "host"));
        s.BindActor(new("hk-a", "a", "tech", [], [], [], []));
        s.AddNeed(new("a", "energy", 100));
        s.EnrollActor(new("a", "lab", 90));
        s.ReportFacility(new("a", "lab", "ops", 1, 0, true, true, []));
        s.DefineProcedure(new("p", 1,
            [new("prep", "raw", "prepped", 4, Resource: "reagent", Units: 4) { Resumable = true }]));
        s.OpenOrder(new("ord-rc", "a", "s1", 1, "raw", "p", 1, "prepped", "lab", "ops", 40, Source: "ops"));

        long idRev = s.ResolveActor(new(ActorId: "a"))!.Revision;
        var s1 = StepToPurpose(s, "a", "operate", 5);
        AdvanceTo(s, 1);
        s.CheckpointOperation(new(
            "a", "ord-rc", "s1", "ops", 0, idRev, s1.Token, "cp-rc-1",
            1, "lab", "ops", "p", 1, "prep", 40, 2, "extracted", "pause",
            ConsumedUnits: 3, RemainingUnits: 1));
        Require(s.ContinueOperation(new("a", "ord-rc", "ops", 0, "cp-rc-1", "resume", 1)), "Resume failed.");

        var s2 = StepToAwaiting(s, "a", 10);
        // "changed" rollback back to "raw" must be REJECTED on a resumed step!
        Reject<ArgumentException>(() => s.RespondAutonomy(new("a", s2.Token, false)
        {
            Work = new("ord-rc", "s1", 1, "raw", "lab", "ops", "changed")
        }), "Supply a confirmed refusal");

        // Valid refusal ("unavailable") -> preserves "extracted" and setup 3 units, releases remaining 1 unit
        s.RespondAutonomy(new("a", s2.Token, false)
        {
            Work = new("ord-rc", "s1", 1, "extracted", "lab", "ops", "unavailable")
        });
        Require(s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 7, Reserved: 0 },
            "Refusal rolled back or leaked setup consumption!");
        var st = s.OrderStatus(new("ord-rc"));
        Require(st.Status == "blocked" && st.Condition == "extracted" &&
            st.OperationProgress is { State: "ready", ConsumedUnits: 3, RemainingUnits: 1 },
            "Refusal did not keep OperationProgress intact.");

        // Refresh facility survey (rev 2) so actor retries resumed step cleanly
        long tRefuse = s.ReadAutonomy(new()).Tick;
        s.ReportFacility(new("a", "lab", "ops", 2, tRefuse, true, true, []));
        var s3 = StepToPurpose(s, "a", "operate", 15);
        Require(s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 7, Reserved: 1 },
            "Did not re-reserve remaining 1 unit.");

        long tCancel = s.ReadAutonomy(new()).Tick;
        var cancelEv = s.CancelOperation(new("a", s3.Token, "ord-rc", "ops", 0, idRev, tCancel, "cancel-rc", true,
            new("ord-rc", "s1", 1, "extracted", "lab", "ops", "interrupted")));
        Require(cancelEv.Kind == "cancelled" &&
            s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 7, Reserved: 0 } &&
            s.OrderStatus(new("ord-rc")).OperationProgress is { State: "ready", ConsumedUnits: 3, RemainingUnits: 1 },
            "CancelOperation altered setup consumption or failed to release remainder reservation.");

        // Refresh facility survey (rev 3) after cancellation and finish both operate & deliver
        s.ReportFacility(new("a", "lab", "ops", 3, tCancel, true, true, []));
        DriveToCompletion(s, "a", "ord-rc", 30);
        Require(s.OrderStatus(new("ord-rc")).Status == "delivered" &&
            s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 6, Reserved: 0 },
            "Total consumed after refusal+cancel+complete should be 4.");
    }

    private static void TestNegativeGuardsAndMixedSessionExecution(string root)
    {
        string slot = Path.Combine(root, "pp-neg-mixed.sim");
        using (var s = EngineSession.Connect(MakeManifest("pp-neg"), slot))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("reagent", 30));
            s.SupplyTarget(new("bin-r", "reagent", 10, 1));
            s.SetupAutonomy(new([new("lab", [], ["bin-r"])], Execution: "mixed"));
            s.BindActor(new("hk-a", "a", "tech", Capabilities: ["witness"]));
            s.BindActor(new("hk-b", "b", "tech"));
            s.AddNeed(new("a", "energy", 100));
            s.AddNeed(new("b", "energy", 100));
            s.EnrollActor(new("a", "lab", 90));
            s.EnrollActor(new("b", "lab", 90));
            s.ReportFacility(new("b", "lab", "ops", 1, 0, true, true, []));
            s.DefineProcedure(new("p", 1,
            [
                new("prep", "raw", "prepped", 5, Resource: "reagent", Units: 4)
                {
                    Effects = [new("energy", -20)],
                    Resumable = true
                }
            ]));
            string sid = s.ReadExecution(new()).SessionId!;

            // Initially executor is "sim" -> OpenOrder on "a" rejected; "b" (host) runs ord-m, CheckpointOperation with sim-owned "a" rejects!
            Reject<ArgumentException>(() => s.OpenOrder(new("ord-sim", "a", "s0", 1, "raw", "p", 1, "prepped", "lab", "ops", 40, Source: "ops")),
                "idle host actor");
            Require(s.SetExecutor(new(sid, "b", "host", 1, 0, 0)), "SetExecutor b->host failed.");
            s.OpenOrder(new("ord-m", "b", "s1", 1, "raw", "p", 1, "prepped", "lab", "ops", 40, Source: "ops"));
            var hostStep = StepToPurpose(s, "b", "operate", 5, sid);
            long idRevA = s.ResolveActor(new(ActorId: "a"))!.Revision;
            Reject<ArgumentException>(() => s.CheckpointOperation(new(
                "a", "ord-m", "s1", "ops", 0, idRevA, hostStep.Token, "cp-sim-err",
                0, "lab", "ops", "p", 1, "prep", 20, 4, "mid", "pause",
                ConsumedUnits: 1, RemainingUnits: 3, AppliedEffects: [new("energy", -10)],
                SessionId: sid, Revision: 0)));
        }

        string slot2 = Path.Combine(root, "pp-mixed2.sim");
        using var s2 = EngineSession.Connect(MakeManifest("pp-mix2"), slot2);
        s2.DefineNeed(new("energy", 100, 0));
        s2.DefineResource(new("reagent", 30));
        s2.SupplyTarget(new("bin-r", "reagent", 10, 1));
        s2.SetupAutonomy(new([new("lab", [], ["bin-r"])], Execution: "mixed"));
        s2.BindActor(new("hk-a", "a", "tech", [], [], [], []));
        s2.AddNeed(new("a", "energy", 25)); // 25 - 20 >= 0 so prep can start; then drain -10 -> 15 at tick 2
        s2.EnrollActor(new("a", "lab", 90));
        s2.ReportFacility(new("a", "lab", "ops", 1, 0, true, true, []));
        s2.DefineProcedure(new("p", 1,
        [
            new("prep", "raw", "prepped", 5, Resource: "reagent", Units: 4)
            {
                Effects = [new("energy", -20)],
                Resumable = true
            }
        ]));
        string sid2 = s2.ReadExecution(new()).SessionId!;
        Require(s2.SetExecutor(new(sid2, "a", "host", 1, 0, 0)), "SetExecutor to host failed.");
        s2.OpenOrder(new("ord-m", "a", "s1", 1, "raw", "p", 1, "prepped", "lab", "ops", 40, Source: "ops"));
        var st = StepToPurpose(s2, "a", "operate", 5, sid2);
        long idRev2 = s2.ResolveActor(new(ActorId: "a"))!.Revision;
        AdvanceTo(s2, 2, sid2);
        Require(s2.ReportNeedDelta(new("pp-mix2", "ev-drain", "a", "energy", -10, 2, "ops", "fatigue")),
            "Need drain at tick 2 failed.");

        // Missing SessionId, wrong Revision
        Reject<ArgumentException>(() => s2.CheckpointOperation(new(
            "a", "ord-m", "s1", "ops", 0, idRev2, st.Token, "cp-x",
            2, "lab", "ops", "p", 1, "prep", 20, 3, "mid", "pause",
            ConsumedUnits: 1, RemainingUnits: 3, AppliedEffects: [new("energy", -10)],
            SessionId: null, Revision: 1)));
        Reject<ArgumentException>(() => s2.CheckpointOperation(new(
            "a", "ord-m", "s1", "ops", 0, idRev2, st.Token, "cp-x",
            2, "lab", "ops", "p", 1, "prep", 20, 3, "mid", "pause",
            ConsumedUnits: 1, RemainingUnits: 3, AppliedEffects: [new("energy", -10)],
            SessionId: sid2, Revision: 99)), "Stale execution owner");
        // Insufficient reserve (-18 > available 15)
        Reject<ArgumentException>(() => s2.CheckpointOperation(new(
            "a", "ord-m", "s1", "ops", 0, idRev2, st.Token, "cp-x",
            2, "lab", "ops", "p", 1, "prep", 20, 3, "mid", "pause",
            ConsumedUnits: 1, RemainingUnits: 3, AppliedEffects: [new("energy", -18)],
            SessionId: sid2, Revision: 1)), "Insufficient reserve");
        // Bad conservation (Consumed + Remaining != 4)
        Reject<ArgumentException>(() => s2.CheckpointOperation(new(
            "a", "ord-m", "s1", "ops", 0, idRev2, st.Token, "cp-x",
            2, "lab", "ops", "p", 1, "prep", 20, 3, "mid", "pause",
            ConsumedUnits: 2, RemainingUnits: 1, AppliedEffects: [new("energy", -10)],
            SessionId: sid2, Revision: 1)), "non-conserving");
        // Invalid IntermediateCondition == op.Output or Final
        Reject<ArgumentException>(() => s2.CheckpointOperation(new(
            "a", "ord-m", "s1", "ops", 0, idRev2, st.Token, "cp-x",
            2, "lab", "ops", "p", 1, "prep", 20, 3, "prepped", "pause",
            ConsumedUnits: 2, RemainingUnits: 2, AppliedEffects: [new("energy", -10)],
            SessionId: sid2, Revision: 1)), "intermediate checkpoint condition");
        // Wrong assignment, identity
        Reject<ArgumentException>(() => s2.CheckpointOperation(new(
            "a", "ord-m", "s1", "ops", 99, idRev2, st.Token, "cp-x",
            2, "lab", "ops", "p", 1, "prep", 20, 3, "mid", "pause",
            ConsumedUnits: 2, RemainingUnits: 2, AppliedEffects: [new("energy", -10)],
            SessionId: sid2, Revision: 1)));
        Reject<ArgumentException>(() => s2.CheckpointOperation(new(
            "a", "ord-m", "s1", "ops", 0, idRev2 + 5, st.Token, "cp-x",
            2, "lab", "ops", "p", 1, "prep", 20, 3, "mid", "pause",
            ConsumedUnits: 2, RemainingUnits: 2, AppliedEffects: [new("energy", -10)],
            SessionId: sid2, Revision: 1)));

        // Valid mixed checkpoint
        s2.CheckpointOperation(new(
            "a", "ord-m", "s1", "ops", 0, idRev2, st.Token, "cp-m-1",
            2, "lab", "ops", "p", 1, "prep", 50, 3, "mid", "pause",
            ConsumedUnits: 2, RemainingUnits: 2, AppliedEffects: [new("energy", -5)],
            SessionId: sid2, Revision: 1));
        // Conflicting replay with same CheckpointId
        Reject<ArgumentException>(() => s2.CheckpointOperation(new(
            "a", "ord-m", "s1", "ops", 0, idRev2, st.Token, "cp-m-1",
            2, "lab", "ops", "p", 1, "prep", 55, 3, "mid", "pause",
            ConsumedUnits: 2, RemainingUnits: 2, AppliedEffects: [new("energy", -5)],
            SessionId: sid2, Revision: 1)), "Conflicting");

        // Wrong SessionId / Revision on ContinueOperation
        Reject<ArgumentException>(() => s2.ContinueOperation(new(
            "a", "ord-m", "ops", 0, "cp-m-1", "resume", 2, SessionId: "wrong", Revision: 1)));
        Reject<ArgumentException>(() => s2.ContinueOperation(new(
            "a", "ord-m", "ops", 0, "cp-m-1", "resume", 2, SessionId: sid2, Revision: 2)));
        Require(s2.ContinueOperation(new(
            "a", "ord-m", "ops", 0, "cp-m-1", "resume", 2, SessionId: sid2, Revision: 1)),
            "Valid mixed continuation failed.");
        Require(s2.ReportNeedDelta(new("pp-mix2", "ev-boost", "a", "energy", 10, 2, "ops", "recover")),
            "Need boost at tick 2 failed.");

        // Next checkpoint trying Progress rollback (<= 50) or unit rollback (< 2) must fail
        var st2 = StepToPurpose(s2, "a", "operate", 6, sid2);
        long t3 = s2.ReadAutonomy(new()).Tick;
        Reject<ArgumentException>(() => s2.CheckpointOperation(new(
            "a", "ord-m", "s1", "ops", 0, idRev2, st2.Token, "cp-m-2",
            t3, "lab", "ops", "p", 1, "prep", 45, 2, "mid2", "pause",
            ConsumedUnits: 2, RemainingUnits: 2, AppliedEffects: [new("energy", -5)],
            SessionId: sid2, Revision: 1)), "regressive");
        Reject<ArgumentException>(() => s2.CheckpointOperation(new(
            "a", "ord-m", "s1", "ops", 0, idRev2, st2.Token, "cp-m-2",
            t3, "lab", "ops", "p", 1, "prep", 60, 2, "mid2", "pause",
            ConsumedUnits: 1, RemainingUnits: 3, AppliedEffects: [new("energy", -5)],
            SessionId: sid2, Revision: 1)), "non-conserving");
    }

    private static void TestAbandonmentReturnOrderAndSalvage(string root)
    {
        string slot = Path.Combine(root, "pp-abandon.sim");
        using var s = EngineSession.Connect(MakeManifest("pp-abn"), slot);
        s.DefineNeed(new("energy", 100, 0));
        s.DefineResource(new("reagent", 20));
        s.SupplyTarget(new("bin-r", "reagent", 10, 1));
        s.SetupAutonomy(new([new("lab", [], ["bin-r"])], Execution: "host"));
        s.BindActor(new("hk-a", "a", "tech", [], [], [], []));
        s.AddNeed(new("a", "energy", 100));
        s.EnrollActor(new("a", "lab", 90));
        s.ReportFacility(new("a", "lab", "ops", 1, 0, true, true, []));
        s.DefineProcedure(new("main", 1,
            [new("prep", "raw", "prepped", 4, Resource: "reagent", Units: 4) { Resumable = true }]));
        s.DefineProcedure(new("salvage", 1,
            [new("reclaim", "halfMixed", "reclaimed", 2)]));

        s.OpenOrder(new("ord-ab", "a", "sample-ab", 1, "raw", "main", 1, "prepped", "lab", "ops", 40, Source: "ops"));
        var st = StepToPurpose(s, "a", "operate", 5);
        long idRev = s.ResolveActor(new(ActorId: "a"))!.Revision;
        AdvanceTo(s, 1);
        s.CheckpointOperation(new(
            "a", "ord-ab", "sample-ab", "ops", 0, idRev, st.Token, "cp-ab-1",
            1, "lab", "ops", "main", 1, "prep", 40, 3, "halfMixed", "contam",
            ConsumedUnits: 2, RemainingUnits: 2));

        // Abandon while paused -> blocked / unrecoverable / returnOrder
        Require(s.ContinueOperation(new("a", "ord-ab", "ops", 0, "cp-ab-1", "abandon", 1)), "Abandon failed.");
        var status = s.OrderStatus(new("ord-ab"));
        Require(status.Status == "blocked" && status.Condition == "halfMixed" &&
            status.Blocker == "unrecoverable" && status.Recovery == "returnOrder" &&
            status.OperationProgress?.State == "abandoned",
            $"Expected abandoned unrecoverable blocker state, got {status}.");

        // Advance does NOT start prep again
        AdvanceTo(s, 5);
        Require(s.ReadAutonomy(new("a")).Actor!.Step == null && s.OrderStatus(new("ord-ab")).Condition == "halfMixed",
            "Abandoned order should not resume autonomously.");

        // Non-deposited ReturnOrder -> salvage into reclaimed order
        Require(s.ReturnOrder(new("ord-ab", "a", "ops", 0, "lab", "sample-ab", 1, "halfMixed")),
            "ReturnOrder on abandoned halfMixed order failed.");
        Require(s.OrderStatus(new("ord-ab")) is { Status: "returned", OperationProgress: null },
            "Returned abandoned order state mismatch.");

        s.OpenOrder(new("ord-sal", "a", "sample-sal", 1, "halfMixed", "salvage", 1, "reclaimed", "lab", "ops", 40, Source: "ops"));
        DriveToCompletion(s, "a", "ord-sal", 20);
        Require(s.OrderStatus(new("ord-sal")).Status == "delivered" &&
            s.OrderStatus(new("ord-sal")).Condition == "reclaimed" &&
            s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 8, Reserved: 0 },
            "Salvage procedure or reagent conservation mismatch.");

        // Also verify ready -> abandon transition (resume then abandon before resumed operate begins)
        AdvanceTo(s, s.ReadAutonomy(new()).Tick + 1);
        s.OpenOrder(new("ord-r2a", "a", "sample-r2a", 1, "raw", "main", 1, "prepped", "lab", "ops", 60, Source: "ops"));
        var stR2a = StepToPurpose(s, "a", "operate", 30);
        long tR2a = s.ReadAutonomy(new()).Tick;
        s.CheckpointOperation(new(
            "a", "ord-r2a", "sample-r2a", "ops", 0, idRev, stR2a.Token, "cp-r2a-1",
            tR2a, "lab", "ops", "main", 1, "prep", 30, 3, "preMixed", "pause",
            ConsumedUnits: 1, RemainingUnits: 3));
        Require(s.ContinueOperation(new("a", "ord-r2a", "ops", 0, "cp-r2a-1", "resume", tR2a)), "Resume before abandon failed.");
        Require(s.OrderStatus(new("ord-r2a")).OperationProgress?.State == "ready", "Expected ready state.");
        Require(s.ContinueOperation(new("a", "ord-r2a", "ops", 0, "cp-r2a-1", "abandon", tR2a)), "Ready->abandon failed.");
        Require(s.OrderStatus(new("ord-r2a")) is { Status: "blocked", Blocker: "unrecoverable", Recovery: "returnOrder", OperationProgress.State: "abandoned" },
            "Ready->abandon status mismatch.");
        Require(s.ReturnOrder(new("ord-r2a", "a", "ops", 0, "lab", "sample-r2a", 1, "preMixed")),
            "ReturnOrder after ready->abandon failed.");
    }

    private static void TestCapacityReleaseTransferOrderAndMidWalkCargo(string root)
    {
        string slot = Path.Combine(root, "pp-cap-xfer.sim");
        var mf = MakeManifest("pp-cx");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("energy", 100, 0, Weight: 2));
        s.DefineResource(new("reagent", 20));
        s.DefineResource(new("ration", 20));
        s.SupplyTarget(new("bin-r", "reagent", 10, 1));
        s.SupplyTarget(new("bin-food", "ration", 5, 1));
        s.DefineAction(new("rest", 1, "ration", 1, 1, [new("energy", 60)]));
        s.SetupAutonomy(new([new("hub", ["bay2"], ["bin-r"]), new("bay2", ["hub"], ["bin-food"])], Execution: "host"));
        s.ReviseHabitat(new(1, "connect", "hub", "bay2", 3));
        foreach (var who in new[] { "a", "b" })
        {
            s.BindActor(new($"hk-{who}", who, "tech", [], [], [], []));
            s.AddNeed(new(who, "energy", 100));
            s.EnrollActor(new(who, "hub", Threshold: 75));
            s.ReportFacility(new(who, "hub", "ops", 1, 0, true, true, []));
            s.ReportFacility(new(who, "bay2", "ops", 1, 0, true, true, []));
        }
        s.ReportCapacity(new("hub", "cradle-1", "ops", 1, 0, 1, true, "operation", "cradle"));
        s.DefineProcedure(new("p", 1,
        [
            new("prep", "raw", "prepped", 4, Resource: "reagent", Units: 4)
            {
                Capacity = new("cradle"),
                Resumable = true
            }
        ]));
        s.OpenOrder(new("ord-a", "a", "sub-a", 1, "raw", "p", 1, "prepped", "bay2", "ops", 50, Source: "ops"));
        s.OpenOrder(new("ord-b", "b", "sub-b", 1, "raw", "p", 1, "prepped", "bay2", "ops", 50, Source: "ops"));

        var stA = StepToPurpose(s, "a", "operate", 5);
        Require(s.CapacityStatus(new("hub")).Pools.Single().Occupied == 1 &&
            s.OrderStatus(new("ord-b")).Blocker == "capacity",
            "Expected A to hold cradle-1 and B blocked on capacity.");

        long idRevA = s.ResolveActor(new(ActorId: "a"))!.Revision;
        AdvanceTo(s, 1);
        s.CheckpointOperation(new(
            "a", "ord-a", "sub-a", "ops", 0, idRevA, stA.Token, "cp-cap-1",
            1, "hub", "ops", "p", 1, "prep", 50, 2, "midPrep", "handoff",
            ConsumedUnits: 2, RemainingUnits: 2));

        // B immediately acquires freed cradle-1 while ord-a is paused, completes operate & delivers at bay2 (observing bin-food)!
        Require(s.CapacityStatus(new("hub")).Pools.Single().Occupied == 0,
            "Checkpoint did not release capacity claim.");
        var stB = StepToPurpose(s, "b", "operate", 5);
        Require(stB.Work?.CapacityClaim?.CapacityId == "cradle-1",
            "Actor B did not acquire released cradle slot.");
        StepToAwaiting(s, "b", 10);
        ConfirmStep(s, "b", "prepped", source: "ops");
        DriveToCompletion(s, "b", "ord-b", 20);
        Require(s.CapacityStatus(new("hub")).Pools.Single().Occupied == 0, "Cradle should be free.");

        // B returns from bay2 to home hub so b knows bay2 (bin-food) and is idle at hub for TransferOrder
        for (int g = 0; g < 10 && s.ReadAutonomy(new("b")).Actor!.Place != "hub"; g++)
        {
            var retStep = StepToAwaiting(s, "b", 25);
            Require(retStep.Work == null && retStep.ActionId == null, $"Expected return walk, got {retStep.Purpose}.");
            s.RespondAutonomy(new("b", retStep.Token, true) { Elapsed = retStep.TravelTicks });
        }
        Require(s.ReadAutonomy(new("b")).Actor!.Place == "hub", "Expected B back at hub.");
        long tPreXfer = s.ReadAutonomy(new()).Tick;
        AdvanceTo(s, tPreXfer + 1);
        Require(s.TransferOrder(new("ord-a", "a", "b", "ops", 1)), "TransferOrder on paused ord-a failed.");
        var stAfterXfer = s.OrderStatus(new("ord-a"));
        Require(stAfterXfer.Holder == "b" && stAfterXfer.Assignment == 1 &&
            stAfterXfer.OperationProgress?.Assignment == 1,
            "TransferOrder did not sync Holder or OperationProgress Assignment.");

        // Drop b's energy to 30 -> b walks (seek) toward known bay2 for ration while carrying paused ord-a
        long tAfterXfer = s.ReadAutonomy(new()).Tick;
        Require(s.ReportNeedDelta(new(mf.World, "ev-tire-b", "b", "energy", -70, tAfterXfer, "ops", "shiftFatigue")),
            "ReportNeedDelta failed.");
        var walkStep = StepToPurpose(s, "b", "seek", tAfterXfer + 5);
        string cargoWhilePaused = walkStep.Cargo ?? throw new Exception("Expected non-null Cargo during seek.");

        // Mid-walk ContinueOperation("resume") succeeds while ord-a is paused
        long tMidWalk = s.ReadAutonomy(new()).Tick;
        Require(s.ContinueOperation(new("b", "ord-a", "ops", 1, "cp-cap-1", "resume", tMidWalk)),
            "B mid-walk ContinueOperation resume of transferred ord-a failed.");
        Require(s.OrderStatus(new("ord-a")).OperationProgress?.State == "ready",
            "Mid-walk ContinueOperation did not update state to ready.");

        // B finishes seek to bay2, consumes rest ration, then walks back to hub (new seek step): Cargo hash stays invariant!
        var arriveBay2 = StepToAwaiting(s, "b", tMidWalk + 5);
        Require(arriveBay2.Work == null && arriveBay2.ActionId == null && arriveBay2.Purpose == "seek",
            $"Expected seek arrival at bay2, got {arriveBay2.Purpose}.");
        s.RespondAutonomy(new("b", arriveBay2.Token, true) { Elapsed = arriveBay2.TravelTicks });
        var restStep = StepToAwaiting(s, "b", tMidWalk + 10);
        Require(restStep.ActionId == "rest", $"Expected rest action at bay2, got {restStep.Purpose}/{restStep.ActionId}.");
        s.RespondAutonomy(new("b", restStep.Token, true));
        var returnWalk = StepToPurpose(s, "b", "seek", tMidWalk + 15);
        Require(returnWalk.Cargo == cargoWhilePaused,
            "Cargo hash must remain invariant between paused state and resumed ready state with LastContinuation.");

        // Finish walking to hub, finish resumed operate (consuming remaining 2 units), and deliver at bay2
        DriveToCompletion(s, "b", "ord-a", tMidWalk + 30);
        var doneA = s.OrderStatus(new("ord-a"));
        Require(doneA.Status == "delivered" && doneA.DeliveredSiteId == "bay2" &&
            s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 2, Reserved: 0 }, // 10 - 4(B) - 4(A) = 2
            "Transferred resumed order completion or stock conservation failed.");
    }

    private static void TestStationaryCustodyAndShortageClaimPause(string root)
    {
        string slot = Path.Combine(root, "pp-custody-shortage.sim");
        var mf = MakeManifest("pp-cs");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("reagent", 20));
            s.SupplyTarget(new("bin-r", "reagent", 10, 1));
            s.SetupAutonomy(new([new("camp", ["cache"], ["bin-r"]), new("cache", ["camp"], [])], Execution: "host", Retention: 100));
            s.BindActor(new("hk-f", "forager", "worker", [], [], [], []));
            s.AddNeed(new("forager", "energy", 100));
            s.EnrollActor(new("forager", "camp", 90));
            s.ReportFacility(new("forager", "camp", "warden", 1, 0, true, true, []));
            s.ReportFacility(new("forager", "cache", "warden", 1, 0, true, true, []));

            s.DefineProcedure(new("pack", 1,
                [new("cure", "raw", "cured", 5, Resource: "reagent", Units: 4) { Resumable = true }]));
            s.PostShortageOrder(new("tkt-p", "ord-sp", "lot-1", 1, "raw", "pack", 1, "cured",
                "cache", "warden", 40, ClaimTimeout: 3));

            var st = StepToPurpose(s, "forager", "operate", 5);
            // ClaimExpiresAt must be active before checkpoint because ClaimTimeout == 3
            Require(s.ShortageStatus(new("tkt-p")).Tickets.Single().ClaimExpiresAt != null,
                "Expected ClaimExpiresAt set prior to checkpoint.");

            long idRev = s.ResolveActor(new(ActorId: "forager"))!.Revision;
            AdvanceTo(s, 2);
            s.CheckpointOperation(new(
                "forager", "ord-sp", "lot-1", "warden", 0, idRev, st.Token, "cp-sh-1",
                2, "camp", "warden", "pack", 1, "cure", 40, 3, "halfCured", "benchPause",
                ConsumedUnits: 2, RemainingUnits: 2));

            // ClaimExpiresAt cleared while paused so claim survives past ClaimTimeout window!
            var tktPaused = s.ShortageStatus(new("tkt-p")).Tickets.Single();
            Require(tktPaused.Status == "claimed" && tktPaused.ClaimExpiresAt == null,
                $"Expected shortage ClaimExpiresAt cleared while paused, got {tktPaused.ClaimExpiresAt}.");

            // Deposit paused item in stationary custody at camp, advance past ClaimTimeout (tick 8), verify claim survives
            Require(s.DepositOrder(new("ord-sp", "forager", "lot-1", 1, "halfCured", "camp", "warden", 0, 1, 2, 2, 1)),
                "Deposit while paused failed.");
            AdvanceTo(s, 8);
            Require(s.ShortageStatus(new("tkt-p")).Tickets.Single().Status == "claimed",
                "Shortage claim expired prematurely while paused/deposited.");

            // Release shortage order while deposited + reopen checkpoint -> OperationProgress.Assignment must sync to 1!
            long cr = s.ShortageStatus(new("tkt-p")).Tickets.Single().ClaimRevision;
            Require(s.ReleaseShortageOrder(new("tkt-p", "forager", "warden", cr + 1, 8, "shiftEnd", "camp", 1)),
                "ReleaseShortageOrder failed.");
            Require(s.OrderStatus(new("ord-sp")).OperationProgress is { Assignment: 1, State: "paused" },
                "ReleaseShortageOrder did not sync OperationProgress Assignment.");

            // Reclaim as forager -> ClaimExpiresAt stays null because batch already has OperationProgress!
            Require(s.ClaimShortageOrder(new("tkt-p", "forager", "warden", cr + 2, 8)),
                "ClaimShortageOrder reclaim failed.");
            var tktReclaimed = s.ShortageStatus(new("tkt-p")).Tickets.Single();
            Require(tktReclaimed.Status == "claimed" && tktReclaimed.ClaimExpiresAt == null &&
                s.OrderStatus(new("ord-sp")).OperationProgress?.Assignment == 1,
                "Reclaim attached spurious ClaimExpiresAt or lost synced Assignment.");
            s.Save();
        }

        string sha = CheckpointDigestHex(slot);
        using (var s = EngineSession.OpenVerified(mf, slot, sha))
        {
            Require(s.OrderStatus(new("ord-sp")).OperationProgress is { Assignment: 1, State: "paused" },
                "Verified reopen after shortage release/reclaim failed ValidateOperationProgress.");
            Require(s.ReportPickup(new("ord-sp", "forager", "lot-1", 1, "halfCured", "camp", "warden", 1, 1, 1, 8, 1, "ready")),
                "Pickup of paused stationary order with synced Assignment 1 failed.");
            Require(s.ContinueOperation(new("forager", "ord-sp", "warden", 1, "cp-sh-1", "resume", 8)),
                "Resume after stationary pickup failed.");
            DriveToCompletion(s, "forager", "ord-sp", 25);
            Require(s.OrderStatus(new("ord-sp")).Status == "delivered" &&
                s.ShortageStatus(new("tkt-p")).Tickets.Single().Status == "delivered" &&
                s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 6, Reserved: 0 },
                "Shortage+custody resumed completion mismatch.");
        }
    }

    private static void TestTamperedProgressAndViewCloning(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"pp-tamper-{tag}.sim");
            var mf = MakeManifest($"pp-tamp-{tag}", enc);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineNeed(new("energy", 100, 0));
                s.DefineResource(new("reagent", 20));
                s.SupplyTarget(new("bin-r", "reagent", 10, 1));
                s.SetupAutonomy(new([new("lab", [], ["bin-r"])], Execution: "host"));
                s.BindActor(new("hk-a", "a", "tech", Capabilities: ["witness"]));
                s.AddNeed(new("a", "energy", 100));
                s.EnrollActor(new("a", "lab", 90));
                s.ReportFacility(new("a", "lab", "ops", 1, 0, true, true, []));
                s.DefineProcedure(new("p", 1,
                [
                    new("prep", "raw", "prepped", 4, Resource: "reagent", Units: 4)
                    {
                        Effects = [new("energy", -10)],
                        Resumable = true
                    }
                ]));
                s.OpenOrder(new("ord-t", "a", "s1", 1, "raw", "p", 1, "prepped", "lab", "ops", 30, Source: "ops"));
                var step = StepToPurpose(s, "a", "operate", 5);
                long idRev = s.ResolveActor(new(ActorId: "a"))!.Revision;
                AdvanceTo(s, 1);
                s.CheckpointOperation(new(
                    "a", "ord-t", "s1", "ops", 0, idRev, step.Token, "cp-tamp-1",
                    1, "lab", "ops", "p", 1, "prep", 50, 3, "extracted", "pause",
                    ConsumedUnits: 2, RemainingUnits: 2,
                    AppliedEffects: [new("energy", -4)],
                    RemainingEffects: [new("energy", -6)]));

                // Defensive cloning check on returned OperationProgressView AppliedEffects & RemainingEffects arrays
                var v = s.OrderStatus(new("ord-t"));
                v.OperationProgress!.AppliedEffects![0] = new("energy", -9);
                v.OperationProgress.RemainingEffects![0] = new("energy", -1);
                var v2 = s.OrderStatus(new("ord-t"));
                Require(v2.OperationProgress!.AppliedEffects![0].Delta == -4 &&
                    v2.OperationProgress.RemainingEffects![0].Delta == -6,
                    $"[{tag}] Mutating OrderStatus OperationProgress arrays aliased internal state.");

                s.Save();
            }

            // Recompute WorkDigest before asserting OpenVerified rejects via ValidateOperationProgress
            TamperWorkAndExpectReject(mf, slot, work =>
            {
                var b = work["batches"]!.AsArray()[0]!.AsObject();
                var opProg = b["operationProgress"]!.AsObject();
                var view = opProg["view"]!.AsObject();
                view["consumedUnits"] = 1; // sum 1 + 2 != 4
            }, "Non-conserving saved operation units");
            TamperWorkAndExpectReject(mf, slot, work =>
            {
                var b = work["batches"]!.AsArray()[0]!.AsObject();
                var hist = b["checkpointHistory"]!.AsArray();
                hist.Add("cp-tamp-1"); // duplicate checkpoint in history
            }, "Duplicate saved checkpointId");
            TamperWorkAndExpectReject(mf, slot, work =>
            {
                var b = work["batches"]!.AsArray()[0]!.AsObject();
                var opProg = b["operationProgress"]!.AsObject();
                opProg.Remove("lastContinuation");
                opProg["view"]!["state"] = "ready"; // ready without continuation receipt
            }, "continuation receipt");
            TamperWorkAndExpectReject(mf, slot, work =>
            {
                var b = work["batches"]!.AsArray()[0]!.AsObject();
                var opProg = b["operationProgress"]!.AsObject();
                opProg["lastCheckpoint"]!["consumedUnits"] = 1; // mismatches view.consumedUnits (2)
            }, "Mismatched saved checkpoint units");

            // Also verify tampered decision ("resume" with state == "abandoned") is caught by ValidateOperationProgress
            using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
            {
                long tAb = s.ReadAutonomy(new()).Tick;
                Require(s.ContinueOperation(new("a", "ord-t", "ops", 0, "cp-tamp-1", "abandon", tAb)),
                    $"[{tag}] Abandon before tamper failed.");
                s.Save();
            }
            TamperWorkAndExpectReject(mf, slot, work =>
            {
                var b = work["batches"]!.AsArray()[0]!.AsObject();
                var opProg = b["operationProgress"]!.AsObject();
                opProg["lastContinuation"]!["decision"] = "resume";
            }, "Invalid saved operation continuation");
        }
    }

    private static void TestPassiveChangeInvalidatesActiveOperationProgress(string root)
    {
        // High #1: ReportPassiveChange while deposited clears OperationProgress while retaining CheckpointHistory
        string slot = Path.Combine(root, "pp-passive-active.sim");
        var mf = MakeManifest("pp-pa");
        long tDupCheck;
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("reagent", 20));
            s.SupplyTarget(new("bin-r", "reagent", 10, 1));
            s.SetupAutonomy(new([new("lab", [], ["bin-r"])], Execution: "host", Retention: 100));
            s.BindActor(new("hk-a", "a", "tech", Capabilities: ["witness"]));
            s.AddNeed(new("a", "energy", 100));
            s.EnrollActor(new("a", "lab", 90));
            s.ReportFacility(new("a", "lab", "ops", 1, 0, true, true, []));
            s.DefineProcedure(new("cureProc", 1,
            [
                new("prep", "raw", "prepped", 5, Resource: "reagent", Units: 4) { Resumable = true },
                new("salvage", "stale", "prepped", 2)
            ])
            {
                PassiveTransitions =
                [
                    new("pt-stale", "halfCured", "stale"),
                    new("pt-spoil", "halfCured", "spoiled", Terminal: true)
                ]
            });

            // 1a. Deposit while paused -> passive transition "halfCured" -> "stale" clears OperationProgress -> reopen + salvage works!
            s.OpenOrder(new("ord-p1", "a", "sub-p1", 1, "raw", "cureProc", 1, "prepped", "lab", "ops", 40, Source: "ops"));
            var st1 = StepToPurpose(s, "a", "operate", 5);
            long idRev = s.ResolveActor(new(ActorId: "a"))!.Revision;
            AdvanceTo(s, 1);
            s.CheckpointOperation(new(
                "a", "ord-p1", "sub-p1", "ops", 0, idRev, st1.Token, "cp-p1",
                1, "lab", "ops", "cureProc", 1, "prep", 40, 3, "halfCured", "benchPause",
                ConsumedUnits: 2, RemainingUnits: 2));
            Require(s.DepositOrder(new("ord-p1", "a", "sub-p1", 1, "halfCured", "lab", "ops", 0, 1, 1, 1, 1)),
                "Deposit while paused failed.");
            AdvanceTo(s, 2);
            Require(s.ReportPassiveChange(new("ord-p1", "obs-p1", "ops", 2, "lab", 1, "sub-p1", 1, "halfCured", "stale")),
                "Passive change halfCured -> stale failed.");

            var afterPassive = s.OrderStatus(new("ord-p1"));
            Require(afterPassive.Condition == "stale" && afterPassive.OperationProgress == null,
                "Passive change did not clear active OperationProgress.");
            Reject<ArgumentException>(() => s.ContinueOperation(new("a", "ord-p1", "ops", 0, "cp-p1", "resume", 2)),
                "Unknown or mismatched");

            s.Save();
        }

        using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
        {
            Require(s.OrderStatus(new("ord-p1")) is { Condition: "stale", OperationProgress: null },
                "Saved passive transition state failed verified reopen.");
            Require(s.ReportPickup(new("ord-p1", "a", "sub-p1", 1, "stale", "lab", "ops", 0, 1, 1, 2, 1, "ready")),
                "Pickup after passive change failed.");
            DriveToCompletion(s, "a", "ord-p1", 20);
            Require(s.OrderStatus(new("ord-p1")).Status == "delivered" &&
                s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 8, Reserved: 0 },
                "Salvage completion or 2 setup unit conservation mismatch.");

            // Verify spent "cp-p1" stayed blocked globally even after passive change cleared OperationProgress!
            tDupCheck = s.ReadAutonomy(new()).Tick;
            AdvanceTo(s, tDupCheck + 1);
            tDupCheck = s.ReadAutonomy(new()).Tick;
            s.OpenOrder(new("ord-p2", "a", "sub-p2", 1, "raw", "cureProc", 1, "prepped", "lab", "ops", 60, Source: "ops"));
            var st2 = StepToPurpose(s, "a", "operate", tDupCheck + 5);
            long idRev = s.ResolveActor(new(ActorId: "a"))!.Revision;
            long tCp2 = s.ReadAutonomy(new()).Tick;
            Reject<ArgumentException>(() => s.CheckpointOperation(new(
                "a", "ord-p2", "sub-p2", "ops", 0, idRev, st2.Token, "cp-p1",
                tCp2, "lab", "ops", "cureProc", 1, "prep", 40, 3, "halfCured", "dupCheck",
                ConsumedUnits: 1, RemainingUnits: 3)), "Conflicting or duplicate");

            // 1b. Continue "resume" ("ready" state) -> deposit -> terminal passive change "spoiled" clears OperationProgress + returns cleanly!
            s.CheckpointOperation(new(
                "a", "ord-p2", "sub-p2", "ops", 0, idRev, st2.Token, "cp-p2",
                tCp2, "lab", "ops", "cureProc", 1, "prep", 40, 3, "halfCured", "benchPause",
                ConsumedUnits: 1, RemainingUnits: 3));
            Require(s.ContinueOperation(new("a", "ord-p2", "ops", 0, "cp-p2", "resume", tCp2)), "Resume on ord-p2 failed.");
            Require(s.OrderStatus(new("ord-p2")).OperationProgress?.State == "ready", "Expected ready state.");
            Require(s.DepositOrder(new("ord-p2", "a", "sub-p2", 1, "halfCured", "lab", "ops", 0, 1, tCp2, tCp2, 1)),
                "Deposit ready ord-p2 failed.");
            long tSpoil = tCp2 + 1;
            AdvanceTo(s, tSpoil);
            Require(s.ReportPassiveChange(new("ord-p2", "obs-p2", "ops", tSpoil, "lab", 1, "sub-p2", 1, "halfCured", "spoiled")),
                "Terminal passive change on ready batch failed.");
            s.Save();
        }

        using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
        {
            var spoiledSt = s.OrderStatus(new("ord-p2"));
            Require(spoiledSt is { Condition: "spoiled", Status: "blocked", Blocker: "unrecoverable", Recovery: "returnOrder", OperationProgress: null },
                $"Expected unrecoverable spoiled order with null OperationProgress, got {spoiledSt}.");
            Require(s.ReturnOrder(new("ord-p2", "a", "ops", 0, "lab", "sub-p2", 1, "spoiled", 1, "ops")),
                "ReturnOrder of deposited spoiled batch failed.");
        }
    }

    private static void TestPassiveToFinalAfterAbandonDeliveryCleanup(string root)
    {
        // High #2: Delivering an "abandoned" batch whose condition reached Final passively clears OperationProgress before save
        string slot = Path.Combine(root, "pp-passive-final.sim");
        var mf = MakeManifest("pp-pf");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("reagent", 20));
            s.SupplyTarget(new("bin-r", "reagent", 10, 1));
            s.SetupAutonomy(new([new("lab", [], ["bin-r"])], Execution: "host", Retention: 100));
            s.BindActor(new("hk-a", "a", "tech", Capabilities: ["witness"]));
            s.AddNeed(new("a", "energy", 100));
            s.EnrollActor(new("a", "lab", 90));
            s.ReportFacility(new("a", "lab", "ops", 1, 0, true, true, []));
            s.DefineProcedure(new("passiveFinProc", 1,
            [
                new("prep", "raw", "finalOut", 5, Resource: "reagent", Units: 4) { Resumable = true }
            ])
            {
                PassiveTransitions = [new("pt-fin", "halfDone", "finalOut")]
            });

            s.OpenOrder(new("ord-pf", "a", "sub-pf", 1, "raw", "passiveFinProc", 1, "finalOut", "lab", "ops", 40, Source: "ops"));
            var st = StepToPurpose(s, "a", "operate", 5);
            long idRev = s.ResolveActor(new(ActorId: "a"))!.Revision;
            AdvanceTo(s, 1);
            s.CheckpointOperation(new(
                "a", "ord-pf", "sub-pf", "ops", 0, idRev, st.Token, "cp-pf-1",
                1, "lab", "ops", "passiveFinProc", 1, "prep", 40, 3, "halfDone", "pause",
                ConsumedUnits: 2, RemainingUnits: 2));
            Require(s.ContinueOperation(new("a", "ord-pf", "ops", 0, "cp-pf-1", "abandon", 1)), "Abandon failed.");
            Require(s.DepositOrder(new("ord-pf", "a", "sub-pf", 1, "halfDone", "lab", "ops", 0, 1, 1, 1, 1)),
                "Deposit abandoned batch failed.");
            AdvanceTo(s, 2);
            Require(s.ReportPassiveChange(new("ord-pf", "obs-pf", "ops", 2, "lab", 1, "sub-pf", 1, "halfDone", "finalOut")),
                "Passive transition halfDone -> finalOut failed.");
            Require(s.ReportPickup(new("ord-pf", "a", "sub-pf", 1, "finalOut", "lab", "ops", 0, 1, 1, 2, 1, "ready")),
                "Pickup finalOut failed.");

            DriveToCompletion(s, "a", "ord-pf", 20);
            Require(s.OrderStatus(new("ord-pf")) is { Status: "delivered", Condition: "finalOut", OperationProgress: null },
                "Delivered order retained OperationProgress after passive arrival at Final.");
            s.Save();
        }

        using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
        {
            Require(s.OrderStatus(new("ord-pf")) is { Status: "delivered", OperationProgress: null },
                "Verified reopen after delivering passively-final abandoned batch failed.");
        }
    }

    private static void TestResumableSalvageAfterAbandon(string root)
    {
        // High #3: Checkpointing a second Resumable == true salvage op after abandoning a prior op
        string slot = Path.Combine(root, "pp-resumable-salvage.sim");
        var mf = MakeManifest("pp-rs");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("reagent", 20));
            s.SupplyTarget(new("bin-r", "reagent", 10, 1));
            s.SetupAutonomy(new([new("lab", [], ["bin-r"])], Execution: "host", Retention: 100));
            s.BindActor(new("hk-a", "a", "tech", Capabilities: ["witness"]));
            s.AddNeed(new("a", "energy", 100));
            s.EnrollActor(new("a", "lab", 90));
            s.ReportFacility(new("a", "lab", "ops", 1, 0, true, true, []));
            s.DefineProcedure(new("salvageProc", 1,
            [
                new("prep", "raw", "prepped", 5, Resource: "reagent", Units: 4) { Resumable = true },
                new("reprocess", "halfMixed", "prepped", 4, Resource: "reagent", Units: 2) { Resumable = true }
            ]));

            s.OpenOrder(new("ord-rs", "a", "sub-rs", 1, "raw", "salvageProc", 1, "prepped", "lab", "ops", 60, Source: "ops"));
            var st1 = StepToPurpose(s, "a", "operate", 5);
            long idRev = s.ResolveActor(new(ActorId: "a"))!.Revision;
            AdvanceTo(s, 1);
            s.CheckpointOperation(new(
                "a", "ord-rs", "sub-rs", "ops", 0, idRev, st1.Token, "cp-rs-1",
                1, "lab", "ops", "salvageProc", 1, "prep", 50, 3, "halfMixed", "contam",
                ConsumedUnits: 3, RemainingUnits: 1));
            Require(s.ContinueOperation(new("a", "ord-rs", "ops", 0, "cp-rs-1", "abandon", 1)), "Abandon failed.");

            // Salvage operation "reprocess" (also Resumable = true!) starts cleanly with CheckpointId == null
            var st2 = StepToPurpose(s, "a", "operate", 6);
            Require(st2.Work!.Operation == "reprocess" && st2.Work.CheckpointId == null && st2.Work.Units == 2,
                $"Expected unlinked reprocess step reserving 2 units, got op={st2.Work.Operation}, cp={st2.Work.CheckpointId}, units={st2.Work.Units}.");

            AdvanceTo(s, s.ReadAutonomy(new()).Tick + 1);
            long tCp2 = s.ReadAutonomy(new()).Tick;
            var ev2 = s.CheckpointOperation(new(
                "a", "ord-rs", "sub-rs", "ops", 0, idRev, st2.Token, "cp-rs-2",
                tCp2, "lab", "ops", "salvageProc", 1, "reprocess", 40, 2, "reclaimed", "pause",
                ConsumedUnits: 1, RemainingUnits: 1));
            Require(ev2.Kind == "checkpointed" &&
                s.OrderStatus(new("ord-rs")).OperationProgress is { OperationId: "reprocess", CheckpointId: "cp-rs-2", ConsumedUnits: 1, RemainingUnits: 1 } &&
                s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 6, Reserved: 0 }, // 10 - 3(prep) - 1(reprocess setup)
                "Resumable salvage checkpoint failed.");
            s.Save();
        }

        using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
        {
            long tRes = s.ReadAutonomy(new()).Tick;
            Require(s.ContinueOperation(new("a", "ord-rs", "ops", 0, "cp-rs-2", "resume", tRes)),
                "Resume of resumable salvage failed after reopen.");
            DriveToCompletion(s, "a", "ord-rs", tRes + 15);
            Require(s.OrderStatus(new("ord-rs")) is { Status: "delivered", OperationProgress: null } &&
                s.ReadBehavior(new(TargetId: "bin-r")).Stock is { Units: 5, Reserved: 0 }, // 10 - 3 - 2 = 5
                "Completed salvage conservation mismatch.");
        }
    }

    private static void TestPrefixShorterAlternativeAndShortageFamilyScore(string root)
    {
        // Low #5: Prefix fallback keeps resumingOp even when IntermediateCondition has a shorter alternative path
        {
            string slot = Path.Combine(root, "pp-prefix.sim");
            using var s = EngineSession.Connect(MakeManifest("pp-pre"), slot);
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("reagent", 20));
            s.SupplyTarget(new("bin-r", "reagent", 10, 1));
            s.SetupAutonomy(new([new("lab", ["dest"], ["bin-r"]), new("dest", ["lab"], [])], Execution: "host"));
            s.BindActor(new("hk-a", "a", "tech"));
            s.AddNeed(new("a", "energy", 100));
            s.EnrollActor(new("a", "lab", 90));
            s.ReportFacility(new("a", "lab", "ops", 1, 0, true, false, []));
            // op1 (raw -> cured, dur=5, Resumable), finish (cured -> done, dur=10, Tool: "kiln" -> answer=null, forces prefix fallback!), shortcut (mid -> done, dur=1 -> remaining["mid"]=2)
            s.DefineProcedure(new("prefixProc", 1,
            [
                new("op1", "raw", "cured", 5, Resource: "reagent", Units: 4) { Resumable = true },
                new("finish", "cured", "done", 10, Tool: "kiln"),
                new("shortcut", "mid", "done", 1)
            ]));
            s.OpenOrder(new("ord-pre", "a", "sub-pre", 1, "raw", "prefixProc", 1, "done", "dest", "ops", 40, Source: "ops"));
            var st1 = StepToPurpose(s, "a", "operate", 5);
            long idRev = s.ResolveActor(new(ActorId: "a"))!.Revision;
            AdvanceTo(s, 1);
            s.CheckpointOperation(new(
                "a", "ord-pre", "sub-pre", "ops", 0, idRev, st1.Token, "cp-pre-1",
                1, "lab", "ops", "prefixProc", 1, "op1", 40, 4, "mid", "pause",
                ConsumedUnits: 2, RemainingUnits: 2));
            Require(s.ContinueOperation(new("a", "ord-pre", "ops", 0, "cp-pre-1", "resume", 1)), "Resume failed.");
            var stRes = StepToPurpose(s, "a", "operate", 5);
            Require(stRes.Work!.Operation == "op1" && stRes.Work.CheckpointId == "cp-pre-1",
                $"Prefix selection suppressed resumingOp when shortcut was shorter (got op={stRes.Work.Operation}).");
        }

        // Low #6: ShortageOrderScore applies op.Family preference on paused/ready shortage batches
        {
            string slot = Path.Combine(root, "pp-shortage-fam.sim");
            using var s = EngineSession.Connect(MakeManifest("pp-sf"), slot);
            s.DefineNeed(new("energy", 100, 0));
            s.SetupAutonomy(new([new("camp", [], [])], Execution: "host", Retention: 100));
            foreach (var who in new[] { "w1", "w2" })
            {
                s.BindActor(new($"hk-{who}", who, "worker"));
                s.AddNeed(new(who, "energy", 100));
                s.EnrollActor(new(who, "camp", 90));
                s.ReportFacility(new(who, "camp", "warden", 1, 0, true, true, []));
            }
            s.SetInclination(new("w2", "alchemy", 90, 1, 0, "profile"));

            s.DefineProcedure(new("chemProc", 1,
            [
                new("cure", "raw", "prepped", 5) { Family = "alchemy", Resumable = true }
            ]));
            s.DefineProcedure(new("plainProc", 1,
            [
                new("pack", "raw", "prepped", 2)
            ]));

            // w1 claims tkt-chem (importance 50), checkpoints halfway -> "halfCured" (no op.Input matches "halfCured"), resumes to "ready", releases while w2 is retired/absent? Wait: post tkt-plain only after pause+release!
            s.PostShortageOrder(new("tkt-chem", "ord-chem", "lot-chem", 1, "raw", "chemProc", 1, "prepped",
                "camp", "warden", 60, Importance: 50));
            var st1 = StepToPurpose(s, "w1", "operate", 5);
            long idRev1 = s.ResolveActor(new(ActorId: "w1"))!.Revision;
            AdvanceTo(s, 1);
            s.CheckpointOperation(new(
                "w1", "ord-chem", "lot-chem", "warden", 0, idRev1, st1.Token, "cp-sf-1",
                1, "camp", "warden", "chemProc", 1, "cure", 40, 3, "halfCured", "pause"));
            Require(s.ContinueOperation(new("w1", "ord-chem", "warden", 0, "cp-sf-1", "resume", 1)), "Resume failed.");
            long cr = s.ShortageStatus(new("tkt-chem")).Tickets.Single().ClaimRevision;
            Require(s.ReleaseShortageOrder(new("tkt-chem", "w1", "warden", cr + 1, 1, "shiftEnd", "camp")), "Release failed.");

            // Keep w1 out of reclaiming by retiring w1, then post higher-base plain ticket (Importance 55 -> 5500; alchemy +90 -> > 5500!)
            s.RetireActor(new("pp-sf", "loss-w1", "w1", idRev1, 0, 1, "retired"));
            s.PostShortageOrder(new("tkt-plain", "ord-plain", "lot-plain", 1, "raw", "plainProc", 1, "prepped",
                "camp", "warden", 60, Importance: 55));

            AdvanceTo(s, 2);
            var chemAfter = s.ShortageStatus(new("tkt-chem")).Tickets.Single();
            var plainAfter = s.ShortageStatus(new("tkt-plain")).Tickets.Single();
            Require(chemAfter.Status == "claimed" && chemAfter.Claimant == "w2" && plainAfter.Status == "open",
                $"Expected w2 to prefer paused/ready alchemy tkt-chem over tkt-plain (chem={chemAfter.Status}/{chemAfter.Claimant}, plain={plainAfter.Status}).");
        }
    }
}
