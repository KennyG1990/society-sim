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

internal static class BorrowedAssetsContract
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
        { Judgment = "exact",
            CheckpointEncoding = encoding
        };

    private static AdvanceResult AdvanceTo(EngineSession s, long until, string? sessionId = null) =>
        s.AdvanceAutonomy(new(until, 32, s.ReadAutonomy(new()).Batch + 1) { SessionId = sessionId });

    private static PendingStep StepToPurpose(EngineSession session, string actorId, string purpose, long maxUntil, string? sessionId = null)
    {
        long batch = session.ReadAutonomy(new()).Batch;
        for (int guard = 0; guard < 96; guard++)
        {
            var cur = session.ReadAutonomy(new(actorId));
            if (cur.Actor?.Step is { } st && st.Purpose == purpose)
                return st;
            if (cur.Tick >= maxUntil) break;
            session.AdvanceAutonomy(new(cur.Tick + 1, 64, ++batch) { SessionId = sessionId });
        }
        throw new Exception($"Actor '{actorId}' did not enter step purpose '{purpose}' by tick {maxUntil}.");
    }

    private static PendingStep StepToAwaitingPurpose(EngineSession session, string actorId, string purpose, long maxUntil, string? sessionId = null)
    {
        long batch = session.ReadAutonomy(new()).Batch;
        for (int guard = 0; guard < 96; guard++)
        {
            var cur = session.ReadAutonomy(new(actorId));
            if (cur.Actor?.Waiting == true && cur.Actor.Step is { } st)
            {
                if (st.Purpose == purpose)
                    return st;
                if (st.Purpose is "seek" or "return" && purpose != st.Purpose)
                {
                    if (sessionId == null)
                        session.RespondAutonomy(new(actorId, st.Token, true));
                    else
                    {
                        long rev = cur.Actor.Owner!.Revision;
                        session.RespondExecution(new(sessionId, actorId, rev, st.Token, true));
                    }
                    continue;
                }
            }
            if (cur.Tick >= maxUntil && cur.Actor?.Waiting != true) break;
            long nxt = Math.Min(maxUntil, cur.Tick + 1);
            session.AdvanceAutonomy(new(nxt, 64, ++batch) { SessionId = sessionId });
        }
        throw new Exception($"Actor '{actorId}' did not reach awaiting '{purpose}' step by tick {maxUntil}.");
    }

    private static readonly JsonSerializerOptions DigestJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static string CheckpointDigestHex(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        return Convert.ToHexStringLower(raw.AsSpan(nl + 1, 32));
    }

    internal static JsonObject ReadCheckpointRoot(string slot, out bool compressed, out string header)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        Require(nl > 0, "Invalid checkpoint header.");
        header = Encoding.UTF8.GetString(raw, 0, nl + 1);
        byte[] body = raw[(nl + 1 + 32)..];
        compressed = header != "SocietySim.Host/1\n";
        string jsonText;
        if (!compressed)
            jsonText = Encoding.UTF8.GetString(body);
        else
        {
            using var ms = new MemoryStream(body);
            using var br = new BrotliStream(ms, CompressionMode.Decompress);
            using var sr = new StreamReader(br, Encoding.UTF8);
            jsonText = sr.ReadToEnd();
        }
        return JsonNode.Parse(jsonText)!.AsObject();
    }

    private static string ComputeTestAssetDigest(JsonObject root, JsonObject assetsObj)
    {
        var imageClone = assetsObj.DeepClone().AsObject();
        imageClone["digest"] = "";
        var receipts = new JsonArray();
        if (root["behavior"]?["autonomy"]?["minds"] is JsonArray minds)
        {
            foreach (var mind in minds.OfType<JsonObject>()
                .OrderBy(x => x["profile"]?["actorId"]?.GetValue<string>(), StringComparer.Ordinal))
            {
                bool hasAsset = mind["lastReceipt"]?["asset"] != null;
                string? resKind = mind["lastResult"]?["kind"]?.GetValue<string>();
                if (!hasAsset && resKind is not ("assetReturned" or "assetReturnRefused")) continue;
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

    /// <summary>Writes edited assets with matching digests, so only the engine's own checks can refuse them.</summary>
    internal static string WriteAssets(string slot, JsonObject root, bool compressed, string header)
    {
        var assetsObj = root["behavior"]!["autonomy"]!["assets"]!.AsObject();
        assetsObj["digest"] = ComputeTestAssetDigest(root, assetsObj);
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
        byte[] framed = new byte[header.Length + 32 + nextPayload.Length];
        Encoding.UTF8.GetBytes(header, framed.AsSpan(0, header.Length));
        digest.CopyTo(framed, header.Length);
        nextPayload.CopyTo(framed, header.Length + 32);
        File.WriteAllBytes(slot, framed);
        return Convert.ToHexStringLower(digest);
    }

    internal static void TamperAssetsAndExpectReject(HostManifest manifest, string slot, Action<JsonObject, JsonObject> mutate, string expectedError)
    {
        byte[] original = File.ReadAllBytes(slot);
        try
        {
            var root = ReadCheckpointRoot(slot, out bool compressed, out string header);
            var assetsObj = root["behavior"]!["autonomy"]!["assets"]!.AsObject();
            string origDigest = assetsObj["digest"]!.GetValue<string>();
            string recomputed = ComputeTestAssetDigest(root, assetsObj);
            Require(recomputed == origDigest, $"Test AssetDigest mismatch before tamper: {recomputed} != {origDigest}");

            mutate(root, assetsObj);
            string hexDigest = WriteAssets(slot, root, compressed, header);
            try
            {
                using var s = EngineSession.OpenVerified(manifest, slot, hexDigest);
            }
            catch (InvalidDataException ex)
            {
                string detail = ex.InnerException?.Message ?? ex.Message;
                Require(detail.Contains(expectedError, StringComparison.OrdinalIgnoreCase),
                    $"Wrong tamper inner rejection '{detail}', expected '{expectedError}'.");
                return;
            }
            throw new Exception($"Expected InvalidDataException containing '{expectedError}'.");
        }
        finally
        {
            File.WriteAllBytes(slot, original);
        }
    }

    private static void TamperRootAndExpectReject(HostManifest manifest, string slot, Action<JsonObject> mutateRoot, string expectedError)
    {
        byte[] original = File.ReadAllBytes(slot);
        try
        {
            var root = ReadCheckpointRoot(slot, out bool compressed, out string header);
            mutateRoot(root);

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
            byte[] framed = new byte[header.Length + 32 + nextPayload.Length];
            Encoding.UTF8.GetBytes(header, framed.AsSpan(0, header.Length));
            digest.CopyTo(framed, header.Length);
            nextPayload.CopyTo(framed, header.Length + 32);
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
                    $"Wrong tamper inner rejection '{detail}', expected '{expectedError}'.");
                return;
            }
            throw new Exception($"Expected InvalidDataException containing '{expectedError}'.");
        }
        finally
        {
            File.WriteAllBytes(slot, original);
        }
    }

    public static void Check(string directory)
    {
        string root = Path.Combine(directory, "borrowed-assets-contract");
        Directory.CreateDirectory(root);

        TestOptOutParity(root);
        TestDisproofPrearrangedReturnAndAlternateRecipient(root);
        TestOrderLifecycleIndependence(root);
        TestHandoffUpdateWearLossRecovery(root);
        TestGuardsMixedCloningAndTamper(root);
        TestChallengerEdgeCases(root);

        Console.WriteLine("PASS: borrowed reusable assets (#195): capability, disproof, lifecycle independence, failover, handoff/wear/loss recovery, mixed mode, and tamper rejection.");
    }

    private static void TestOptOutParity(string root)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps.TryGetValue("borrowedAssets", out var cap) && cap.Module == "behavior" && cap.Version == 1,
            "Missing borrowedAssets capability v1.");
        var beh = ModuleCatalog.Describe().Single(m => m.Id == "behavior");
        Require(beh.BorrowedAssetsVersion == 1 &&
            beh.Operations.Contains("borrowAsset") &&
            beh.Operations.Contains("handoffAsset") &&
            beh.Operations.Contains("updateAssetReturn") &&
            beh.Operations.Contains("reportAssetState") &&
            beh.Operations.Contains("assetStatus"),
            "Behavior module missing borrowedAssets metadata or operations.");

        string slot = Path.Combine(root, "ba-optout.sim");
        var mf = MakeManifest("ba-opt");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.SetupAutonomy(new([new("depot", [], [])], Execution: "host", Retention: 50));
            s.DefineNeed(new("energy", 100, 0));
            s.BindActor(new("hk-a", "a", "tech"));
            s.AddNeed(new("a", "energy", 80));
            s.EnrollActor(new("a", "depot", 90));
            Require(s.AssetStatus().Assets.Length == 0, "Expected empty AssetStatus when unused.");
            AdvanceTo(s, 3);
            s.Save();
        }

        var cpRoot = ReadCheckpointRoot(slot, out _, out _);
        Require(cpRoot["behavior"]?["autonomy"]?["assets"] == null,
            "Unused BorrowedAssets must omit behavior.autonomy.assets from checkpoints.");
        using var reopened = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot));
        Require(reopened.AssetStatus().Assets.Length == 0, "Unexpected asset after opt-out reload.");
    }

    private static void TestDisproofPrearrangedReturnAndAlternateRecipient(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"ba-disproof-{tag}.sim");
            var mf = MakeManifest($"ba-dp-{tag}", enc);
            string returnToken;

            using (var s = EngineSession.Connect(mf, slot))
            {
                s.SetupAutonomy(new(
                    [
                        new("depot", ["branch"], []),
                        new("branch", ["depot"], [])
                    ],
                    Execution: "host",
                    Retention: 100));
                s.DefineNeed(new("energy", 100, 0));
                s.BindActor(new("hk-hub", "hub", "institution"));
                s.BindActor(new("hk-lead", "lead", "supervisor", Capabilities: ["witness"]));
                s.BindActor(new("hk-dep", "deputy", "supervisor", Capabilities: ["witness"]));
                s.BindActor(new("hk-tech", "tech", "tech", Capabilities: ["witness"]));
                s.AddNeed(new("lead", "energy", 95));
                s.AddNeed(new("deputy", "energy", 95));
                s.AddNeed(new("tech", "energy", 95));
                s.EnrollActor(new("lead", "depot", 90));
                s.EnrollActor(new("deputy", "branch", 90));
                s.EnrollActor(new("tech", "depot", 90));

                s.ReportFacility(new("tech", "depot", "lab", 1, 0, true, true, []));
                s.ReportFacility(new("tech", "branch", "lab", 1, 0, true, true, []));
                s.DefineProcedure(new("benchProc", 1, [new("run", "raw", "done", 2)]));
                s.DefineProcedure(new("quickBenchProc", 1, [new("run", "raw", "done", 1)]));

                // Lower-importance unrelated order (50 -> 5000 score vs borrowed asset 70 -> 7000 score)
                s.OpenOrder(new("ord-work", "tech", "sample-1", 1, "raw", "benchProc", 1, "done",
                    "depot", "lab", 60, Importance: 50, Source: "lab"));

                Require(s.BorrowAsset(new(
                    AssetId: "rig-1",
                    Kind: "sensorRig",
                    OwnerId: "hub",
                    LenderId: "lead",
                    HolderId: "tech",
                    Authority: "lab",
                    TransferEventId: "ev-borrow-rig1",
                    Tick: 0,
                    OriginSiteId: "depot",
                    InitialCondition: "calibrated",
                    DueTick: 14,
                    ReturnSites: [new("depot", 20), new("branch", 5)],
                    PermittedRecipients: ["lead", "deputy"],
                    UseUntilTick: 12,
                    UseScope: ["survey"],
                    Importance: 70)),
                    "Initial BorrowAsset should apply.");

                // Replay borrow must be idempotent (applied: false)
                Require(!s.BorrowAsset(new(
                    AssetId: "rig-1",
                    Kind: "sensorRig",
                    OwnerId: "hub",
                    LenderId: "lead",
                    HolderId: "tech",
                    Authority: "lab",
                    TransferEventId: "ev-borrow-rig1",
                    Tick: 0,
                    OriginSiteId: "depot",
                    InitialCondition: "calibrated",
                    DueTick: 14,
                    ReturnSites: [new("depot", 20), new("branch", 5)],
                    PermittedRecipients: ["lead", "deputy"],
                    UseUntilTick: 12,
                    UseScope: ["survey"],
                    Importance: 70)),
                    "Identical BorrowAsset replay should return false.");

                // Second checkout while borrowed must be rejected
                Reject<ArgumentException>(() => s.BorrowAsset(new(
                    "rig-1", "sensorRig", "hub", "lead", "tech", "lab", "ev-borrow-rig1-dup", 0,
                    "depot", "calibrated", 14, [new("depot", 10)], ["lead"])),
                    "checked out again");

                var st0 = s.AssetStatus(new(AssetId: "rig-1")).Assets.Single();
                Require(st0.Status == "borrowed" && st0.UseRightsActive && !st0.ReturnDue && st0.Recommendation == "hold",
                    "Before UseUntilTick, use rights must stay active and recommendation must be hold.");

                // Advance across ord-work cleanly before UseUntilTick (12)
                var opStep = StepToAwaitingPurpose(s, "tech", "operate", 4);
                Require(opStep.Work?.OrderId == "ord-work", "Worker should focus on ord-work while use rights are active.");
                s.RespondAutonomy(new("tech", opStep.Token, true)
                {
                    Work = new("ord-work", "sample-1", 1, "done", "depot", "lab")
                });
                var delStep = StepToAwaitingPurpose(s, "tech", "deliver", 11);
                s.RespondAutonomy(new("tech", delStep.Token, true)
                {
                    Work = new("ord-work", "sample-1", 1, "done", "depot", "lab")
                });
                Require(s.OrderStatus(new("ord-work")).Status == "delivered", "ord-work should finish before UseUntilTick.");

                // Retire lender "lead" at tick 11 -> lender NOT holding active assets retires cleanly!
                AdvanceTo(s, 11);
                long leadRev = s.ResolveActor(new(ActorId: "lead"))!.Revision;
                Require(s.RetireActor(new(mf.World, "loss-lead", "lead", leadRev, 0, 11, "reassigned")),
                    "Non-holding lender should retire cleanly.");

                // Open ord-work2 (Importance = 50) at tick 11 -> completes operate at tick 12, then its deliver (5000) directly competes with rig-1 return (7000) at tick 12!
                s.OpenOrder(new("ord-work2", "tech", "sample-2", 1, "raw", "quickBenchProc", 1, "done",
                    "depot", "lab", 60, Importance: 50, Source: "lab"));
                var op2 = StepToAwaitingPurpose(s, "tech", "operate", 13);
                Reject<ArgumentException>(() => s.RetireActor(new(mf.World, "loss-tech", "tech", s.ResolveActor(new(ActorId: "tech"))!.Revision, 0,
                    s.ReadAutonomy(new()).Tick, "lost") { OpenStep = "unknown" }), "Answer the open step for the order first");
                s.RespondAutonomy(new("tech", op2.Token, true)
                {
                    Work = new("ord-work2", "sample-2", 1, "done", "depot", "lab")
                });

                // At tick 12 (UseUntilTick reached): rig-1 prearranged return beats ord-work2 deliver (7000 > 5000),
                // skips retired "lead" at "depot", moves "tech" to "branch" for alternate recipient "deputy",
                // syncs AssetRecord.SiteId -> "branch", and initiates returnAsset PendingStep!
                var retStep = StepToAwaitingPurpose(s, "tech", "returnAsset", 16);
                Require(s.OrderStatus(new("ord-work2")).Status != "delivered", "rig-1 return should preempt ord-work2 delivery.");
                returnToken = retStep.Token;
                Require(retStep.Asset is { AssetId: "rig-1", RecipientId: "deputy", SiteId: "branch", LenderId: "lead", ExpectedCondition: "calibrated", LoanRevision: 1 },
                    $"Unexpected returnAsset intent: {retStep.Asset}");

                var midView = s.AssetStatus(new(AssetId: "rig-1")).Assets.Single();
                Require(midView.SiteId == "branch" && midView.ReturnDue && midView.Recommendation == "return",
                    $"Expected mobile rig-1 synced to branch mid-step, got site={midView.SiteId}, due={midView.ReturnDue}.");

                s.Save();
            }

            // Verified reload mid-returnAsset step, then settle via HostResult.Asset and test replay + re-borrow
            using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
            {
                var resumedStep = s.ReadAutonomy(new("tech")).Actor!.Step!;
                Require(resumedStep.Purpose == "returnAsset" && resumedStep.Token == returnToken && resumedStep.Asset?.RecipientId == "deputy",
                    "Pending returnAsset step lost across checkpoint reload.");

                long tSettle = s.ReadAutonomy(new()).Tick;
                var proof = new AssetProof("rig-1", "tech", "deputy", "branch", "good", "lab", 1, PossessionConfirmed: true);
                var ev = s.RespondAutonomy(new("tech", returnToken, true) { Asset = proof });
                Require(ev.Kind == "assetReturned", $"Expected assetReturned, got {ev.Kind}");

                // Idempotent receipt replay
                var evReplay = s.RespondAutonomy(new("tech", returnToken, true) { Asset = proof });
                Require(evReplay == ev, "Receipt replay altered LifeEvent.");

                var doneView = s.AssetStatus(new(AssetId: "rig-1")).Assets.Single();
                Require(doneView is { Status: "available", HolderId: "deputy", SiteId: "branch", Condition: "good", ReturnDue: false, UseRightsActive: false, ActiveLoan: null } &&
                    doneView.LastReturn is { HolderId: "tech", RecipientId: "deputy", SiteId: "branch", Condition: "good", LoanRevision: 1, Token: var rt } &&
                    rt == returnToken,
                    $"Unexpected settled asset view: {doneView}");

                // Wrong metadata / unauthorized lender re-borrow rejected; valid re-borrow from deputy succeeds!
                long tRe = tSettle;
                Reject<ArgumentException>(() => s.BorrowAsset(new(
                    "rig-1", "otherKind", "hub", "deputy", "tech", "lab", "ev-bad-kind", tRe,
                    "branch", "good", tRe + 10, [new("branch", 1)], ["deputy"])),
                    "contradicts current singleton asset state");
                Require(s.BorrowAsset(new(
                    AssetId: "rig-1",
                    Kind: "sensorRig",
                    OwnerId: "hub",
                    LenderId: "deputy",
                    HolderId: "tech",
                    Authority: "lab",
                    TransferEventId: "ev-reborrow-rig1",
                    Tick: tRe,
                    OriginSiteId: "branch",
                    InitialCondition: "good",
                    DueTick: tRe + 10,
                    ReturnSites: [new("branch", 5)],
                    PermittedRecipients: ["deputy"])),
                    "Re-borrow of available singleton from deputy should succeed.");
                Require(s.AssetStatus(new(AssetId: "rig-1")).Assets.Single().LoanRevision == 2,
                    "Re-borrow should increment LoanRevision to 2.");
            }
        }
    }

    private static void TestOrderLifecycleIndependence(string root)
    {
        string slot = Path.Combine(root, "ba-orders.sim");
        var mf = MakeManifest("ba-ord");
        using var s = EngineSession.Connect(mf, slot);
        s.SetupAutonomy(new([new("depot", ["yard"], []), new("yard", ["depot"], [])], Execution: "host", Retention: 100));
        s.DefineNeed(new("energy", 100, 0));
        s.BindActor(new("hk-hub", "hub", "institution"));
        s.BindActor(new("hk-clerk", "clerk", "custodian"));
        s.BindActor(new("hk-rec", "rec", "keeper"));
        s.BindActor(new("hk-w", "w", "tech", Capabilities: ["witness"]));
        s.BindActor(new("hk-w2", "w2", "tech"));
        s.AddNeed(new("rec", "energy", 100));
        s.AddNeed(new("w", "energy", 100));
        s.AddNeed(new("w2", "energy", 100));
        s.EnrollActor(new("rec", "yard", 90)); // Starts away from depot -> blocks until rec arrives or yard chosen
        s.EnrollActor(new("w", "depot", 90));
        s.EnrollActor(new("w2", "depot", 90));
        s.ReportFacility(new("w", "depot", "ops", 1, 0, true, true, []));
        s.DefineProcedure(new("p", 1, [new("work", "raw", "done", 6) { Resumable = true }]));

        void BorrowForOrder(string assetId, string orderId, string evId, long now)
        {
            string here = s.ReadAutonomy(new("w")).Actor!.Place;
            Require(s.BorrowAsset(new(
                assetId, "meter", "hub", "clerk", "w", "ops", evId, now,
                here, "good", 200, [new("depot", 10)], ["rec"],
                DueOnOrderId: orderId, Importance: 80)),
                $"Borrow {assetId} failed.");
        }

        void ReturnHomeAndIdle()
        {
            if (s.ReadAutonomy(new("w")).Actor!.Place != "depot")
            {
                var retHome = StepToAwaitingPurpose(s, "w", "return", s.ReadAutonomy(new()).Tick + 6);
                s.RespondAutonomy(new("w", retHome.Token, true));
            }
            AdvanceTo(s, s.ReadAutonomy(new()).Tick + 1);
        }

        // 1. CancelOperation wakes holder & retains obligation before DueTick=200
        s.OpenOrder(new("ord-c", "w", "sub-c", 1, "raw", "p", 1, "done", "depot", "ops", 150, Importance: 40, Source: "ops"));
        BorrowForOrder("m-cancel", "ord-c", "ev-mc", 0);
        var sc = StepToPurpose(s, "w", "operate", 3);
        long idRevW = s.ResolveActor(new(ActorId: "w"))!.Revision;
        AdvanceTo(s, 1);
        s.CancelOperation(new("w", sc.Token, "ord-c", "ops", 0, idRevW, 1, "can-1", true,
            new("ord-c", "sub-c", 1, "raw", "depot", "ops", "interrupted")));
        Require(s.AssetStatus(new(AssetId: "m-cancel")).Assets.Single() is { Status: "borrowed", ReturnDue: true, Recommendation: "requestHandoff", Blocker: "recipientAbsent" },
            "Cancelled order must preserve loan, mark ReturnDue, and report recipientAbsent while rec is at yard.");

        // 2. Wrap invalid update on settled asset -> rejected; also verify completed WorkOrder preserves DueOnOrderId obligation!
        Require(s.UpdateAssetReturn(new("m-cancel", "ops", 1, 1, ReturnSites: [new("yard", 10)])),
            "UpdateAssetReturn to yard failed.");
        s.ReportFacility(new("w", "yard", "ops", 1, 1, true, true, []));
        var retCancel = StepToAwaitingPurpose(s, "w", "returnAsset", 10);
        Require(retCancel.Asset?.AssetId == "m-cancel" && retCancel.Asset.SiteId == "yard", "m-cancel return failed after CancelOperation.");
        s.RespondAutonomy(new("w", retCancel.Token, true)
        {
            Asset = new("m-cancel", "w", "rec", "yard", "good", "ops", 1, PossessionConfirmed: true)
        });
        Require(s.AssetStatus(new(AssetId: "m-cancel")).Assets.Single().Status == "available", "m-cancel should settle available.");
        Require(s.ReturnOrder(new("ord-c", "w", "ops", 0, "yard", "sub-c", 1, "raw")), "ReturnOrder on cancelled ord-c failed.");

        Reject<ArgumentException>(() => s.UpdateAssetReturn(new("m-cancel", "ops", 1, s.ReadAutonomy(new()).Tick)),
            "active asset loans");
        ReturnHomeAndIdle();

        long tComp = s.ReadAutonomy(new()).Tick;
        s.DefineProcedure(new("quickProc", 1, [new("pack", "raw", "done", 1)]));
        s.OpenOrder(new("ord-done", "w", "sub-done", 1, "raw", "quickProc", 1, "done", "depot", "ops", 150, Importance: 40, Source: "ops"));
        BorrowForOrder("m-done", "ord-done", "ev-mdone", tComp);
        var sopDone = StepToAwaitingPurpose(s, "w", "operate", tComp + 4);
        s.RespondAutonomy(new("w", sopDone.Token, true)
        {
            Work = new("ord-done", "sub-done", 1, "done", "depot", "ops")
        });
        var sdelDone = StepToAwaitingPurpose(s, "w", "deliver", tComp + 6);
        s.RespondAutonomy(new("w", sdelDone.Token, true)
        {
            Work = new("ord-done", "sub-done", 1, "done", "depot", "ops")
        });
        Require(s.OrderStatus(new("ord-done")).Status == "delivered" &&
            s.AssetStatus(new(AssetId: "m-done")).Assets.Single() is { Status: "borrowed", ReturnDue: true },
            "Completed DueOnOrderId work order must preserve asset loan and trigger ReturnDue.");
        s.UpdateAssetReturn(new("m-done", "ops", 1, s.ReadAutonomy(new()).Tick, ReturnSites: [new("yard", 10)]));
        var retDone = StepToAwaitingPurpose(s, "w", "returnAsset", s.ReadAutonomy(new()).Tick + 6);
        s.RespondAutonomy(new("w", retDone.Token, true)
        {
            Asset = new("m-done", "w", "rec", "yard", "good", "ops", 1, PossessionConfirmed: true)
        });
        Require(s.AssetStatus(new(AssetId: "m-done")).Assets.Single().Status == "available", "m-done did not return after completion.");

        ReturnHomeAndIdle();
        long t2 = s.ReadAutonomy(new()).Tick;
        // 3. ReturnOrder frees ord-r cleanly while preserving borrowed asset obligation & marking ReturnDue
        s.OpenOrder(new("ord-r", "w", "sub-r", 1, "raw", "p", 1, "done", "depot", "ops", 150, Importance: 40, Source: "ops"));
        BorrowForOrder("m-ret", "ord-r", "ev-mr", t2);
        Require(s.ReturnOrder(new("ord-r", "w", "ops", 0, "depot", "sub-r", 1, "raw")), "ReturnOrder failed.");
        Require(s.AssetStatus(new(AssetId: "m-ret")).Assets.Single() is { Status: "borrowed", ReturnDue: true },
            "ReturnOrder must flip DueOnOrderId loan to ReturnDue.");
        s.UpdateAssetReturn(new("m-ret", "ops", 1, t2, ReturnSites: [new("yard", 10)]));
        var stepRet = StepToAwaitingPurpose(s, "w", "returnAsset", t2 + 8);
        s.RespondAutonomy(new("w", stepRet.Token, true)
        {
            Asset = new("m-ret", "w", "rec", "yard", "good", "ops", 1, PossessionConfirmed: true)
        });
        Require(s.AssetStatus(new(AssetId: "m-ret")).Assets.Single().Status == "available", "m-ret did not return.");

        // 3b. TransferOrder moves ord-tx from w -> w2 (at depot): w keeps m-tx and ReturnDue flips true immediately!
        ReturnHomeAndIdle();
        long tTx = s.ReadAutonomy(new()).Tick;
        s.OpenOrder(new("ord-tx", "w", "sub-tx", 1, "raw", "p", 1, "done", "depot", "ops", 150, Importance: 40, Source: "ops"));
        BorrowForOrder("m-tx", "ord-tx", "ev-mtx", tTx);
        Require(s.TransferOrder(new("ord-tx", "w", "w2", "ops", 1)), "TransferOrder failed.");
        Require(s.AssetStatus(new(AssetId: "m-tx")).Assets.Single() is { Status: "borrowed", HolderId: "w", ReturnDue: true },
            "TransferOrder must keep asset on original holder and flip ReturnDue.");
        s.UpdateAssetReturn(new("m-tx", "ops", 1, tTx, ReturnSites: [new("yard", 10)]));
        var stepTx = StepToAwaitingPurpose(s, "w", "returnAsset", tTx + 8);
        s.RespondAutonomy(new("w", stepTx.Token, true)
        {
            Asset = new("m-tx", "w", "rec", "yard", "good", "ops", 1, PossessionConfirmed: true)
        });
        Require(s.AssetStatus(new(AssetId: "m-tx")).Assets.Single().Status == "available", "m-tx did not return after transfer.");

        // 4. ContinueOperation("abandon") preserves asset & sets ReturnDue
        ReturnHomeAndIdle();
        long t3 = s.ReadAutonomy(new()).Tick;
        s.OpenOrder(new("ord-ab", "w", "sub-ab", 1, "raw", "p", 1, "done", "depot", "ops", 150, Importance: 40, Source: "ops"));
        BorrowForOrder("m-ab", "ord-ab", "ev-ma", t3);
        var sab = StepToPurpose(s, "w", "operate", t3 + 5);
        long tCp = s.ReadAutonomy(new()).Tick;
        s.CheckpointOperation(new("w", "ord-ab", "sub-ab", "ops", 0, idRevW, sab.Token, "cp-ba-1", tCp,
            "depot", "ops", "p", 1, "work", 50, 3, "halfDone", "pause"));
        Require(s.ContinueOperation(new("w", "ord-ab", "ops", 0, "cp-ba-1", "abandon", tCp)), "Abandon failed.");
        Require(s.AssetStatus(new(AssetId: "m-ab")).Assets.Single() is { Status: "borrowed", ReturnDue: true },
            "Procedure abandonment must trigger ReturnDue on DueOnOrderId asset.");
        // Clean up ord-ab at depot and return m-ab via yard
        Require(s.ReturnOrder(new("ord-ab", "w", "ops", 0, "depot", "sub-ab", 1, "halfDone")), "ReturnOrder on abandoned order failed.");
        s.UpdateAssetReturn(new("m-ab", "ops", 1, tCp, ReturnSites: [new("yard", 10)]));
        var stepAb = StepToAwaitingPurpose(s, "w", "returnAsset", tCp + 6);
        s.RespondAutonomy(new("w", stepAb.Token, true)
        {
            Asset = new("m-ab", "w", "rec", "yard", "good", "ops", 1, PossessionConfirmed: true)
        });

        // 5. ReleaseShortageOrder keeps asset with releasing holder and marks ReturnDue
        ReturnHomeAndIdle();
        long t4 = s.ReadAutonomy(new()).Tick;
        s.PostShortageOrder(new("tkt-ba", "ord-sh", "sub-sh", 1, "raw", "p", 1, "done", "depot", "ops", 180));
        Require(s.ClaimShortageOrder(new("tkt-ba", "w", "ops", 1, t4)), "Manual ClaimShortageOrder failed.");
        BorrowForOrder("m-sh", "ord-sh", "ev-msh", t4);
        Require(s.ReleaseShortageOrder(new("tkt-ba", "w", "ops", 2, t4, "handoffShift", "depot")),
            "ReleaseShortageOrder failed.");
        Require(s.AssetStatus(new(AssetId: "m-sh")).Assets.Single() is { Status: "borrowed", HolderId: "w", ReturnDue: true },
            "Released shortage order must retain asset with w and mark ReturnDue.");
        s.UpdateAssetReturn(new("m-sh", "ops", 1, t4, ReturnSites: [new("yard", 10)]));
        var stepSh = StepToAwaitingPurpose(s, "w", "returnAsset", t4 + 6);
        s.RespondAutonomy(new("w", stepSh.Token, true)
        {
            Asset = new("m-sh", "w", "rec", "yard", "good", "ops", 1, PossessionConfirmed: true)
        });
        Require(s.AssetStatus(new(AssetId: "m-sh")).Assets.Single().Status == "available", "m-sh should be available.");
    }

    private static void TestHandoffUpdateWearLossRecovery(string root)
    {
        string slot = Path.Combine(root, "ba-hlw.sim");
        var mf = MakeManifest("ba-hlw");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.SetupAutonomy(new([new("depot", ["field"], []), new("field", ["depot"], [])], Execution: "host", Retention: 100));
            s.DefineNeed(new("energy", 100, 0));
            s.BindActor(new("hk-owner", "owner", "custodian"));
            s.BindActor(new("hk-lender", "lender", "custodian"));
            s.BindActor(new("hk-alt", "alt", "custodian"));
            s.BindActor(new("hk-w1", "w1", "worker"));
            s.BindActor(new("hk-w2", "w2", "worker"));
            foreach (var id in new[] { "owner", "lender", "alt", "w1", "w2" })
                s.AddNeed(new(id, "energy", 95));
            s.EnrollActor(new("lender", "depot", 90));
            s.EnrollActor(new("alt", "depot", 90));
            s.EnrollActor(new("w1", "field", 90));
            s.EnrollActor(new("w2", "field", 90));
            s.ReportFacility(new("w2", "depot", "hub", 1, 0, true, true, []));
            s.ReportFacility(new("w2", "field", "hub", 1, 0, true, true, []));

            // Borrow probe-1 to w1 at field
            s.BorrowAsset(new("probe-1", "probe", "owner", "owner", "w1", "hub", "ev-p1", 0,
                "field", "pristine", 10, [new("depot", 5)], ["lender", "alt"], Source: "hub"));

            // Report wear -> Condition updates cleanly
            Require(s.ReportAssetState(new("probe-1", "ev-wear-1", "hub", 0, "field", "weathered", "worn", 1,
                PossessionConfirmed: true, ActorId: "w1", Reason: "dust", Source: "hub")),
                "Wear report failed.");
            Require(s.AssetStatus(new(AssetId: "probe-1")).Assets.Single().Condition == "weathered",
                "Condition should update to weathered.");

            // Handoff w1 -> w2 at field increments LoanRevision -> 2, releases w1 to retire!
            long revW1 = s.ResolveActor(new(ActorId: "w1"))!.Revision;
            Require(s.HandoffAsset(new("probe-1", "ev-ho-1", "w1", "w2", "hub", 0, "field", "weathered", 1,
                PossessionConfirmed: true, Source: "hub")),
                "HandoffAsset failed.");
            var afterHo = s.AssetStatus(new(AssetId: "probe-1")).Assets.Single();
            Require(afterHo is { HolderId: "w2", LoanRevision: 2, Condition: "weathered" },
                "Handoff state mismatch.");

            // w1 has no remaining borrowed assets -> retires cleanly!
            Require(s.RetireActor(new(mf.World, "loss-w1", "w1", revW1, 0, 0, "done")),
                "Former holder should retire cleanly after HandoffAsset.");

            // Trigger return due at tick 10 -> refuse with "damaged" -> condition becomes "cracked"
            var stDam = StepToAwaitingPurpose(s, "w2", "returnAsset", 14);
            long tRef = s.ReadAutonomy(new()).Tick;
            Reject<ArgumentException>(() => s.RetireActor(new(mf.World, "loss-w2-open", "w2", s.ResolveActor(new(ActorId: "w2"))!.Revision, 0,
                tRef, "lost") { OpenStep = "unknown" }), "Answer the open return of the borrowed asset first");
            s.RespondAutonomy(new("w2", stDam.Token, false)
            {
                Asset = new("probe-1", "w2", stDam.Asset!.RecipientId, "depot", "cracked", "hub", 2, PossessionConfirmed: true, Failure: "damaged")
            });
            var damagedView = s.AssetStatus(new(AssetId: "probe-1")).Assets.Single();
            Require(damagedView is { Status: "borrowed", Condition: "cracked", ActiveLoan.LastFailure: "damaged" },
                "Damaged refusal should preserve loan and update Condition.");

            // UpdateAssetReturn refreshes options cleanly
            Require(s.UpdateAssetReturn(new("probe-1", "hub", 1, tRef,
                PermittedRecipients: ["alt"], DueTick: tRef + 2, ReturnRequested: true)),
                "UpdateAssetReturn failed.");

            // Report "missing" -> Status == "missing", blocker == "missing", cannot re-borrow or retire w2!
            Require(s.ReportAssetState(new("probe-1", "ev-miss-1", "hub", tRef, "depot", "missing", "missing", 2,
                PossessionConfirmed: false, ActorId: "w2", Reason: "dropped", Source: "hub")),
                "Missing report failed.");
            var missView = s.AssetStatus(new(AssetId: "probe-1")).Assets.Single();
            Require(missView is { Status: "missing", Condition: "missing", Blocker: "missing", Recovery: "recoverAsset" },
                "Missing view mismatch.");
            Reject<ArgumentException>(() => s.BorrowAsset(new(
                "probe-1", "probe", "owner", "lender", "alt", "hub", "ev-bad-reborrow", tRef,
                "depot", "good", tRef + 5, [new("depot", 1)], ["lender"])),
                "checked out again");
            long revW2 = s.ResolveActor(new(ActorId: "w2"))!.Revision;
            Reject<ArgumentException>(() => s.RetireActor(new(mf.World, "loss-w2", "w2", revW2, 0, tRef, "blocked")),
                "custody");

            s.Save();
        }

        // Reopen missing asset -> verify recovered back to borrowed custody -> finishes return -> borrow & recover direct to recipient!
        using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
        {
            long tRec = s.ReadAutonomy(new()).Tick;
            var mv = s.AssetStatus(new(AssetId: "probe-1")).Assets.Single();
            Require(mv.Status == "missing" && mv.Blocker == "missing", "Missing status lost on reload.");

            // Recover back to w2 at depot -> LoanRevision 3 -> autonomous return finishes to "alt"
            Require(s.ReportAssetState(new("probe-1", "ev-rec-custody", "hub", tRec, "depot", "repaired", "recovered", 2,
                PossessionConfirmed: true, ActorId: "w2", Source: "hub")),
                "Recovered custody report failed.");
            s.ReportFacility(new("w2", "depot", "hub", 2, tRec, true, true, []));
            var stFin = StepToAwaitingPurpose(s, "w2", "returnAsset", tRec + 5);
            s.RespondAutonomy(new("w2", stFin.Token, true)
            {
                Asset = new("probe-1", "w2", "alt", "depot", "repaired", "hub", 3, PossessionConfirmed: true)
            });
            Require(s.AssetStatus(new(AssetId: "probe-1")).Assets.Single() is { Status: "available", HolderId: "alt", Condition: "repaired" },
                "Expected probe-1 available at alt.");

            // Second asset: test direct recovery into RecipientId ("alt")
            long t2 = s.ReadAutonomy(new()).Tick;
            s.BorrowAsset(new("probe-2", "probe", "owner", "lender", "w2", "hub", "ev-p2", t2,
                "depot", "good", t2 + 10, [new("depot", 5)], ["alt"], Source: "hub"));
            s.ReportAssetState(new("probe-2", "ev-miss-2", "hub", t2, "depot", "missing", "missing", 1,
                PossessionConfirmed: false, ActorId: "w2", Source: "hub"));
            Require(s.ReportAssetState(new("probe-2", "ev-rec-direct", "hub", t2, "depot", "intact", "recovered", 1,
                PossessionConfirmed: true, ActorId: "w2", RecipientId: "alt", Source: "hub")),
                "Direct recovery to recipient failed.");
            Require(s.AssetStatus(new(AssetId: "probe-2")).Assets.Single() is { Status: "available", HolderId: "alt", Condition: "intact", LastReturn.HolderId: "w2" },
                "Direct recovery did not settle immediately to available.");

            long revW2 = s.ResolveActor(new(ActorId: "w2"))!.Revision;
            Require(s.RetireActor(new(mf.World, "loss-w2-free", "w2", revW2, 0, t2, "retired")),
                "w2 should retire cleanly after returning all assets.");
        }
    }

    private static void TestGuardsMixedCloningAndTamper(string root)
    {
        // Mixed mode + guards + cloning
        string mixedSlot = Path.Combine(root, "ba-mixed.sim");
        var mfMixed = MakeManifest("ba-mix", "br2");
        using (var s = EngineSession.Connect(mfMixed, mixedSlot))
        {
            s.SetupAutonomy(new([new("hub", ["outpost"], []), new("outpost", ["hub"], [])], Execution: "mixed", Retention: 100));
            s.DefineNeed(new("energy", 100, 0));
            s.BindActor(new("hk-hub", "hub", "institution"));
            s.BindActor(new("hk-rec", "rec", "keeper"));
            s.BindActor(new("hk-c1", "c1", "courier"));
            s.BindActor(new("hk-c2", "c2", "courier"));
            foreach (var id in new[] { "rec", "c1", "c2" }) s.AddNeed(new(id, "energy", 95));
            s.EnrollActor(new("rec", "outpost", 90));
            s.EnrollActor(new("c1", "outpost", 90));
            s.EnrollActor(new("c2", "outpost", 90));
            s.ReportFacility(new("c2", "outpost", "ctrl", 1, 0, true, true, []));

            string sid = s.ReadExecution(new()).SessionId!;
            Require(s.SetExecutor(new(sid, "c1", "host", 1, 0, 0)), "c1 host handoff failed.");
            Require(s.SetExecutor(new(sid, "c2", "host", 1, 0, 0)), "c2 host handoff failed.");

            // Negative guards: UseUntilTick > DueTick, unknown borrower, non-active lender
            Reject<ArgumentException>(() => s.BorrowAsset(new(
                "bad-1", "tool", "hub", "rec", "unknown", "ctrl", "ev-b1", 0,
                "outpost", "good", 5, [new("outpost", 1)], ["rec"], SessionId: sid)), "Unknown asset borrower");
            Reject<ArgumentException>(() => s.BorrowAsset(new(
                "bad-1", "tool", "hub", "rec", "c1", "ctrl", "ev-b2", 0,
                "outpost", "good", 5, [new("outpost", 1)], ["rec"], UseUntilTick: 6, SessionId: sid)), "Invalid asset borrow schedule");
            Reject<ArgumentException>(() => s.BorrowAsset(new(
                "bad-1", "tool", "hub", "rec", "c1", "ctrl", "ev-b3", 0,
                "outpost", "good", 5, [new("outpost", 1)], ["c1"], SessionId: sid)), "other than the borrower");

            // Valid mixed borrow with SessionId + Revision
            Require(s.BorrowAsset(new(
                "case-1", "instrument", "hub", "rec", "c1", "ctrl", "ev-m-1", 0,
                "outpost", "good", 4, [new("outpost", 10)], ["rec"],
                UseUntilTick: 2, UseScope: ["measure"], SessionId: sid, Revision: 1)),
                "Mixed BorrowAsset failed.");

            // SetExecutor blocked while holding borrowed asset
            Reject<ArgumentException>(() => s.SetExecutor(new(sid, "c1", "sim", 2, 0, 0)), "borrowed assets");

            // Mixed handoff c1 -> c2
            Require(s.HandoffAsset(new("case-1", "ev-m-ho", "c1", "c2", "ctrl", 0, "outpost", "good", 1,
                PossessionConfirmed: true, SessionId: sid, Revision: 1)),
                "Mixed handoff failed.");

            // Defensive array cloning check
            var view = s.AssetStatus(new(AssetId: "case-1")).Assets.Single();
            view.ActiveLoan!.ReturnSites[0] = new("mutated", -999);
            view.ActiveLoan.PermittedRecipients[0] = "tampered";
            view.ActiveLoan.UseScope![0] = "mutatedScope";
            var freshView = s.AssetStatus(new(AssetId: "case-1")).Assets.Single();
            Require(freshView.ActiveLoan!.ReturnSites[0].SiteId == "outpost" &&
                freshView.ActiveLoan.PermittedRecipients[0] == "rec" &&
                freshView.ActiveLoan.UseScope![0] == "measure",
                "AssetStatus leaked mutable internal arrays.");

            var stepRet = StepToAwaitingPurpose(s, "c2", "returnAsset", 6, sid);
            var proof = new AssetProof("case-1", "c2", "rec", "outpost", "good", "ctrl", 2, PossessionConfirmed: true);
            Require(s.RespondExecution(new(sid, "c2", 1, stepRet.Token, true) { Asset = proof }).Kind == "assetReturned",
                "RespondExecution did not settle assetReturned.");
            Require(s.RespondExecution(new(sid, "c2", 1, stepRet.Token, true) { Asset = proof }).Kind == "assetReturned",
                "Mixed RespondExecution replay failed.");

            // Site holding available asset at "outpost" cannot be retired!
            Reject<ArgumentException>(() => s.ReviseHabitat(new(1, "retire", "outpost")), "custody");

            s.Save();
        }
        using (var s = EngineSession.OpenVerified(mfMixed, mixedSlot, CheckpointDigestHex(mixedSlot)))
        {
            Require(s.AssetStatus(new(AssetId: "case-1")).Assets.Single().Status == "available",
                "Mixed available asset lost on reload.");
        }

        // Tamper detection suite across plain and br2
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"ba-tamper-{tag}.sim");
            var mf = MakeManifest($"ba-tp-{tag}", enc);
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.SetupAutonomy(new([new("s1", ["s2"], []), new("s2", ["s1"], [])], Execution: "host", Retention: 100));
                s.DefineNeed(new("energy", 100, 0));
                s.BindActor(new("hk-o", "owner", "institution"));
                s.BindActor(new("hk-l", "lender", "k"));
                s.BindActor(new("hk-h", "holder", "w"));
                s.AddNeed(new("lender", "energy", 95));
                s.AddNeed(new("holder", "energy", 95));
                s.EnrollActor(new("lender", "s1", 90));
                s.EnrollActor(new("holder", "s1", 90));
                s.ReportFacility(new("holder", "s1", "lab", 1, 0, true, true, []));
                s.BorrowAsset(new("t-asset", "kit", "owner", "lender", "holder", "lab", "ev-t1", 0,
                    "s1", "good", 2, [new("s1", 5)], ["lender"], UseUntilTick: 2));
                var st = StepToAwaitingPurpose(s, "holder", "returnAsset", 4);
                s.RespondAutonomy(new("holder", st.Token, true)
                {
                    Asset = new("t-asset", "holder", "lender", "s1", "good", "lab", 1, PossessionConfirmed: true)
                });
                // Re-borrow at s2 after short travel step or keep available? Tamper on BOTH settled (lastReceipt) AND active loan:
                s.Save();
            }

            TamperAssetsAndExpectReject(mf, slot, (_, aObj) =>
            {
                aObj["assets"]!.AsArray()[0]!.AsObject()["condition"] = "missing";
            }, "available asset");

            TamperAssetsAndExpectReject(mf, slot, (rootObj, _) =>
            {
                var minds = rootObj["behavior"]!["autonomy"]!["minds"]!.AsArray();
                var hm = minds.OfType<JsonObject>().First(x => x["profile"]!["actorId"]!.GetValue<string>() == "holder");
                hm["lastReceipt"]!["asset"]!["loanRevision"] = 99;
            }, "Host receipt contradicts");

            TamperAssetsAndExpectReject(mf, slot, (rootObj, _) =>
            {
                var minds = rootObj["behavior"]!["autonomy"]!["minds"]!.AsArray();
                var hm = minds.OfType<JsonObject>().First(x => x["profile"]!["actorId"]!.GetValue<string>() == "holder");
                hm["lastReceipt"]!["asset"]!["source"] = "forged";
            }, "Asset proof differs");

            // Active loan tamper (site mismatch & UseUntilTick > DueTick)
            string activeSlot = Path.Combine(root, $"ba-tamper-act-{tag}.sim");
            var mfAct = MakeManifest($"ba-ta-{tag}", enc);
            using (var s = EngineSession.Connect(mfAct, activeSlot))
            {
                s.SetupAutonomy(new([new("s1", ["s2"], []), new("s2", ["s1"], [])], Execution: "host", Retention: 100));
                s.DefineNeed(new("energy", 100, 0));
                s.BindActor(new("hk-o", "owner", "institution"));
                s.BindActor(new("hk-l", "lender", "k"));
                s.BindActor(new("hk-h", "holder", "w"));
                s.AddNeed(new("lender", "energy", 95));
                s.AddNeed(new("holder", "energy", 95));
                s.EnrollActor(new("lender", "s1", 90));
                s.EnrollActor(new("holder", "s1", 90));
                s.BorrowAsset(new("t-act", "kit", "owner", "lender", "holder", "lab", "ev-ta1", 0,
                    "s1", "good", 10, [new("s1", 5)], ["lender"], UseUntilTick: 8));
                s.Save();
            }

            TamperAssetsAndExpectReject(mfAct, activeSlot, (_, aObj) =>
            {
                aObj["assets"]!.AsArray()[0]!.AsObject()["siteId"] = "s2";
            }, "active asset loan");

            TamperAssetsAndExpectReject(mfAct, activeSlot, (_, aObj) =>
            {
                aObj["assets"]!.AsArray()[0]!.AsObject()["activeLoan"]!.AsObject()["useUntilTick"] = 12;
            }, "active asset loan");
        }

        // Retired ReturnSite on active loan: tolerated on reload and reports siteRetired when no active site remains!
        string retSlot = Path.Combine(root, "ba-retsite-retired.sim");
        var mfRet = MakeManifest("ba-rs", "br2");
        using (var s = EngineSession.Connect(mfRet, retSlot))
        {
            s.SetupAutonomy(new([new("base", ["annex"], []), new("annex", ["base"], [])], Execution: "host", Retention: 100));
            s.DefineNeed(new("energy", 100, 0));
            s.BindActor(new("hk-o", "owner", "institution"));
            s.BindActor(new("hk-l", "lender", "keeper"));
            s.BindActor(new("hk-h", "holder", "worker"));
            s.AddNeed(new("lender", "energy", 95));
            s.AddNeed(new("holder", "energy", 95));
            s.EnrollActor(new("holder", "base", 90));
            s.BorrowAsset(new("r-asset", "kit", "owner", "lender", "holder", "lab", "ev-r1", 0,
                "base", "good", 5, [new("annex", 10)], ["lender"]));
            Require(s.ReviseHabitat(new(1, "retire", "annex")), "Retiring empty ReturnSite should succeed while loan is active.");
            s.Save();
        }
        using (var s = EngineSession.OpenVerified(mfRet, retSlot, CheckpointDigestHex(retSlot)))
        {
            var view = s.AssetStatus(new(AssetId: "r-asset")).Assets.Single();
            Require(view.Blocker == "siteRetired" && view.Recovery == "updateReturnOptions",
                $"Expected siteRetired blocker after reload, got blocker={view.Blocker}, rec={view.Recovery}.");
        }
    }

    private static void TestChallengerEdgeCases(string root)
    {
        // H1 (multi-actor blocked due assets at same tick -> no livelock, CaughtUp == true),
        // H3 (overdue UpdateAssetReturn without DueTick/UseUntilTick), L10 (UseRightsActive vs ReturnDue), L11 (null array guard)
        {
            string slot = Path.Combine(root, "ba-h1-h3.sim");
            var mf = MakeManifest("ba-h1", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.SetupAutonomy(new([new("s1", [], []), new("s2", [], [])], Execution: "host", Retention: 100));
            s.DefineNeed(new("energy", 100, 0));
            s.BindActor(new("hk-o", "owner", "institution"));
            s.BindActor(new("hk-l", "lender", "keeper"));
            s.BindActor(new("hk-r", "rec", "keeper"));
            s.BindActor(new("hk-a1", "a1", "worker"));
            s.BindActor(new("hk-a2", "a2", "worker"));
            foreach (var id in new[] { "lender", "rec", "a1", "a2" }) s.AddNeed(new(id, "energy", 95));
            s.EnrollActor(new("lender", "s1", 90));
            s.EnrollActor(new("rec", "s2", 90));
            s.EnrollActor(new("a1", "s1", 90));
            s.EnrollActor(new("a2", "s1", 90));

            s.BorrowAsset(new("a-h1", "kit", "owner", "lender", "a1", "lab", "ev-h1-1", 0,
                "s1", "good", 2, [new("s2", 5)], ["rec"], UseUntilTick: 1));
            s.BorrowAsset(new("a-h2", "kit", "owner", "lender", "a2", "lab", "ev-h1-2", 0,
                "s1", "good", 2, [new("s2", 5)], ["rec"], UseUntilTick: 2));

            // L11: null ReturnSites on existing AssetId throws ArgumentException, not ArgumentNullException
            Reject<ArgumentException>(() => s.BorrowAsset(new(
                "a-h1", "kit", "owner", "lender", "a1", "lab", "ev-null", 0,
                "s1", "good", 2, null!, ["rec"])), "Supply 1 to 16");

            // Advance to DueTick == request.Until (2), then beyond (5) -> must NOT spin!
            var atDue = AdvanceTo(s, 2);
            Require(atDue.CaughtUp && atDue.Tick == 2, $"Expected CaughtUp at DueTick == Until, got caughtUp={atDue.CaughtUp}, tick={atDue.Tick}");
            var later = AdvanceTo(s, 5);
            Require(later.CaughtUp && later.Tick == 5, "Blocked dual due assets must remain caught up.");
            Require(s.ReadAutonomy(new("a1")).Actor!.Turns <= 6 && s.ReadAutonomy(new("a2")).Actor!.Turns <= 6,
                "H1 regression: blocked due assets spun excessive turns.");

            // H3 + L10: overdue UpdateAssetReturn omitting DueTick/UseUntilTick succeeds and keeps UseRightsActive == false
            Require(s.UpdateAssetReturn(new("a-h1", "lab", 1, 5, ReturnSites: [new("s1", 10)], PermittedRecipients: ["rec", "lender"], ReturnRequested: true)),
                "Overdue UpdateAssetReturn without DueTick/UseUntilTick should succeed.");
            var stOverdue = s.AssetStatus(new(AssetId: "a-h1")).Assets.Single();
            Require(stOverdue is { ReturnDue: true, UseRightsActive: false },
                "L10: ReturnDue asset must never report UseRightsActive == true.");
        }

        // H2: deleting "assets" from checkpoint when Step.Asset or LastReceipt.Asset exists fails across plain & br2
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string stepSlot = Path.Combine(root, $"ba-h2-step-{tag}.sim");
            string settledSlot = Path.Combine(root, $"ba-h2-settled-{tag}.sim");
            var mf = MakeManifest($"ba-h2-{tag}", enc);
            using (var s = EngineSession.Connect(mf, stepSlot))
            {
                s.SetupAutonomy(new([new("s1", [], [])], Execution: "host", Retention: 100));
                s.DefineNeed(new("energy", 100, 0));
                s.BindActor(new("hk-o", "o", "inst"));
                s.BindActor(new("hk-l", "l", "k"));
                s.BindActor(new("hk-h", "h", "w"));
                s.AddNeed(new("l", "energy", 95));
                s.AddNeed(new("h", "energy", 95));
                s.EnrollActor(new("l", "s1", 90));
                s.EnrollActor(new("h", "s1", 90));
                s.ReportFacility(new("h", "s1", "lab", 1, 0, true, true, []));
                s.BorrowAsset(new("a-step", "kit", "o", "l", "h", "lab", "ev-s1", 0,
                    "s1", "good", 1, [new("s1", 5)], ["l"]));
                var st = StepToAwaitingPurpose(s, "h", "returnAsset", 3);
                // H4: bump ReportFacility rev -> 2 and BindActor identity rev -> 2 BEFORE saving mid-step!
                long tMid = s.ReadAutonomy(new()).Tick;
                s.ReportFacility(new("h", "s1", "lab", 2, tMid, true, true, []));
                s.BindActor(new("hk-h", "h", "w", Tags: ["certified"], ExpectedRevision: 1));
                s.Save();
            }
            TamperRootAndExpectReject(mf, stepSlot, r => r["behavior"]!["autonomy"]!.AsObject().Remove("assets"), "saved asset");

            // H4 verification: OpenVerified succeeds despite revision bumps, Success: true rejects, Failure: "interrupted" succeeds & retries!
            using (var s = EngineSession.OpenVerified(mf, stepSlot, CheckpointDigestHex(stepSlot)))
            {
                var st = s.ReadAutonomy(new("h")).Actor!.Step!;
                Reject<ArgumentException>(() => s.RespondAutonomy(new("h", st.Token, true)
                {
                    Asset = new("a-step", "h", "l", "s1", "good", "lab", 1, PossessionConfirmed: true)
                }), "current survey");
                Require(s.RespondAutonomy(new("h", st.Token, false)
                {
                    Asset = new("a-step", "h", "l", "s1", "good", "lab", 1, PossessionConfirmed: true, Failure: "interrupted")
                }).Kind == "assetReturnRefused", "Interrupted refusal after H4 reopen failed.");

                // Refresh survey rev 3 so retries succeed and settle -> settledSlot for H2 settled tamper test!
                long tRetry = s.ReadAutonomy(new()).Tick;
                s.ReportFacility(new("h", "s1", "lab", 3, tRetry, true, true, []));
                var st2 = StepToAwaitingPurpose(s, "h", "returnAsset", tRetry + 4);
                Require(s.RespondAutonomy(new("h", st2.Token, true)
                {
                    Asset = new("a-step", "h", "l", "s1", "good", "lab", 1, PossessionConfirmed: true)
                }).Kind == "assetReturned", "Settling retried step after H4 failed.");
                s.Save();
                File.Copy(stepSlot, settledSlot, overwrite: true);
            }
            TamperRootAndExpectReject(mf, settledSlot, r => r["behavior"]!["autonomy"]!.AsObject().Remove("assets"), "Missing saved asset");
        }

        // M5 (multi-site hazard failover), M6 (replay after site retired), M8 (2-recipient & site-level refusal non-oscillation),
        // L9 (mixed HandoffAsset session fence on replay), L14 (OrderEnded latched), L15 (no self-return on recover)
        {
            string slot = Path.Combine(root, "ba-m5-m6-m8.sim");
            var mf = MakeManifest("ba-m5", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.SetupAutonomy(new([
                new("start", ["danger", "safe", "spare"], []),
                new("danger", ["start"], []),
                new("safe", ["start"], []),
                new("spare", ["start"], [])
            ], Execution: "mixed", Retention: 100));
            s.DefineNeed(new("energy", 100, 0));
            s.BindActor(new("hk-o", "o", "inst"));
            s.BindActor(new("hk-l", "l", "k"));
            s.BindActor(new("hk-r1", "rec1", "k"));
            s.BindActor(new("hk-r2", "rec2", "k"));
            s.BindActor(new("hk-r3", "rec3", "k"));
            s.BindActor(new("hk-r4", "rec4", "k"));
            s.BindActor(new("hk-w", "w", "w"));
            foreach (var id in new[] { "l", "rec1", "rec2", "rec3", "rec4", "w" }) s.AddNeed(new(id, "energy", 95));
            s.EnrollActor(new("l", "start", 90));
            s.EnrollActor(new("rec1", "danger", 90));
            s.EnrollActor(new("rec4", "danger", 90));
            s.EnrollActor(new("rec2", "safe", 90));
            s.EnrollActor(new("rec3", "safe", 90));
            s.EnrollActor(new("w", "start", 90));
            s.ReportFacility(new("w", "start", "lab", 1, 0, true, true, []));
            s.ReportFacility(new("w", "danger", "lab", 1, 0, true, true, []));
            s.ReportFacility(new("w", "safe", "lab", 1, 0, true, true, []));
            s.DefineProcedure(new("p", 1, [new("op", "raw", "done", 4) { Resumable = true }]));

            string sid = s.ReadExecution(new()).SessionId!;
            Require(s.SetExecutor(new(sid, "w", "host", 1, 0, 0)), "w host handoff failed.");

            // M6 + L14: Open ord-latch (CancelOperation then Continue/process-like guard -> check OrderEnded stayed true)
            s.OpenOrder(new("ord-latch", "w", "sub-l", 1, "raw", "p", 1, "done", "safe", "lab", 100, Importance: 20, Source: "lab"));
            var borrowSpec = new AssetBorrow("a-m5", "kit", "o", "l", "w", "lab", "ev-m5-1", 0,
                "start", "good", 50, [new("danger", 20), new("safe", 5), new("spare", 1)],
                ["rec1", "rec2", "rec3", "rec4"], DueOnOrderId: "ord-latch", Importance: 70, SessionId: sid, Revision: 1);
            Require(s.BorrowAsset(borrowSpec), "Borrow a-m5 failed.");
            var updSpec = new AssetReturnUpdate("a-m5", "lab", 1, 0,
                ReturnSites: [new("danger", 20), new("safe", 5), new("spare", 1)], SessionId: sid, Revision: 1);
            Require(s.UpdateAssetReturn(updSpec), "Initial UpdateAssetReturn failed.");

            // Retire "spare", then replay BOTH borrowSpec and updSpec -> must return false cleanly (M6)!
            Require(s.ReviseHabitat(new(1, "retire", "spare")), "Retiring spare failed.");
            Require(!s.BorrowAsset(borrowSpec), "M6: BorrowAsset replay after ReturnSite retirement must return false.");
            Require(!s.UpdateAssetReturn(updSpec), "M6: UpdateAssetReturn replay after ReturnSite retirement must return false.");

            // L9: HandoffAsset replay with missing/bad SessionId in mixed mode must reject!
            // Borrow a second quick asset at start for L9 + L15 self-return check
            Require(s.BorrowAsset(new("a-l9", "kit", "o", "l", "w", "lab", "ev-l9", 0,
                "start", "good", 50, [new("start", 5)], ["l", "rec1"], SessionId: sid, Revision: 1)), "Borrow a-l9 failed.");
            s.BindActor(new("hk-w2", "w2", "w"));
            s.AddNeed(new("w2", "energy", 95));
            s.EnrollActor(new("w2", "start", 90));
            Require(s.SetExecutor(new(sid, "w2", "host", 1, 0, 0)), "w2 host handoff failed.");
            var hoSpec = new AssetHandoff("a-l9", "ev-ho-l9", "w", "w2", "lab", 0, "start", "good", 1,
                PossessionConfirmed: true, SessionId: sid, Revision: 1);
            Require(s.HandoffAsset(hoSpec), "Initial HandoffAsset failed.");
            Reject<ArgumentException>(() => s.HandoffAsset(hoSpec with { SessionId = null }), "session");
            Require(!s.HandoffAsset(hoSpec), "Valid HandoffAsset replay should return false.");

            // L15: Self-return on recovered missing asset ("w2" -> "rec1", change PermittedRecipients or verify "w2" cannot recover to self!)
            Require(s.UpdateAssetReturn(new("a-l9", "lab", 1, 0, PermittedRecipients: ["rec1", "rec2", "w2"], SessionId: sid, Revision: 1)),
                "Update a-l9 recipients failed.");
            s.ReportAssetState(new("a-l9", "ev-l9-m", "lab", 0, "start", "missing", "missing", 2, PossessionConfirmed: false, ActorId: "w2"));
            Reject<ArgumentException>(() => s.ReportAssetState(new("a-l9", "ev-l9-self", "lab", 0, "start", "good", "recovered", 2,
                PossessionConfirmed: true, ActorId: "w2", RecipientId: "w2")), "active permitted recipient");
            // L15: Self-return on recovered missing asset, and R4-L2 explicit wrong-site ActorId rejection before direct null-ActorId recovery
            Reject<ArgumentException>(() => s.ReportAssetState(new("a-l9", "ev-l9-badsite", "lab", 0, "safe", "good", "recovered", 2,
                PossessionConfirmed: true, ActorId: "w2", RecipientId: "rec2")), "active present actor");
            s.ReportAssetState(new("a-l9", "ev-l9-ok", "lab", 0, "safe", "good", "recovered", 2,
                PossessionConfirmed: true, ActorId: null, RecipientId: "rec2"));

            // Trigger CancelOperation on ord-latch at tick 1 -> OrderEnded latched; return ord-latch at start
            var sop = StepToPurpose(s, "w", "operate", 3, sid);
            long idRevW = s.ResolveActor(new(ActorId: "w"))!.Revision;
            AdvanceTo(s, 1, sid);
            s.CancelOperation(new("w", sop.Token, "ord-latch", "lab", 0, idRevW, 1, "can-latch", true,
                new("ord-latch", "sub-l", 1, "raw", "start", "lab", "interrupted"), SessionId: sid, Revision: 1));
            Require(s.ReturnOrder(new("ord-latch", "w", "lab", 0, "start", "sub-l", 1, "raw")), "Return ord-latch failed.");
            Require(s.AssetStatus(new(AssetId: "a-m5")).Assets.Single().ReturnDue, "L14: OrderEnded should remain latched.");

            // M5: Place severe hazard on "danger" (score > 7000) -> w fails over to "safe" -> rec2!
            s.ReportHazard(new("haz-danger", "site", 90, "storm", 1, 30, 1, "env", ["danger"], Active: true));
            var stepSafe1 = StepToAwaitingPurpose(s, "w", "returnAsset", 8, sid);
            Require(stepSafe1.Asset?.SiteId == "safe" && stepSafe1.Asset.RecipientId == "rec2",
                $"M5 failover failed: got site={stepSafe1.Asset?.SiteId}, rec={stepSafe1.Asset?.RecipientId}.");

            // M8 Part 1 (same-site 2 recipients): refuse rec2 at safe -> must try rec3 (NOT rec2 again!) -> refuse rec3!
            s.RespondExecution(new(sid, "w", 1, stepSafe1.Token, false)
            {
                Asset = new("a-m5", "w", "rec2", "safe", "good", "lab", 1, PossessionConfirmed: true, Failure: "recipientAbsent")
            });
            long tRef1 = s.ReadAutonomy(new()).Tick;
            var stepSafe2 = StepToAwaitingPurpose(s, "w", "returnAsset", tRef1 + 5, sid);
            Require(stepSafe2.Asset?.SiteId == "safe" && stepSafe2.Asset.RecipientId == "rec3",
                $"M8 expected second recipient rec3 at safe without oscillating to rec2, got {stepSafe2.Asset?.SiteId}/{stepSafe2.Asset?.RecipientId}.");
            s.RespondExecution(new(sid, "w", 1, stepSafe2.Token, false)
            {
                Asset = new("a-m5", "w", "rec3", "safe", "good", "lab", 1, PossessionConfirmed: true, Failure: "interrupted")
            });

            // Clear hazard on "danger" at exact current tick -> fails over to danger/rec1; refuse site-level "blocked" -> must skip rec4!
            long tClear = s.ReadAutonomy(new()).Tick;
            s.ReportHazard(new("haz-danger", "site", 90, "storm", tClear, 30, 2, "env", ["danger"], Active: false));
            var stepDanger = StepToAwaitingPurpose(s, "w", "returnAsset", tClear + 8, sid);
            Require(stepDanger.Asset?.SiteId == "danger" && stepDanger.Asset.RecipientId == "rec1",
                $"M8 expected failover to danger/rec1, got {stepDanger.Asset?.SiteId}/{stepDanger.Asset?.RecipientId}.");
            s.RespondExecution(new(sid, "w", 1, stepDanger.Token, false)
            {
                Asset = new("a-m5", "w", "rec1", "danger", "good", "lab", 1, PossessionConfirmed: true, Failure: "blocked")
            });
            var m8Blocked = s.AssetStatus(new(AssetId: "a-m5")).Assets.Single();
            Require(m8Blocked.Blocker is "blocked" or "recipientAbsent",
                $"M8 expected exhausted sites blocker, got {m8Blocked.Blocker}");

            // Confirm no returnAsset oscillation occurs across subsequent ticks (confirm return home if walking home)
            for (int stepIdx = 0; stepIdx < 3; stepIdx++)
            {
                var cur = s.ReadAutonomy(new("w"));
                if (cur.Actor?.Waiting == true && cur.Actor.Step is { } ws)
                {
                    Require(ws.Purpose != "returnAsset", "M8: actor oscillated back to returnAsset under refused survey.");
                    if (ws.Purpose == "return")
                        s.RespondExecution(new(sid, "w", 1, ws.Token, true));
                }
                AdvanceTo(s, s.ReadAutonomy(new()).Tick + 1, sid);
                Require(s.ReadAutonomy(new("w")).Actor?.Step?.Purpose != "returnAsset",
                    "M8: actor scheduled returnAsset under refused survey.");
            }

            // Refresh survey on "safe" (rev 2) -> unblocks and completes cleanly!
            long tUnblock = s.ReadAutonomy(new()).Tick;
            s.ReportFacility(new("w", "safe", "lab", 2, tUnblock, true, true, []));
            var stepOk = StepToAwaitingPurpose(s, "w", "returnAsset", tUnblock + 8, sid);
            Require(s.RespondExecution(new(sid, "w", 1, stepOk.Token, true)
            {
                Asset = new("a-m5", "w", "rec2", "safe", "good", "lab", 1, PossessionConfirmed: true)
            }).Kind == "assetReturned", "Asset did not return after M8 survey refresh.");
        }

        // Hazard-clear wake for sleeping due borrowed-asset holder
        {
            string slot = Path.Combine(root, "ba-haz-wake.sim");
            var mf = MakeManifest("ba-hw", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.SetupAutonomy(new([
                new("home", ["vault"], []),
                new("vault", ["home"], [])
            ], Execution: "mixed", Retention: 200));
            s.DefineNeed(new("energy", 1000, 1));
            s.BindActor(new("hk-o", "o", "inst"));
            s.BindActor(new("hk-l", "l", "k"));
            s.BindActor(new("hk-r", "rec", "k"));
            s.BindActor(new("hk-h", "h", "w"));
            foreach (var id in new[] { "l", "h" }) s.AddNeed(new(id, "energy", 900));
            s.EnrollActor(new("l", "home", 20));
            s.EnrollActor(new("h", "home", 20));
            string sid = s.ReadExecution(new()).SessionId!;
            Require(s.SetExecutor(new(sid, "h", "host", 1, 0, 0)), "h host handoff failed.");
            s.ReportFacility(new("h", "vault", "lab", 1, 0, true, true, []));

            Require(s.BorrowAsset(new("a-hw", "kit", "o", "l", "h", "lab", "ev-hw-1", 0,
                "home", "good", 1, [new("vault", 10)], ["rec"], Importance: 20, SessionId: sid, Revision: 1)),
                "Borrow a-hw failed.");
            s.ReportHazard(new("haz-vault", "site", 90, "storm", 0, 100, 1, "env", ["vault"], Active: true));
            AdvanceTo(s, 2, sid);

            var sleepStatus = s.AssetStatus(new(AssetId: "a-hw")).Assets.Single();
            var sleepingMind = s.ReadAutonomy(new("h")).Actor!;
            Require(sleepStatus.ReturnDue && sleepStatus.Blocker == "hazard",
                $"Expected hazard blocker on sleeping due holder, got blocker={sleepStatus.Blocker}.");
            Require(sleepingMind.Step == null && !sleepingMind.Waiting && sleepingMind.Due > 10,
                $"Expected sleeping due holder with Due > 10, got step={sleepingMind.Step?.Purpose}, waiting={sleepingMind.Waiting}, due={sleepingMind.Due}.");

            s.ReportHazard(new("haz-vault", "site", 90, "storm", 2, 100, 2, "env", ["vault"], Active: false));
            var stepWake = StepToAwaitingPurpose(s, "h", "returnAsset", 5, sid);
            Require(stepWake.Asset?.SiteId == "vault" && stepWake.Asset.RecipientId == "rec",
                $"Expected woken return to vault/rec, got {stepWake.Asset?.SiteId}/{stepWake.Asset?.RecipientId}.");
            Require(s.RespondExecution(new(sid, "h", 1, stepWake.Token, true)
            {
                Asset = new("a-hw", "h", "rec", "vault", "good", "lab", 1, PossessionConfirmed: true)
            }).Kind == "assetReturned", "Asset did not return immediately after hazard clearance.");
        }

        // Round 2 Challenger regressions: R2-H1, R2-H2/M1, R2-M2, R2-L1, R2-L2, R2-L3
        // R2-H1: mixed asset return -> SetExecutor handoff to sim -> Save -> OpenVerified
        {
            string slot = Path.Combine(root, "ba-r2-h1.sim");
            var mf = MakeManifest("ba-r2-h1", "br2");
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.SetupAutonomy(new([new("outpost", [], [])], Execution: "mixed", Retention: 100));
                s.DefineNeed(new("energy", 100, 0));
                s.BindActor(new("hk-o", "o", "inst"));
                s.BindActor(new("hk-l", "l", "k"));
                s.BindActor(new("hk-r", "rec", "k"));
                s.BindActor(new("hk-c", "c", "w"));
                s.AddNeed(new("c", "energy", 95));
                s.EnrollActor(new("c", "outpost", 90));
                s.ReportFacility(new("c", "outpost", "ctrl", 1, 0, true, true, []));
                string sid = s.ReadExecution(new()).SessionId!;
                Require(s.SetExecutor(new(sid, "c", "host", 1, 0, 0)), "c host handoff failed.");
                Require(s.BorrowAsset(new("a-r2h1", "kit", "o", "l", "c", "ctrl", "ev-r2h1", 0,
                    "outpost", "good", 1, [new("outpost", 10)], ["rec"], SessionId: sid, Revision: 1)),
                    "Borrow a-r2h1 failed.");
                var st = StepToAwaitingPurpose(s, "c", "returnAsset", 4, sid);
                Require(s.RespondExecution(new(sid, "c", 1, st.Token, true)
                {
                    Asset = new("a-r2h1", "c", "rec", "outpost", "good", "ctrl", 1, PossessionConfirmed: true)
                }).Kind == "assetReturned", "Expected assetReturned before sim handoff.");
                var curC = s.ReadAutonomy(new("c"));
                Require(s.SetExecutor(new(sid, "c", "sim", curC.Actor!.Owner!.Revision + 1, curC.Batch, curC.Actor.Turns)),
                    "c sim handoff after return failed.");
                s.Save();
            }
            using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
            {
                Require(s.AssetStatus(new(AssetId: "a-r2h1")).Assets.Single().Status == "available",
                    "R2-H1: Expected available asset after sim handoff reload.");
                Require(s.ReadAutonomy(new("c")).Actor!.Owner!.Executor == "sim",
                    "R2-H1: Expected sim executor after reload.");
            }
        }

        // R2-H2/M1: atomic holder capacity check in HandoffAsset & ReportAssetState("recovered")
        {
            string slot = Path.Combine(root, "ba-r2-h2.sim");
            var mf = MakeManifest("ba-r2-h2", "br2");
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.SetupAutonomy(new([new("s1", [], [])], Execution: "host", Retention: 100));
                s.DefineNeed(new("energy", 100, 0));
                s.BindActor(new("hk-o", "o", "inst"));
                s.BindActor(new("hk-l", "l", "k"));
                s.BindActor(new("hk-r", "rec", "k"));
                s.BindActor(new("hk-f", "from", "w"));
                s.BindActor(new("hk-t", "full", "w"));
                foreach (var id in new[] { "from", "full" }) s.AddNeed(new(id, "energy", 95));
                s.EnrollActor(new("from", "s1", 90));
                s.EnrollActor(new("full", "s1", 90));
                for (int i = 0; i < 16; i++)
                {
                    Require(s.BorrowAsset(new($"full-{i:00}", "kit", "o", "l", "full", "lab", $"ev-full-{i:00}", 0,
                        "s1", "good", 50, [new("s1", 10)], ["rec"])), $"Borrow full-{i:00} failed.");
                }
                Require(s.BorrowAsset(new("ho-cap", "kit", "o", "l", "from", "lab", "ev-ho-cap-b", 0,
                    "s1", "good", 50, [new("s1", 10)], ["rec"])), "Borrow ho-cap failed.");
                Require(s.BorrowAsset(new("miss-cap", "kit", "o", "l", "from", "lab", "ev-miss-cap-b", 0,
                    "s1", "good", 50, [new("s1", 10)], ["rec"])), "Borrow miss-cap failed.");
                s.ReportAssetState(new("miss-cap", "ev-miss-mark", "lab", 0, "s1", "missing", "missing", 1,
                    PossessionConfirmed: false, ActorId: "from"));

                Reject<ArgumentException>(() => s.HandoffAsset(new("ho-cap", "ev-ho-fail", "from", "full", "lab", 0,
                    "s1", "good", 1, PossessionConfirmed: true)), "limit");
                Reject<ArgumentException>(() => s.ReportAssetState(new("miss-cap", "ev-rec-fail", "lab", 0,
                    "s1", "good", "recovered", 1, PossessionConfirmed: true, ActorId: "full")), "limit");

                // Verify "from" still retains tracked borrowed custody (RetireActor must still reject & Save/Reload cleanly)
                long revFrom = s.ResolveActor(new(ActorId: "from"))!.Revision;
                Reject<ArgumentException>(() => s.RetireActor(new(mf.World, "ret-from-fail", "from", revFrom, 0, 0, "blocked")),
                    "custody");
                Require(s.AssetStatus(new(HolderId: "from")).Assets.Length == 2,
                    "R2-H2: Expected both assets still held by 'from'.");
                s.Save();
            }
            using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
            {
                Require(s.AssetStatus(new(HolderId: "from")).Assets.Length == 2,
                    "R2-H2: Reload lost original holder tracking after overflow rejection.");
            }
        }

        // R2-M2: Importance == 0 borrowed asset still returns autonomously when actor is idle (plan == null)
        {
            string slot = Path.Combine(root, "ba-r2-m2.sim");
            var mf = MakeManifest("ba-r2-m2", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.SetupAutonomy(new([new("home", ["depot"], []), new("depot", ["home"], [])], Execution: "host", Retention: 200));
            s.DefineNeed(new("energy", 1000, 1));
            s.BindActor(new("hk-o", "o", "inst"));
            s.BindActor(new("hk-l", "l", "k"));
            s.BindActor(new("hk-r", "rec", "k"));
            s.BindActor(new("hk-h", "h", "w"));
            s.AddNeed(new("h", "energy", 900));
            s.EnrollActor(new("h", "home", 20));
            s.ReportFacility(new("h", "depot", "lab", 1, 0, true, true, []));
            Require(s.BorrowAsset(new("a-zero", "kit", "o", "l", "h", "lab", "ev-zero", 0,
                "home", "good", 1, [new("depot", 10)], ["rec"], Importance: 0)), "Borrow a-zero failed.");
            AdvanceTo(s, 1);
            var stZero = s.AssetStatus(new(AssetId: "a-zero")).Assets.Single();
            Require(stZero is { ReturnDue: true, Recommendation: "return", Blocker: null },
                $"R2-M2 expected return recommendation, got rec={stZero.Recommendation}, blocker={stZero.Blocker}.");
            var stepZero = StepToAwaitingPurpose(s, "h", "returnAsset", 5);
            Require(s.RespondAutonomy(new("h", stepZero.Token, true)
            {
                Asset = new("a-zero", "h", "rec", "depot", "good", "lab", 1, PossessionConfirmed: true)
            }).Kind == "assetReturned", "R2-M2: Zero-importance asset did not return autonomously.");
        }

        // R2-L1: CheckAssetStep reload tolerates ReportFacility updating Source while returnAsset pending (no WorkOrder)
        {
            string slot = Path.Combine(root, "ba-r2-l1.sim");
            var mf = MakeManifest("ba-r2-l1", "br2");
            PendingStep? pendingL1 = null;
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.SetupAutonomy(new([new("s1", [], [])], Execution: "host", Retention: 100));
                s.DefineNeed(new("energy", 100, 0));
                s.BindActor(new("hk-o", "o", "inst"));
                s.BindActor(new("hk-l", "l", "k"));
                s.BindActor(new("hk-r", "rec", "k"));
                s.BindActor(new("hk-h", "h", "w"));
                s.AddNeed(new("h", "energy", 95));
                s.EnrollActor(new("h", "s1", 90));
                s.ReportFacility(new("h", "s1", "lab", 1, 0, true, true, []));
                Require(s.BorrowAsset(new("a-l1", "kit", "o", "l", "h", "lab", "ev-l1", 0,
                    "s1", "good", 1, [new("s1", 10)], ["rec"])), "Borrow a-l1 failed.");
                pendingL1 = StepToAwaitingPurpose(s, "h", "returnAsset", 3);
                long tMid = s.ReadAutonomy(new()).Tick;
                s.ReportFacility(new("h", "s1", "aux", 2, tMid, true, true, []));
                s.Save();
            }
            using (var s = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
            {
                Reject<ArgumentException>(() => s.RespondAutonomy(new("h", pendingL1!.Token, true)
                {
                    Asset = new("a-l1", "h", "rec", "s1", "good", "lab", 1, PossessionConfirmed: true)
                }), "current survey");
                Require(s.RespondAutonomy(new("h", pendingL1!.Token, false)
                {
                    Asset = new("a-l1", "h", "rec", "s1", "good", "lab", 1, PossessionConfirmed: true, Failure: "interrupted")
                }).Kind == "assetReturnRefused", "R2-L1: Expected clean interrupted refusal after Source change.");
            }
        }

        // R2-L2: WakeDueAssetHoldersForOrder latches OrderEnded even while DueOnOrderId asset is "missing"
        {
            string slot = Path.Combine(root, "ba-r2-l2.sim");
            var mf = MakeManifest("ba-r2-l2", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.SetupAutonomy(new([new("s1", [], [])], Execution: "host", Retention: 100));
            s.DefineNeed(new("energy", 100, 0));
            s.BindActor(new("hk-o", "o", "inst"));
            s.BindActor(new("hk-l", "l", "k"));
            s.BindActor(new("hk-r", "rec", "k"));
            s.BindActor(new("hk-h", "h", "w"));
            s.AddNeed(new("h", "energy", 95));
            s.EnrollActor(new("h", "s1", 90));
            s.ReportFacility(new("h", "s1", "lab", 1, 0, true, true, []));
            s.DefineProcedure(new("p-l2", 1, [new("op", "raw", "done", 2) { Resumable = true }]));
            s.PostShortageOrder(new("tkt-l2", "ord-l2", "sub-l2", 1, "raw", "p-l2", 1, "done", "s1", "lab", 180));
            Require(s.ClaimShortageOrder(new("tkt-l2", "h", "lab", 1, 0)), "Claim tkt-l2 failed.");
            Require(s.BorrowAsset(new("a-l2", "kit", "o", "l", "h", "lab", "ev-l2", 0,
                "s1", "good", 80, [new("s1", 10)], ["rec"], DueOnOrderId: "ord-l2")), "Borrow a-l2 failed.");

            s.ReportAssetState(new("a-l2", "ev-l2-miss", "lab", 0, "s1", "missing", "missing", 1,
                PossessionConfirmed: false, ActorId: "h"));
            Require(s.ReleaseShortageOrder(new("tkt-l2", "h", "lab", 2, 0, "handoffShift", "s1")),
                "Release tkt-l2 failed.");

            // Re-claim the shortage order so IsDueOrderEndedForHolder would return false without OrderEnded latch,
            // then recover a-l2 -> ReturnDue must still remain latched true!
            Require(s.ClaimShortageOrder(new("tkt-l2", "h", "lab", 3, 0)), "Re-claim tkt-l2 failed.");
            s.ReportAssetState(new("a-l2", "ev-l2-rec", "lab", 0, "s1", "good", "recovered", 1,
                PossessionConfirmed: true, ActorId: "h", RecipientId: null));
            Require(s.AssetStatus(new(AssetId: "a-l2")).Assets.Single().ReturnDue,
                "R2-L2: OrderEnded did not latch while asset was missing.");
        }

        // R2-L3: ChangePassage(Open: true) wakes sleeping due holder blocked on closed passage when hazards.Count == 0
        {
            string slot = Path.Combine(root, "ba-r2-l3.sim");
            var mf = MakeManifest("ba-r2-l3", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.SetupAutonomy(new([new("home", ["vault"], []), new("vault", ["home"], [])], Execution: "host", Retention: 200));
            s.DefineNeed(new("energy", 1000, 1));
            s.BindActor(new("hk-o", "o", "inst"));
            s.BindActor(new("hk-l", "l", "k"));
            s.BindActor(new("hk-r", "rec", "k"));
            s.BindActor(new("hk-h", "h", "w"));
            s.AddNeed(new("h", "energy", 900));
            s.EnrollActor(new("h", "home", 20));
            s.ReportFacility(new("h", "vault", "lab", 1, 0, true, true, []));
            Require(s.SetPassage(new("home", "vault", false, 1)), "Closing passage failed.");
            Require(s.BorrowAsset(new("a-l3", "kit", "o", "l", "h", "lab", "ev-l3", 0,
                "home", "good", 1, [new("vault", 10)], ["rec"], Importance: 20)), "Borrow a-l3 failed.");
            AdvanceTo(s, 2);

            var sleepStatus = s.AssetStatus(new(AssetId: "a-l3")).Assets.Single();
            var sleepMind = s.ReadAutonomy(new("h")).Actor!;
            Require(sleepStatus is { ReturnDue: true, Blocker: "route" },
                $"R2-L3 expected route blocker on sleeping holder, got blocker={sleepStatus.Blocker}.");
            Require(sleepMind.Step == null && !sleepMind.Waiting && sleepMind.Due > 10,
                $"R2-L3 expected Due > 10 while passage closed, got due={sleepMind.Due}.");

            Require(s.SetPassage(new("home", "vault", true, 2)), "Reopening passage failed.");
            var stepOpen = StepToAwaitingPurpose(s, "h", "returnAsset", 5);
            Require(s.RespondAutonomy(new("h", stepOpen.Token, true)
            {
                Asset = new("a-l3", "h", "rec", "vault", "good", "lab", 1, PossessionConfirmed: true)
            }).Kind == "assetReturned", "R2-L3: Holder did not wake and return after passage reopened.");
        }

        // Round 3 Challenger regressions: R3-M1 (active + parked caravan dispatch & in-transit holder) & R3-L1 (HasWorkEligibilityBlockers)
        {
            string slot = Path.Combine(root, "ba-r3-guards.sim");
            var mfActive = new HostManifest(1, "ba-r3", ["actorIds", "opportunities", "actionOutcomes"],
                ["identity", "behavior", "network"])
            { Judgment = "exact",
                CheckpointEncoding = "br2"
            };
            using var s = EngineSession.Connect(mfActive, slot);
            s.SetupAutonomy(new([new("alpha", [], [])], Execution: "host", Retention: 100));
            s.DefineNeed(new("energy", 100, 0));
            s.BindActor(new("hk-o", "o", "inst"));
            s.BindActor(new("hk-l", "l", "k"));
            s.BindActor(new("hk-r", "rec", "k"));
            s.BindActor(new("hk-h", "h", "w"));
            s.BindActor(new("hk-e", "esc", "w"));
            s.AddNeed(new("h", "energy", 95));
            s.AddNeed(new("esc", "energy", 95));
            s.EnrollActor(new("h", "alpha", 90));
            s.EnrollActor(new("esc", "alpha", 90));
            s.RecordLifecycle(new("arr-h", 0, "h", "arrive", HomeSite: "alpha"));
            s.RecordLifecycle(new("arr-e", 0, "esc", "arrive", HomeSite: "alpha"));
            s.DefineSettlement(new("st-a", 0, "alpha"));
            s.DefineSettlement(new("st-b", 0, "beta"));
            s.DefineRoute(new("rt-ab", 0, "r-ab", "alpha", "beta", 2, 4));
            Require(s.BorrowAsset(new("a-r3", "kit", "o", "l", "h", "lab", "ev-r3", 0,
                "alpha", "good", 50, [new("alpha", 10)], ["rec"])), "Borrow a-r3 failed.");

            Reject<ArgumentException>(() => s.DispatchCaravan(
                new("car-lead", 0, "c-lead", "r-ab", "alpha", "beta", "h")), "borrowed");
            Reject<ArgumentException>(() => s.DispatchCaravan(
                new("car-esc", 0, "c-esc", "r-ab", "alpha", "beta", "esc", EscortIds: ["h"])), "borrowed");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(
                new("stg-h", 0, "h", "stage", Stage: "retired", CanWork: false)));
            Reject<ArgumentException>(() => s.BorrowAsset(new(null!, "kit", "o", "l", "esc", "lab", "ev-null", 0,
                "alpha", "good", 10, [new("alpha", 10)], ["rec"])), "assetId");
            Reject<ArgumentException>(() => s.ReportAssetState(new(null!, "ev-null2", "lab", 0,
                "alpha", "good", "worn", 1, PossessionConfirmed: true)), "assetId");

            AdvanceTo(s, 1);
            s.Configure(new(1, mfActive.World, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "network"])
            { Judgment = "exact",
                CheckpointEncoding = "br2"
            });
            Reject<ArgumentException>(() => s.DispatchCaravan(
                new("car-parked", 0, "c-parked", "r-ab", "alpha", "beta", "h")), "borrowed");

            // Re-enable behavior, recover/return a-r3 via host ReportAssetState, then DispatchCaravan succeeds!
            s.Configure(mfActive);
            s.ReportAssetState(new("a-r3", "ev-r3-m", "lab", 1, "alpha", "missing", "missing", 1,
                PossessionConfirmed: false, ActorId: "h"));
            s.ReportAssetState(new("a-r3", "ev-r3-ret", "lab", 1, "alpha", "good", "recovered", 1,
                PossessionConfirmed: true, ActorId: "h", RecipientId: "rec"));
            Require(s.DispatchCaravan(new("car-ok", 1, "c-ok", "r-ab", "alpha", "beta", "h")),
                "R3-M1: Expected DispatchCaravan to succeed after borrowed asset returned.");
        }

        // R3-L1 (recover reassignment clears stale OrderEnded when recovered to active order holder)
        {
            string slot = Path.Combine(root, "ba-r3-reassign.sim");
            var mf = MakeManifest("ba-r3-r", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.SetupAutonomy(new([new("s1", [], [])], Execution: "host", Retention: 100));
            s.DefineNeed(new("energy", 100, 0));
            s.BindActor(new("hk-o", "o", "inst"));
            s.BindActor(new("hk-l", "l", "k"));
            s.BindActor(new("hk-r", "rec", "k"));
            s.BindActor(new("hk-a", "a", "w"));
            s.BindActor(new("hk-b", "b", "w"));
            foreach (var id in new[] { "a", "b" }) s.AddNeed(new(id, "energy", 95));
            s.EnrollActor(new("a", "s1", 90));
            s.EnrollActor(new("b", "s1", 90));
            s.ReportFacility(new("b", "s1", "lab", 1, 0, true, true, []));
            s.DefineProcedure(new("p-r3", 1, [new("op", "raw", "done", 2) { Resumable = true }]));
            s.PostShortageOrder(new("tkt-r3", "ord-r3", "sub-r3", 1, "raw", "p-r3", 1, "done", "s1", "lab", 180));
            Require(s.ClaimShortageOrder(new("tkt-r3", "a", "lab", 1, 0)), "Claim tkt-r3 by a failed.");
            Require(s.BorrowAsset(new("a-r3r", "kit", "o", "l", "a", "lab", "ev-r3r", 0,
                "s1", "good", 80, [new("s1", 10)], ["rec"], DueOnOrderId: "ord-r3")), "Borrow a-r3r failed.");

            s.ReportAssetState(new("a-r3r", "ev-r3-m", "lab", 0, "s1", "missing", "missing", 1,
                PossessionConfirmed: false, ActorId: "a"));
            Require(s.ReleaseShortageOrder(new("tkt-r3", "a", "lab", 2, 0, "handoffShift", "s1")), "Release tkt-r3 failed.");
            Require(s.ClaimShortageOrder(new("tkt-r3", "b", "lab", 3, 0)), "Claim tkt-r3 by b failed.");
            s.ReportAssetState(new("a-r3r", "ev-r3-ok", "lab", 0, "s1", "good", "recovered", 1,
                PossessionConfirmed: true, ActorId: "b", RecipientId: null));
            var stRe = s.AssetStatus(new(AssetId: "a-r3r")).Assets.Single();
            Require(stRe is { HolderId: "b", ReturnDue: false, UseRightsActive: true },
                $"R3-L1 expected active rights for new holder b, got due={stRe.ReturnDue}, use={stRe.UseRightsActive}.");
        }

        // Round 4 Challenger regressions: R4-L1 (DiscretionaryStatus HostInterruptSuggested on due borrowed asset) & R4-L2 (explicit recovered ActorId guards)
        {
            string slot = Path.Combine(root, "ba-r4-disc.sim");
            var mf = new HostManifest(1, "ba-r4-d", ["actorIds", "opportunities", "actionOutcomes"],
                ["identity", "behavior"])
            { Judgment = "exact",
                CheckpointEncoding = "br2",
                RequiresCapabilities = new() { ["discretionaryIntents"] = 1 }
            };
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("hk-o", "o", "inst"));
            s.BindActor(new("hk-l", "l", "k"));
            s.BindActor(new("hk-r", "rec", "k"));
            s.BindActor(new("hk-w1", "w1", "worker", [], [], ["permitted"], []));
            s.DefineNeed(new("energy", 100, 0));
            s.DefineResource(new("tonic", 20));
            s.DefineAction(new("loungeAct", 1, "tonic", 4, 4, [new("energy", 12)], RequiredTag: "permitted")
            {
                Discretionary = true,
                Divisible = true
            });
            s.SupplyTarget(new("tea-urn", "tonic", 10, 1));
            s.AddNeed(new("w1", "energy", 90));
            s.SetupAutonomy(new([new("hub", [], ["tea-urn"])], Execution: "mixed"));
            s.EnrollActor(new("w1", "hub", Threshold: 75)
            {
                Discretionary = new(Enabled: true, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 100)
            });
            s.ReportFacility(new("w1", "hub", "lab", 1, 0, true, true, []));

            string sid = s.ReadExecution(new()).SessionId!;
            Require(s.SetExecutor(new(sid, "w1", "host", 1, 0, 0)), "w1 host handoff failed.");
            Require(s.BorrowAsset(new("a-r4d", "kit", "o", "l", "w1", "lab", "ev-r4d", 0,
                "hub", "good", 1, [new("hub", 10)], ["rec"], SessionId: sid, Revision: 1)), "Borrow a-r4d failed.");

            var ev0 = s.AdvanceAutonomy(new(0, 16, 1) { SessionId = sid }).Events.Single();
            Require(ev0.Kind == "act" && ev0.Step?.ActionId == "loungeAct", $"R4-L1 expected loungeAct at tick 0, got {ev0.Kind}.");
            var dv0 = s.DiscretionaryStatus(new("w1", ActiveOnly: true)).Actors.Single();
            Require(!dv0.HostInterruptSuggested && dv0.PreemptReason == null,
                $"R4-L1 expected no preemption at tick 0, got {dv0}.");

            s.AdvanceAutonomy(new(1, 16, 2) { SessionId = sid });
            var dv1 = s.DiscretionaryStatus(new("w1", ActiveOnly: true)).Actors.Single();
            Require(dv1.HostInterruptSuggested && dv1.PreemptReason == "priority",
                $"R4-L1 expected HostInterruptSuggested=true & PreemptReason='priority' at tick 1, got {dv1}.");
            Require(s.ReadAutonomy(new("w1")).Actor!.Step?.Token == ev0.Step!.Token,
                "R4-L1 must not forge physical interruption of host-owned discretionary step.");
        }

        {
            string slot = Path.Combine(root, "ba-r4-actor.sim");
            var mf = MakeManifest("ba-r4-a", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.SetupAutonomy(new([new("s1", ["s2"], []), new("s2", ["s1"], [])], Execution: "host", Retention: 100));
            s.DefineNeed(new("energy", 100, 0));
            s.BindActor(new("hk-o", "o", "inst"));
            s.BindActor(new("hk-l", "l", "k"));
            s.BindActor(new("hk-r", "rec", "k"));
            s.BindActor(new("hk-h", "h", "w"));
            s.BindActor(new("hk-rem", "remote", "w"));
            s.BindActor(new("hk-ret", "ret", "w"));
            s.BindActor(new("hk-dec", "dec", "w"));
            foreach (var id in new[] { "h", "remote", "ret" }) s.AddNeed(new(id, "energy", 95));
            s.EnrollActor(new("h", "s1", 90));
            s.EnrollActor(new("remote", "s2", 90));
            s.EnrollActor(new("ret", "s1", 90));
            long revRet = s.ResolveActor(new(ActorId: "ret"))!.Revision;
            Require(s.RetireActor(new(mf.World, "ev-ret-r4", "ret", revRet, 0, 0, "done")), "RetireActor failed.");
            s.RecordLifecycle(new("arr-dec-r4", 0, "dec", "arrive", HomeSite: "s1"));
            s.RecordLifecycle(new("die-dec-r4", 0, "dec", "death", HomeSite: "s1"));

            Require(s.BorrowAsset(new("a-r4r", "kit", "o", "l", "h", "lab", "ev-r4r", 0,
                "s1", "good", 50, [new("s1", 10)], ["rec"])), "Borrow a-r4r failed.");
            s.ReportAssetState(new("a-r4r", "ev-r4r-m", "lab", 0, "s1", "missing", "missing", 1,
                PossessionConfirmed: false, ActorId: "h"));

            Reject<ArgumentException>(() => s.ReportAssetState(new("a-r4r", "ev-r4r-rem", "lab", 0, "s1", "good", "recovered", 1,
                PossessionConfirmed: true, ActorId: "remote", RecipientId: "rec")), "active present actor");
            Reject<ArgumentException>(() => s.ReportAssetState(new("a-r4r", "ev-r4r-ret", "lab", 0, "s1", "good", "recovered", 1,
                PossessionConfirmed: true, ActorId: "ret", RecipientId: "rec")), "active present actor");
            Reject<ArgumentException>(() => s.ReportAssetState(new("a-r4r", "ev-r4r-dec", "lab", 0, "s1", "good", "recovered", 1,
                PossessionConfirmed: true, ActorId: "dec", RecipientId: "rec")), "active present actor");

            Require(s.ReportAssetState(new("a-r4r", "ev-r4r-ok", "lab", 0, "s1", "good", "recovered", 1,
                PossessionConfirmed: true, ActorId: null, RecipientId: "rec")), "Direct null-ActorId recovery failed.");
            Require(s.AssetStatus(new(AssetId: "a-r4r")).Assets.Single().Status == "available",
                "R4-L2 expected available status after direct recovery.");
        }
    }
}
