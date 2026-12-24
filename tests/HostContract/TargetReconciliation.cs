#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class TargetReconciliationContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Check(string directory)
    {
        string slot = Path.Combine(directory, "target-reconcile.sim");
        var manifest = new HostManifest(
            1,
            "v4-reconcile",
            ["actorIds", "opportunities", "actionOutcomes"],
            ["identity", "behavior"]);

        using (var session = EngineSession.Connect(manifest, slot))
        {
            session.BindActor(new("hk-a1", "a1", "worker", [], [], [], []));
            session.DefineNeed(new("energy", 100, 1));
            session.DefineResource(new("stock", 20));
            session.DefineAction(new("use", 1, "stock", 2, 3, [new("energy", 25)]));
            session.AddNeed(new("a1", "energy", 40));
            session.SupplyTarget(new("bin-1", "stock", 8, 1));

            session.BeginDeltaFeed(new(Capacity: 32));
            Require(session.ReconcileTarget(new(manifest.World, "bin-1", 5, 1, 0, "host", "manual removal")),
                "Initial reconcileTarget must return true.");

            var stock = session.ReadBehavior(new BehaviorQuery(TargetId: "bin-1")).Stock!;
            Require(stock.Units == 5 && stock.Reserved == 0 && stock.Revision == 1 && stock.ReconciliationRevision == 1,
                "ReconcileTarget did not update stock/reconciliationRevision as expected.");

            var batch = session.PollDeltas(new(SinceCursor: 0, Limit: 16));
            Require(batch.Entries.Length == 1 &&
                    batch.Entries[0].Category == "behavior" &&
                    batch.Entries[0].Kind == "reconcileTarget" &&
                    batch.Entries[0].SiteId == null &&
                    batch.Entries[0].SubjectId == "bin-1" &&
                    batch.Entries[0].ReferenceId == "host" &&
                    batch.Entries[0].Amount == 5,
                "DeltaFeed missing expected reconcileTarget entry.");

            Require(!session.ReconcileTarget(new(manifest.World, "bin-1", 5, 1, 0, "host", "manual removal")),
                "Exact replay at same tick must return false.");
            Require(session.PollDeltas(new(SinceCursor: batch.NextCursor, Limit: 16)).Entries.Length == 0,
                "Exact replay must not emit duplicate delta.");

            var choice = session.ChooseAction(new("a1", 1, 2, [new("bin-1", 0)], "ctx-1"));
            Require(choice.State == "pending" && choice.Intent != null, "Expected pending choice.");

            Require(!session.ReconcileTarget(new(manifest.World, "bin-1", 5, 1, 0, "host", "manual removal")),
                "Exact replay after behavior clock advance must return false.");

            bool belowReserved = false;
            try { session.ReconcileTarget(new(manifest.World, "bin-1", 1, 2, 2, "host", "below reserved")); }
            catch (ArgumentException) { belowReserved = true; }
            Require(belowReserved, "ReconcileTarget allowed units below active Reserved.");

            Require(session.ReconcileTarget(new(manifest.World, "bin-1", 2, 2, 2, "host", "trim to reserved")),
                "ReconcileTarget to exact Reserved level failed.");

            var resolved = session.ResolveAction(new("a1", choice.Intent!.IntentId, 5, true));
            Require(resolved.State == "completed", "Expected action completion after reconcile to Reserved.");
            var postResolve = session.ReadBehavior(new BehaviorQuery(TargetId: "bin-1")).Stock!;
            Require(postResolve.Units == 0 && postResolve.Reserved == 0 && postResolve.ReconciliationRevision == 2,
                "Unexpected post-resolution stock or reconciliationRevision.");

            Require(session.ReconcileTarget(new(manifest.World, "bin-1", 12, 3, 5, "host", "external restock")),
                "Upward reconcileTarget failed.");
            Require(session.SupplyTarget(new("bin-1", "stock", 3, 2)), "Follow-up supplyTarget failed.");
            var afterSupply = session.ReadBehavior(new BehaviorQuery(TargetId: "bin-1")).Stock!;
            Require(afterSupply.Units == 15 && afterSupply.Revision == 2 && afterSupply.ReconciliationRevision == 3,
                "SupplyTarget overwrote LastReconciliation.");

            foreach (var bad in new TargetReconciliation[]
            {
                new("other-world", "bin-1", 10, 4, 5, "host", "wrong world"),
                new(manifest.World, "missing-bin", 10, 1, 5, "host", "missing target"),
                new(manifest.World, "bin-1", -1, 4, 5, "host", "negative units"),
                new(manifest.World, "bin-1", 21, 4, 5, "host", "over capacity"),
                new(manifest.World, "bin-1", 10, 5, 5, "host", "skipped revision"),
                new(manifest.World, "bin-1", 10, 2, 5, "host", "stale revision"),
                new(manifest.World, "bin-1", 99, 3, 5, "host", "conflicting replay"),
                new(manifest.World, "bin-1", 10, 4, 4, "host", "wrong tick"),
                new(manifest.World, "bin-1", 10, 4, 5, "host", "   "),
                new(manifest.World, "bin-1", 10, 4, 5, "host", new string('r', 257)),
            })
            {
                bool rejected = false;
                try { session.ReconcileTarget(bad); }
                catch (ArgumentException) { rejected = true; }
                Require(rejected, $"Expected invalid reconcileTarget rejection: {bad.Reason}");
            }

            using (var ro = session.Fork(new ForkOptions(ReadOnly: true)))
            {
                bool roRejected = false;
                try { ro.ReconcileTarget(new(manifest.World, "bin-1", 10, 4, 5, "host", "ro fork")); }
                catch (InvalidOperationException) { roRejected = true; }
                Require(roRejected, "Read-only fork accepted reconcileTarget.");
            }

            session.Save();
        }

        using (var reopened = EngineSession.Connect(manifest, slot))
        {
            var stock = reopened.ReadBehavior(new BehaviorQuery(TargetId: "bin-1")).Stock!;
            Require(stock.Units == 15 && stock.Revision == 2 && stock.ReconciliationRevision == 3,
                "Reopened checkpoint lost target reconciliation state.");
            bool conflictAfterLoad = false;
            try { reopened.ReconcileTarget(new(manifest.World, "bin-1", 1, 3, 5, "host", "tampered replay")); }
            catch (ArgumentException) { conflictAfterLoad = true; }
            Require(conflictAfterLoad, "Reopened session allowed conflicting replay of saved reconciliation.");
        }

        // Scaled topology (> 128 sites, > 16 neighbors, > 16 targets) + br2 RetainHabitatChanges compaction
        string scaledSlot = Path.Combine(directory, "scaled-br2.sim");
        var scaledManifest = manifest with
        {
            World = "v4-scaled",
            CheckpointEncoding = "br2",
            Compaction = new CompactionPolicy(RetainObservations: 16, RetainTransfers: 16, RetainUses: 16)
            {
                RetainHabitatChanges = 20
            }
        };

        string scaledSha;
        using (var session = EngineSession.Connect(scaledManifest, scaledSlot))
        {
            session.BindActor(new("hk-w1", "w1", "worker", [], [], [], []));
            session.DefineNeed(new("energy", 100, 1));
            session.DefineResource(new("stock", 10));
            session.DefineAction(new("use", 1, "stock", 1, 2, [new("energy", 20)]));
            session.AddNeed(new("w1", "energy", 60));

            for (int t = 0; t < 24; t++)
                session.SupplyTarget(new($"t-{t}", "stock", 5, 1));

            var sites = new Site[160];
            var hubNeighbors = Enumerable.Range(1, 24).Select(i => $"n-{i}").ToArray();
            var hubTargets = Enumerable.Range(0, 24).Select(t => $"t-{t}").ToArray();
            sites[0] = new("n-0", hubNeighbors, hubTargets);
            // Include an unregistered target on SetupAutonomy (supplied later or left unsupplied) to verify br2 FoldedMap parity.
            sites[1] = new("n-1", ["n-0"], ["unsupplied-setup-target"]);
            for (int i = 2; i < 160; i++)
                sites[i] = new($"n-{i}", i <= 24 ? ["n-0"] : [], []);

            session.SetupAutonomy(new(sites));
            session.EnrollActor(new("w1", "n-0"));
            session.BeginDeltaFeed(new(Capacity: 16));
            Require(session.ReconcileTarget(new(scaledManifest.World, "t-0", 4, 1, 0, "host", "site delta check")),
                "Scaled autonomy reconcileTarget failed.");
            var siteBatch = session.PollDeltas(new(SinceCursor: 0, Limit: 16));
            Require(siteBatch.Entries.Any(e => e.Kind == "reconcileTarget" && e.SiteId == "n-0" && e.SubjectId == "t-0" && e.Amount == 4),
                "DeltaFeed missing expected SiteId for attached autonomy target.");
            session.EndDeltaFeed();
            for (int rev = 1; rev <= 250; rev++)
                session.ReviseHabitat(new(rev, "connect", "n-0", $"n-{(rev % 24) + 1}", (rev % 5) + 1));

            session.Save();
            var stats = session.ReadStats();
            Require(stats.Epoch?.FoldedHabitatChanges == 230,
                $"Expected 230 folded habitat changes, got {stats.Epoch?.FoldedHabitatChanges}.");

            var ticket = session.BeginSave();
            CheckpointReceipt receipt;
            while ((receipt = session.SaveStatus(ticket)).State == "writing")
                System.Threading.Thread.Sleep(5);
            Require(receipt.State == "durable" && receipt.PayloadSha256 != null, "Expected durable scaled br2 save.");
            scaledSha = receipt.PayloadSha256!;
        }

        using (var reopened = EngineSession.OpenVerified(scaledManifest, scaledSlot, scaledSha))
        {
            Require(reopened.ReadStats().Epoch?.FoldedHabitatChanges == 230,
                "Reopened br2 epoch stats lost FoldedHabitatChanges.");
            reopened.AdvanceAutonomy(new(0, 8, 1));
            Require(reopened.KnownSite(new("w1", "n-24")).State == "reachable",
                "Expected neighbor beyond old 16-neighbor cap to be reachable.");
            Require(!reopened.ReviseHabitat(new(231, "connect", "n-0", "n-16", 2)),
                "Idempotent replay of a retained habitat change should return false.");

            // A folded change is forgotten, so a repeat is refused, identical or not (#378).
            foreach (string other in new[] { "n-11", "n-12" })
            {
                bool lateRefused = false;
                try { reopened.ReviseHabitat(new(10, "connect", "n-0", other, 1)); }
                catch (ArgumentException) { lateRefused = true; }
                Require(lateRefused, "A replay of a folded habitat revision must be rejected.");
            }
        }

        // Tampered br2 FoldedMap checks via OpenVerified
        byte[] header = "SocietySim.Host/E\n"u8.ToArray();
        byte[] raw = File.ReadAllBytes(scaledSlot);
        string jsonText;
        using (var ms = new MemoryStream(raw, header.Length + 32, raw.Length - header.Length - 32))
        using (var br = new BrotliStream(ms, CompressionMode.Decompress))
        using (var sr = new StreamReader(br, Encoding.UTF8))
            jsonText = sr.ReadToEnd();

        var rootNode = JsonNode.Parse(jsonText)!.AsObject();
        rootNode["epoch"]!["foldedHabitatChanges"] = 229;
        WriteBr2Slot(Path.Combine(directory, "bad-epoch-hab.sim"), header, rootNode.ToJsonString(), out var badSha);
        bool mismatchRejected = false;
        try { EngineSession.OpenVerified(scaledManifest, Path.Combine(directory, "bad-epoch-hab.sim"), badSha); }
        catch (InvalidDataException) { mismatchRejected = true; }
        Require(mismatchRejected, "Mismatched Epoch.FoldedHabitatChanges vs FoldedMap must be rejected.");

        // Exact scaled limits: 2048 sites / 64 neighbors / 256 targets / 65536 changes accepted; +1 rejected without retainHabitatChanges, accepted with it
        string limitSlot = Path.Combine(directory, "limit-ceiling.sim");
        var limitManifest = scaledManifest with { World = "v4-limits", Compaction = new(16, 16, 16) { RetainHabitatChanges = 16 } };
        var okSites = new Site[2048];
        okSites[0] = new("s-0", Enumerable.Range(1, 64).Select(i => $"s-{i}").ToArray(), Enumerable.Range(0, 256).Select(t => $"lt-{t}").ToArray());
        for (int i = 1; i < 2048; i++)
            okSites[i] = new($"s-{i}", [], []);

        using (var lim = EngineSession.Connect(limitManifest, limitSlot))
        {
            lim.DefineResource(new("stock", 10));

            bool tooManySites = false;
            try { lim.SetupAutonomy(new(Enumerable.Range(0, 2049).Select(i => new Site($"x-{i}", [], [])).ToArray())); }
            catch (ArgumentException) { tooManySites = true; }
            Require(tooManySites, "Expected 2049 sites to be rejected.");

            bool tooManyNeighbors = false;
            try { lim.SetupAutonomy(new([new Site("s-0", Enumerable.Range(1, 65).Select(i => $"s-{i}").ToArray(), []), .. Enumerable.Range(1, 65).Select(i => new Site($"s-{i}", [], []))])); }
            catch (ArgumentException) { tooManyNeighbors = true; }
            Require(tooManyNeighbors, "Expected 65 neighbors on a site to be rejected.");

            bool tooManyTargets = false;
            try { lim.SetupAutonomy(new([new Site("s-0", [], Enumerable.Range(0, 257).Select(t => $"lt-{t}").ToArray())])); }
            catch (ArgumentException) { tooManyTargets = true; }
            Require(tooManyTargets, "Expected 257 targets on a site to be rejected.");

            lim.SetupAutonomy(new(okSites));
            for (int rev = 1; rev <= 65_536; rev++)
                lim.ReviseHabitat(new(rev, "connect", "s-0", $"s-{(rev % 64) + 1}", (rev % 5) + 1));

            Require(lim.ReviseHabitat(new(65_537, "connect", "s-0", "s-1", 2)),
                "Expected a running world with retainHabitatChanges to accept its 65,537th habitat change (#332).");

            var tkt = lim.BeginSave();
            CheckpointReceipt rec;
            while ((rec = lim.SaveStatus(tkt)).State == "writing")
                System.Threading.Thread.Sleep(5);
            Require(rec.State == "durable", "Expected durable limit-ceiling br2 save.");
            Require(lim.ReadStats().Epoch?.FoldedHabitatChanges == 65_537 - 16,
                "Expected 65,521 folded habitat changes on 65,537-edit br2 save.");
            scaledSha = rec.PayloadSha256!;
        }

        using (var limReopen = EngineSession.OpenVerified(limitManifest, limitSlot, scaledSha))
        {
            Require(limReopen.ReviseHabitat(new(65_538, "connect", "s-0", "s-1", 3)),
                "Expected br2 habitat folding to allow 65,538th cumulative revision across epochs.");
        }

        using (var full = EngineSession.Connect(limitManifest with { World = "v4-limits-full", Compaction = new(16, 16, 16) }, Path.Combine(directory, "limit-full.sim")))
        {
            full.SetupAutonomy(new(okSites.Select((s, i) => i == 0 ? s with { Targets = [] } : s).ToArray()));
            for (int rev = 1; rev <= 65_536; rev++)
                full.ReviseHabitat(new(rev, "connect", "s-0", $"s-{(rev % 64) + 1}", (rev % 5) + 1));

            bool overChangeCap = false;
            try { full.ReviseHabitat(new(65_537, "connect", "s-0", "s-1", 2)); }
            catch (ArgumentException) { overChangeCap = true; }
            Require(overChangeCap, "Expected 65,537th habitat change without retainHabitatChanges to be rejected.");
        }

        Console.WriteLine("PASS: reconcileTarget, scaled habitat topology, br2 habitat compaction, and tamper rejection.");
    }

    private static void WriteBr2Slot(string path, byte[] header, string json, out string shaHex)
    {
        var payloadMs = new MemoryStream();
        using (var bw = new BrotliStream(payloadMs, CompressionLevel.Fastest, leaveOpen: true))
        using (var sw = new StreamWriter(bw, new UTF8Encoding(false)))
            sw.Write(json);
        byte[] payload = payloadMs.ToArray();
        byte[] digest = SHA256.HashData(payload);
        shaHex = Convert.ToHexStringLower(digest);
        using var fs = File.Create(path);
        fs.Write(header);
        fs.Write(digest);
        fs.Write(payload);
    }
}
