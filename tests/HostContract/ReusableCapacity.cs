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

internal static class ReusableCapacityContract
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
                throw new Exception($"Wrong exception text '{ex.Message}', expected '{contains}'.");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static HostManifest MakeManifest(string world = "cap-test", string? encoding = null) =>
        new(1, world, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = encoding
        };

    private static void TamperWorkAndExpectReject(HostManifest manifest, string slot, Action<JsonObject> mutate)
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
            mutate(work);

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
            Reject<Exception>(() =>
            {
                using var s = EngineSession.OpenVerified(manifest, slot, hexDigest);
            });
        }
        finally
        {
            File.WriteAllBytes(slot, original);
        }
    }

    private static FacilityReport Facility(string actorId, string siteId, long rev, long tick, bool access = true,
        bool accepting = true, string source = "observer") =>
        new(actorId, siteId, source, rev, tick, access, accepting, []);

    private static void ConfirmStep(EngineSession s, string actorId, string condition, bool success = true,
        string? failure = null, string source = "observer")
    {
        var mind = s.ReadAutonomy(new(actorId)).Actor!;
        if (!mind.Waiting || mind.Step?.Work is not { } w)
            throw new Exception($"Expected waiting work step for '{actorId}'.");
        var proof = new WorkProof(w.OrderId, w.SubjectId, w.Quantity, condition, mind.Place, source, failure);
        s.RespondAutonomy(new(actorId, mind.Step.Token, success) { Work = proof });
    }

    public static void Check(string root)
    {
        TestReleasesLeaveWithTheirOrders(root);
        TestFullReleaseHistory(root);
        TestReleaseRepeatedAfterReuseInOneTick(root);
        TestCancelledShortageKeepsItsRelease(root);
        TestReturnedWorkKeepsItsRelease(root);
        TestReleaseHistoryFilledInOneTick(root);
        TestSingleSlotContentionSwitchOtherWorkAndReuse(root);
        TestTwoSlotPoolAndUniqueAssets(root);
        TestCustodyOutlivesOperatorTransferAndReclaim(root);
        TestReopenUnknownOutcomeAndTamper(root);
        TestReplayReleaseCrossOwnerAndOldToken(root);
        TestRevocationCapacityDropAndRegrantOldToken(root);
        TestRetirementGuardsAndShortageDeposit(root);
        TestPerUnitAlternatesBr2CompactionAndBlockerMasking(root);
        Console.WriteLine("PASS: C# reusable capacity coordination, custody handoff, revocation, idempotent release, and checkpoint contracts.");
    }

    // One worker, one storage slot. Every operation fills the slot and the worker empties it with releaseCapacity.
    private static EngineSession OpenBay(HostManifest manifest, string slot, int operations)
    {
        var s = EngineSession.Connect(manifest, slot);
        if (s.ReadBehavior(new()).Actors > 0) return s;
        s.DefineNeed(new("rest", 100, 0));
        s.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
        s.DefineProcedure(new("job", 1, [.. Enumerable.Range(1, operations)
            .Select(i => new Operation($"op{i}", $"c{i - 1}", $"c{i}", 1) { Capacity = new("cradle") })]));
        s.ReportCapacity(new("bay", "cradle", "observer", 1, 0, 1, true, "custody"));
        s.BindActor(new("ada", "ada", "person"));
        s.AddNeed(new("ada", "rest", 100));
        s.EnrollActor(new("ada", "bay"));
        s.ReportFacility(Facility("ada", "bay", 1, 0));
        return s;
    }

    private static List<CapacityRelease> FinishOrder(EngineSession s, string orderId, int operations, string? evidence = null)
    {
        void Advance()
        {
            var now = s.ReadAutonomy(new());
            s.AdvanceAutonomy(new(now.Tick + 1, 64, now.Batch + 1));
        }
        Advance();
        long tick = s.ReadAutonomy(new()).Tick, revision = s.CapacityStatus(new("bay", "cradle")).Pools.Single().Report.Revision + 1;
        s.ReportFacility(Facility("ada", "bay", revision, tick));
        s.ReportCapacity(new("bay", "cradle", "observer", revision, tick, 1, true, "custody"));
        s.OpenOrder(new(orderId, "ada", $"item-{orderId}-{tick}", 1, "c0", "job", 1, $"c{operations}", "bay", "observer", tick + 500, Source: "observer"));
        var releases = new List<CapacityRelease>();
        for (int guard = 0; guard < operations * 4 + 8; guard++)
        {
            if (s.ReadAutonomy(new("ada")).Actor is { Waiting: true, Step.Work: { } w })
                ConfirmStep(s, "ada", w.Operation == null ? $"c{operations}" : "c" + w.Operation[2..]);
            var order = s.OrderStatus(new(orderId));
            if (order.Status == "delivered") return releases;
            if (order.CapacityClaim is { State: "held" } held)
            {
                var release = new CapacityRelease(held.ClaimId, held.Token, "bay", "cradle", orderId, "observer", held.Assignment,
                    s.ReadAutonomy(new()).Tick, evidence ?? $"ev-{orderId}-{releases.Count}", "ada");
                Require(s.ReleaseCapacity(release), "The slot was not released.");
                releases.Add(release);
            }
            Advance();
        }
        throw new Exception($"{orderId} was never delivered: {s.OrderStatus(new(orderId))}");
    }

    private static string WorkState(EngineSession s) => JsonSerializer.Serialize(new { capacity = s.CapacityStatus(), mind = s.ReadAutonomy(new("ada")) });

    // A settled order takes its releases with it, so they never keep it (#331).
    private static void TestReleasesLeaveWithTheirOrders(string root)
    {
        const int retain = 8, limit = retain + 64;
        var manifest = MakeManifest("cap-longrun", "br2") with { Compaction = new CompactionPolicy(8, 8, 8) { RetainSettledOrders = retain } };
        string slot = Path.Combine(root, "cap-longrun.sim");
        var s = OpenBay(manifest, slot, 1);
        try
        {
            var releases = new List<CapacityRelease>();
            for (int i = 0; i < 200; i++)
            {
                releases.AddRange(FinishOrder(s, $"job{i:D3}", 1));
                if (i % 67 != 66) continue;
                s.Save();
                s.Dispose();
                s = OpenBay(manifest, slot, 1);
            }
            bool Kept(string id)
            {
                try { s.OrderStatus(new(id)); return true; }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException) { return false; }
            }
            Require(releases.Count == 200, "Setup: every order must release its slot once.");
            int kept = releases.Count(r => Kept(r.OrderId));
            Require(kept is >= retain and <= limit && !Kept("job000") && Kept("job199"), $"{kept} of 200 settled orders were kept, expected at most {limit}.");

            string before = WorkState(s);
            foreach (var release in releases)
            {
                if (Kept(release.OrderId)) Require(!s.ReleaseCapacity(release), "A repeated release of a kept order was not recognised.");
                else Reject<ArgumentException>(() => s.ReleaseCapacity(release), "Unknown or already released");
            }
            Require(WorkState(s) == before, "A repeated release changed the world.");

            // The order ID and the evidence ID are free again, but the old release still does nothing.
            FinishOrder(s, "job000", 1, releases[0].EvidenceId);
            Reject<ArgumentException>(() => s.ReleaseCapacity(releases[0]), "Unknown or already released");
        }
        finally { s.Dispose(); }
    }

    // Within one tick a reused order ID gets the same claim again, so a repeated release would empty the new order's slot (#331).
    private static void TestReleaseRepeatedAfterReuseInOneTick(string root)
    {
        const int retain = 8, limit = retain + 64;
        var manifest = MakeManifest("cap-reuse", "br2") with { Compaction = new CompactionPolicy(8, 8, 8) { RetainSettledOrders = retain } };
        using var s = OpenBay(manifest, Path.Combine(root, "cap-reuse.sim"), 1);
        s.ReportCapacity(new("bay", "shelf", "observer", 1, 0, 1, true, "custody"));
        long tick = 0;
        bool Open(string id) => s.OpenOrder(new(id, "ada", $"item-{id}", 1, "c0", "job", 1, "c1", "bay", "observer", 500, Source: "observer"));
        CapacityRelease Store(string id)
        {
            Open(id);
            s.DepositOrder(new(id, "ada", $"item-{id}", 1, "c0", "bay", "observer", 0, 1, tick, 400, 1) { CapacityId = "shelf" });
            var claim = s.OrderStatus(new(id)).CapacityClaim!;
            return new(claim.ClaimId, claim.Token, "bay", "shelf", id, "observer", claim.Assignment, tick, $"ev-{id}", "ada", 1);
        }
        void Fill(string name)
        {
            for (int i = 0; i < limit + 8; i++)
            {
                string id = $"{name}{i:D3}";
                Open(id);
                s.ReturnOrder(new(id, "ada", "observer", 0, "bay", $"item-{id}", 1, "c0"));
            }
        }

        var first = Store("job");
        Require(s.ReleaseCapacity(first), "The shelf was not released.");
        s.ReturnOrder(new("job", "ada", "observer", 0, "bay", "item-job", 1, "c0", 1, "observer"));
        Fill("other-a"); // These sort after "job", so clean-up would take "job" first.
        Require(s.OrderStatus(new("job")).Status == "returned" && !s.ReleaseCapacity(first), "An order that released its slot in this tick was dropped.");
        Require(!Open("job"), "The ID of an order that released its slot in this tick was free again.");

        var now = s.ReadAutonomy(new());
        s.AdvanceAutonomy(new(tick = now.Tick + 1, 64, now.Batch + 1));
        Fill("other-b");
        var second = Store("job");
        Require(second.ClaimId != first.ClaimId, "A later order got the claim of a dropped one.");
        Reject<ArgumentException>(() => s.ReleaseCapacity(first), "Unknown or already released");
        Require(s.CapacityStatus(new("bay", "shelf")).Pools.Single().Occupied == 1 && s.ReleaseCapacity(second), "The new order lost its slot.");
    }

    // A cancelled shortage order that gave up its slot in this tick stays too, or its ID would get the same claim again (#331).
    private static void TestCancelledShortageKeepsItsRelease(string root)
    {
        const int retain = 8, limit = retain + 64;
        var manifest = MakeManifest("cap-shortage", "br2") with { Compaction = new CompactionPolicy(8, 8, 8) { RetainSettledOrders = retain } };
        using var s = OpenBay(manifest, Path.Combine(root, "cap-shortage.sim"), 1);
        s.ReportCapacity(new("bay", "shelf", "observer", 1, 0, 1, true, "custody"));
        bool Post(string id) => s.PostShortageOrder(new($"t-{id}", id, $"item-{id}", 1, "c0", "job", 1, "c1", "bay", "observer", 500, Source: "observer"));
        void Cancel(string id, long tick) => s.CancelShortageOrder(new($"t-{id}", "observer", tick, "not needed"));
        void Fill(string name, long tick)
        {
            for (int i = 0; i < limit + 8; i++) { Post($"{name}{i:D3}"); Cancel($"{name}{i:D3}", tick); }
        }

        Post("job");
        s.ClaimShortageOrder(new("t-job", "ada", "observer", 1, 0));
        s.DepositOrder(new("job", "ada", "item-job", 1, "c0", "bay", "observer", 0, 1, 0, 400, 1) { CapacityId = "shelf" });
        var claim = s.OrderStatus(new("job")).CapacityClaim!;
        var release = new CapacityRelease(claim.ClaimId, claim.Token, "bay", "shelf", "job", "observer", claim.Assignment, 0, "ev-job", "ada", 1);
        Require(s.ReleaseCapacity(release), "The shelf was not released.");
        s.ReleaseShortageOrder(new("t-job", "ada", "observer", 2, 0, "not needed", "bay", 1, "observer"));
        Cancel("job", 0);
        Fill("other-a", 0);
        Require(!s.ReleaseCapacity(release), "A shortage order that released its slot in this tick was dropped.");

        s.AdvanceAutonomy(new(1, 64, 1));
        Fill("other-b", 1);
        Reject<ArgumentException>(() => s.ReleaseCapacity(release), "Unknown or already released");
        Require(Post("job"), "The ID of a dropped shortage order must be free again.");
    }

    // The same for a slot that was emptied right after the work in it was confirmed (#331).
    private static void TestReturnedWorkKeepsItsRelease(string root)
    {
        const int retain = 8, limit = retain + 64;
        var manifest = MakeManifest("cap-held", "br2") with { Compaction = new CompactionPolicy(8, 8, 8) { RetainSettledOrders = retain } };
        using var s = OpenBay(manifest, Path.Combine(root, "cap-held.sim"), 1);
        bool Open(string id) => s.OpenOrder(new(id, "ada", $"item-{id}", 1, "c0", "job", 1, "c1", "bay", "observer", 500, Source: "observer"));
        void Fill(string name)
        {
            for (int i = 0; i < limit + 8; i++)
            {
                Open($"{name}{i:D3}");
                s.ReturnOrder(new($"{name}{i:D3}", "ada", "observer", 0, "bay", $"item-{name}{i:D3}", 1, "c0"));
            }
        }

        Open("job");
        s.AdvanceAutonomy(new(1, 64, 1));
        s.AdvanceAutonomy(new(2, 64, 2));
        ConfirmStep(s, "ada", "c1");
        var held = s.OrderStatus(new("job")).CapacityClaim!;
        Require(held.State == "held", "Setup: the finished work must still hold its slot.");
        var release = new CapacityRelease(held.ClaimId, held.Token, "bay", "cradle", "job", "observer", held.Assignment, 2, "ev-job", "ada");
        Require(s.ReleaseCapacity(release), "The slot was not released.");
        s.ReturnOrder(new("job", "ada", "observer", 0, "bay", "item-job", 1, "c1"));
        Fill("other-a");
        Require(!s.ReleaseCapacity(release), "An order that emptied its slot in this tick was dropped.");
        FinishOrder(s, "next", 1); // Until then, Ada's last receipt keeps the order as well.
        Fill("other-b");
        Reject<ArgumentException>(() => s.ReleaseCapacity(release), "Unknown or already released");
    }

    // Releases of this tick never go. A list full of them refuses the next release, but only until the next tick (#331).
    private static void TestReleaseHistoryFilledInOneTick(string root)
    {
        const int max = 8_192;
        var manifest = MakeManifest("cap-tick");
        string slot = Path.Combine(root, "cap-tick.sim");
        var s = OpenBay(manifest, slot, 1);
        try
        {
            s.ReportCapacity(new("bay", "shelf", "observer", 1, 0, 1, true, "custody"));
            s.PostShortageOrder(new("t-job", "job", "item-job", 1, "c0", "job", 1, "c1", "bay", "observer", 500, Source: "observer"));
            // Ada takes the order, stores the goods and empties the shelf again.
            CapacityRelease Store(int round)
            {
                s.ClaimShortageOrder(new("t-job", "ada", "observer", round * 2 + 1, 0));
                s.DepositOrder(new("job", "ada", "item-job", 1, "c0", "bay", "observer", s.OrderStatus(new("job")).Assignment, round + 1, 0, 400, 1) { CapacityId = "shelf" });
                var claim = s.OrderStatus(new("job")).CapacityClaim!;
                return new(claim.ClaimId, claim.Token, "bay", "shelf", "job", "observer", claim.Assignment, 0, $"ev-{round}", "ada", round + 1);
            }
            var releases = new List<CapacityRelease>();
            for (int i = 0; i < max; i++)
            {
                releases.Add(Store(i));
                Require(s.ReleaseCapacity(releases[i]), "The shelf was not released.");
                s.ReleaseShortageOrder(new("t-job", "ada", "observer", i * 2 + 2, 0, "again", "bay", i + 1, "observer"));
            }
            var next = Store(max);
            string before = WorkState(s);
            Reject<ArgumentException>(() => s.ReleaseCapacity(next), "Released capacity history limit reached.");
            Require(WorkState(s) == before && releases.All(r => !s.ReleaseCapacity(r)), "The refused release changed something.");
            s.Save();
            s.Dispose();
            s = OpenBay(manifest, slot, 1);
            Reject<ArgumentException>(() => s.ReleaseCapacity(next), "Released capacity history limit reached.");

            s.AdvanceAutonomy(new(1, 64, 1));
            Require(s.ReleaseCapacity(next with { Tick = 1 }), "The next tick must make room again.");
            Require(releases.Count(r => { try { return !s.ReleaseCapacity(r); } catch (ArgumentException) { return false; } }) == max - 1, "Exactly one old release must go.");
        }
        finally { s.Dispose(); }
    }

    // Without order clean-up, a full list of releases drops the oldest one instead of locking every slot (#331).
    private static void TestFullReleaseHistory(string root)
    {
        const int max = 8_192, operations = 32;
        var manifest = MakeManifest("cap-full");
        string slot = Path.Combine(root, "cap-full.sim");
        var s = OpenBay(manifest, slot, operations);
        try
        {
            // Ben stores goods on a shelf and gives up the shelf claim. This oldest release must stay while the goods do.
            s.DefineProcedure(new("keep", 1, [new("store", "raw", "stored", 1) { Capacity = new("shelf") }]));
            s.ReportCapacity(new("bay", "shelf", "observer", 1, 0, 1, true, "custody"));
            s.BindActor(new("ben", "ben", "person"));
            s.AddNeed(new("ben", "rest", 100));
            s.EnrollActor(new("ben", "bay"));
            s.ReportFacility(Facility("ben", "bay", 1, 0));
            s.OpenOrder(new("stored", "ben", "goods", 1, "raw", "keep", 1, "stored", "bay", "observer", 900_000, Source: "observer"));
            s.AdvanceAutonomy(new(1, 64, 1));
            ConfirmStep(s, "ben", "stored");
            var shelf = s.OrderStatus(new("stored")).CapacityClaim!;
            s.DepositOrder(new("stored", "ben", "goods", 1, "stored", "bay", "observer", 0, 1, 1, 800_000, 1) { CapacityClaimId = shelf.ClaimId });
            s.ReportPickup(new("stored", "ben", "goods", 1, "stored", "bay", "observer", 0, 1, 1, 1, 1, "waiting"));
            shelf = s.OrderStatus(new("stored")).CapacityClaim!;
            var stored = new CapacityRelease(shelf.ClaimId, shelf.Token, "bay", "shelf", "stored", "observer", 0, 1, "ev-stored", "ben", 1);
            Require(s.ReleaseCapacity(stored), "The shelf was not released.");

            // Four releases in one tick, which have only their claim IDs to tell them apart.
            CapacityRelease StoreOnce(string id, long tick, long survey)
            {
                s.OpenOrder(new(id, "ada", $"item-{id}", 1, "c0", "job", 1, $"c{operations}", "bay", "observer", 800_000, Source: "observer"));
                s.DepositOrder(new(id, "ada", $"item-{id}", 1, "c0", "bay", "observer", 0, 1, tick, 700_000, survey) { CapacityId = "rack" });
                var claim = s.OrderStatus(new(id)).CapacityClaim!;
                var release = new CapacityRelease(claim.ClaimId, claim.Token, "bay", "rack", id, "observer", claim.Assignment, tick, $"ev-{id}", "ada", 1);
                Require(s.ReleaseCapacity(release), "The rack was not released.");
                s.ReturnOrder(new(id, "ada", "observer", 0, "bay", $"item-{id}", 1, "c0", 1, "observer"));
                return release;
            }
            s.ReportCapacity(new("bay", "rack", "observer", 1, 1, 1, true, "custody"));
            var ties = Enumerable.Range(0, 4).Select(i => StoreOnce($"tie{i}", 1, 1)).OrderBy(x => x.ClaimId, StringComparer.Ordinal).ToArray();
            Require(!ties.Select(x => x.OrderId).SequenceEqual(["tie0", "tie1", "tie2", "tie3"]), "Setup: the claims must not sort like the orders.");

            var releases = new List<CapacityRelease>();
            for (int i = 0; releases.Count < max; i++)
            {
                releases.AddRange(FinishOrder(s, $"job{i:D3}", operations));
                if (releases.Count != max - operations) continue;
                // The list holds one release for the shelf, four ties and the jobs. Fill it up, then drop the ties one by one.
                var now = s.ReadAutonomy(new());
                long tick = now.Tick + 1, survey = s.CapacityStatus(new("bay", "cradle")).Pools.Single().Report.Revision + 1;
                s.AdvanceAutonomy(new(tick, 64, now.Batch + 1));
                s.ReportFacility(Facility("ada", "bay", survey, tick));
                s.ReportCapacity(new("bay", "cradle", "observer", survey, tick, 1, true, "custody"));
                s.ReportCapacity(new("bay", "rack", "observer", 2, tick, 1, true, "custody"));
                for (int n = 0; n < operations - 5; n++) StoreOnce($"fill{n}", tick, survey);
                foreach (var tie in ties) Require(!s.ReleaseCapacity(tie), "A release was dropped before the list was full.");
                for (int n = 0; n < ties.Length; n++)
                {
                    StoreOnce($"push{n}", tick, survey);
                    Reject<ArgumentException>(() => s.ReleaseCapacity(ties[n]), "Unknown or already released");
                    foreach (var later in ties.Skip(n + 1)) Require(!s.ReleaseCapacity(later), "Equal ticks must drop by claim ID.");
                }
            }
            Reject<ArgumentException>(() => s.ReleaseCapacity(releases[operations - 1]), "Unknown or already released");
            Require(releases.Count == max && !s.ReleaseCapacity(releases[operations]), "Setup: the last job must have dropped the first one.");
            s.Save();
            s.Dispose();
            s = OpenBay(manifest, slot, operations);
            var more = FinishOrder(s, "extra", operations);
            string before = WorkState(s);
            for (int i = 0; i < operations * 2; i++) Reject<ArgumentException>(() => s.ReleaseCapacity(releases[i]), "Unknown or already released");
            foreach (var release in releases.Skip(operations * 2).Concat(more).Append(stored)) Require(!s.ReleaseCapacity(release), "A newer release, or the one behind stored goods, was dropped.");
            Require(WorkState(s) == before, "A repeated release changed the world.");
            s.Save();
            s.Dispose();
            s = OpenBay(manifest, slot, operations);
            Require(WorkState(s) == before, "Reopening changed the world.");
        }
        finally { s.Dispose(); }
    }

    private static void TestSingleSlotContentionSwitchOtherWorkAndReuse(string root)
    {
        // 1a. One slot, two overlapping candidates -> one grant, no stock consumption; reuse on completion.
        string slot1 = Path.Combine(root, "cap-1a.sim");
        var mf = MakeManifest("cradle-1a");
        using (var s = EngineSession.Connect(mf, slot1))
        {
            s.DefineNeed(new("charge", 100, 0));
            s.DefineResource(new("cell", 20));
            s.SupplyTarget(new("bin-1", "cell", 8, 1));
            s.DefineAction(new("recharge", 1, "cell", 1, 1, [new("charge", 40)]));
            s.SetupAutonomy(new([new("bay-1", ["bay-2"], ["bin-1"]), new("bay-2", ["bay-1"], [])], Execution: "host"));
            foreach (var who in new[] { "a", "b" })
            {
                s.BindActor(new(who, who, "unit"));
                s.AddNeed(new(who, "charge", 100));
                s.EnrollActor(new(who, "bay-1"));
                s.ReportFacility(Facility(who, "bay-1", 1, 0));
            }
            s.DefineProcedure(new("p", 1, [
                new("chargeOp", "flat", "charged", 3) { Capacity = new("cradle") }
            ]));
            s.ReportCapacity(new("bay-1", "cradle-1", "observer", 1, 0, 1, true, "operation", "cradle"));
            s.OpenOrder(new("job-a", "a", "dev-a", 2, "flat", "p", 1, "charged", "bay-1", "observer", 30, Source: "observer"));
            s.OpenOrder(new("job-b", "b", "dev-b", 2, "flat", "p", 1, "charged", "bay-1", "observer", 30, Source: "observer"));

            var b0 = s.AdvanceAutonomy(new(1, 16, 1));
            var aMind = s.ReadAutonomy(new("a")).Actor!;
            var bMind = s.ReadAutonomy(new("b")).Actor!;
            var aStatus = s.OrderStatus(new("job-a"));
            var bStatus = s.OrderStatus(new("job-b"));

            var claimA = aMind.Step?.Work?.CapacityClaim ?? throw new Exception("Expected capacity claim on actor A step.");
            Require(claimA.ActorId == "a" && claimA.OrderId == "job-a" && claimA.OperationId == "chargeOp" &&
                claimA.CapacityId == "cradle-1" && claimA.Kind == "cradle" && claimA.Slots == 1 && claimA.State == "active",
                "Claim fields mismatch.");
            Require(aStatus.CapacityClaim == claimA && bStatus.CapacityClaim == null, "Only A should hold claim.");
            Require(bMind.Step == null && bStatus.Status == "blocked" && bStatus.Blocker == "capacity" &&
                bStatus.Recovery == "waitOrRelease", $"Expected B blocked on capacity, got {bStatus.Status}/{bStatus.Blocker}.");

            var capStatus = s.CapacityStatus(new(SiteId: "bay-1", CapacityId: "cradle"));
            Require(capStatus.Pools.Single() is { Occupied: 1, Available: 0 } &&
                capStatus.Pools.Single().Claims.Single() == claimA, "Pool accounting mismatch.");
            // No stock consumed or reserved by capacity operation.
            Require(s.ReadBehavior(new(TargetId: "bin-1")).Stock is { Units: 8, Reserved: 0 }, "Capacity consumed stock!");

            // Finish A's operation -> slot frees -> B reuses slot without minting stock.
            s.AdvanceAutonomy(new(3, 16, 2));
            ConfirmStep(s, "a", "charged");
            Require(s.CapacityStatus(new("bay-1")).Pools.Single() is { Occupied: 0, Available: 1, Claims.Length: 0 },
                "Slot not freed after completion.");

            s.AdvanceAutonomy(new(3, 16, 3));
            var bMind2 = s.ReadAutonomy(new("b")).Actor!;
            Require(bMind2.Step?.Work?.CapacityClaim is { } claimB && claimB.CapacityId == "cradle-1" &&
                claimB.ActorId == "b" && claimB.ClaimId != claimA.ClaimId && claimB.Token != claimA.Token,
                "B did not reuse freed slot with fresh claim.");
            Require(s.ReadBehavior(new(TargetId: "bin-1")).Stock is { Units: 8, Reserved: 0 }, "Reuse minted/consumed stock!");
            Require(b0.Events.Length > 0, "Missing advance events.");
        }

        // 1b & 1c: Switch sites when another site has capacity; or do other work (need) when all sites full.
        string slot1b = Path.Combine(root, "cap-1b.sim");
        using (var s = EngineSession.Connect(MakeManifest("cradle-1b"), slot1b))
        {
            s.DefineNeed(new("charge", 100, 0));
            s.DefineResource(new("cell", 20));
            s.SupplyTarget(new("bin-1", "cell", 8, 1));
            s.DefineAction(new("rest", 1, "cell", 1, 1, [new("charge", 60)]));
            s.SetupAutonomy(new([new("bay-1", ["bay-2"], ["bin-1"]), new("bay-2", ["bay-1"], [])], Execution: "host"));
            foreach (var who in new[] { "a", "b" })
            {
                s.BindActor(new(who, who, "unit"));
                s.AddNeed(new(who, "charge", who == "b" ? 40 : 100));
                s.EnrollActor(new(who, "bay-1", Threshold: 75, Importance: who == "a" ? 900 : 0));
                s.ReportFacility(Facility(who, "bay-1", 1, 0));
                if (who == "b") s.ReportFacility(Facility(who, "bay-2", 1, 0));
            }
            s.DefineProcedure(new("p", 1, [
                new("chargeOp", "flat", "charged", 4) { Capacity = new("cradle") }
            ]));
            s.ReportCapacity(new("bay-1", "cradle-1", "observer", 1, 0, 1, true, "operation", "cradle"));
            s.OpenOrder(new("job-a", "a", "dev-a", 1, "flat", "p", 1, "charged", "bay-1", "observer", 30, 80, "observer"));
            s.OpenOrder(new("job-b", "b", "dev-b", 1, "flat", "p", 1, "charged", "bay-1", "observer", 30, 80, "observer"));

            // Both at bay-1, no cradle at bay-2 yet -> A takes cradle-1, B falls back to other work ("rest").
            s.AdvanceAutonomy(new(0, 16, 1));
            var aMind = s.ReadAutonomy(new("a")).Actor!;
            var bMind = s.ReadAutonomy(new("b")).Actor!;
            Require(aMind.Step?.Work?.CapacityClaim?.CapacityId == "cradle-1", "A should hold cradle-1.");
            Require(bMind.Step?.ActionId == "rest", $"Expected B to do other work 'rest', got {bMind.Step?.ActionId}/{bMind.Step?.Purpose}.");

            s.AdvanceAutonomy(new(1, 16, 2));
            s.RespondAutonomy(new("b", bMind.Step!.Token, true));
            Require(s.OrderStatus(new("job-b")).Blocker == "capacity", "B should now see capacity blocker after finishing other work.");

            // Now reveal cradle-2 at bay-2 -> B switches sites!
            s.ReportCapacity(new("bay-2", "cradle-2", "observer", 1, 1, 1, true, "operation", "cradle"));
            s.AdvanceAutonomy(new(1, 16, 3));
            bMind = s.ReadAutonomy(new("b")).Actor!;
            Require(bMind.Step?.Purpose == "seek" && bMind.Step.Destination == "bay-2",
                $"Expected B to switch to bay-2, got {bMind.Step?.Purpose}->{bMind.Step?.Destination}.");
            s.AdvanceAutonomy(new(2, 16, 4));
            s.RespondAutonomy(new("b", bMind.Step!.Token, true));
            s.AdvanceAutonomy(new(2, 16, 5));
            bMind = s.ReadAutonomy(new("b")).Actor!;
            Require(bMind.Place == "bay-2" && bMind.Step?.Work?.CapacityClaim?.CapacityId == "cradle-2",
                "Expected B to claim cradle-2 upon arrival.");
        }
    }

    private static void TestTwoSlotPoolAndUniqueAssets(string root)
    {
        // Two slots allow two concurrent grants; three candidates leave the third waiting (both 2-slot pool & 2x1-slot assets).
        foreach (bool pooled in new[] { true, false })
        {
            string slot = Path.Combine(root, $"cap-2-{(pooled ? "pool" : "unique")}.sim");
            using var s = EngineSession.Connect(MakeManifest($"cent-{pooled}"), slot);
            s.DefineNeed(new("energy", 100, 0));
            s.SetupAutonomy(new([new("lab", [], [])], Execution: "host"));
            s.DefineProcedure(new("spin", 1, [
                new("centrifugeOp", "raw", "spun", 3) { Capacity = new("centrifuge") }
            ]));
            if (pooled)
                s.ReportCapacity(new("lab", "centrifuge-pool", "observer", 1, 0, 2, true, "operation", "centrifuge"));
            else
            {
                s.ReportCapacity(new("lab", "centrifuge-1", "observer", 1, 0, 1, true, "operation", "centrifuge"));
                s.ReportCapacity(new("lab", "centrifuge-2", "observer", 1, 0, 1, true, "operation", "centrifuge"));
            }
            foreach (var who in new[] { "a", "b", "c" })
            {
                s.BindActor(new(who, who, "tech"));
                s.AddNeed(new(who, "energy", 100));
                s.EnrollActor(new(who, "lab"));
                s.ReportFacility(Facility(who, "lab", 1, 0));
                s.OpenOrder(new($"job-{who}", who, $"sample-{who}", 1, "raw", "spin", 1, "spun", "lab", "observer", 30, Source: "observer"));
            }

            s.AdvanceAutonomy(new(0, 16, 1));
            var aClaim = s.ReadAutonomy(new("a")).Actor!.Step?.Work?.CapacityClaim ?? throw new Exception("Expected claim for A.");
            var bClaim = s.ReadAutonomy(new("b")).Actor!.Step?.Work?.CapacityClaim ?? throw new Exception("Expected claim for B.");
            var cStatus = s.OrderStatus(new("job-c"));
            Require(aClaim.ClaimId != bClaim.ClaimId, "Two slots must grant two concurrent claims.");
            if (pooled) Require(aClaim.CapacityId == "centrifuge-pool" && bClaim.CapacityId == "centrifuge-pool", "Expected shared pool.");
            else Require(aClaim.CapacityId == "centrifuge-1" && bClaim.CapacityId == "centrifuge-2", "Expected distinct unique assets.");
            Require(cStatus.Blocker == "capacity", $"Expected 3rd candidate blocked on capacity, got {cStatus.Blocker}.");

            // Cancel A pre-due -> slot opens immediately for C -> replay CancelOperation keeps C intact!
            var aMind = s.ReadAutonomy(new("a")).Actor!;
            var cancelReq = new OperationCancellation("a", aMind.Step!.Token, "job-a", "observer", 0, 1, 0, "ev-cancel-a", true,
                new("job-a", "sample-a", 1, "raw", "lab", "observer", Failure: "interrupted"));
            var cancelEv = s.CancelOperation(cancelReq);
            Require(cancelEv.Kind == "cancelled", "Cancel failed.");

            s.AdvanceAutonomy(new(0, 16, 2));
            var cClaim = s.ReadAutonomy(new("c")).Actor!.Step?.Work?.CapacityClaim;
            Require(cClaim != null && cClaim.CapacityId == aClaim.CapacityId, "C should occupy the slot cancelled by A.");
            Require(s.CancelOperation(cancelReq) == cancelEv, "Replay of cancelOperation should return original event.");
            Require(s.OrderStatus(new("job-c")).CapacityClaim == cClaim, "Replay of cancelOperation disturbed C's claim!");
        }
    }

    private static void TestCustodyOutlivesOperatorTransferAndReclaim(string root)
    {
        string slot = Path.Combine(root, "cap-custody.sim");
        var mf = MakeManifest("cavity");
        CapacityClaim claimAfterOp;
        DepositReceipt dep1;
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("rest", 100, 0));
            s.DefineResource(new("sleep", 10));
            s.SupplyTarget(new("bed", "sleep", 5, 1));
            s.DefineAction(new("nap", 1, "sleep", 1, 1, [new("rest", 80)]));
            s.SetupAutonomy(new([new("nest", ["roost"], []), new("roost", ["nest"], ["bed"])], Execution: "host"));
            s.DefineProcedure(new("hatch", 1, [
                new("place", "laid", "settled", 1) { Capacity = new("cavity-1") }
            ]));
            s.ReportCapacity(new("nest", "cavity-1", "observer", 1, 0, 1, true, "custody", "cavity"));
            foreach (var who in new[] { "a", "b", "c" })
            {
                s.BindActor(new(who, who, "bird"));
                s.AddNeed(new(who, "rest", who == "a" ? 30 : 100));
                s.EnrollActor(new(who, who == "b" ? "roost" : "nest", Threshold: 75));
                if (who != "b") s.ReportFacility(Facility(who, "nest", 1, 0));
            }
            s.OpenOrder(new("egg-a", "a", "clutch-a", 1, "laid", "hatch", 1, "settled", "nest", "observer", 40, 80, "observer"));
            s.OpenOrder(new("egg-c", "c", "clutch-c", 1, "laid", "hatch", 1, "settled", "nest", "observer", 40, 80, "observer"));

            // Step 1: A runs place op with custody scope.
            s.AdvanceAutonomy(new(1, 16, 1));
            ConfirmStep(s, "a", "settled");

            // Claim now in "held" state -> slot STILL occupied -> C blocked, B blocked, A held at nest.
            var viewA = s.OrderStatus(new("egg-a"));
            claimAfterOp = viewA.CapacityClaim!;
            Require(claimAfterOp.State == "held" && viewA.Blocker == "capacityHeld" && viewA.Recovery == "depositOrRelease",
                $"Expected held custody claim, got {claimAfterOp.State}/{viewA.Blocker}.");
            Require(s.OrderStatus(new("egg-c")).Blocker == "capacity", "C should see cavity-1 still occupied while held.");
            Reject<ArgumentException>(() => s.TransferOrder(new("egg-a", "a", "b", "observer", 1)), "handover");

            // Bind held claim to depositOrder! Wrong claims or mutual exclusions rejected.
            dep1 = new("egg-a", "a", "clutch-a", 1, "settled", "nest", "observer", 0, 1, 1, 3, 1) { CapacityClaimId = claimAfterOp.ClaimId };
            Reject<ArgumentException>(() => s.DepositOrder(dep1 with { CapacityClaimId = null }));
            Reject<ArgumentException>(() => s.DepositOrder(dep1 with { CapacityId = "cavity-1" }));
            Require(s.DepositOrder(dep1), "DepositOrder binding claim failed.");
            s.ReportPickup(new("egg-a", "a", "clutch-a", 1, "settled", "nest", "observer", 0, 1, 1, 1, 1, "waiting"));

            var depClaim = s.OrderStatus(new("egg-a")).CapacityClaim!;
            Require(depClaim.State == "deposited" && depClaim.DepositRevision == 1 && depClaim.Token != claimAfterOp.Token,
                "Deposit should advance state and rotate token.");

            // Operator A walks to roost and naps while cavity-1 stays occupied!
            s.AdvanceAutonomy(new(2, 16, 2));
            var stepA = s.ReadAutonomy(new("a")).Actor!.Step!;
            Require(stepA.Destination == "roost", "Expected A to walk to roost.");
            s.RespondAutonomy(new("a", stepA.Token, true));
            Require(s.CapacityStatus(new("nest")).Pools.Single().Occupied == 1, "Slot released prematurely when operator left!");
            Require(s.OrderStatus(new("egg-c")).Blocker == "capacity", "C must stay blocked while A is away and batch is deposited.");

            // Transfer deposited batch remotely to B -> token rotates, A's old token rejected for release!
            Require(s.TransferOrder(new("egg-a", "a", "b", "observer", 1)), "TransferOrder failed.");
            var bClaim = s.OrderStatus(new("egg-a")).CapacityClaim!;
            Require(bClaim.ActorId == "b" && bClaim.Assignment == 1 && bClaim.Token != depClaim.Token, "Transfer must rotate claim token.");
            Reject<ArgumentException>(() => s.ReleaseCapacity(new(claimAfterOp.ClaimId, depClaim.Token, "nest", "cavity-1",
                "egg-a", "observer", 0, 2, "bad-rel", "a", 1)), "token");

            s.Save();
        }

        // Reopen and collect as B -> releases cavity-1 -> C immediately acquires cavity-1!
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.AdvanceAutonomy(new(3, 16, 3));
            s.ReportFacility(Facility("b", "nest", 1, 3));
            s.ReportPickup(new("egg-a", "b", "clutch-a", 1, "settled", "nest", "observer", 1, 1, 1, 3, 1, "ready"));
            s.AdvanceAutonomy(new(4, 16, 4));
            var walkB = s.ReadAutonomy(new("b")).Actor!.Step!;
            Require(walkB.Destination == "nest", "Expected B to walk to nest.");
            s.RespondAutonomy(new("b", walkB.Token, true));
            s.AdvanceAutonomy(new(5, 16, 5));
            var collectB = s.ReadAutonomy(new("b")).Actor!.Step!;
            Require(collectB.Purpose == "collect" && collectB.Work?.CapacityClaim?.State == "deposited",
                "Expected collect step with deposited claim.");
            // Cannot releaseCapacity while collect is pending!
            Reject<ArgumentException>(() => s.ReleaseCapacity(new(collectB.Work!.CapacityClaim!.ClaimId,
                collectB.Work.CapacityClaim.Token, "nest", "cavity-1", "egg-a", "observer", 1, 5, "rel-busy", "b", 1)));

            ConfirmStep(s, "b", "settled");
            Require(s.OrderStatus(new("egg-a")).CapacityClaim == null, "Claim must clear on collect.");
            Require(s.CapacityStatus(new("nest")).Pools.Single() is { Occupied: 0, Available: 1 }, "Slot not freed on collect.");

            s.AdvanceAutonomy(new(5, 16, 6));
            var cMind = s.ReadAutonomy(new("c")).Actor!;
            Require(cMind.Step?.Work?.CapacityClaim?.CapacityId == "cavity-1", "C did not claim freed cavity after collect.");
        }

        // Direct Pattern B deposit (without prior operation capacity) + returnOrder reclaim frees slot.
        string slotB = Path.Combine(root, "cap-custody-direct.sim");
        using (var s = EngineSession.Connect(mf, slotB))
        {
            s.DefineNeed(new("rest", 100, 0));
            s.SetupAutonomy(new([new("nest", [], [])], Execution: "host"));
            s.DefineProcedure(new("hold", 1, [new("waitOp", "raw", "ready", 1)]));
            s.ReportCapacity(new("nest", "cavity-2", "observer", 1, 0, 1, true, "custody"));
            foreach (var who in new[] { "a", "c" })
            {
                s.BindActor(new(who, who, "bird"));
                s.AddNeed(new(who, "rest", 100));
                s.EnrollActor(new(who, "nest"));
                s.ReportFacility(Facility(who, "nest", 1, 0));
            }
            s.OpenOrder(new("job-a", "a", "s-a", 1, "ready", "hold", 1, "ready", "nest", "observer", 20, Source: "observer"));
            s.DepositOrder(new("job-a", "a", "s-a", 1, "ready", "nest", "observer", 0, 1, 0, 5, 1) { CapacityId = "cavity-2" });
            s.OpenOrder(new("job-c", "c", "s-c", 1, "ready", "hold", 1, "ready", "nest", "observer", 20, Source: "observer"));
            Reject<ArgumentException>(() => s.DepositOrder(new("job-c", "c", "s-c", 1, "ready", "nest", "observer", 0, 1, 0, 5, 1)
                { CapacityId = "cavity-2" }), "Unavailable");
            Require(s.CapacityStatus(new("nest")).Pools.Single().Occupied == 1, "Expected 1 occupied.");
            Require(s.ReturnOrder(new("job-a", "a", "observer", 0, "nest", "s-a", 1, "ready", 1, "observer")), "ReturnOrder failed.");
            Require(s.CapacityStatus(new("nest")).Pools.Single().Occupied == 0, "ReturnOrder must release deposited slot.");
            Require(s.DepositOrder(new("job-c", "c", "s-c", 1, "ready", "nest", "observer", 0, 1, 0, 5, 1)
                { CapacityId = "cavity-2" }), "C could not reuse slot after ReturnOrder.");
        }
    }

    private static void TestReopenUnknownOutcomeAndTamper(string root)
    {
        string slot = Path.Combine(root, "cap-unknown.sim");
        var mf = MakeManifest("unknown-outcome");
        string activeClaimId;
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("power", 100, 0));
            s.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
            s.DefineProcedure(new("p", 1, [new("op1", "raw", "done", 2) { Capacity = new("cradle-1") }]));
            s.ReportCapacity(new("bay", "cradle-1", "observer", 1, 0, 1, true, "operation"));
            foreach (var who in new[] { "a", "b" })
            {
                s.BindActor(new(who, who, "unit"));
                s.AddNeed(new(who, "power", 100));
                s.EnrollActor(new(who, "bay"));
                s.ReportFacility(Facility(who, "bay", 1, 0));
                s.OpenOrder(new($"job-{who}", who, $"item-{who}", 1, "raw", "p", 1, "done", "bay", "observer", 20, Source: "observer"));
            }
            s.AdvanceAutonomy(new(10, 16, 1));
            var aMind = s.ReadAutonomy(new("a")).Actor!;
            activeClaimId = aMind.Step!.Work!.CapacityClaim!.ClaimId;
            // Host fails to respond (unknown physical outcome) even well past DueTick 2.
            Reject<ArgumentException>(() => s.ReleaseCapacity(new(activeClaimId, aMind.Step.Work.CapacityClaim.Token,
                "bay", "cradle-1", "job-a", "observer", 0, 2, "unsafe-free", "a")));
            s.Save();
        }
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.AdvanceAutonomy(new(12, 16, 2));
            Require(s.CapacityStatus(new("bay")).Pools.Single() is { Occupied: 1, Available: 0 },
                "Unknown outcome must stay occupied across ticks and reopen!");
            Require(s.ReadAutonomy(new("a")).Actor!.Waiting && s.OrderStatus(new("job-b")).Blocker == "capacity",
                "Unknown outcome must remain unresolved.");
        }

        // Tamper checks (capacities, capacityClaims, releasedCapacities) -> rejected by WorkDigest on OpenVerified.
        TamperWorkAndExpectReject(mf, slot, w => w["capacityClaims"]!.AsArray()[0]!["slots"] = 0);
        TamperWorkAndExpectReject(mf, slot, w => w["capacities"]!.AsArray()[0]!["slots"] = 5);
    }

    private static void TestReplayReleaseCrossOwnerAndOldToken(string root)
    {
        string slot = Path.Combine(root, "cap-replay.sim");
        var mf = MakeManifest("replay-rel");
        CapacityRelease relA;
        CapacityClaim claimC;
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("n", 100, 0));
            s.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
            s.DefineProcedure(new("p", 1, [new("op1", "raw", "done", 1) { Capacity = new("cradle-1") }]));
            s.ReportCapacity(new("bay", "cradle-1", "observer", 1, 0, 1, true, "custody"));
            foreach (var who in new[] { "a", "c" })
            {
                s.BindActor(new(who, who, "unit"));
                s.AddNeed(new(who, "n", 100));
                s.EnrollActor(new(who, "bay"));
                s.ReportFacility(Facility(who, "bay", 1, 0));
                s.OpenOrder(new($"job-{who}", who, $"item-{who}", 1, "raw", "p", 1, "done", "bay", "observer", 30, Source: "observer"));
            }
            s.AdvanceAutonomy(new(1, 16, 1));
            ConfirmStep(s, "a", "done");
            var held = s.OrderStatus(new("job-a")).CapacityClaim!;
            relA = new(held.ClaimId, held.Token, "bay", "cradle-1", "job-a", "observer", 0, 1, "rel-a-1", "a");
            Require(s.ReleaseCapacity(relA), "First releaseCapacity failed.");

            // C immediately claims freed cradle-1.
            s.AdvanceAutonomy(new(1, 16, 2));
            claimC = s.ReadAutonomy(new("c")).Actor!.Step!.Work!.CapacityClaim!;
            Require(claimC.ActorId == "c" && claimC.CapacityId == "cradle-1", "C should claim freed cradle-1.");

            // Replaying A's release returns false cleanly and leaves C's claim intact!
            Require(!s.ReleaseCapacity(relA), "Replay must return false.");
            Reject<ArgumentException>(() => s.ReleaseCapacity(relA with { EvidenceId = "rel-a-diff" }), "already released");
            // Completing C allows held transition then explicit cross-owner rejection test.
            s.AdvanceAutonomy(new(2, 16, 3));
            ConfirmStep(s, "c", "done");
            var heldC = s.OrderStatus(new("job-c")).CapacityClaim!;
            Reject<ArgumentException>(() => s.ReleaseCapacity(new(heldC.ClaimId, heldC.Token, "bay", "cradle-1",
                "job-c", "observer", 0, 2, "cross-1", "a")), "another owner");
            Reject<ArgumentException>(() => s.ReleaseCapacity(new(heldC.ClaimId, held.Token, "bay", "cradle-1",
                "job-c", "observer", 0, 2, "cross-2", "c")), "token");
            Reject<ArgumentException>(() => s.ReleaseCapacity(new(heldC.ClaimId, heldC.Token, "bay", "cradle-1",
                "job-c", "stranger", 0, 2, "cross-3", "c")), "Unauthorized");
            Require(s.OrderStatus(new("job-c")).CapacityClaim == heldC, "Cross-owner rejection mutated C's claim!");
            s.Save();
        }
        using (var s = EngineSession.Connect(mf, slot))
        {
            Require(!s.ReleaseCapacity(relA), "Replay after reopen must remain idempotent (false).");
            Require(s.CapacityStatus(new("bay")).Pools.Single().Occupied == 1, "Replayed release freed C's claim!");
        }
        TamperWorkAndExpectReject(mf, slot, w => w["releasedCapacities"]!.AsArray()[0]!["receipt"]!["evidenceId"] = "tampered");
    }

    private static void TestRevocationCapacityDropAndRegrantOldToken(string root)
    {
        string slot = Path.Combine(root, "cap-revoke.sim");
        var mf = MakeManifest("revoke");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("n", 100, 0));
        s.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
        s.DefineProcedure(new("p", 1, [new("op1", "raw", "done", 2) { Capacity = new("cradle-1") }]));
        s.ReportCapacity(new("bay", "cradle-1", "observer", 1, 0, 1, true, "operation", AllowedActors: ["a", "b"]));
        foreach (var who in new[] { "a", "b" })
        {
            s.BindActor(new(who, who, "unit"));
            s.AddNeed(new(who, "n", 100));
            s.EnrollActor(new(who, "bay"));
            s.ReportFacility(Facility(who, "bay", 1, 0));
            s.OpenOrder(new($"job-{who}", who, $"item-{who}", 1, "raw", "p", 1, "done", "bay", "observer", 30, Source: "observer"));
        }
        s.AdvanceAutonomy(new(1, 16, 1));
        var oldStep = s.ReadAutonomy(new("a")).Actor!.Step!;
        string oldStepToken = oldStep.Token;

        // Revoke permission mid-use (Access = false) AND advance to DueTick = 2.
        s.ReportCapacity(new("bay", "cradle-1", "observer", 2, 1, 1, false, "operation", AllowedActors: ["a", "b"]));
        Require(s.OrderStatus(new("job-a")).CapacityClaim?.Revoked == true, "Claim must be marked revoked.");
        Require(s.CapacityStatus(new("bay")).Pools.Single().Occupied == 1, "Revoked pending claim stays occupied until resolved.");

        // Re-grant access at Rev 3 -> old step token from Rev 1 must STILL be rejected on success!
        s.AdvanceAutonomy(new(2, 16, 2));
        s.ReportCapacity(new("bay", "cradle-1", "observer", 3, 2, 1, true, "operation", AllowedActors: ["b"]));
        Reject<ArgumentException>(() => s.RespondAutonomy(new("a", oldStepToken, true)
            { Work = new("job-a", "item-a", 1, "done", "bay", "observer") }), "capacity");

        // Confirm refusal -> slot freed; A is no longer in AllowedActors (blocker = access) while B can claim immediately!
        ConfirmStep(s, "a", "raw", false, "access");
        Require(s.OrderStatus(new("job-a")).Blocker == "access", "A should now be blocked on access (not in AllowedActors).");
        s.AdvanceAutonomy(new(2, 16, 3));
        var bStep = s.ReadAutonomy(new("b")).Actor!.Step!;
        Require(bStep.Work?.CapacityClaim?.ActorId == "b" && bStep.Token != oldStepToken, "B should claim cradle-1 at Rev 3.");

        // Delivering old step token is rejected cleanly.
        Reject<ArgumentException>(() => s.RespondAutonomy(new("a", oldStepToken, true)
            { Work = new("job-a", "item-a", 1, "done", "bay", "observer") }));

        // Also test slot-count reduction revocation (Slots 2 -> 1 while 2 active claims running, then restored to 2).
        string slotDrop = Path.Combine(root, "cap-drop.sim");
        using var sd = EngineSession.Connect(MakeManifest("drop-slots"), slotDrop);
        sd.DefineNeed(new("n", 100, 0));
        sd.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
        sd.DefineProcedure(new("p", 1, [new("op1", "raw", "done", 2) { Capacity = new("pool-1") }]));
        sd.ReportCapacity(new("bay", "pool-1", "observer", 1, 0, 2, true, "operation"));
        foreach (var who in new[] { "a", "b" })
        {
            sd.BindActor(new(who, who, "unit"));
            sd.AddNeed(new(who, "n", 100));
            sd.EnrollActor(new(who, "bay"));
            sd.ReportFacility(Facility(who, "bay", 1, 0));
            sd.OpenOrder(new($"job-{who}", who, $"item-{who}", 1, "raw", "p", 1, "done", "bay", "observer", 30, Source: "observer"));
        }
        sd.AdvanceAutonomy(new(1, 16, 1));
        string dropTokA = sd.ReadAutonomy(new("a")).Actor!.Step!.Token;
        sd.ReportCapacity(new("bay", "pool-1", "observer", 2, 1, 1, true, "operation"));
        Require(sd.OrderStatus(new("job-a")).CapacityClaim?.Revoked == true &&
            sd.OrderStatus(new("job-b")).CapacityClaim?.Revoked == true &&
            sd.CapacityStatus(new("bay")).Pools.Single().Occupied == 2,
            "Slot drop below occupied must mark active claims revoked without auto-freeing.");
        sd.AdvanceAutonomy(new(2, 16, 2));
        sd.ReportCapacity(new("bay", "pool-1", "observer", 3, 2, 2, true, "operation"));
        Reject<ArgumentException>(() => sd.RespondAutonomy(new("a", dropTokA, true)
            { Work = new("job-a", "item-a", 1, "done", "bay", "observer") }), "capacity");
        ConfirmStep(sd, "a", "raw", false, "unavailable");
        ConfirmStep(sd, "b", "raw", false, "unavailable");
        Require(sd.CapacityStatus(new("bay")).Pools.Single() is { Occupied: 0, Available: 2 },
            "Refusals after slot drop must free all slots cleanly.");
    }

    private static void TestRetirementGuardsAndShortageDeposit(string root)
    {
        string slot = Path.Combine(root, "cap-retire-shortage.sim");
        var mf = MakeManifest("retire-shortage");
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("n", 100, 0));
        s.SetupAutonomy(new([new("bay", [], [])], Execution: "host"));
        s.DefineProcedure(new("p", 1, [new("op1", "raw", "incubated", 1) { Capacity = new("cavity-1") }]));
        s.ReportCapacity(new("bay", "cavity-1", "observer", 1, 0, 1, true, "custody"));
        foreach (var who in new[] { "a", "b" })
        {
            s.BindActor(new(who, who, "worker"));
            s.AddNeed(new(who, "n", 100));
            s.EnrollActor(new(who, "bay"));
            s.ReportFacility(Facility(who, "bay", 1, 0));
        }
        s.PostShortageOrder(new("t1", "ord-t1", "egg-t1", 1, "raw", "p", 1, "incubated", "bay", "observer", 30, Source: "observer"));
        s.ClaimShortageOrder(new("t1", "a", "observer", 1, 0));
        s.AdvanceAutonomy(new(1, 16, 1));
        ConfirmStep(s, "a", "incubated");

        var held = s.OrderStatus(new("ord-t1")).CapacityClaim!;
        // Cannot retire site, cannot retire actor, and cannot release shortage while capacity is un-deposited held!
        Reject<ArgumentException>(() => s.ReviseHabitat(new(1, "retire", "bay")), "custody");
        Reject<ArgumentException>(() => s.RetireActor(new("retire-shortage", "loss-a", "a", 1, 0, 1, "exit")), "custody");
        Reject<ArgumentException>(() => s.ReleaseShortageOrder(new("t1", "a", "observer", 2, 1, "pause", "bay")), "Deposit or release");
        Reject<ArgumentException>(() => s.TransferOrder(new("ord-t1", "a", "b", "observer", 1)), "Deposit");

        // Deposit into custody capacity -> release shortage keeping deposit -> claim remains occupied with ActorId == null!
        s.DepositOrder(new("ord-t1", "a", "egg-t1", 1, "incubated", "bay", "observer", 0, 1, 1, 2, 1) { CapacityClaimId = held.ClaimId });
        Reject<ArgumentException>(() => s.RetireActor(new("retire-shortage", "loss-a", "a", 1, 0, 1, "exit")), "custody");
        Require(s.ReleaseShortageOrder(new("t1", "a", "observer", 2, 1, "shift-end", "bay", 1)), "Keep-deposit shortage release failed.");

        var openClaim = s.OrderStatus(new("ord-t1")).CapacityClaim!;
        Require(openClaim.State == "deposited" && openClaim.ActorId == null && openClaim.Assignment == 1 &&
            s.CapacityStatus(new("bay")).Pools.Single().Occupied == 1,
            "Unclaimed deposited shortage must preserve slot occupancy with null ActorId.");

        // Explicitly claim as B at tick 1 -> binds and rotates token; external reclaim frees slot!
        s.ClaimShortageOrder(new("t1", "b", "observer", 3, 1));
        var claimedB = s.OrderStatus(new("ord-t1")).CapacityClaim!;
        Require(claimedB.ActorId == "b" && claimedB.Token != openClaim.Token, "Claiming shortage must bind and rotate capacity token.");

        Require(s.ReleaseShortageOrder(new("t1", "b", "observer", 4, 1, "reclaim", "bay", 1, "observer")), "Shortage reclaim failed.");
        Require(s.CapacityStatus(new("bay")).Pools.Single().Occupied == 0, "Shortage reclaim must free slot.");
    }

    private static void TestPerUnitAlternatesBr2CompactionAndBlockerMasking(string root)
    {
        // PerUnit=true + Slots=2 + alternate op fallback + br2 compaction + CapacitySlots>1 + noCapacity non-masking.
        string slot = Path.Combine(root, "cap-perunit-br2.sim");
        var mf = new HostManifest(1, "perunit-br2", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])
        {
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy(RetainObservations: 0, RetainTransfers: 0, RetainUses: 0)
        };
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("n", 100, 0));
            s.DefineResource(new("foil", 20));
            s.SupplyTarget(new("bin-a", "foil", 2, 1));
            s.SetupAutonomy(new([
                new("alpha", ["beta"], ["bin-a"]),
                new("beta", ["alpha"], [])
            ], Execution: "host"));
            foreach (var who in new[] { "a", "b", "c" })
            {
                s.BindActor(new(who, who, "tech"));
                s.AddNeed(new(who, "n", 100));
                s.EnrollActor(new(who, who == "c" ? "alpha" : "beta"));
                s.ReportFacility(Facility(who, "beta", 1, 0));
                if (who == "c") s.ReportFacility(Facility(who, "alpha", 1, 0));
            }
            s.DefineProcedure(new("multi", 1, [
                new("slotOp", "raw", "done", 2) { Capacity = new("rack-pool", Slots: 2, PerUnit: true) },
                new("fallbackOp", "raw", "done", 2)
            ]));
            s.DefineProcedure(new("stockCheck", 1, [
                new("withStock", "raw", "done", 1, Resource: "foil", Units: 5) { Capacity = new("rack-pool") }
            ]));
            s.DefineProcedure(new("equipCheck", 1, [
                new("withTool", "raw", "done", 1, Tool: "wrench") { Capacity = new("rack-pool") }
            ]));
            s.BindActor(new("d", "d", "tech"));
            s.AddNeed(new("d", "n", 100));
            s.EnrollActor(new("d", "alpha"));
            s.ReportFacility(new("d", "alpha", "observer", 1, 0, true, true, ["wrench"]));
            s.ReportFacility(Facility("d", "beta", 1, 0));
            s.ReportCapacity(new("beta", "rack-pool", "observer", 1, 0, 5, true, "custody"));
            s.OpenOrder(new("job-a", "a", "s-a", 2, "raw", "multi", 1, "done", "beta", "observer", 30, Source: "observer"));
            s.OpenOrder(new("job-b", "b", "s-b", 2, "raw", "multi", 1, "done", "beta", "observer", 30, Source: "observer"));

            s.AdvanceAutonomy(new(0, 16, 1));
            var stepA = s.ReadAutonomy(new("a")).Actor!.Step!;
            var stepB = s.ReadAutonomy(new("b")).Actor!.Step!;
            Require(stepA.Work?.Operation == "slotOp" && stepA.Work.CapacityClaim?.Slots == 4,
                "PerUnit=true Quantity=2 Slots=2 must reserve 4 slots.");
            Require(stepB.Work?.Operation == "fallbackOp" && stepB.Work.CapacityClaim == null,
                "When remaining 1 slot < 4, B must take alternate operation 'fallbackOp'.");

            // alpha has no rack-pool (noCapacity) while beta has open rack-pool capacity but lacks foil stock -> blocker must be 'stock'.
            s.OpenOrder(new("job-c", "c", "s-c", 1, "raw", "stockCheck", 1, "done", "beta", "observer", 30, Source: "observer"));
            var stC = s.OrderStatus(new("job-c"));
            Require(stC.Blocker == "stock", $"Expected downstream 'stock' blocker at beta, got '{stC.Blocker}'.");
            // alpha passes tool check (wrench) then hits noCapacity; beta has rack-pool but lacks wrench -> blocker must be 'equipment'.
            s.OpenOrder(new("job-d", "d", "s-d", 1, "raw", "equipCheck", 1, "done", "beta", "observer", 30, Source: "observer"));
            var stD = s.OrderStatus(new("job-d"));
            Require(stD.Blocker == "equipment", $"Expected 'equipment' blocker at beta, got '{stD.Blocker}'.");

            // Finish A -> release CapacitySlots=2 Pattern B deposit check on a fresh order, save under br2 compaction & reopen!
            s.AdvanceAutonomy(new(2, 16, 2));
            ConfirmStep(s, "a", "done");
            ConfirmStep(s, "b", "done");
            var heldA = s.OrderStatus(new("job-a")).CapacityClaim!;
            s.DepositOrder(new("job-a", "a", "s-a", 2, "done", "beta", "observer", 0, 1, 2, 3, 1) { CapacityClaimId = heldA.ClaimId });
            s.Save();
        }
        using (var s = EngineSession.Connect(mf, slot))
        {
            var depA = s.OrderStatus(new("job-a")).CapacityClaim!;
            Require(depA.State == "deposited" && depA.Slots == 4, "br2 compacted deposit claim lost.");
            s.ReturnOrder(new("job-a", "a", "observer", 0, "beta", "s-a", 2, "done", 1, "observer"));
            // Pattern B DepositOrder with explicit CapacitySlots = 2.
            s.ReturnOrder(new("job-b", "b", "observer", 0, "beta", "s-b", 2, "done"));
            s.OpenOrder(new("job-b2", "b", "s-b2", 2, "ready", "multi", 1, "ready", "beta", "observer", 30, Source: "observer"));
            s.DepositOrder(new("job-b2", "b", "s-b2", 2, "ready", "beta", "observer", 0, 1, 2, 4, 1)
                { CapacityId = "rack-pool", CapacitySlots = 2 });
            var p2 = s.CapacityStatus(new("beta")).Pools.Single();
            Require(p2.Occupied == 2 && p2.Available == 3 && p2.Claims.Single().Slots == 2,
                "Pattern B CapacitySlots=2 deposit failed.");
            s.Save();
        }
        using (var s = EngineSession.Connect(mf, slot))
        {
            Require(s.CapacityStatus(new("beta")).Pools.Single().Occupied == 2, "Pattern B br2 reload mismatch.");
        }
    }
}
