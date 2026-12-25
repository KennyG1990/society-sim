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

internal static class FacilityQueuesContract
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
        bool includeQueues = true)
    {
        string[] enable = includeQueues
            ? ["identity", "queues", .. (extraModules ?? [])]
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

    private static void RecomputeInnerQueuesDigest(JsonObject root)
    {
        var qNode = root["queues"]!.AsObject();
        var img = JsonSerializer.Deserialize<QueuesImage>(qNode.ToJsonString(), EngineSession.Json)!;
        qNode["digest"] = QueuesBook.ComputeImageDigest(img);
    }

    private static void TamperAndExpectReject(
        HostManifest mf,
        string slot,
        Action<JsonObject> mutate,
        bool recomputeInnerDigest = true,
        string? contains = null)
    {
        string badSlot = slot + "." + Guid.NewGuid().ToString("N")[..8] + ".tamper.sim";
        var root = ReadCheckpointRoot(slot);
        mutate(root);
        if (recomputeInnerDigest && root["queues"] != null)
            RecomputeInnerQueuesDigest(root);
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
        CheckCatalogAndOptOutParity(root);
        CheckDagGrantsAndAffiliationIsolation(root);
        CheckSlotsEscrowRecipeUpdateAndAtomicity(root);
        CheckRevocationCustodyAndRecipeUnlock(root);
        CheckRatesSparseVsDenseAndWakeups(root);
        CheckParkingRolloverForkAndInnerTamper(root);
        CheckDeltaPreservationAndAtomicGrantExhaustion(root);
        CheckExpiryWakeupsForModifiersAndGrants(root);
        CheckClaudeReviewFindings(root);
        Console.WriteLine("PASS: FacilityQueues (#263 V6-S5) DAG capabilities, concurrent slots, conserved escrow, rates, wakeups, rollover & tamper checks.");
    }

    private static void CheckCatalogAndOptOutParity(string root)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps.TryGetValue("queues", out var cap) && cap.Module == "queues" && cap.Version == 1,
            "Missing queues v1 capability.");
        var spec = ModuleCatalog.Describe().Single(m => m.Id == "queues");
        Require(spec.RequiresModules!.SequenceEqual(["identity"]), "Unexpected queues module dependencies.");
        Require(spec.Owns!.Order().SequenceEqual(["capabilityTrees", "facilityQueues"]), "Unexpected queues owned claims.");
        string[] expectedOps =
        [
            "advanceQueues", "defineCapability", "defineFacility", "defineQueueRecipe",
            "enqueueFacilityItem", "evaluateCapabilities", "manageQueueItem", "queueStatus",
            "setCapabilityGrant", "setFacilityRate"
        ];
        Require(spec.Operations!.Order().SequenceEqual(expectedOps), "Unexpected queues operations catalog.");

        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slotOff1 = Path.Combine(root, $"queues-optout-off1-{tag}.sim");
            string slotOff2 = Path.Combine(root, $"queues-optout-off2-{tag}.sim");
            string slotOn = Path.Combine(root, $"queues-optout-on-{tag}.sim");
            var mfOff = Manifest($"w-q-opt-{tag}", ["behavior"], ["opportunities", "actionOutcomes"], enc, includeQueues: false);
            var mfOn = Manifest($"w-q-opt-{tag}", ["behavior"], ["opportunities", "actionOutcomes"], enc, includeQueues: true);

            foreach (var (mf, slot) in new[] { (mfOff, slotOff1), (mfOff, slotOff2), (mfOn, slotOn) })
            {
                using var s = EngineSession.Connect(mf, slot);
                s.DefineNeed(new("energy", 100, 2, 10));
                s.DefineResource(new("ration", 100));
                s.DefineAction(new("eat", 1, "ration", 1, 1, [new("energy", 40)]));
                s.SupplyTarget(new("bin-1", "ration", 20, 1));
                s.SetupAutonomy(new([new("hub", [], ["bin-1"])], Execution: "host"));
                s.BindActor(new("hk-1", "worker-1", "generic", Affiliations: ["group-a"]));
                s.AddNeed(new("worker-1", "energy", 75));
                s.EnrollActor(new("worker-1", "hub"));
                long b = 0;
                AdvanceUntilActorDone(s, 10, ref b);
                s.Save();
            }

            byte[] bytesOff1 = File.ReadAllBytes(slotOff1);
            byte[] bytesOff2 = File.ReadAllBytes(slotOff2);
            Require(bytesOff1.SequenceEqual(bytesOff2), "Opt-out saves must be byte-identical.");
            var rootOff = ReadCheckpointRoot(slotOff1);
            var rootOn = ReadCheckpointRoot(slotOn);
            Require(!rootOff.ContainsKey("queues"), "Opt-out checkpoint must omit queues field.");
            Require(rootOff["behavior"]!.ToJsonString() == rootOn["behavior"]!.ToJsonString(),
                "Unused queues altered behavior state.");

            using (var sOff = EngineSession.Connect(mfOff, slotOff1))
            {
                Reject<InvalidOperationException>(() => sOff.QueueStatus(), "disabled");
            }
        }
    }

    private static void CheckDagGrantsAndAffiliationIsolation(string root)
    {
        string slot = Path.Combine(root, "queues-dag.sim");
        var mf = Manifest("w-q-dag");
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("hk-a", "worker-a", "specialist", Affiliations: ["alpha"]));
        s.BindActor(new("hk-b", "worker-b", "specialist", Affiliations: ["beta"]));
        s.BindActor(new("hk-neutral", "freelance", "specialist"));

        Require(s.DefineCapability(new("d1", 0, "cap-root", Category: "foundations")), "Expected cap-root applied.");
        Require(!s.DefineCapability(new("d1", 0, "cap-root", Category: "foundations")), "Expected idempotent replay.");
        Reject<InvalidOperationException>(() => s.DefineCapability(new("d1", 0, "cap-other")), "Conflicting");

        Require(s.DefineCapability(new("d2", 0, "cap-mid", Prerequisites: ["cap-root"])), "cap-mid failed.");
        Require(s.DefineCapability(new("d3", 0, "cap-leaf", Prerequisites: ["cap-mid"])), "cap-leaf failed.");

        // Self-loop and multi-hop cycle rejections
        Reject<ArgumentException>(() => s.DefineCapability(new("cyc1", 0, "cap-self", Prerequisites: ["cap-self"])), "self");
        Reject<ArgumentException>(() => s.DefineCapability(new("cyc2", 0, "cap-root", Prerequisites: ["cap-leaf"])), "Cyclic");
        Reject<ArgumentException>(() => s.DefineCapability(new("unk", 0, "cap-bad", Prerequisites: ["missing-cap"])), "Unknown");

        // Unknown actor grant rejected
        Reject<ArgumentException>(() =>
            s.SetCapabilityGrant(new("g-unk", 0, "g-bad", "actor", "ghost", "cap-root", true)), "Unknown actor");

        // Scoped grants + expiry
        s.SetCapabilityGrant(new("g1", 0, "gr-global-root", "global", null, "cap-root", true, UntilTick: 15));
        s.SetCapabilityGrant(new("g2", 0, "gr-aff-mid", "affiliation", "alpha", "cap-mid", true));
        s.SetCapabilityGrant(new("g3", 0, "gr-site-leaf", "site", "site-alpha", "cap-leaf", true));
        s.SetCapabilityGrant(new("g4", 0, "gr-beta-sec", "actor", "worker-b", "cap-mid", true));

        s.DefineFacility(new("f1", 0, "fac-a", "lab", AffiliationId: "alpha", SiteId: "site-alpha", ActorId: "worker-a"));
        s.DefineFacility(new("f2", 0, "fac-b", "lab", AffiliationId: "beta", SiteId: "site-beta", ActorId: "worker-b"));

        var evalAlpha = s.EvaluateCapabilities(new(AffiliationId: "alpha", ActorId: "worker-a", FacilityId: "fac-a"));
        Require(evalAlpha.UnlockedCapabilities.SequenceEqual(["cap-leaf", "cap-mid", "cap-root"]),
            $"Expected full DAG unlocked for alpha: {string.Join(",", evalAlpha.UnlockedCapabilities)}");

        var evalBeta = s.EvaluateCapabilities(new(FacilityId: "fac-b"));
        Require(evalBeta.UnlockedCapabilities.SequenceEqual(["cap-mid", "cap-root"]),
            $"Expected beta missing cap-leaf: {string.Join(",", evalBeta.UnlockedCapabilities)}");
        var leafCheck = evalBeta.Checks.Single(c => c.CapabilityId == "cap-leaf");
        Require(!leafCheck.Unlocked && !leafCheck.DirectlyGranted && leafCheck.MissingPrerequisites.Length == 0,
            "Unexpected leaf check for beta.");

        // Cross-affiliation probing must return empty across facility, actor, site, and neutral-actor bindings
        s.BindActor(new("hk-nb", "worker-nb", "specialist"));
        s.SetCapabilityGrant(new("g-nb", 0, "gr-nb-sec", "actor", "worker-nb", "cap-leaf", true));
        s.DefineFacility(new("f-b2", 0, "fac-b2", "lab", AffiliationId: "beta", SiteId: "site-beta2", ActorId: "worker-nb"));
        s.DefineFacility(new("f-sb", 0, "fac-shared-b", "lab", AffiliationId: null, SiteId: "site-shared", ActorId: "worker-nb"));
        s.SetCapabilityGrant(new("g-sb", 0, "gr-site-beta", "site", "site-beta", "cap-leaf", true));
        s.SetCapabilityGrant(new("g-fl", 0, "gr-freelance", "actor", "freelance", "cap-leaf", true));

        var crossFac = s.EvaluateCapabilities(new(AffiliationId: "alpha", FacilityId: "fac-b"));
        Require(crossFac.UnlockedCapabilities.Length == 0 && crossFac.Checks.Length == 0,
            "Cross-affiliation facility capability probe leaked!");
        var crossActor = s.EvaluateCapabilities(new(AffiliationId: "alpha", ActorId: "worker-b"));
        Require(crossActor.UnlockedCapabilities.Length == 0 && crossActor.Checks.Length == 0,
            "Cross-affiliation actor capability probe leaked!");
        var crossSite = s.EvaluateCapabilities(new(AffiliationId: "alpha", SiteId: "site-beta"));
        Require(crossSite.UnlockedCapabilities.Length == 0 && crossSite.Checks.Length == 0,
            "Cross-affiliation site capability probe leaked!");
        var crossSiteFac = s.EvaluateCapabilities(new(AffiliationId: "alpha", FacilityId: "fac-a", SiteId: "site-beta"));
        Require(crossSiteFac.UnlockedCapabilities.Length == 0 && crossSiteFac.Checks.Length == 0,
            "Cross-affiliation facility+site probe leaked!");
        var crossUnbounded = s.EvaluateCapabilities(new(AffiliationId: "alpha", ActorId: "freelance"));
        Require(crossUnbounded.UnlockedCapabilities.Length == 0 && crossUnbounded.Checks.Length == 0,
            "Unassociated actor private grant leaked to alpha!");
        var crossNeutralOwned = s.EvaluateCapabilities(new(AffiliationId: "alpha", FacilityId: "fac-shared-b"));
        Require(crossNeutralOwned.UnlockedCapabilities.Length == 0 && crossNeutralOwned.Checks.Length == 0,
            "Neutral facility operated by beta actor leaked to alpha!");

        // DefineFacility & EnqueueItem cross-affiliation actor/affiliation guards
        Reject<ArgumentException>(() =>
            s.DefineFacility(new("f-bad-aff", 0, "fac-bad", "lab", AffiliationId: "alpha", ActorId: "worker-b")),
            "conflicts");
        s.DefineQueueRecipe(new("rec-iso", 0, "iso-test", "lab", WorkRequired: 2));
        Reject<ArgumentException>(() =>
            s.EnqueueFacilityItem(new("enq-bad-owner", 0, "it-bad1", "fac-a", "iso-test", OwnerActorId: "worker-b")),
            "conflicts");
        Reject<ArgumentException>(() =>
            s.EnqueueFacilityItem(new("enq-poison", 0, "it-bad2", "fac-b", "iso-test", OwnerActorId: "worker-a")),
            "conflicts");

        // QueueStatus affiliation isolation hides rival actor grants, neutral-actor-owned shared facilities, and rival facilities
        var alphaStatus = s.QueueStatus(new(AffiliationId: "alpha"));
        Require(alphaStatus.Facilities.Select(f => f.FacilityId).SequenceEqual(["fac-a"]),
            $"Alpha status leaked beta/shared facility: {string.Join(",", alphaStatus.Facilities.Select(f => f.FacilityId))}");
        Require(!alphaStatus.Grants.Any(g => g.GrantId is "gr-beta-sec" or "gr-nb-sec" or "gr-site-beta"),
            "Alpha status leaked beta actor/site grant.");
        var betaStatus = s.QueueStatus(new(AffiliationId: "beta"));
        Require(betaStatus.Grants.Any(g => g.GrantId == "gr-beta-sec"),
            "Beta status missing own actor grant.");

        // Unbuilt site/facility grants and neutral-actor facility grants remain hidden to alpha ([HIGH-2])
        s.SetCapabilityGrant(new("g-site-unb", 0, "gr-site-unb", "site", "site-unbuilt", "cap-leaf", true));
        s.SetCapabilityGrant(new("g-fac-unb", 0, "gr-fac-unb", "facility", "fac-unbuilt", "cap-leaf", true));
        s.DefineFacility(new("f-sfl", 0, "fac-shared-fl", "lab", AffiliationId: null, SiteId: "site-fl", ActorId: "freelance"));
        Require(!s.EvaluateCapabilities(new(AffiliationId: "alpha", SiteId: "site-unbuilt")).UnlockedCapabilities.Contains("cap-leaf"),
            "Unbuilt site grant leaked to alpha!");
        Require(s.EvaluateCapabilities(new(AffiliationId: "alpha", FacilityId: "fac-unbuilt")).UnlockedCapabilities.Length == 0,
            "Unbuilt facility grant leaked to alpha!");
        Require(!s.EvaluateCapabilities(new(AffiliationId: "alpha", FacilityId: "fac-shared-fl")).UnlockedCapabilities.Contains("cap-leaf"),
            "Neutral actor private grant leaked through shared facility!");

        // Round 3 [HIGH-1]: prevent neutral-facility private-actor-grant exploitation via AffiliationId or associated-actor bypass
        s.DefineQueueRecipe(new("rec-priv-leaf", 0, "priv-leaf-rec", "lab", WorkRequired: 2, RequiredCapabilities: ["cap-leaf"]));
        Reject<ArgumentException>(() =>
            s.EnqueueFacilityItem(new("enq-fl-exploit-w", 0, "it-fl-bad1", "fac-shared-fl", "priv-leaf-rec", OwnerActorId: "worker-a", AffiliationId: "alpha")),
            "conflicts");
        Reject<ArgumentException>(() =>
            s.EnqueueFacilityItem(new("enq-fl-exploit-n", 0, "it-fl-bad2", "fac-shared-fl", "priv-leaf-rec", OwnerActorId: null, AffiliationId: "alpha")),
            "conflicts");
        Reject<ArgumentException>(() =>
            s.EnqueueFacilityItem(new("enq-faca-freelance", 0, "it-fl-bad3", "fac-a", "priv-leaf-rec", OwnerActorId: "freelance")),
            "conflicts");
        s.BindActor(new("hk-aa", "assoc-a", "specialist"));
        s.DefineFacility(new("f-assoc-a", 0, "fac-assoc-a", "lab", AffiliationId: "alpha", ActorId: "assoc-a"));
        Reject<ArgumentException>(() =>
            s.EnqueueFacilityItem(new("enq-assoc-cross", 0, "it-fl-bad4", "fac-shared-fl", "iso-test", OwnerActorId: "assoc-a")),
            "conflicts");

        // Round 3 [MEDIUM-1] & [LOW-1]: dual-affiliated worker on rival neutral facility stays hidden from alpha in history,
        // neutral unassociated facility stays visible, and FacilityKind filter applies to RecentTransitions
        s.BindActor(new("hk-ab", "worker-ab", "specialist", Affiliations: ["alpha", "beta"]));
        s.DefineFacility(new("f-sb-med", 0, "fac-sb-med", "alt-lab", AffiliationId: null, ActorId: "worker-b"));
        s.DefineQueueRecipe(new("rec-alt", 0, "alt-rec", "alt-lab", WorkRequired: 2));
        Require(s.EnqueueFacilityItem(new("enq-sb-med", 0, "it-sb-med", "fac-sb-med", "alt-rec", OwnerActorId: "worker-ab")),
            "Dual-affiliated worker on beta-operated neutral facility failed.");
        Require(s.EnqueueFacilityItem(new("enq-fl-neutral", 0, "it-fl-neut", "fac-shared-fl", "iso-test", OwnerActorId: "freelance")),
            "Neutral actor enqueue on own neutral facility failed.");

        // Neutral actor-operated facility queue poisoning guard ([HIGH-1]) & affiliation lock on items/grants ([MEDIUM-2])
        s.DefineFacility(new("f-aop", 0, "fac-a-op", "lab", MaxQueueDepth: 1, AffiliationId: null, SiteId: "site-alpha", ActorId: "worker-a"));
        Reject<ArgumentException>(() =>
            s.EnqueueFacilityItem(new("enq-aop-poison", 0, "it-aop-bad", "fac-a-op", "iso-test", OwnerActorId: "worker-b")),
            "conflicts");
        Require(s.EnqueueFacilityItem(new("enq-aop-ok", 0, "it-aop-good", "fac-a-op", "iso-test", OwnerActorId: "worker-a")),
            "Own-affiliation actor enqueue onto actor-operated facility failed.");
        Reject<ArgumentException>(() =>
            s.DefineFacility(new("f-aop-steal", 0, "fac-a-op", "lab", MaxQueueDepth: 1, AffiliationId: "beta", ActorId: "worker-b")),
            "open facility items or active facility grants");

        s.DefineFacility(new("f-fg", 0, "fac-fg", "lab", AffiliationId: "alpha", ActorId: "worker-a"));
        s.SetCapabilityGrant(new("g-fg", 0, "gr-fg", "facility", "fac-fg", "cap-mid", true));
        Reject<ArgumentException>(() =>
            s.DefineFacility(new("f-fg-steal", 0, "fac-fg", "lab", AffiliationId: "beta", ActorId: "worker-b")),
            "open facility items or active facility grants");

        // Tick-0 setup for replay checks ([MEDIUM-1] in DefineCapability & DefineFacility)
        s.DefineCapability(new("cx-1", 0, "cx-a"));
        s.DefineCapability(new("cx-2", 0, "cx-b"));
        Require(s.DefineCapability(new("cx-edge", 0, "cx-a", Prerequisites: ["cx-b"])), "cx-edge failed.");
        s.BindActor(new("hk-f2", "freelance2", "specialist"));
        Require(s.DefineFacility(new("f-med1", 0, "fac-med1", "lab", AffiliationId: "alpha", ActorId: "freelance2")), "f-med1 failed.");

        // Tick-1 mutations + exact tick-0 replays
        s.DefineCapability(new("cx-clear", 1, "cx-a", Prerequisites: []));
        s.DefineCapability(new("cx-flip", 1, "cx-b", Prerequisites: ["cx-a"]));
        Require(!s.DefineCapability(new("cx-edge", 0, "cx-a", Prerequisites: ["cx-b"])),
            "Replaying DefineCapability after valid DAG reversal threw instead of returning false!");
        s.DefineFacility(new("f-med1-upd", 1, "fac-med1", "lab", AffiliationId: "beta", ActorId: null));
        s.DefineFacility(new("f-med1-b", 1, "fac-med1-b", "lab", AffiliationId: "beta", ActorId: "freelance2"));
        Require(!s.DefineFacility(new("f-med1", 0, "fac-med1", "lab", AffiliationId: "alpha", ActorId: "freelance2")),
            "Replaying DefineFacility after neutral actor became bound to beta threw instead of returning false!");

        // Tick-2 transition visibility & FacilityKind filtering for neutral / affiliated facilities ([MEDIUM-1] & [LOW-1])
        s.AdvanceQueues(new("adv-hist", 2));
        var alphaHistSt = s.QueueStatus(new(AffiliationId: "alpha", IncludeTerminal: true, IncludeHistory: true));
        Require(alphaHistSt.RecentTransitions.Any(t => t.FacilityId == "fac-a-op" && t.ItemId == "it-aop-good"),
            "QueueStatus(alpha) omitted transitions from alpha-operated neutral facility.");
        Require(!alphaHistSt.RecentTransitions.Any(t => t.FacilityId == "fac-sb-med"),
            "QueueStatus(alpha) leaked dual-affiliated worker transition on beta-operated neutral facility.");
        Require(alphaHistSt.RecentTransitions.Any(t => t.FacilityId == "fac-shared-fl" && t.ItemId == "it-fl-neut"),
            "QueueStatus(alpha) omitted visible unassociated neutral facility transition.");
        Require(!s.QueueStatus(new(AffiliationId: "beta", IncludeTerminal: true, IncludeHistory: true)).RecentTransitions.Any(t => t.FacilityId == "fac-a-op"),
            "QueueStatus(beta) leaked transitions from alpha-operated neutral facility.");
        var altKindHist = s.QueueStatus(new(FacilityKind: "alt-lab", IncludeTerminal: true, IncludeHistory: true));
        Require(altKindHist.RecentTransitions.Length > 0 && altKindHist.RecentTransitions.All(t => t.FacilityId == "fac-sb-med"),
            "QueueStatus(FacilityKind) failed to filter RecentTransitions.");

        // Advance to expiry tick 15: cap-root expires -> cap-mid and cap-leaf transitively lock!
        s.AdvanceQueues(new("adv-exp", 15));
        var afterExp = s.EvaluateCapabilities(new(FacilityId: "fac-a"));
        Require(afterExp.UnlockedCapabilities.Length == 0, "Root grant expiry did not cascade through DAG.");
        var midAfter = afterExp.Checks.Single(c => c.CapabilityId == "cap-mid");
        Require(!midAfter.Unlocked && midAfter.DirectlyGranted && midAfter.MissingPrerequisites.SequenceEqual(["cap-root"]),
            "MissingPrerequisites failed to report expired cap-root.");
    }

    private static void CheckSlotsEscrowRecipeUpdateAndAtomicity(string root)
    {
        string slot = Path.Combine(root, "queues-slots-escrow.sim");
        var mf = Manifest("w-q-slots");
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("hk-1", "op-1", "operator", Affiliations: ["guild"]));
            s.DefineCapability(new("c-tech", 0, "tech-a"));
            s.SetCapabilityGrant(new("g-tech", 0, "gr-tech", "global", null, "tech-a", true));

            s.DefineFacility(new("f-1", 0, "bay-1", "assembly", ConcurrencySlots: 2, MaxQueueDepth: 3, BaseRateBps: 10_000,
                Paused: true, AffiliationId: "guild", SiteId: "hub-1", ActorId: "op-1"));
            s.DefineQueueRecipe(new("rec-std", 0, "part-x", "assembly", WorkRequired: 10,
                RequiredCapabilities: ["tech-a"],
                EscrowCosts: [new("alloy", 100), new("credits", 50)],
                CancelRefundBps: 7500, OutputKind: "component-x", OutputQuantity: 1));
            s.DefineQueueRecipe(new("rec-big", 0, "bulk-x", "assembly", WorkRequired: 100,
                EscrowCosts: [new("bulk-mat", 1_000_000_000)],
                CancelRefundBps: 5000));

            // 2 slots, max depth 3: enqueue while paused so priority + FIFO tie-break is evaluated together upon unpausing
            s.EnqueueFacilityItem(new("e-1", 0, "it-low", "bay-1", "part-x", Priority: 10));
            s.EnqueueFacilityItem(new("e-2", 0, "it-hi1", "bay-1", "part-x", Priority: 50));
            s.EnqueueFacilityItem(new("e-3", 0, "it-hi2", "bay-1", "part-x", Priority: 50));

            // MaxQueueDepth = 3 reached
            Reject<InvalidOperationException>(() =>
                s.EnqueueFacilityItem(new("e-full-0", 0, "it-excess", "bay-1", "part-x")), "full");

            s.DefineFacility(new("f-1-go", 0, "bay-1", "assembly", ConcurrencySlots: 2, MaxQueueDepth: 3, BaseRateBps: 10_000,
                Paused: false, AffiliationId: "guild", SiteId: "hub-1", ActorId: "op-1"));

            var st0 = s.QueueStatus(new(FacilityId: "bay-1"));
            var running0 = st0.Items.Where(i => i.Status == "running").Select(i => i.ItemId).Order().ToArray();
            var queued0 = st0.Items.Where(i => i.Status == "queued").Select(i => i.ItemId).ToArray();
            Require(running0.SequenceEqual(["it-hi1", "it-hi2"]),
                $"Expected FIFO+priority running [it-hi1,it-hi2], got {string.Join(",", running0)}");
            Require(queued0.SequenceEqual(["it-low"]), "Expected it-low queued.");

            // Atomic failure: enqueue across advance at tick 5 where queue stays full (items finish at 10) -> clock stays at 0!
            Reject<InvalidOperationException>(() =>
                s.EnqueueFacilityItem(new("e-fail-adv", 5, "it-too-early", "bay-1", "part-x")), "full");
            Require(s.QueueStatus().Tick == 0, "Failed EnqueueItem after AdvanceTo mutated clock!");

            // Pause it-low, advance to tick 10: it-hi1 and it-hi2 complete!
            s.ManageQueueItem(new("m-pause", 2, "it-low", "pause", Reason: "hold"));
            var adv10 = s.AdvanceQueues(new("a-10", 10));
            Require(adv10.Applied && adv10.Transitions.Count(t => t.Kind == "itemCompleted") == 2,
                "Expected both priority-50 items to complete at tick 10.");

            // Atomic failure on ManageItem across advance: pause/cancel an item that completes during AdvanceTo -> rollback!
            s.EnqueueFacilityItem(new("e-fast", 10, "it-short", "bay-1", "part-x", Priority: 20));
            Reject<ArgumentException>(() =>
                s.ManageQueueItem(new("m-late-cancel", 25, "it-short", "cancel")), "terminal");
            var stAfterAbort = s.QueueStatus(new(ItemId: "it-short"));
            Require(s.QueueStatus().Tick == 10 && stAfterAbort.Items.Single().Status == "running",
                $"Failed ManageItem across advance mutated state: tick={s.QueueStatus().Tick}, status={stAfterAbort.Items.Single().Status}");

            // Now actually let it-short complete at tick 20, check completed escrow conservation
            s.AdvanceQueues(new("a-20", 20));
            var compShort = s.QueueStatus(new(ItemId: "it-short", IncludeTerminal: true)).Items.Single();
            Require(compShort.Status == "completed" && compShort.CompletedTick == 20, "it-short did not complete.");
            Require(compShort.Escrow.All(r => r.Escrowed == r.Consumed && r.Refunded == 0 && r.Forfeited == 0),
                "Completed escrow conservation mismatch.");

            // Cancel it-low with override vs default refund
            s.ManageQueueItem(new("m-cancel-low", 21, "it-low", "cancel", RefundBpsOverride: 3333, Reason: "reallocated"));
            var canLow = s.QueueStatus(new(ItemId: "it-low", IncludeTerminal: true)).Items.Single();
            Require(canLow.Status == "cancelled" && canLow.RefundBpsApplied == 3333, "Refund override missing.");
            foreach (var r in canLow.Escrow)
                Require(r.Consumed == 0 && r.Refunded == r.Escrowed * 3333 / 10_000 && r.Refunded + r.Forfeited == r.Escrowed,
                    "Cancelled escrow conservation mismatch.");

            // Large quantity * max amount (10_000 * 1_000_000_000 = 10^13) without signed overflow
            s.EnqueueFacilityItem(new("e-big", 21, "it-big", "bay-1", "bulk-x", Quantity: 10_000));
            s.ManageQueueItem(new("m-big-cancel", 22, "it-big", "cancel", RefundBpsOverride: 9999));
            var canBig = s.QueueStatus(new(ItemId: "it-big", IncludeTerminal: true)).Items.Single();
            var bigRow = canBig.Escrow.Single();
            Require(bigRow.Escrowed == 10_000_000_000_000L && bigRow.Refunded == 9_999_000_000_000L && bigRow.Forfeited == 1_000_000_000L,
                $"Large escrow refund overflowed: {bigRow}");

            // Bug #1 regression: update WorkRequired of existing recipe after completed/active items exist, then Save & Reopen!
            s.EnqueueFacilityItem(new("e-snap", 22, "it-snap", "bay-1", "part-x", Quantity: 1));
            s.DefineQueueRecipe(new("rec-upd", 23, "part-x", "assembly", WorkRequired: 25, RequiredCapabilities: ["tech-a"]));
            s.Save();
        }

        using (var reopened = EngineSession.Connect(mf, slot))
        {
            var snap = reopened.QueueStatus(new(ItemId: "it-snap", IncludeTerminal: true)).Items.Single();
            Require(snap.WorkRequiredBps == 100_000L, "Snapshotted WorkRequiredBps lost on reopen.");
            reopened.AdvanceQueues(new("a-reopen", 40));
            var doneSnap = reopened.QueueStatus(new(ItemId: "it-snap", IncludeTerminal: true)).Items.Single();
            Require(doneSnap.Status == "completed" && doneSnap.CompletedTick == 32,
                $"Expected snapshotted completion at tick 32, got {doneSnap.Status}@{doneSnap.CompletedTick}");
        }
    }

    private static void CheckRevocationCustodyAndRecipeUnlock(string root)
    {
        string slot = Path.Combine(root, "queues-custody.sim");
        var mf = Manifest("w-q-custody");
        using var s = EngineSession.Connect(mf, slot);
        s.BindActor(new("hk-1", "tech-1", "engineer", Affiliations: ["ops"]));

        s.DefineCapability(new("c-0", 0, "precision"));
        s.DefineCapability(new("c-1", 0, "advanced-alloy", Prerequisites: ["precision"]));
        s.SetCapabilityGrant(new("g-0", 0, "gr-prec", "affiliation", "ops", "precision", true));

        s.DefineFacility(new("f-main", 0, "line-1", "fabricator", ConcurrencySlots: 1, MaxQueueDepth: 8, BaseRateBps: 10_000,
            AffiliationId: "ops", SiteId: "yard-1", ActorId: "tech-1"));
        s.DefineFacility(new("f-res", 0, "lab-1", "research", ConcurrencySlots: 1, MaxQueueDepth: 4, BaseRateBps: 10_000,
            AffiliationId: "ops", SiteId: "yard-1", ActorId: "tech-1"));

        s.DefineQueueRecipe(new("r-part", 0, "gear", "fabricator", WorkRequired: 10, RequiredCapabilities: ["precision"]));
        s.DefineQueueRecipe(new("r-unlock", 0, "unlock-alloy", "research", WorkRequired: 6,
            RequiredCapabilities: ["precision"], GrantsCapabilityId: "advanced-alloy", GrantsScope: "affiliation"));
        s.DefineQueueRecipe(new("r-adv", 0, "adv-gear", "fabricator", WorkRequired: 4, RequiredCapabilities: ["advanced-alloy"]));

        s.EnqueueFacilityItem(new("e-1", 0, "it-run", "line-1", "gear", Priority: 100));
        s.EnqueueFacilityItem(new("e-2", 0, "it-wait", "line-1", "gear", Priority: 50));

        // Advance halfway to tick 5, then revoke precision
        s.AdvanceQueues(new("a-5", 5));
        s.SetCapabilityGrant(new("g-rev", 5, "gr-prec", "affiliation", "ops", "precision", false, Reason: "auditHold"));

        var st5 = s.QueueStatus(new(FacilityId: "line-1"));
        Require(st5.Items.Single(i => i.ItemId == "it-run").Status == "running",
            "Revoking capability wrongly aborted in-flight running custody!");
        Require(st5.Items.Single(i => i.ItemId == "it-wait").Status == "suspended",
            "Queued waiting item was not suspended on capability revocation.");

        // Advance to 10: it-run completes under custody while it-wait remains suspended
        s.AdvanceQueues(new("a-10", 10));
        Require(s.QueueStatus(new(ItemId: "it-run", IncludeTerminal: true)).Items.Single().Status == "completed",
            "In-flight item failed to finish after capability revocation.");
        Require(s.QueueStatus(new(ItemId: "it-wait")).Items.Single().Status == "suspended",
            "Suspended item started despite missing capability.");

        // Restore precision at tick 12 -> it-wait resumes and runs, plus enqueue r-unlock & locked adv-gear (with RequireCapabilitiesOnEnqueue: false)
        s.SetCapabilityGrant(new("g-rest", 12, "gr-prec", "affiliation", "ops", "precision", true));
        Require(s.QueueStatus(new(ItemId: "it-wait")).Items.Single().Status == "running",
            "Restored capability failed to resume & dispatch waiting item.");

        s.EnqueueFacilityItem(new("e-unl", 12, "it-research", "lab-1", "unlock-alloy", Priority: 100));
        // Enqueue adv-gear after it-wait finishes (or with RequireCapabilitiesOnEnqueue=false)
        s.EnqueueFacilityItem(new("e-adv", 12, "it-adv", "line-1", "adv-gear", Priority: 40, RequireCapabilitiesOnEnqueue: false));

        // lab-1 finishes unlock-alloy at 12+6 = 18; line-1 finishes it-wait at 12+10 = 22 and then immediately starts/finishes it-adv by 26!
        var advJump = s.AdvanceQueues(new("a-jump", 30));
        Require(advJump.Transitions.Any(t => t.Kind == "capabilityGranted" && t.CapabilityId == "advanced-alloy" && t.Tick == 18),
            "Expected mid-advance capabilityGranted at tick 18.");
        var advDone = s.QueueStatus(new(ItemId: "it-adv", IncludeTerminal: true)).Items.Single();
        Require(advDone.Status == "completed" && advDone.CompletedTick == 26,
            $"Downstream unlocked item completed at {advDone.CompletedTick}, expected 26.");
    }

    private static void CheckRatesSparseVsDenseAndWakeups(string root)
    {
        // Sparse vs dense parity across multiple rate scopes & expiries in plain and br2
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string sSparse = Path.Combine(root, $"q-sd-sparse-{tag}.sim");
            string sDense = Path.Combine(root, $"q-sd-dense-{tag}.sim");
            var mf = Manifest($"w-q-sd-{tag}", encoding: enc);

            void SetupWorld(EngineSession s)
            {
                s.BindActor(new("hk-w", "w-1", "craft", Affiliations: ["team-1"]));
                s.DefineCapability(new("c-1", 0, "base-cap"));
                s.SetCapabilityGrant(new("g-1", 0, "gr-1", "global", null, "base-cap", true));
                s.DefineFacility(new("f-1", 0, "fac-1", "mill", ConcurrencySlots: 2, MaxQueueDepth: 8, BaseRateBps: 10_000,
                    AffiliationId: "team-1", SiteId: "site-1", RegionId: "reg-1", ActorId: "w-1"));
                s.DefineQueueRecipe(new("r-1", 0, "rec-a", "mill", WorkRequired: 100, RequiredCapabilities: ["base-cap"]));
                s.SetFacilityRate(new("m-1", 0, "mod-region", "region", "reg-1", FacilityKind: "mill", RateMultiplierBps: 15_000, UntilTick: 12));
                s.SetFacilityRate(new("m-2", 0, "mod-fac", "facility", "fac-1", RateMultiplierBps: 20_000, UntilTick: 25));
                s.EnqueueFacilityItem(new("q-1", 0, "it-1", "fac-1", "rec-a", Quantity: 1, Priority: 50, EscrowOverride: [new("ore", 10)]));
                s.EnqueueFacilityItem(new("q-2", 0, "it-2", "fac-1", "rec-a", Quantity: 2, Priority: 40));
            }

            using (var sp = EngineSession.Connect(mf, sSparse))
            {
                SetupWorld(sp);
                sp.AdvanceQueues(new("adv-50", 50));
                sp.Save();
            }
            using (var dn = EngineSession.Connect(mf, sDense))
            {
                SetupWorld(dn);
                for (long t = 1; t <= 49; t++)
                    dn.AdvanceQueues(new($"adv-step-{t}", t));
                // Match final eventId at 50? Wait: EventId affects Digest! Check status & recentTransitions identity, and check replay parity with same final event sequence on equal events!
                dn.AdvanceQueues(new("adv-50", 50));
                dn.Save();
            }

            using var rSp = EngineSession.Connect(mf, sSparse);
            using var rDn = EngineSession.Connect(mf, sDense);
            var stSp = rSp.QueueStatus(new(IncludeTerminal: true, IncludeHistory: true));
            var stDn = rDn.QueueStatus(new(IncludeTerminal: true, IncludeHistory: true));
            Require(stSp.Tick == 50 && stDn.Tick == 50, "Ticks diverged between sparse and dense.");
            Require(stSp.TransitionSequence == stDn.TransitionSequence, "TransitionSequence diverged.");
            Require(JsonSerializer.Serialize(stSp.Items, EngineSession.Json) == JsonSerializer.Serialize(stDn.Items, EngineSession.Json),
                "Item progress/completion diverged between sparse and dense jumps!");
            Require(JsonSerializer.Serialize(stSp.RecentTransitions, EngineSession.Json) == JsonSerializer.Serialize(stDn.RecentTransitions, EngineSession.Json),
                "Transitions diverged between sparse and dense jumps!");
        }

        // Exact Wakeups + 0 Spurious Wakeups + DeltaFeed
        string slotWake = Path.Combine(root, "queues-wake.sim");
        var mfWake = Manifest("w-q-wake", ["behavior"], ["opportunities", "actionOutcomes"]);
        using var sw = EngineSession.Connect(mfWake, slotWake);
        sw.BeginDeltaFeed(new DeltaFeedOptions(64, Categories: ["queues"]));
        sw.DefineNeed(new("focus", 100, 1, 2));
        sw.DefineResource(new("cell", 100));
        sw.DefineAction(new("charge", 1, "cell", 1, 2, [new("focus", 20)]));
        sw.SupplyTarget(new("pad-1", "cell", 10, 1));
        sw.SetupAutonomy(new([new("site-watch", [], ["pad-1"]), new("site-idle", [], [])], Execution: "host"));
        sw.BindActor(new("hk-w", "planner-1", "planner", Affiliations: ["blue"]));
        sw.BindActor(new("hk-i", "planner-idle", "planner", Affiliations: ["blue"]));
        sw.AddNeed(new("planner-1", "focus", 95));
        sw.AddNeed(new("planner-idle", "focus", 95));
        sw.EnrollActor(new("planner-1", "site-watch", Threshold: 50));
        sw.EnrollActor(new("planner-idle", "site-idle", Threshold: 50));

        sw.DefineCapability(new("wc-1", 0, "cap-alpha"));
        sw.DefineFacility(new("wf-1", 0, "bay-watch", "foundry", BaseRateBps: 10_000, AffiliationId: "blue", SiteId: "site-watch", ActorId: "planner-1"));
        sw.DefineFacility(new("wf-paused", 0, "bay-paused", "foundry", BaseRateBps: 10_000, Paused: true, AffiliationId: "blue", SiteId: "site-idle", ActorId: "planner-idle"));

        // Put both actors into bounded sleep (ComputeSleepDelay cap = 16 -> Due = 16)
        long bWake = 0;
        AdvanceUntilActorDone(sw, 1, ref bWake);
        long dueBeforeWatch = sw.ReadAutonomy(new("planner-1")).Actor!.Due;
        long dueBeforeIdle = sw.ReadAutonomy(new("planner-idle")).Actor!.Due;
        Require(dueBeforeWatch > 10 && dueBeforeIdle > 10, "Actors not sleeping before queue no-ops.");

        // Spurious wakeup guard:
        // Spurious wakeup guard ([LOW-2]): creating paused/disabled facility or unlocking capability on paused facility wakes 0 actors
        sw.DefineCapability(new("wc-p", 2, "cap-paused-only"));
        sw.DefineFacility(new("wf-p2", 2, "bay-paused2", "foundry", BaseRateBps: 10_000, Paused: true, AffiliationId: "blue", SiteId: "site-idle", ActorId: "planner-idle",
            RequiredCapabilities: ["cap-paused-only"]));
        sw.DefineFacility(new("wf-dis", 2, "bay-disabled", "foundry", BaseRateBps: 10_000, Enabled: false, AffiliationId: "blue", SiteId: "site-idle", ActorId: "planner-idle"));
        sw.SetCapabilityGrant(new("wg-p", 2, "gr-p-only", "global", null, "cap-paused-only", true));

        // 1) SetFacilityRate targeting wrong FacilityKind ("nursery" != "foundry") or 10_000 bps or paused bay
        sw.SetFacilityRate(new("wm-noop1", 2, "m-other-kind", "global", null, FacilityKind: "nursery", RateMultiplierBps: 20_000));
        sw.SetFacilityRate(new("wm-noop2", 2, "m-unity", "facility", "bay-watch", RateMultiplierBps: 10_000));
        // 2) DefineFacility tag-only update on bay-watch
        sw.DefineFacility(new("wf-tag", 2, "bay-watch", "foundry", BaseRateBps: 10_000, AffiliationId: "blue", SiteId: "site-watch", ActorId: "planner-1", Tags: ["clean-room"]));
        // 3) DefineQueueRecipe on paused facility kind where recipe is locked -> should NOT wake bay-paused!
        sw.DefineQueueRecipe(new("wr-locked", 2, "rec-locked", "foundry", WorkRequired: 10, RequiredCapabilities: ["cap-alpha"]));

        Require(sw.ReadAutonomy(new("planner-1")).Actor!.Due == dueBeforeWatch,
            $"Spurious wakeup on planner-1: was {dueBeforeWatch}, now {sw.ReadAutonomy(new("planner-1")).Actor!.Due}");
        Require(sw.ReadAutonomy(new("planner-idle")).Actor!.Due == dueBeforeIdle,
            $"Spurious wakeup on planner-idle: was {dueBeforeIdle}, now {sw.ReadAutonomy(new("planner-idle")).Actor!.Due}");

        // Relevant grant unlock on actor planner-1 SHOULD wake planner-1, leaving planner-idle asleep!
        sw.SetCapabilityGrant(new("wg-wake", 3, "gr-watch-only", "actor", "planner-1", "cap-alpha", true));
        Require(sw.ReadAutonomy(new("planner-1")).Actor!.Due == 3,
            $"Grant unlock failed to wake planner-1: due={sw.ReadAutonomy(new("planner-1")).Actor!.Due}");
        Require(sw.ReadAutonomy(new("planner-idle")).Actor!.Due == dueBeforeIdle,
            "Unrelated idle actor woke on actor-scoped grant.");

        // Redundant second grant when cap-alpha is already unlocked at site-watch/planner-1 -> should NOT wake!
        AdvanceUntilActorDone(sw, 4, ref bWake);
        long dueAfterStep4 = sw.ReadAutonomy(new("planner-1")).Actor!.Due;
        Require(dueAfterStep4 > 10, "planner-1 didn't return to sleep.");
        sw.SetCapabilityGrant(new("wg-dup", 5, "gr-watch-dup", "facility", "bay-watch", "cap-alpha", true));
        Require(sw.ReadAutonomy(new("planner-1")).Actor!.Due == dueAfterStep4,
            "Redundant capability grant caused spurious wakeup.");

        // Enqueue item -> starts immediately and emits DeltaFeed "itemStarted" and wakes planner-1!
        sw.EnqueueFacilityItem(new("we-1", 6, "it-wake", "bay-watch", "rec-locked"));
        var deltas = sw.PollDeltas().Entries;
        Require(deltas.Any(d => d.Category == "queues" && d.Kind == "itemStarted" && d.SubjectId == "it-wake" && d.ReferenceId == "bay-watch"),
            "DeltaFeed missing queues itemStarted transition.");

        // Sibling idle facility wakeup on recipe-grant unlock ([LOW-1])
        sw.DefineCapability(new("wc-sib", 6, "cap-sib-unlock"));
        sw.DefineQueueRecipe(new("wr-sib", 6, "rec-grants-sib", "foundry", WorkRequired: 4, GrantsCapabilityId: "cap-sib-unlock", GrantsScope: "affiliation"));
        sw.DefineFacility(new("wf-sib2", 6, "bay-sib2", "foundry", BaseRateBps: 10_000, AffiliationId: "blue", SiteId: "site-idle", ActorId: "planner-idle",
            RequiredCapabilities: ["cap-sib-unlock"]));
        sw.DefineFacility(new("wf-unl", 6, "bay-unl", "foundry", BaseRateBps: 10_000, AffiliationId: "blue", SiteId: "site-watch", ActorId: "planner-1"));
        AdvanceUntilActorDone(sw, 7, ref bWake);
        long dueSibBefore = sw.ReadAutonomy(new("planner-idle")).Actor!.Due;
        Require(dueSibBefore > 10, "planner-idle should be asleep before sibling unlock.");
        sw.EnqueueFacilityItem(new("we-sib2", 7, "it-sib-unl2", "bay-unl", "rec-grants-sib"));
        sw.AdvanceQueues(new("wa-sib", 12));
        Require(sw.ReadAutonomy(new("planner-idle")).Actor!.Due == 12,
            $"Sibling facility bay-sib2 did not wake planner-idle on recipe unlock: due={sw.ReadAutonomy(new("planner-idle")).Actor!.Due}");
    }

    private static void CheckParkingRolloverForkAndInnerTamper(string root)
    {
        // Fork isolation + Park/unpark + Modifiers rollover + Flapping advance cache pruning + Tamper
        string slot = Path.Combine(root, "queues-park-rollover.sim");
        var mfFull = Manifest("w-q-roll", encoding: "br2");
        var mfParked = Manifest("w-q-roll", encoding: "br2", includeQueues: false);

        using (var s = EngineSession.Connect(mfFull, slot))
        {
            s.BindActor(new("hk-1", "a-1", "unit"));
            s.DefineCapability(new("c-1", 0, "cap-x"));
            s.SetCapabilityGrant(new("g-1", 0, "gr-x", "global", null, "cap-x", true));
            s.DefineFacility(new("f-1", 0, "fac-x", "printer", ConcurrencySlots: 2, MaxQueueDepth: 32, BaseRateBps: 10_000, ActorId: "a-1"));
            s.DefineQueueRecipe(new("r-1", 0, "rec-x", "printer", WorkRequired: 10, RequiredCapabilities: ["cap-x"]));

            // 1) Rollover on rate modifiers (> 256 expired modifiers)
            for (int i = 0; i < 270; i++)
                s.SetFacilityRate(new($"rm-{i}", i + 1, $"m-{i}", "global", RateMultiplierBps: 10_000 + (i % 50), UntilTick: i + 2));

            // 2) Enqueue 2 fast 1-tick items per step so > 4_096 cached advance transitions accumulate across AdvanceQueues events
            s.DefineQueueRecipe(new("r-fast", 4_700, "rec-fast", "printer", WorkRequired: 1));
            for (int k = 0; k < 2_100; k++)
            {
                long tEnq = 4_701 + k * 2L;
                s.EnqueueFacilityItem(new($"ef-{k}-a", tEnq, $"it-f-{k}-a", "fac-x", "rec-fast"));
                s.EnqueueFacilityItem(new($"ef-{k}-b", tEnq, $"it-f-{k}-b", "fac-x", "rec-fast"));
                var ar = s.AdvanceQueues(new($"af-{k}", tEnq + 1));
                Require(ar.Applied && ar.Transitions.Count(t => t.Kind == "itemCompleted") == 2, "Expected fast completions in AdvanceQueues.");
            }
            // Earliest cached AdvanceQueues event ("af-0") should now have been pruned from transition cache while still replaying Applied=false!
            var prunedReplay = s.AdvanceQueues(new("af-0", 4_702));
            Require(!prunedReplay.Applied && prunedReplay.TransitionsPruned && prunedReplay.Transitions.Length == 0,
                "Expected oldest cached advance transition array to be pruned under 4096 budget.");

            long beforeForkTick = s.QueueStatus().Tick;
            // Fork lookahead must not leak into parent
            var fk = s.OpenFork(new ForkOptions(MaxOperations: 8, MaxTickAdvance: 20));
            var fkSess = s.RequireFork(fk.ForkId);
            fkSess.EnqueueFacilityItem(new("ef-fork", beforeForkTick + 5, "it-fork-only", "fac-x", "rec-fast"));
            fkSess.AdvanceQueues(new("af-fork", beforeForkTick + 6));
            s.CloseFork(fk.ForkId);
            Require(s.QueueStatus(new(ItemId: "it-fork-only", IncludeTerminal: true)).Items.Length == 0 && s.QueueStatus().Tick == beforeForkTick,
                "Fork queue mutation leaked into parent session.");

            s.Save();
        }

        long expectedTick = 4_701 + 2_099 * 2L + 1;
        // Park & Unpark
        using (var sPark = EngineSession.Connect(mfFull, slot))
        {
            sPark.Configure(mfParked);
            Reject<InvalidOperationException>(() => sPark.AdvanceQueues(new("parked-call", expectedTick + 5)), "disabled");
            sPark.Save();
        }
        using (var sUnpark = EngineSession.Connect(mfParked, slot))
        {
            sUnpark.Configure(mfFull);
            var st = sUnpark.QueueStatus(new(IncludeHistory: true));
            Require(st.Tick == expectedTick && st.RateModifiers.Length <= 256,
                "Unparked queues lost tick or exceeded MaxRateModifiers.");
        }

        // Save size stayed bounded under flapping + rollover
        long saveBytes = new FileInfo(slot).Length;
        Require(saveBytes < 4 * 1024 * 1024, $"Flapping save bloated unexpectedly: {saveBytes} bytes.");

        // Reopen test after rollover + MaxGrants eviction collision regression ([HIGH-1])
        string maxGrantSlot = Path.Combine(root, "queues-maxgrants.sim");
        var mfMaxG = Manifest("w-q-maxg", encoding: "br2");
        using (var smg = EngineSession.Connect(mfMaxG, maxGrantSlot))
        {
            smg.BindActor(new("hk-m", "am-1", "tech"));
            smg.DefineCapability(new("mc-a", 0, "cap-ma"));
            smg.DefineCapability(new("mc-b", 0, "cap-mb"));
            smg.DefineFacility(new("mf-1", 0, "fac-m", "lab", BaseRateBps: 10_000, ActorId: "am-1"));
            smg.DefineQueueRecipe(new("mr-u", 0, "rec-mu", "lab", WorkRequired: 5, GrantsCapabilityId: "cap-mb", GrantsScope: "global"));
            for (int gi = 0; gi < 4_095; gi++)
                smg.SetCapabilityGrant(new($"mg-{gi}", 0, $"perm-{gi}", "global", null, "cap-ma", true));
            smg.SetCapabilityGrant(new("mg-exp", 0, "exp-0", "global", null, "cap-ma", true, UntilTick: 3));
            smg.EnqueueFacilityItem(new("me-1", 3, "it-mu", "fac-m", "rec-mu"));

            // At tick 8 it-mu finishes & evicts exp-0 to store unlock/global/0:/cap-mb (4096 grants total, 0 evictable left!).
            // Calling SetCapabilityGrant on exp-0 at tick 10 must roll back cleanly instead of writing 4097 grants or advancing clock!
            Reject<InvalidOperationException>(() =>
                smg.SetCapabilityGrant(new("mg-fail", 10, "exp-0", "global", null, "cap-ma", true, UntilTick: 20)), "The limit 'capabilityGrants' is reached: 4096.");
            Require(smg.QueueStatus().Tick == 3, $"Failed MaxGrants SetCapabilityGrant mutated clock to {smg.QueueStatus().Tick}.");

            // Now advance cleanly to 8; count stays 4096
            smg.AdvanceQueues(new("ma-8", 8));
            Require(smg.QueueStatus().Grants.Length <= 4_096, "Grant count exceeded MaxGrants.");
            smg.Save();
        }
        using (var reopenedMaxG = EngineSession.Connect(mfMaxG, maxGrantSlot))
        {
            Require(reopenedMaxG.EvaluateCapabilities().UnlockedCapabilities.Contains("cap-mb"),
                "Expected recipe grant preserved at MaxGrants capacity.");
        }

        // Case B: 4094 perm grants + exp-0 (until 3) + exp-1 (until 4): unlock enqueued at 3 evicts exp-0 at 8, then updating exp-0 at 10 evicts exp-1 keeping 4096 total!
        string maxGrantSlot2 = Path.Combine(root, "queues-maxgrants2.sim");
        using (var smg2 = EngineSession.Connect(mfMaxG, maxGrantSlot2))
        {
            smg2.BindActor(new("hk-m", "am-1", "tech"));
            smg2.DefineCapability(new("mc-a", 0, "cap-ma"));
            smg2.DefineCapability(new("mc-b", 0, "cap-mb"));
            smg2.DefineFacility(new("mf-1", 0, "fac-m", "lab", BaseRateBps: 10_000, ActorId: "am-1"));
            smg2.DefineQueueRecipe(new("mr-u", 0, "rec-mu", "lab", WorkRequired: 5, GrantsCapabilityId: "cap-mb", GrantsScope: "global"));
            for (int gi = 0; gi < 4_094; gi++)
                smg2.SetCapabilityGrant(new($"mg-{gi}", 0, $"perm-{gi}", "global", null, "cap-ma", true));
            smg2.SetCapabilityGrant(new("mg-e0", 0, "exp-0", "global", null, "cap-ma", true, UntilTick: 3));
            smg2.SetCapabilityGrant(new("mg-e1", 0, "exp-1", "global", null, "cap-ma", true, UntilTick: 4));
            smg2.EnqueueFacilityItem(new("me-1", 3, "it-mu", "fac-m", "rec-mu"));
            Require(smg2.SetCapabilityGrant(new("mg-readd", 10, "exp-0", "global", null, "cap-ma", true, UntilTick: 20)),
                "Updating evicted exp-0 when exp-1 can be evicted failed.");
            Require(smg2.QueueStatus().Grants.Length == 4_096, $"Expected 4096 grants, got {smg2.QueueStatus().Grants.Length}");
            smg2.Save();
        }
        using (var reopenedMaxG2 = EngineSession.Connect(mfMaxG, maxGrantSlot2))
        {
            Require(reopenedMaxG2.EvaluateCapabilities().UnlockedCapabilities.Contains("cap-mb"),
                "Expected MaxGrants Case B reopen to keep cap-mb unlocked.");
        }

        string plainSlot = Path.Combine(root, "queues-tamper.sim");
        var mfPlain = Manifest("w-q-tamper");
        using (var stp = EngineSession.Connect(mfPlain, plainSlot))
        {
            stp.BindActor(new("hk-t", "at-1", "tech"));
            stp.DefineCapability(new("c1", 0, "c-a"));
            stp.DefineCapability(new("c2", 0, "c-b", Prerequisites: ["c-a"]));
            stp.SetCapabilityGrant(new("g1", 0, "gr-a", "global", null, "c-a", true));
            stp.SetCapabilityGrant(new("g2", 0, "gr-b", "global", null, "c-b", true));
            stp.DefineFacility(new("f1", 0, "fac-t", "forge", BaseRateBps: 10_000, ActorId: "at-1"));
            stp.DefineQueueRecipe(new("r1", 0, "rec-t", "forge", WorkRequired: 10, RequiredCapabilities: ["c-b"], EscrowCosts: [new("iron", 50)], CancelRefundBps: 5000));
            stp.EnqueueFacilityItem(new("e1", 0, "it-t1", "fac-t", "rec-t"));
            stp.EnqueueFacilityItem(new("e2", 0, "it-t2", "fac-t", "rec-t"));
            stp.AdvanceQueues(new("a1", 5));
            stp.ManageQueueItem(new("m1", 5, "it-t2", "cancel"));
            stp.AdvanceQueues(new("a2", 10));
            stp.Save();
        }

        // 1) Corrupted inner digest (without recompute)
        TamperAndExpectReject(mfPlain, plainSlot, r =>
        {
            r["queues"]!["tick"] = 11;
        }, recomputeInnerDigest: false, contains: "digest mismatch");

        // 2) Cycle in capability prerequisites (recomputing inner digest)
        TamperAndExpectReject(mfPlain, plainSlot, r =>
        {
            var caps = r["queues"]!["capabilities"]!.AsArray();
            caps[0]!["prerequisites"] = new JsonArray("c-b");
        }, recomputeInnerDigest: true, contains: "Cyclic");

        // 3) Escrow conservation mismatch on completed item
        TamperAndExpectReject(mfPlain, plainSlot, r =>
        {
            var its = r["queues"]!["items"]!.AsArray();
            var completed = its.First(i => i!["status"]!.GetValue<string>() == "completed")!;
            completed["escrow"]![0]!["refunded"] = 1;
        }, recomputeInnerDigest: true, contains: "Escrow conservation");

        // 4) Escrow amount exceeding MaxEscrowAmount * 10_000L
        TamperAndExpectReject(mfPlain, plainSlot, r =>
        {
            var its = r["queues"]!["items"]!.AsArray();
            its[0]!["escrow"]![0]!["escrowed"] = 20_000_000_000_000L;
            its[0]!["escrow"]![0]!["consumed"] = 20_000_000_000_000L;
        }, recomputeInnerDigest: true, contains: "escrow");

        // 5) Non-terminal workProgressBps >= workRequiredBps
        TamperAndExpectReject(mfPlain, plainSlot, r =>
        {
            var its = r["queues"]!["items"]!.AsArray();
            var target = its[0]!.AsObject();
            target["status"] = "running";
            target["completedTick"] = null;
            target["refundBpsApplied"] = null;
            target["escrow"]![0]!["consumed"] = 0;
            target["workProgressBps"] = target["workRequiredBps"]!.GetValue<long>();
        }, recomputeInnerDigest: true, contains: "queue item");

        // 6) Unknown actor in facility
        TamperAndExpectReject(mfPlain, plainSlot, r =>
        {
            r["queues"]!["facilities"]![0]!["actorId"] = "ghost-actor";
        }, recomputeInnerDigest: true, contains: "facility");

        // 7) Cached advance transition budget > 4096
        TamperAndExpectReject(mfPlain, plainSlot, r =>
        {
            var ev = r["queues"]!["events"]!.AsArray().Last(e => e!["kind"]!.GetValue<string>() == "advance")!;
            var evs = r["queues"]!["events"]!.AsArray();
            for (int k = 0; k < 2_050; k++)
            {
                var dupEv = ev.DeepClone().AsObject();
                dupEv["eventId"] = $"z-{k:D4}";
                dupEv["advanceResult"]!["transitions"] = new JsonArray(
                    new JsonObject
                    {
                        ["sequence"] = 1,
                        ["tick"] = 10,
                        ["kind"] = "itemCompleted",
                        ["facilityId"] = "fac-t"
                    },
                    new JsonObject
                    {
                        ["sequence"] = 2,
                        ["tick"] = 10,
                        ["kind"] = "itemCompleted",
                        ["facilityId"] = "fac-t"
                    });
                evs.Add(dupEv);
            }
        }, recomputeInnerDigest: true, contains: "budget");

        // 8) Pruned advance event ordered AFTER retained advance event
        TamperAndExpectReject(mfPlain, plainSlot, r =>
        {
            var evs = r["queues"]!["events"]!.AsArray();
            evs.Add(new JsonObject
            {
                ["eventId"] = "z-pruned-after",
                ["tick"] = 10,
                ["kind"] = "advance",
                ["requestHash"] = "abc",
                ["advanceResult"] = new JsonObject
                {
                    ["applied"] = true,
                    ["tick"] = 10,
                    ["transitions"] = new JsonArray(),
                    ["transitionsPruned"] = true
                }
            });
        }, recomputeInnerDigest: true, contains: "budget");
    }

    private static void CheckDeltaPreservationAndAtomicGrantExhaustion(string root)
    {
        // 1) Over 1,024 completions in a single AdvanceQueues call still publish every delta to DeltaFeed
        string slotDelta = Path.Combine(root, "queues-delta-preserve.sim");
        var mfDelta = Manifest("w-q-delta");
        using (var sd = EngineSession.Connect(mfDelta, slotDelta))
        {
            sd.BeginDeltaFeed(new DeltaFeedOptions(4096, Categories: ["queues"]));
            sd.BindActor(new("hk-d", "worker-d", "unit"));
            sd.DefineQueueRecipe(new("rd-1", 0, "rec-d", "fab", WorkRequired: 1));
            for (int f = 0; f < 17; f++)
            {
                sd.DefineFacility(new($"dfd-{f:D2}", 0, $"fac-d-{f:D2}", "fab",
                    ConcurrencySlots: 64, MaxQueueDepth: 64, BaseRateBps: 10_000, ActorId: "worker-d"));
                for (int k = 0; k < 64; k++)
                    sd.EnqueueFacilityItem(new($"eqd-{f:D2}-{k:D2}", 0, $"it-d-{f:D2}-{k:D2}", $"fac-d-{f:D2}", "rec-d"));
            }
            var startBatch = sd.PollDeltas(new(SinceCursor: 0, Limit: 4_096));
            Require(!startBatch.Truncated && !startBatch.GapDetected &&
                    startBatch.Entries.Count(e => e.Category == "queues" && e.Kind == "itemStarted") == 1_088,
                $"Expected 1,088 itemStarted deltas, got {startBatch.Entries.Count(e => e.Category == "queues" && e.Kind == "itemStarted")}.");

            var adv = sd.AdvanceQueues(new("adv-delta-all", 1));
            Require(adv.Applied && adv.TransitionsPruned && adv.Transitions.Length == 1_024,
                $"Expected pruned advance response (1024), got len={adv.Transitions.Length}, pruned={adv.TransitionsPruned}.");
            var endBatch = sd.PollDeltas(new(SinceCursor: startBatch.NextCursor, Limit: 4_096));
            int completedDeltas = endBatch.Entries.Count(e => e.Category == "queues" && e.Kind == "itemCompleted");
            Require(!endBatch.Truncated && !endBatch.GapDetected && completedDeltas == 1_088,
                $"DeltaFeed dropped queue completions! Expected 1,088, got {completedDeltas}.");
            Require(sd.QueueStatus(new(IncludeHistory: true)).RecentTransitions.Length == 1_024,
                "Expected recentTransitions bounded at 1,024.");
            sd.Save();
        }
        using (var sdRe = EngineSession.Connect(mfDelta, slotDelta))
        {
            var advRe = sdRe.AdvanceQueues(new("adv-delta-all", 1));
            Require(!advRe.Applied && advRe.TransitionsPruned && advRe.Transitions.Length == 1_024,
                "Pruned advance replay after Save/Open failed parity.");
        }

        // 1b) 4,095 grants + 1 pending unlocking item + new manual SetCapabilityGrant advancing across completion rolls back atomically
        string slotEdge = Path.Combine(root, "queues-grant-edge.sim");
        var mfEdge = Manifest("w-q-edge");
        using (var se = EngineSession.Connect(mfEdge, slotEdge))
        {
            se.BindActor(new("hk-e", "worker-e", "unit"));
            se.DefineCapability(new("ce-p", 0, "cap-p"));
            se.DefineCapability(new("ce-u", 0, "cap-u"));
            se.DefineFacility(new("fe-1", 0, "fac-e", "forge", BaseRateBps: 10_000, ActorId: "worker-e"));
            se.DefineQueueRecipe(new("re-u", 0, "rec-eu", "forge", WorkRequired: 3, GrantsCapabilityId: "cap-u", GrantsScope: "facility"));
            for (int i = 0; i < 4_095; i++)
                se.SetCapabilityGrant(new($"ge-{i}", 0, $"ge-{i:D4}", "global", null, "cap-p", true));
            LimitProbe.Room(se, "capabilityGrants", 1);
            se.EnqueueFacilityItem(new("ee-u", 0, "it-eu", "fac-e", "rec-eu"));
            LimitProbe.Room(se, "capabilityGrants", 0);
            Reject<InvalidOperationException>(() => se.SetCapabilityGrant(new("ge-over", 5, "ge-over", "global", null, "cap-p", true)),
                "The limit 'capabilityGrants' is reached: 4096.");
            Require(se.QueueStatus().Tick == 0 && se.QueueStatus().Items.Single().Status == "running" &&
                    se.QueueStatus().Grants.Length == 4_095,
                "Failed SetCapabilityGrant (4095 + pending unlocker) did not roll back atomically.");
        }

        // 2) Grant-budget reservation: open unlockers reserve distinct (scope, scopeId, capId) slots across enqueue, setCapabilityGrant, defineFacility, defineQueueRecipe, timed expiry, and checkpoint restore
        var mfExh = Manifest("w-q-exh");
        string slotFull = Path.Combine(root, "queues-grant-upfront-full.sim");
        using (var srFull = EngineSession.Connect(mfExh, slotFull))
        {
            srFull.BeginDeltaFeed(new DeltaFeedOptions(256, Categories: ["queues"]));
            srFull.BindActor(new("hk-rf", "worker-r", "unit"));
            srFull.DefineCapability(new("cr-perm", 0, "cap-perm"));
            srFull.DefineCapability(new("cr-u1", 0, "cap-u1"));
            srFull.DefineFacility(new("fr-unl", 0, "fac-unl", "forge", BaseRateBps: 10_000, ActorId: "worker-r"));
            srFull.DefineQueueRecipe(new("rr-u1", 0, "rec-u1", "forge", WorkRequired: 5,
                EscrowCosts: [new("ore", 20)], GrantsCapabilityId: "cap-u1", GrantsScope: "facility"));
            for (int i = 0; i < 4_096; i++)
                srFull.SetCapabilityGrant(new($"gp-{i}", 0, $"g-{i:D4}", "global", null, "cap-perm", true));
            long curFull = srFull.DeltaFeedStatus().LatestCursor;
            Reject<InvalidOperationException>(() =>
                srFull.EnqueueFacilityItem(new("en-blocked", 0, "it-blocked", "fac-unl", "rec-u1")),
                "The limit 'capabilityGrants' is reached: 4096.");
            Require(srFull.QueueStatus().Items.Length == 0 && srFull.DeltaFeedStatus().LatestCursor == curFull,
                "Failed upfront grant-full EnqueueFacilityItem mutated state or emitted deltas.");
        }

        string slotExh = Path.Combine(root, "queues-grant-exhaustion.sim");
        using (var sr = EngineSession.Connect(mfExh, slotExh))
        {
            sr.BeginDeltaFeed(new DeltaFeedOptions(256, Categories: ["queues"]));
            sr.BindActor(new("hk-r", "worker-r", "unit"));
            sr.DefineCapability(new("cr-perm", 0, "cap-perm"));
            sr.DefineCapability(new("cr-u1", 0, "cap-u1"));
            sr.DefineCapability(new("cr-u2", 0, "cap-u2"));
            sr.DefineFacility(new("fr-norm", 0, "fac-norm", "forge",
                ConcurrencySlots: 4, MaxQueueDepth: 8, BaseRateBps: 10_000, ActorId: "worker-r"));
            sr.DefineFacility(new("fr-unl", 0, "fac-unl", "forge",
                ConcurrencySlots: 4, MaxQueueDepth: 8, BaseRateBps: 10_000, ActorId: "worker-r"));
            sr.DefineFacility(new("fr-unl2", 0, "fac-unl2", "forge",
                ConcurrencySlots: 4, MaxQueueDepth: 8, BaseRateBps: 10_000, ActorId: "worker-r"));
            sr.DefineQueueRecipe(new("rr-norm", 0, "rec-norm", "forge", WorkRequired: 2, EscrowCosts: [new("ore", 10)]));
            sr.DefineQueueRecipe(new("rr-u1", 0, "rec-u1", "forge", WorkRequired: 2,
                EscrowCosts: [new("ore", 20)], GrantsCapabilityId: "cap-u1", GrantsScope: "facility"));
            sr.DefineQueueRecipe(new("rr-u2", 0, "rec-u2", "forge", WorkRequired: 5,
                EscrowCosts: [new("ore", 30)], GrantsCapabilityId: "cap-u2", GrantsScope: "facility"));

            for (int i = 0; i < 4_095; i++)
                sr.SetCapabilityGrant(new($"gp-{i}", 0, $"g-{i:D4}", "global", null, "cap-perm", true));

            sr.EnqueueFacilityItem(new("en-norm", 0, "it-norm", "fac-norm", "rec-norm"));
            sr.EnqueueFacilityItem(new("en-u1", 0, "it-u1", "fac-unl", "rec-u1"));
            // Duplicate pending unlock for the same (facility, fac-unl, cap-u1) shares the 1 reserved slot
            sr.EnqueueFacilityItem(new("en-u1-dup", 0, "it-u1-dup", "fac-unl", "rec-u1"));
            long seqBeforeFail = sr.QueueStatus().TransitionSequence;
            long deltaCursorBefore = sr.DeltaFeedStatus().LatestCursor;

            LimitProbe.Room(sr, "capabilityGrants", 0);
            // Distinct pending unlock it-u2 exceeds remaining budget -> refused upfront at tick 0 AND rolled back across tick jump 2
            Reject<InvalidOperationException>(() =>
                sr.EnqueueFacilityItem(new("en-u2-0", 0, "it-u2", "fac-unl2", "rec-u2")),
                "The limit 'capabilityGrants' is reached: 4096.");
            Reject<InvalidOperationException>(() =>
                sr.EnqueueFacilityItem(new("en-u2-2", 2, "it-u2", "fac-unl2", "rec-u2")),
                "The limit 'capabilityGrants' is reached: 4096.");

            // SetCapabilityGrant cannot steal the last slot reserved by pending it-u1
            Reject<InvalidOperationException>(() =>
                sr.SetCapabilityGrant(new("gp-steal", 0, "g-steal", "global", null, "cap-perm", true)),
                "The limit 'capabilityGrants' is reached: 4096.");

            // DefineQueueRecipe cannot turn open it-norm into an extra pending unlocker past budget
            Reject<InvalidOperationException>(() =>
                sr.DefineQueueRecipe(new("rr-morph", 0, "rec-norm", "forge", WorkRequired: 2,
                    EscrowCosts: [new("ore", 10)], GrantsCapabilityId: "cap-u2", GrantsScope: "facility")),
                "The limit 'capabilityGrants' is reached: 4096.");

            var stAfterFail = sr.QueueStatus(new(IncludeHistory: true));
            Require(stAfterFail.Tick == 0 && stAfterFail.TransitionSequence == seqBeforeFail &&
                    stAfterFail.Items.Length == 3 && stAfterFail.Grants.Length == 4_095 &&
                    stAfterFail.Items.Single(i => i.ItemId == "it-u1").Status == "running" &&
                    stAfterFail.Recipes.Single(r => r.RecipeId == "rec-norm").GrantsCapabilityId == null &&
                    !sr.EvaluateCapabilities(new(FacilityId: "fac-unl")).UnlockedCapabilities.Contains("cap-u1") &&
                    sr.DeltaFeedStatus().LatestCursor == deltaCursorBefore,
                "Failed grant-budget refusals mutated state or emitted deltas.");

            // Revoke g-0000 at tick 0 to free one slot -> it-u2 enqueues cleanly, then re-granting g-0000 is refused atomically
            Require(sr.SetCapabilityGrant(new("gp-rev", 0, "g-0000", "global", null, "cap-perm", false)),
                "Revoking existing grant failed.");
            LimitProbe.Room(sr, "capabilityGrants", 1);
            Require(sr.EnqueueFacilityItem(new("en-u2", 0, "it-u2", "fac-unl2", "rec-u2")),
                "Expected it-u2 enqueue to succeed once g-0000 became evictable.");
            LimitProbe.Room(sr, "capabilityGrants", 0);
            Reject<InvalidOperationException>(() =>
                sr.SetCapabilityGrant(new("gp-regrant", 0, "g-0000", "global", null, "cap-perm", true)),
                "The limit 'capabilityGrants' is reached: 4096.");
            Require(sr.QueueStatus(new(IncludeInactive: true)).Grants.Single(g => g.GrantId == "g-0000").Granted == false,
                "Failed re-grant did not roll back g-0000 atomically.");

            var advOk = sr.AdvanceQueues(new("adv-ok", 5));
            Require(advOk.Applied && advOk.Tick == 5, "Expected AdvanceQueues to succeed with reserved grant budget.");
            var stOk = sr.QueueStatus(new(IncludeTerminal: true));
            Require(stOk.Grants.Length == 4_096 &&
                    stOk.Items.Single(i => i.ItemId == "it-norm").Status == "completed" &&
                    stOk.Items.Single(i => i.ItemId == "it-u1").Status == "completed" &&
                    stOk.Items.Single(i => i.ItemId == "it-u1-dup").Status == "completed" &&
                    stOk.Items.Single(i => i.ItemId == "it-u2").Status == "completed" &&
                    sr.EvaluateCapabilities(new(FacilityId: "fac-unl")).UnlockedCapabilities.Contains("cap-u1") &&
                    sr.EvaluateCapabilities(new(FacilityId: "fac-unl2")).UnlockedCapabilities.Contains("cap-u2"),
                "Expected completed items and deduplicated cap-u1/cap-u2 grants after evicting g-0000.");
            sr.Save();
        }

        using (var reopened = EngineSession.Connect(mfExh, slotExh))
        {
            var stRe = reopened.QueueStatus(new(IncludeTerminal: true));
            Require(stRe.Tick == 5 && stRe.Grants.Length == 4_096 &&
                    reopened.EvaluateCapabilities(new(FacilityId: "fac-unl")).UnlockedCapabilities.Contains("cap-u1") &&
                    reopened.EvaluateCapabilities(new(FacilityId: "fac-unl2")).UnlockedCapabilities.Contains("cap-u2"),
                "Reopen after folded grant eviction failed parity.");
        }

        // Active timed grant filling slot 4,096 blocks pending unlocker until its UntilTick is reached
        string slotTimed = Path.Combine(root, "queues-grant-timed-budget.sim");
        using (var st = EngineSession.Connect(mfExh, slotTimed))
        {
            st.DefineCapability(new("ct-p", 0, "cap-p"));
            st.DefineCapability(new("ct-u", 0, "cap-u"));
            st.DefineFacility(new("ft-1", 0, "fac-t1", "lab"));
            st.DefineQueueRecipe(new("rt-u", 0, "rec-tu", "lab", 2, GrantsCapabilityId: "cap-u", GrantsScope: "facility"));
            for (int i = 0; i < 4_095; i++)
                st.SetCapabilityGrant(new($"gt-{i}", 0, $"gt-{i:D4}", "global", null, "cap-p", true));
            st.SetCapabilityGrant(new("gt-exp", 0, "gt-timed", "global", null, "cap-p", true, UntilTick: 10));
            LimitProbe.Room(st, "capabilityGrants", 0);
            Reject<InvalidOperationException>(() =>
                st.EnqueueFacilityItem(new("et-early", 0, "it-tu", "fac-t1", "rec-tu")),
                "The limit 'capabilityGrants' is reached: 4096.");
            Require(st.EnqueueFacilityItem(new("et-at10", 10, "it-tu", "fac-t1", "rec-tu")),
                "Expected enqueue to succeed at UntilTick=10 when timed grant becomes evictable for tick 11+.");
            var advTimed = st.AdvanceQueues(new("adv-15", 15));
            Require(advTimed.Applied && st.QueueStatus().Grants.Length == 4_096 &&
                    !st.QueueStatus().Grants.Any(g => g.GrantId == "gt-timed") &&
                    st.EvaluateCapabilities(new(FacilityId: "fac-t1")).UnlockedCapabilities.Contains("cap-u"),
                "Timed grant eviction during post-expiry unlocker completion failed.");
        }

        // Tamper test: checkpoint exceeding grant budget (4,096 permanent grants + open unlocker) is rejected on restore
        string slotTamperBudget = Path.Combine(root, "queues-grant-tamper-budget.sim");
        using (var sb = EngineSession.Connect(mfExh, slotTamperBudget))
        {
            sb.DefineCapability(new("cb-p", 0, "cap-p"));
            sb.DefineCapability(new("cb-u", 0, "cap-u"));
            sb.DefineFacility(new("fb-1", 0, "fac-b1", "lab"));
            sb.DefineQueueRecipe(new("rb-u", 0, "rec-bu", "lab", 2, GrantsCapabilityId: "cap-u", GrantsScope: "facility"));
            for (int i = 0; i < 4_095; i++)
                sb.SetCapabilityGrant(new($"gb-{i}", 0, $"gb-{i:D4}", "global", null, "cap-p", true));
            sb.EnqueueFacilityItem(new("eb-1", 0, "it-bu", "fac-b1", "rec-bu"));
            sb.Save();
        }
        TamperAndExpectReject(mfExh, slotTamperBudget, r =>
        {
            var extra = r["queues"]!["grants"]![0]!.DeepClone()!.AsObject();
            extra["grantId"] = "gz-extra";
            r["queues"]!["grants"]!.AsArray().Add(extra);
        }, recomputeInnerDigest: true, contains: "grant capacity");

        // DefineFacility & DefineQueueRecipe ExceedsGrantBudget checks across req.Tick == Tick and req.Tick > Tick rollback
        string slotDefBudget = Path.Combine(root, "queues-grant-def-budget.sim");
        using (var sd = EngineSession.Connect(mfExh, slotDefBudget))
        {
            sd.DefineCapability(new("cd-p", 0, "cap-p"));
            sd.DefineCapability(new("cd-s", 0, "cap-s"));
            sd.DefineCapability(new("cd-u2", 0, "cap-u2"));
            sd.DefineFacility(new("fd-1", 0, "fac-s1", "lab", ConcurrencySlots: 3, SiteId: "site-1"));
            sd.DefineQueueRecipe(new("rd-s", 0, "rec-s", "lab", 5, GrantsCapabilityId: "cap-s", GrantsScope: "site"));
            sd.DefineQueueRecipe(new("rd-pre", 0, "rec-pre", "lab", 1));
            sd.DefineQueueRecipe(new("rd-open", 0, "rec-open", "lab", 5));
            for (int i = 0; i < 4_095; i++)
                sd.SetCapabilityGrant(new($"gd-{i}", 0, $"gd-{i:D4}", "global", null, "cap-p", true));
            sd.SetCapabilityGrant(new("gd-s1", 0, "gd-s1", "site", "site-1", "cap-s", true));
            // Same site-1 already permanently unlocked, so rec-s uses 0 extra grant budget
            sd.EnqueueFacilityItem(new("ed-s", 0, "it-s", "fac-s1", "rec-s"));
            LimitProbe.Room(sd, "capabilityGrants", 0);
            sd.EnqueueFacilityItem(new("ed-pre", 0, "it-pre", "fac-s1", "rec-pre"));
            sd.EnqueueFacilityItem(new("ed-open", 0, "it-open", "fac-s1", "rec-open"));

            Reject<InvalidOperationException>(() =>
                sd.DefineFacility(new("fd-swap0", 0, "fac-s1", "lab", ConcurrencySlots: 3, SiteId: "site-2")),
                "The limit 'capabilityGrants' is reached: 4096.");
            Reject<InvalidOperationException>(() =>
                sd.DefineFacility(new("fd-swap2", 2, "fac-s1", "lab", ConcurrencySlots: 3, SiteId: "site-2")),
                "The limit 'capabilityGrants' is reached: 4096.");
            Reject<InvalidOperationException>(() =>
                sd.DefineQueueRecipe(new("rd-morph2", 2, "rec-open", "lab", 5, GrantsCapabilityId: "cap-u2", GrantsScope: "site")),
                "The limit 'capabilityGrants' is reached: 4096.");

            var stSd = sd.QueueStatus();
            Require(stSd.Tick == 0 &&
                    stSd.Facilities.Single(f => f.FacilityId == "fac-s1").SiteId == "site-1" &&
                    stSd.Items.Single(i => i.ItemId == "it-pre").Status == "running" &&
                    stSd.Recipes.Single(r => r.RecipeId == "rec-open").GrantsCapabilityId == null,
                "Failed DefineFacility/DefineQueueRecipe grant-budget tick-jump rollback leaked state.");
        }
    }

    private static void CheckExpiryWakeupsForModifiersAndGrants(string root)
    {
        string slot = Path.Combine(root, "queues-expiry-wake.sim");
        var mf = Manifest("w-q-exp-wake", ["behavior"], ["opportunities", "actionOutcomes"]);
        using var s = EngineSession.Connect(mf, slot);
        s.DefineNeed(new("focus", 100, 1, 2));
        s.DefineResource(new("cell", 100));
        s.DefineAction(new("charge", 1, "cell", 1, 2, [new("focus", 20)]));
        s.SupplyTarget(new("pad-1", "cell", 10, 1));
        s.SetupAutonomy(new([new("site-watch", [], ["pad-1"]), new("site-idle", [], [])], Execution: "host"));
        s.BindActor(new("hk-w", "planner-1", "planner", Affiliations: ["blue"]));
        s.BindActor(new("hk-i", "planner-idle", "planner", Affiliations: ["blue"]));
        s.AddNeed(new("planner-1", "focus", 95));
        s.AddNeed(new("planner-idle", "focus", 95));
        s.EnrollActor(new("planner-1", "site-watch", Threshold: 50));
        s.EnrollActor(new("planner-idle", "site-idle", Threshold: 50));

        s.DefineFacility(new("f-m", 0, "fac-m", "foundry", BaseRateBps: 10_000, AffiliationId: "blue", SiteId: "site-watch", ActorId: "planner-1"));
        s.DefineFacility(new("f-mp", 0, "fac-mp", "foundry", BaseRateBps: 10_000, Paused: true, AffiliationId: "blue", SiteId: "site-idle", ActorId: "planner-idle"));
        s.SetFacilityRate(new("m-exp", 0, "mod-zero", "facility", "fac-m", RateMultiplierBps: 0, UntilTick: 5));
        s.SetFacilityRate(new("m-expp", 0, "mod-zero-p", "facility", "fac-mp", RateMultiplierBps: 0, UntilTick: 5));

        long bWake = 0;
        AdvanceUntilActorDone(s, 1, ref bWake);
        long dueIdleBefore = s.ReadAutonomy(new("planner-idle")).Actor!.Due;
        Require(s.ReadAutonomy(new("planner-1")).Actor!.Due > 10 && dueIdleBefore > 10,
            "Actors did not enter sleep before modifier expiry test.");

        // 1) Timed modifier expiry at exact tick 5 on empty operational fac-m wakes planner-1; paused fac-mp does not wake planner-idle
        s.AdvanceQueues(new("adv-m5", 5));
        Require(s.ReadAutonomy(new("planner-1")).Actor!.Due == 5,
            $"Timed modifier expiry failed to wake planner-1 at tick 5: due={s.ReadAutonomy(new("planner-1")).Actor!.Due}");
        Require(s.ReadAutonomy(new("planner-idle")).Actor!.Due == dueIdleBefore,
            "Expired modifier on paused facility caused spurious wakeup.");

        // 2) Sparse advance past timed modifier expiry (UntilTick: 8 -> AdvanceQueues tick 10) wakes planner-1 at tick 10
        s.SetFacilityRate(new("m-exp2", 6, "mod-zero2", "facility", "fac-m", RateMultiplierBps: 0, UntilTick: 8));
        AdvanceUntilActorDone(s, 7, ref bWake);
        Require(s.ReadAutonomy(new("planner-1")).Actor!.Due > 12, "planner-1 did not sleep after tick 7.");
        s.AdvanceQueues(new("adv-m10", 10));
        Require(s.ReadAutonomy(new("planner-1")).Actor!.Due == 10,
            $"Sparse advance past timed modifier expiry failed to wake planner-1: due={s.ReadAutonomy(new("planner-1")).Actor!.Due}");

        // 3) Timed grant expiry on empty operational facility wakes planner-1
        s.DefineCapability(new("c-exp", 10, "cap-exp"));
        s.DefineFacility(new("f-cap", 10, "fac-cap", "foundry", BaseRateBps: 10_000, AffiliationId: "blue",
            SiteId: "site-watch", ActorId: "planner-1", RequiredCapabilities: ["cap-exp"]));
        s.SetCapabilityGrant(new("g-exp", 10, "gr-exp", "facility", "fac-cap", "cap-exp", true, UntilTick: 15));
        AdvanceUntilActorDone(s, 11, ref bWake);
        Require(s.ReadAutonomy(new("planner-1")).Actor!.Due > 18, "planner-1 did not sleep before timed grant expiry.");
        s.AdvanceQueues(new("adv-g16", 16));
        Require(s.ReadAutonomy(new("planner-1")).Actor!.Due == 16,
            $"Timed capability grant expiry failed to wake planner-1: due={s.ReadAutonomy(new("planner-1")).Actor!.Due}");

        // 4) Simultaneous actor-scoped expiries do not cross-poison wakeup evaluation
        s.DefineCapability(new("c-actor-only", 16, "cap-actor-only"));
        s.SetCapabilityGrant(new("g-a1-t", 16, "gr-a1-exp", "actor", "planner-1", "cap-actor-only", true, UntilTick: 21));
        s.SetCapabilityGrant(new("g-a2-t", 16, "gr-a2-exp", "actor", "planner-idle", "cap-actor-only", true, UntilTick: 21));
        s.SetCapabilityGrant(new("g-a2-perm", 16, "gr-a2-perm", "actor", "planner-idle", "cap-actor-only", true));
        AdvanceUntilActorDone(s, 17, ref bWake);
        long dueIdleMultiBefore = s.ReadAutonomy(new("planner-idle")).Actor!.Due;
        Require(s.ReadAutonomy(new("planner-1")).Actor!.Due > 24 && dueIdleMultiBefore > 24,
            "Actors did not sleep before simultaneous actor expiry test.");
        s.AdvanceQueues(new("adv-g22", 22));
        Require(s.ReadAutonomy(new("planner-1")).Actor!.Due == 22,
            $"Simultaneous actor grant expiry missed waking planner-1: due={s.ReadAutonomy(new("planner-1")).Actor!.Due}");
        Require(s.ReadAutonomy(new("planner-idle")).Actor!.Due == dueIdleMultiBefore,
            "Simultaneous actor grant expiry spuriously woke planner-idle despite backup grant.");
    }

    private static void CheckClaudeReviewFindings(string root)
    {
        // #1 Long recipe ID (249..256 chars) saves and reopens cleanly in plain and br2
        foreach (string? enc in new string?[] { null, "br2" })
        {
            foreach (int len in new[] { 249, 250, 256 })
            {
                string slot = Path.Combine(root, $"q-longrec-{enc ?? "plain"}-{len}.sim");
                var mf = Manifest($"w-lr-{len}", encoding: enc);
                string rid = new('r', len);
                using (var s = EngineSession.Connect(mf, slot))
                {
                    s.DefineCapability(new("c", 0, "cap-long"));
                    s.DefineFacility(new("f", 0, "fac-long", "lab"));
                    s.DefineQueueRecipe(new("r", 0, rid, "lab", WorkRequired: 1, GrantsCapabilityId: "cap-long", GrantsScope: "global"));
                    s.EnqueueFacilityItem(new("e", 0, "it-long", "fac-long", rid));
                    s.AdvanceQueues(new("a", 2));
                    Require(s.EvaluateCapabilities().UnlockedCapabilities.Contains("cap-long"),
                        $"Long recipe {len} did not unlock capability.");
                    var gr = s.QueueStatus().Grants.Single();
                    Require(gr.Reason != null && gr.Reason.StartsWith("recipe:", StringComparison.Ordinal) && gr.Reason.Length <= 256,
                        $"Invalid long recipe unlock reason length ({gr.Reason?.Length}).");
                    s.Save();
                }
                using (var re = EngineSession.Connect(mf, slot))
                {
                    Require(re.EvaluateCapabilities().UnlockedCapabilities.Contains("cap-long"),
                        $"Reopen failed for recipe length {len}.");
                }
            }
        }

        // #2 Permanent unlock deduplication + re-grant after host revocation
        {
            string slot = Path.Combine(root, "q-dedup.sim");
            var mf = Manifest("w-dedup", encoding: "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.DefineCapability(new("cb", 0, "badge"));
            s.DefineCapability(new("cw", 0, "wings"));
            s.DefineCapability(new("cf", 0, "fac-badge"));
            for (int f = 0; f < 16; f++)
                s.DefineFacility(new($"f-{f}", 0, $"fac-{f}", "lab", ConcurrencySlots: 64, MaxQueueDepth: 256));
            s.DefineQueueRecipe(new("rb", 0, "train", "lab", 1, GrantsCapabilityId: "badge", GrantsScope: "global"));
            s.DefineQueueRecipe(new("rw", 0, "fly", "lab", 1, GrantsCapabilityId: "wings", GrantsScope: "global"));
            s.DefineQueueRecipe(new("rf", 0, "badge-f", "lab", 1, GrantsCapabilityId: "fac-badge", GrantsScope: "facility"));

            for (int i = 0; i < 4_096; i++)
                s.EnqueueFacilityItem(new($"et-{i}", 0, $"t-{i}", $"fac-{i % 16}", "train"));
            s.AdvanceQueues(new("at-10", 10));
            Require(s.QueueStatus().Grants.Length == 1,
                $"Expected 1 deduplicated global grant after 4,096 runs, got {s.QueueStatus().Grants.Length}.");

            s.EnqueueFacilityItem(new("ef-1", 10, "fly-1", "fac-0", "fly"));
            s.EnqueueFacilityItem(new("el-0", 10, "loc-0", "fac-0", "badge-f"));
            s.EnqueueFacilityItem(new("el-1", 10, "loc-1", "fac-1", "badge-f"));
            s.AdvanceQueues(new("at-20", 20));
            Require(s.QueueStatus().Grants.Length == 4 &&
                    s.EvaluateCapabilities(new(FacilityId: "fac-0")).UnlockedCapabilities.Order().SequenceEqual(["badge", "fac-badge", "wings"]) &&
                    !s.EvaluateCapabilities(new(FacilityId: "fac-2")).UnlockedCapabilities.Contains("fac-badge"),
                "Unexpected scoped grant deduplication state.");

            // Revoke global 'wings' grant -> re-running 'fly' grants again
            string wingsGrantId = s.QueueStatus().Grants.Single(g => g.CapabilityId == "wings").GrantId;
            s.SetCapabilityGrant(new("rev-w", 20, wingsGrantId, "global", null, "wings", false));
            Require(!s.EvaluateCapabilities().UnlockedCapabilities.Contains("wings"), "Expected wings locked after revocation.");
            s.EnqueueFacilityItem(new("ef-2", 20, "fly-2", "fac-0", "fly"));
            s.AdvanceQueues(new("at-22", 22));
            Require(s.EvaluateCapabilities().UnlockedCapabilities.Contains("wings"),
                "Re-running fly after permanent grant revocation did not restore wings.");
        }

        // #3 Facility & recipe rollover + Save/Reopen parity + inner tamper + full-live refusal
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string slot = Path.Combine(root, $"q-rollover-facrec-{enc ?? "plain"}.sim");
            var mf = Manifest($"w-fr-{enc ?? "plain"}", encoding: enc);
            int ev = 0;
            string Ev() => $"efr-{ev++}";
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineCapability(new(Ev(), 0, "cap-fr"));
                s.DefineQueueRecipe(new(Ev(), 0, "rec-live", "barracks", 1));
                s.DefineFacility(new(Ev(), 0, "fac-0000", "barracks"));
                s.SetCapabilityGrant(new(Ev(), 0, "gr-f0", "facility", "fac-0000", "cap-fr", true));
                s.SetFacilityRate(new(Ev(), 0, "mod-f0", "facility", "fac-0000", RateMultiplierBps: 15_000));
                s.EnqueueFacilityItem(new(Ev(), 0, "it-f0", "fac-0000", "rec-live"));
                s.AdvanceQueues(new(Ev(), 1));
                s.DefineFacility(new(Ev(), 1, "fac-0000", "barracks", Enabled: false));

                for (int i = 1; i < 1_024; i++)
                    s.DefineFacility(new(Ev(), 2, $"fac-{i:D4}", "barracks", Enabled: i > 120));

                // Define 100 more facilities past 1,024 while disabling older ones -> deterministic rollover
                long curTick = 3;
                for (int i = 1_024; i < 1_124; i++)
                {
                    s.DefineFacility(new(Ev(), curTick, $"fac-{i:D4}", "barracks"));
                    s.DefineFacility(new(Ev(), curTick, $"fac-{i:D4}", "barracks", Enabled: false));
                    curTick++;
                }

                // Cascade removed fac-0000's finished item, facility grant, and modifier cleanly;
                // pre-eviction transitions retain original FacilityKind even after fac-0000 is recreated with a new kind (#LOW-1)
                var st = s.QueueStatus(new(IncludeInactive: true, IncludeTerminal: true));
                Require(st.Facilities.Length == 1_024 &&
                        !st.Facilities.Any(f => f.FacilityId == "fac-0000") &&
                        !st.Items.Any(i => i.ItemId == "it-f0") &&
                        !st.Grants.Any(g => g.GrantId == "gr-f0") &&
                        !st.RateModifiers.Any(m => m.ModifierId == "mod-f0"),
                    "Facility rollover failed to evict oldest disabled facility or cascade-remove its artifacts.");
                Require(s.QueueStatus(new(FacilityKind: "barracks", IncludeHistory: true)).RecentTransitions.Any(t => t.ItemId == "it-f0"),
                    "Evicted facility transitions dropped from FacilityKind filter.");
                s.DefineFacility(new(Ev(), curTick, "fac-0000", "foundry", Enabled: true));
                Require(s.QueueStatus(new(FacilityKind: "barracks", IncludeHistory: true)).RecentTransitions.Any(t => t.ItemId == "it-f0") &&
                        !s.QueueStatus(new(FacilityKind: "foundry", IncludeHistory: true)).RecentTransitions.Any(t => t.ItemId == "it-f0"),
                    "Recreating evicted facilityId with a new FacilityKind misattributed historical transitions.");

                // Enable all 1,024 facilities -> sparse & dense attempts at 1,025th refuse cleanly with zero mutation
                foreach (var f in s.QueueStatus(new(IncludeInactive: true)).Facilities)
                    if (!f.Enabled) s.DefineFacility(new(Ev(), curTick, f.FacilityId, f.FacilityKind, Enabled: true));
                Reject<InvalidOperationException>(() =>
                    s.DefineFacility(new(Ev(), curTick + 5, "fac-overflow", "barracks")),
                    "The limit 'facilities' is reached: 1024.");
                Require(s.QueueStatus().Tick == curTick && s.QueueStatus().Facilities.Length == 1_024,
                    "Failed overflow DefineFacility mutated clock or count.");

                // Recipe rollover: 1,024 recipes (oldest with finished item), then 100 more inactive recipes
                s.DefineQueueRecipe(new(Ev(), curTick, "rec-0001", "barracks", 1));
                s.EnqueueFacilityItem(new(Ev(), curTick, "it-r1", "fac-1000", "rec-0001"));
                s.AdvanceQueues(new(Ev(), curTick + 1));
                s.DefineQueueRecipe(new(Ev(), curTick + 1, "rec-0001", "barracks", 1, Active: false));
                for (int i = 2; i < 1_024; i++)
                    s.DefineQueueRecipe(new(Ev(), curTick + 2, $"rec-{i:D4}", "barracks", 1, Active: false));
                curTick += 3;
                for (int i = 1_024; i < 1_124; i++)
                {
                    s.DefineQueueRecipe(new(Ev(), curTick, $"rec-{i:D4}", "barracks", 1, Active: false));
                    curTick++;
                }
                var stRec = s.QueueStatus(new(IncludeInactive: true, IncludeTerminal: true));
                Require(stRec.Recipes.Length == 1_024 &&
                        !stRec.Recipes.Any(r => r.RecipeId == "rec-0001") &&
                        !stRec.Items.Any(i => i.ItemId == "it-r1"),
                    "Recipe rollover failed to evict oldest inactive recipe or its finished items.");

                // Activate all 1,024 recipes -> overflow refuses atomically
                foreach (var r in stRec.Recipes)
                    if (!r.Active) s.DefineQueueRecipe(new(Ev(), curTick, r.RecipeId, "barracks", 1, Active: true));
                Reject<InvalidOperationException>(() =>
                    s.DefineQueueRecipe(new(Ev(), curTick + 5, "rec-overflow", "barracks", 1)),
                    "The limit 'queueRecipes' is reached: 1024.");
                Require(s.QueueStatus().Tick == curTick && s.QueueStatus().Recipes.Length == 1_024,
                    "Failed overflow DefineQueueRecipe mutated state.");

                s.Save();
            }
            using (var re = EngineSession.Connect(mf, slot))
            {
                var stRe = re.QueueStatus(new(IncludeInactive: true, IncludeTerminal: true));
                Require(stRe.Facilities.Length == 1_024 && stRe.Recipes.Length == 1_024,
                    "Reopen after facility & recipe rollover failed parity.");
            }
            TamperAndExpectReject(mf, slot, r =>
            {
                r["queues"]!["foldedFacilities"] = -1;
            }, recomputeInnerDigest: true, contains: "header or counts");
            TamperAndExpectReject(mf, slot, r =>
            {
                r["queues"]!["facilities"]!.AsArray().RemoveAt(0);
            }, recomputeInnerDigest: true, contains: "header or counts");
            TamperAndExpectReject(mf, slot, r =>
            {
                r["queues"]!["recipes"]!.AsArray().RemoveAt(0);
            }, recomputeInnerDigest: true, contains: "header or counts");
        }

        // #4 Facility capture (transfer after finished items; finished items keep original affiliation; sparse transfer works)
        {
            string slot = Path.Combine(root, "q-capture.sim");
            var mf = Manifest("w-cap", encoding: "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("hk-r", "red-op", "unit", Affiliations: ["red"]));
            s.BindActor(new("hk-b", "blue-op", "unit", Affiliations: ["blue"]));
            s.DefineCapability(new("c-op", 0, "cap-op"));
            s.DefineFacility(new("f-cap", 0, "bldg-1", "foundry", AffiliationId: "red", ActorId: "red-op"));
            s.DefineFacility(new("f-sp", 0, "bldg-sparse", "foundry", AffiliationId: "red", ActorId: "red-op"));
            s.DefineQueueRecipe(new("r-cap", 0, "rec-unit", "foundry", 1));
            s.SetCapabilityGrant(new("g-timed", 0, "gr-temp", "facility", "bldg-1", "cap-op", true, UntilTick: 10));
            s.EnqueueFacilityItem(new("e-1", 0, "it-red", "bldg-1", "rec-unit"));
            s.AdvanceQueues(new("a-5", 5));

            // Still blocked at tick 5 by active timed facility grant (untilTick 10)
            Reject<ArgumentException>(() =>
                s.DefineFacility(new("f-early", 5, "bldg-1", "foundry", AffiliationId: "blue", ActorId: "blue-op")),
                "open facility items or active facility grants");

            // At tick 10 timed facility grant expired & zero open items -> blue takes over bldg-1!
            Require(s.DefineFacility(new("f-take1", 10, "bldg-1", "foundry", AffiliationId: "blue", ActorId: "blue-op")),
                "Facility capture failed after items finished and facility grant expired.");

            // Sparse takeover without prior AdvanceQueues on bldg-sparse
            s.EnqueueFacilityItem(new("e-sp", 10, "it-red-sp", "bldg-sparse", "rec-unit"));
            Require(s.DefineFacility(new("f-take2", 20, "bldg-sparse", "foundry", AffiliationId: "blue", ActorId: "blue-op")),
                "Sparse facility capture failed.");

            var redSt = s.QueueStatus(new(AffiliationId: "red", IncludeTerminal: true, IncludeHistory: true));
            var blueSt = s.QueueStatus(new(AffiliationId: "blue", IncludeTerminal: true, IncludeHistory: true));
            Require(redSt.Facilities.Length == 0 && blueSt.Facilities.Length == 2,
                "Captured facilities should appear under blue POV only.");
            Require(redSt.Items.Select(i => i.ItemId).Order().SequenceEqual(["it-red", "it-red-sp"]) &&
                    blueSt.Items.Length == 0,
                "Finished items must remain visible to red only and not leak to blue.");
            Require(redSt.RecentTransitions.Any(t => t.ItemId == "it-red" && t.Kind == "itemCompleted") &&
                    !blueSt.RecentTransitions.Any(t => t.ItemId == "it-red"),
                "Pre-capture transitions must remain visible to red only.");
        }

        // #5 DeltaFeed delivers all 2,000 completions in AdvanceQueues AND EnqueueFacilityItem clock jump
        foreach (bool viaAdvance in new[] { true, false })
        {
            string slot = Path.Combine(root, $"q-jump2k-{viaAdvance}.sim");
            var mf = Manifest($"w-j2k-{viaAdvance}");
            using var s = EngineSession.Connect(mf, slot);
            s.BeginDeltaFeed(new DeltaFeedOptions(65_536, Categories: ["queues"]));
            s.DefineQueueRecipe(new("r", 0, "rec-2k", "lab", 1));
            for (int f = 0; f < 32; f++)
                s.DefineFacility(new($"f-{f}", 0, $"fac-{f}", "lab", ConcurrencySlots: 64, MaxQueueDepth: 128));
            for (int i = 0; i < 2_000; i++)
                s.EnqueueFacilityItem(new($"e-{i}", 0, $"it-{i}", $"fac-{i % 32}", "rec-2k"));

            if (viaAdvance)
            {
                var adv = s.AdvanceQueues(new("adv-2k", 100));
                Require(adv.TransitionsPruned && adv.Transitions.Length == 1_024,
                    "Expected AdvanceQueues result truncated to 1,024 transitions.");
            }
            else
            {
                s.EnqueueFacilityItem(new("e-jump", 100, "it-extra", "fac-0", "rec-2k"));
            }

            int totalDone = 0;
            bool gap = false;
            long cursor = 0;
            while (true)
            {
                var batch = s.PollDeltas(new(SinceCursor: cursor, Limit: 512));
                totalDone += batch.Entries.Count(e => e.Kind == "itemCompleted");
                gap |= batch.GapDetected;
                cursor = batch.NextCursor;
                if (!batch.Truncated) break;
            }
            Require(!gap && totalDone == 2_000 && s.QueueStatus(new(IncludeHistory: true)).RecentTransitions.Length == 1_024,
                $"Expected 2,000 DeltaFeed completions (got {totalDone}, gap={gap}).");
        }

        // #6 & #9 ManageQueueItem + AdvanceQueues with 20 facilities and 8,000 finished items
        {
            string slot = Path.Combine(root, "q-scale8k.sim");
            var mf = Manifest("w-s8k");
            using var s = EngineSession.Connect(mf, slot);
            s.DefineQueueRecipe(new("r1", 0, "rec-fast", "fab", 1));
            s.DefineQueueRecipe(new("r10", 0, "rec-slow", "fab", 10, CancelRefundBps: 5_000));
            for (int f = 0; f < 20; f++)
                s.DefineFacility(new($"f-{f}", 0, $"fac-{f:D2}", "fab", ConcurrencySlots: 64, MaxQueueDepth: 256));
            long tick = 0;
            for (int batchIdx = 0; batchIdx < 4; batchIdx++)
            {
                for (int i = 0; i < 2_000; i++)
                    s.EnqueueFacilityItem(new($"ef-{batchIdx}-{i}", tick, $"done-{batchIdx}-{i}", $"fac-{i % 20:D2}", "rec-fast"));
                tick += 5;
                s.AdvanceQueues(new($"af-{batchIdx}", tick));
            }
            s.EnqueueFacilityItem(new("el-1", tick, "live-1", "fac-00", "rec-slow"));
            // Advance by 5 ticks (cannot complete 10-tick item) then cancel cleanly
            Require(s.ManageQueueItem(new("mc-1", tick + 5, "live-1", "cancel")),
                "Cancel across tick jump with 8,000 finished items failed.");
            s.EnqueueFacilityItem(new("el-2", tick + 5, "live-2", "fac-00", "rec-slow"));
            // Cancel at tick + 15 where live-2 finishes -> must throw and roll back cleanly!
            Reject<ArgumentException>(() =>
                s.ManageQueueItem(new("mc-fail", tick + 15, "live-2", "cancel")),
                "terminal status");
            Require(s.QueueStatus().Tick == tick + 5 && s.QueueStatus().Items.Single(i => i.ItemId == "live-2").Status == "running",
                "Failed ManageQueueItem did not roll back atomically.");
        }

        // #7 Scoped unlock without target rejected at enqueue and protected on facility/recipe updates
        {
            string slot = Path.Combine(root, "q-scope-target.sim");
            var mf = Manifest("w-sc");
            using var s = EngineSession.Connect(mf, slot);
            s.DefineCapability(new("c", 0, "cap-sc"));
            s.DefineFacility(new("f-n", 0, "fac-neut", "lab"));
            foreach (string scope in new[] { "actor", "site", "affiliation" })
            {
                s.DefineQueueRecipe(new($"rs-{scope}", 0, $"rec-{scope}", "lab", 1,
                    GrantsCapabilityId: "cap-sc", GrantsScope: scope, EscrowCosts: [new("ore", 5)]));
                Reject<ArgumentException>(() =>
                    s.EnqueueFacilityItem(new($"es-{scope}", 0, $"it-{scope}", "fac-neut", $"rec-{scope}")),
                    "no target");
            }
            Require(s.QueueStatus().Items.Length == 0 && s.QueueStatus().Grants.Length == 0,
                "Rejected targetless unlock enqueue left items or grants.");

            s.DefineFacility(new("f-s", 0, "fac-site", "lab", SiteId: "site-1"));
            s.EnqueueFacilityItem(new("es-ok", 0, "it-site-ok", "fac-site", "rec-site"));
            Reject<ArgumentException>(() =>
                s.DefineFacility(new("f-s-drop", 0, "fac-site", "lab", SiteId: null)),
                "open unlocking queue item");

            s.DefineQueueRecipe(new("r-neut", 0, "rec-f-ok", "lab", 1, GrantsCapabilityId: "cap-sc", GrantsScope: "facility"));
            s.EnqueueFacilityItem(new("en-f", 0, "it-f-ok", "fac-neut", "rec-f-ok"));
            Reject<ArgumentException>(() =>
                s.DefineQueueRecipe(new("r-neut-bad", 0, "rec-f-ok", "lab", 1, GrantsCapabilityId: "cap-sc", GrantsScope: "site")),
                "unavailable on an open item's facility");
        }

        // #8 ScopeId + CapabilityId containing '/' do not collide, and reused item IDs / matching host grant IDs preserve prior unlocks
        {
            string slot = Path.Combine(root, "q-slash-id.sim");
            var mf = Manifest("w-slash");
            using var s = EngineSession.Connect(mf, slot);
            s.DefineCapability(new("c1", 0, "c"));
            s.DefineCapability(new("c2", 0, "b/c"));
            s.DefineFacility(new("f1", 0, "a/b", "lab", ConcurrencySlots: 2));
            s.DefineFacility(new("f2", 0, "a", "lab", ConcurrencySlots: 2));
            s.DefineQueueRecipe(new("r1", 0, "r1", "lab", 1, GrantsCapabilityId: "c", GrantsScope: "facility"));
            s.DefineQueueRecipe(new("r2", 0, "r2", "lab", 2, GrantsCapabilityId: "b/c", GrantsScope: "facility"));
            s.EnqueueFacilityItem(new("e1", 0, "same-item", "a/b", "r1"));
            s.EnqueueFacilityItem(new("e2", 0, "same-item-2", "a", "r2"));
            s.AdvanceQueues(new("adv", 2));
            Require(s.EvaluateCapabilities(new(FacilityId: "a/b")).UnlockedCapabilities.Contains("c") &&
                    s.EvaluateCapabilities(new(FacilityId: "a")).UnlockedCapabilities.Contains("b/c") &&
                    s.QueueStatus().Grants.Length == 2,
                "Slash grant ID collision dropped capability.");
        }

        // Claude R3 MEDIUM (item rollover + recipe rollover): reusing a rolled-over itemId never overwrites another facility's unlock grant
        foreach (bool viaItemRollover in new[] { false, true })
        {
            string slot = Path.Combine(root, $"q-reuse-item-id-{viaItemRollover}.sim");
            var mf = Manifest($"w-reuse-{viaItemRollover}", encoding: "br2");
            long t = 0;
            int ev = 0;
            string Ev() => $"eu-{ev++}";
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineCapability(new(Ev(), 0, "badge"));
                s.DefineFacility(new(Ev(), 0, "f0", "lab", ConcurrencySlots: 4, MaxQueueDepth: 256));
                s.DefineFacility(new(Ev(), 0, "f1", "lab", ConcurrencySlots: 4, MaxQueueDepth: 256));
                s.DefineQueueRecipe(new(Ev(), 0, "train", "lab", 1, GrantsCapabilityId: "badge", GrantsScope: "facility"));

                if (viaItemRollover)
                {
                    for (int f = 0; f < 32; f++)
                        s.DefineFacility(new(Ev(), 0, $"m{f}", "mill", ConcurrencySlots: 64, MaxQueueDepth: 256));
                    s.DefineQueueRecipe(new(Ev(), 0, "grind", "mill", 1));
                    s.EnqueueFacilityItem(new(Ev(), 0, "train-1", "f0", "train"));
                    t = 5;
                    s.AdvanceQueues(new(Ev(), t));

                    int n = 0;
                    while (n < 8_300)
                    {
                        for (int k = 0; k < 4_000 && n < 8_300; k++, n++)
                            s.EnqueueFacilityItem(new(Ev(), t, $"x{n}", $"m{n % 32}", "grind"));
                        t += 10;
                        s.AdvanceQueues(new(Ev(), t));
                    }
                }
                else
                {
                    // Cascade-drop train-1's terminal record via recipe rollover past 1,024 recipes
                    s.DefineQueueRecipe(new(Ev(), 0, "r-temp", "lab", 1, GrantsCapabilityId: "badge", GrantsScope: "facility"));
                    s.EnqueueFacilityItem(new(Ev(), 0, "train-1", "f0", "r-temp"));
                    t = 2;
                    s.AdvanceQueues(new(Ev(), t));
                    s.DefineQueueRecipe(new(Ev(), t, "r-temp", "lab", 1, GrantsCapabilityId: "badge", GrantsScope: "facility", Active: false));
                    t++;
                    for (int r = 0; r < 1_024; r++)
                    {
                        s.DefineQueueRecipe(new(Ev(), t, $"pad-{r:D4}", "lab", 1, Active: false));
                        t++;
                    }
                    Require(!s.QueueStatus(new(IncludeTerminal: true)).Items.Any(i => i.ItemId == "train-1"),
                        "Setup: expected train-1 to roll out via recipe eviction.");
                }

                s.EnqueueFacilityItem(new(Ev(), t, "train-1", "f1", "train"));
                t += 5;
                s.AdvanceQueues(new(Ev(), t));
                Require(s.EvaluateCapabilities(new(FacilityId: "f0")).UnlockedCapabilities.Contains("badge") &&
                        s.EvaluateCapabilities(new(FacilityId: "f1")).UnlockedCapabilities.Contains("badge"),
                    $"Reused itemId overwrote f0's badge unlock (viaItemRollover={viaItemRollover}).");
                s.Save();
            }
            using (var re = EngineSession.Connect(mf, slot))
            {
                Require(re.EvaluateCapabilities(new(FacilityId: "f0")).UnlockedCapabilities.Contains("badge") &&
                        re.EvaluateCapabilities(new(FacilityId: "f1")).UnlockedCapabilities.Contains("badge"),
                    $"Reused itemId unlock retention failed reopen parity (viaItemRollover={viaItemRollover}).");
            }
        }

        // Host grant ID matching deterministic unlock ID for a different scope/capability is preserved without overwrite
        {
            string slot = Path.Combine(root, "q-host-grant-collision.sim");
            var mf = Manifest("w-host-col", encoding: "br2");
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineCapability(new("cp", 0, "cap-p"));
                s.DefineCapability(new("cb", 0, "badge"));
                s.DefineCapability(new("co", 0, "cap-other"));
                s.DefineFacility(new("ff", 0, "f0", "lab"));
                s.DefineQueueRecipe(new("rr", 0, "train", "lab", 1, GrantsCapabilityId: "badge", GrantsScope: "facility"));
                for (int i = 0; i < 4_094; i++)
                    s.SetCapabilityGrant(new($"gp-{i}", 0, $"gp-{i:D4}", "global", null, "cap-p", true));
                // Host grant occupying the exact base unlock ID for a different scope & capability
                s.SetCapabilityGrant(new("gh", 0, "unlock/facility/2:f0/badge", "global", null, "cap-other", true));
                s.EnqueueFacilityItem(new("et", 0, "train-1", "f0", "train"));
                s.AdvanceQueues(new("adv", 2));
                var st = s.QueueStatus();
                var hostGrant = st.Grants.Single(g => g.GrantId == "unlock/facility/2:f0/badge");
                Require(st.Grants.Length == 4_096 &&
                        hostGrant.Scope == "global" && hostGrant.CapabilityId == "cap-other" &&
                        st.Grants.Any(g => g.GrantId == "unlock/facility/2:f0/badge#1" && g.Scope == "facility" && g.ScopeId == "f0" && g.CapabilityId == "badge") &&
                        s.EvaluateCapabilities(new(FacilityId: "f0")).UnlockedCapabilities.Contains("badge") &&
                        s.EvaluateCapabilities().UnlockedCapabilities.Contains("cap-other"),
                    "Unlock grant overwrote unrelated host grant or failed #1 disambiguation.");
                s.Save();
            }
            using (var re = EngineSession.Connect(mf, slot))
            {
                Require(re.EvaluateCapabilities(new(FacilityId: "f0")).UnlockedCapabilities.Contains("badge") &&
                        re.EvaluateCapabilities().UnlockedCapabilities.Contains("cap-other"),
                    "Disambiguated unlock grant failed reopen parity.");
            }
        }

        // Challenger regression checks (45f14159 M1, M2, L1, L2, L3, L4)
        // C-M1: Neutral facility with affiliated operator isolates finished items & pre-capture transitions before and after capture
        {
            string slot = Path.Combine(root, "q-neut-capture-pov.sim");
            var mf = Manifest("w-neut-pov", encoding: "br2");
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("hk-a", "alpha-op", "unit", Affiliations: ["alpha"]));
                s.BindActor(new("hk-b", "beta-op", "unit", Affiliations: ["beta"]));
                s.BindActor(new("hk-ab", "dual-op", "unit", Affiliations: ["alpha", "beta"]));
                s.DefineFacility(new("fn", 0, "fac-nc", "foundry", AffiliationId: null, ActorId: "beta-op"));
                s.DefineQueueRecipe(new("rn", 0, "rec-nc", "foundry", 1));
                s.EnqueueFacilityItem(new("en1", 0, "it-no-owner", "fac-nc", "rec-nc"));
                s.EnqueueFacilityItem(new("en2", 0, "it-dual-owner", "fac-nc", "rec-nc", OwnerActorId: "dual-op"));
                s.AdvanceQueues(new("an", 2));

                // Before capture: alpha must see neither finished items nor transitions from beta-operated fac-nc
                var alphaPre = s.QueueStatus(new(AffiliationId: "alpha", IncludeTerminal: true, IncludeHistory: true));
                Require(alphaPre.Items.Length == 0 && alphaPre.RecentTransitions.Length == 0,
                    "Neutral beta-operated facility leaked finished items or transitions to alpha before capture.");

                // Alpha captures fac-nc at tick 5
                Require(s.DefineFacility(new("fcap", 5, "fac-nc", "foundry", AffiliationId: "alpha", ActorId: "alpha-op")),
                    "Neutral facility capture by alpha failed.");

                // After capture: alpha still sees neither old item nor old transition; beta retains both!
                var alphaPost = s.QueueStatus(new(AffiliationId: "alpha", IncludeTerminal: true, IncludeHistory: true));
                var betaPost = s.QueueStatus(new(AffiliationId: "beta", IncludeTerminal: true, IncludeHistory: true));
                Require(alphaPost.Items.Length == 0 && alphaPost.RecentTransitions.Length == 0,
                    "Neutral beta-operated facility leaked finished items or transitions to alpha after capture.");
                Require(betaPost.Items.Select(i => i.ItemId).Order().SequenceEqual(["it-dual-owner", "it-no-owner"]) &&
                        betaPost.RecentTransitions.Count(t => t.Kind == "itemCompleted") == 2,
                    "Beta lost access to its own pre-capture finished items or transitions after alpha capture.");
                s.Save();
            }
            using (var re = EngineSession.Connect(mf, slot))
            {
                var alphaRe = re.QueueStatus(new(AffiliationId: "alpha", IncludeTerminal: true, IncludeHistory: true));
                var betaRe = re.QueueStatus(new(AffiliationId: "beta", IncludeTerminal: true, IncludeHistory: true));
                Require(alphaRe.Items.Length == 0 && alphaRe.RecentTransitions.Length == 0 &&
                        betaRe.Items.Length == 2 && betaRe.RecentTransitions.Count(t => t.Kind == "itemCompleted") == 2,
                    "Neutral capture POV isolation failed reopen parity.");
            }
        }

        // C-R2-L1: Affiliated facility operator swap syncs FacilityActorId for open items (while pre-swap settlements retain prior operator)
        {
            string slot = Path.Combine(root, "q-aff-op-swap.sim");
            var mf = Manifest("w-aff-swap", encoding: "br2");
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("hk-a1", "alpha-op", "unit", Affiliations: ["alpha"]));
                s.BindActor(new("hk-a2", "alpha-op2", "unit", Affiliations: ["alpha"]));
                s.DefineFacility(new("f-sw", 0, "fac-sw", "foundry", ConcurrencySlots: 3, AffiliationId: "alpha", ActorId: "alpha-op"));
                s.DefineQueueRecipe(new("r-early", 0, "rec-early", "foundry", 1));
                s.DefineQueueRecipe(new("r-done", 0, "rec-done", "foundry", 3));
                s.DefineQueueRecipe(new("r-can", 0, "rec-can", "foundry", 10));
                s.EnqueueFacilityItem(new("e-early", 0, "it-early", "fac-sw", "rec-early"));
                s.EnqueueFacilityItem(new("e-done", 0, "it-done", "fac-sw", "rec-done"));
                s.EnqueueFacilityItem(new("e-can", 0, "it-can", "fac-sw", "rec-can"));

                // Jump tick 0->2: it-early completes at tick 1 under alpha-op; remaining open items sync to alpha-op2
                Require(s.DefineFacility(new("f-swap", 2, "fac-sw", "foundry", ConcurrencySlots: 3, AffiliationId: "alpha", ActorId: "alpha-op2")),
                    "Affiliated operator swap with open items failed.");
                s.AdvanceQueues(new("a-sw", 3));
                Require(s.ManageQueueItem(new("c-sw", 3, "it-can", "cancel")),
                    "Cancelling open item after operator swap failed.");

                var op2St = s.QueueStatus(new(ActorId: "alpha-op2", IncludeTerminal: true));
                var op1St = s.QueueStatus(new(ActorId: "alpha-op", IncludeTerminal: true));
                Require(op2St.Items.Select(i => i.ItemId).Order().SequenceEqual(["it-can", "it-done"]) &&
                        op1St.Items.Select(i => i.ItemId).SequenceEqual(["it-early"]),
                    "Settled items did not track pre/post-swap affiliated facility operators.");
                s.Save();
            }
            using (var re = EngineSession.Connect(mf, slot))
            {
                var op2Re = re.QueueStatus(new(ActorId: "alpha-op2", IncludeTerminal: true));
                var op1Re = re.QueueStatus(new(ActorId: "alpha-op", IncludeTerminal: true));
                Require(op2Re.Items.Select(i => i.ItemId).Order().SequenceEqual(["it-can", "it-done"]) &&
                        op1Re.Items.Select(i => i.ItemId).SequenceEqual(["it-early"]),
                    "Settled item operator tracking failed reopen parity.");
            }
        }

        // C-M2: Sparse-vs-dense MaxItems rollover parity when all 8,192 items are open at Tick=0 and finish at tick 1
        {
            string slotDense = Path.Combine(root, "q-maxitems-dense.sim");
            string slotSparse = Path.Combine(root, "q-maxitems-sparse.sim");
            var mfDense = Manifest("w-mi-parity", encoding: "br2");
            var mfSparse = Manifest("w-mi-parity", encoding: "br2");
            using (var sd = EngineSession.Connect(mfDense, slotDense))
            using (var ss = EngineSession.Connect(mfSparse, slotSparse))
            {
                foreach (var sx in new[] { sd, ss })
                {
                    sx.DefineQueueRecipe(new("rm", 0, "rec-m", "fab", 1));
                    for (int f = 0; f < 128; f++)
                        sx.DefineFacility(new($"fm-{f:D3}", 0, $"fac-m-{f:D3}", "fab", ConcurrencySlots: 64, MaxQueueDepth: 65));
                    for (int i = 0; i < 8_192; i++)
                        sx.EnqueueFacilityItem(new($"em-{i:D4}", 0, $"itm-{i:D4}", $"fac-m-{i / 64:D3}", "rec-m"));
                }

                // Upfront overflow at tick 0 throws InvalidOperationException cleanly (#L4)
                Reject<InvalidOperationException>(() =>
                    sd.EnqueueFacilityItem(new("em-over0", 0, "itm-over0", "fac-m-000", "rec-m")),
                    "The limit 'queueItems' is reached: 8192.");

                // Dense: AdvanceQueues(5) then Enqueue at tick 5
                sd.AdvanceQueues(new("adv-m5", 5));
                Require(sd.EnqueueFacilityItem(new("em-8193", 5, "itm-8192", "fac-m-000", "rec-m")),
                    "Dense MaxItems post-advance enqueue failed.");

                // Sparse: Enqueue directly at tick 5 without prior AdvanceQueues
                Require(ss.EnqueueFacilityItem(new("em-8193", 5, "itm-8192", "fac-m-000", "rec-m")),
                    "Sparse MaxItems enqueue across completion failed parity.");

                sd.Save();
                ss.Save();
                var stD = sd.QueueStatus(new(IncludeTerminal: true, IncludeHistory: true));
                var stS = ss.QueueStatus(new(IncludeTerminal: true, IncludeHistory: true));
                Require(stD.Tick == 5 && stS.Tick == 5 &&
                        stD.Items.Length == 8_192 && stS.Items.Length == 8_192 &&
                        !stD.Items.Any(i => i.ItemId == "itm-0000") &&
                        !stS.Items.Any(i => i.ItemId == "itm-0000") &&
                        stD.Items.Any(i => i.ItemId == "itm-8192") &&
                        stS.Items.Any(i => i.ItemId == "itm-8192") &&
                        stD.RecentTransitions.SequenceEqual(stS.RecentTransitions),
                    "Sparse-vs-dense MaxItems rollover diverged.");
            }
            using (var reD = EngineSession.Connect(mfDense, slotDense))
            using (var reS = EngineSession.Connect(mfSparse, slotSparse))
            {
                Require(reD.QueueStatus(new(IncludeTerminal: true)).Items.Select(i => i.ItemId)
                    .SequenceEqual(reS.QueueStatus(new(IncludeTerminal: true)).Items.Select(i => i.ItemId)),
                    "Reopened sparse-vs-dense MaxItems rollover diverged.");
            }
        }

        // C-L2: Surrogate-safe truncation on 250-char recipe ID with UTF-16 surrogate pair across index 231..232
        {
            string slot = Path.Combine(root, "q-surrogate-rec.sim");
            var mf = Manifest("w-surr", encoding: "br2");
            string rid = new string('r', 231) + "\U0001D400" + new string('z', 17);
            Require(rid.Length == 250, "Setup: expected 250 UTF-16 chars.");
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineCapability(new("c", 0, "cap-surr"));
                s.DefineFacility(new("f", 0, "fac-surr", "lab"));
                s.DefineQueueRecipe(new("r", 0, rid, "lab", 1, GrantsCapabilityId: "cap-surr", GrantsScope: "global"));
                s.EnqueueFacilityItem(new("e", 0, "it-surr", "fac-surr", rid));
                s.AdvanceQueues(new("a", 2));
                var gr = s.QueueStatus().Grants.Single();
                Require(gr.Reason != null && gr.Reason.Length <= 256 && s.EvaluateCapabilities().UnlockedCapabilities.Contains("cap-surr"),
                    "Surrogate-pair long recipe ID failed unlock or reason bound.");
                s.Save();
            }
            using (var re = EngineSession.Connect(mf, slot))
            {
                Require(re.EvaluateCapabilities().UnlockedCapabilities.Contains("cap-surr"),
                    "Reopen failed after surrogate-pair recipe unlock.");
            }
        }

        // C-L3: Restore rejects tampered save with open unlocking item whose facility lacks required scope target
        {
            string slot = Path.Combine(root, "q-tamper-scope.sim");
            var mf = Manifest("w-tscope");
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineCapability(new("c", 0, "cap-t"));
                s.DefineFacility(new("f", 0, "fac-t", "lab", SiteId: "site-t"));
                s.DefineQueueRecipe(new("r", 0, "rec-t", "lab", 5, GrantsCapabilityId: "cap-t", GrantsScope: "site"));
                s.EnqueueFacilityItem(new("e", 0, "it-t", "fac-t", "rec-t"));
                s.Save();
            }
            TamperAndExpectReject(mf, slot, r =>
            {
                r["queues"]!["facilities"]![0]!.AsObject().Remove("siteId");
            }, recomputeInnerDigest: true, contains: "scope target");
        }

        // C-L4: Upfront capacity refusals at Tick == req.Tick throw InvalidOperationException for capabilities, grants & modifiers
        {
            string slot = Path.Combine(root, "q-cap-exc.sim");
            var mf = Manifest("w-cexc");
            using var s = EngineSession.Connect(mf, slot);
            s.DefineCapability(new("c", 0, "cap-c"));
            for (int i = 1; i < 512; i++)
                s.DefineCapability(new($"c-{i}", 0, $"cap-{i:D3}"));
            Reject<InvalidOperationException>(() =>
                s.DefineCapability(new("c-over", 0, "cap-over")),
                "The limit 'capabilities' is reached: 512.");
            Require(s.DefineCapability(new("c-upd", 0, "cap-001", Category: "updated")),
                "Updating an existing capability at MaxCapabilities should succeed.");
            for (int i = 0; i < 4_096; i++)
                s.SetCapabilityGrant(new($"g-{i}", 0, $"gr-{i:D4}", "global", null, "cap-c", true));
            Reject<InvalidOperationException>(() =>
                s.SetCapabilityGrant(new("g-over", 0, "gr-over", "global", null, "cap-c", true)),
                "The limit 'capabilityGrants' is reached: 4096.");
            for (int i = 0; i < 256; i++)
                s.SetFacilityRate(new($"m-{i}", 0, $"mod-{i:D3}", "global", RateMultiplierBps: 10_000));
            Reject<InvalidOperationException>(() =>
                s.SetFacilityRate(new("m-over", 0, "mod-over", "global", RateMultiplierBps: 10_000)),
                "The limit 'facilityRates' is reached: 256.");
        }
    }
}
