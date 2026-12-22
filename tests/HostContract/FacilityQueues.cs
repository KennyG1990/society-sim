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
            "items or facility grants");

        s.DefineFacility(new("f-fg", 0, "fac-fg", "lab", AffiliationId: "alpha", ActorId: "worker-a"));
        s.SetCapabilityGrant(new("g-fg", 0, "gr-fg", "facility", "fac-fg", "cap-mid", true));
        Reject<ArgumentException>(() =>
            s.DefineFacility(new("f-fg-steal", 0, "fac-fg", "lab", AffiliationId: "beta", ActorId: "worker-b")),
            "items or facility grants");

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
            smg.EnqueueFacilityItem(new("me-1", 0, "it-mu", "fac-m", "rec-mu"));

            // At tick 5 it-mu finishes & evicts exp-0 to store unlock/it-mu/cap-mb (4096 grants total, 0 evictable left!).
            // Calling SetCapabilityGrant on exp-0 at tick 10 must roll back cleanly instead of writing 4097 grants or advancing clock!
            Reject<InvalidOperationException>(() =>
                smg.SetCapabilityGrant(new("mg-fail", 10, "exp-0", "global", null, "cap-ma", true, UntilTick: 20)), "Maximum");
            Require(smg.QueueStatus().Tick == 0, $"Failed MaxGrants SetCapabilityGrant mutated clock to {smg.QueueStatus().Tick}.");

            // Now advance cleanly to 5, then replace one permanent grant? Actually replace "perm-0" in place succeeds; count stays 4096
            smg.AdvanceQueues(new("ma-5", 5));
            Require(smg.QueueStatus().Grants.Length <= 4_096, "Grant count exceeded MaxGrants.");
            smg.Save();
        }
        using (var reopenedMaxG = EngineSession.Connect(mfMaxG, maxGrantSlot))
        {
            Require(reopenedMaxG.EvaluateCapabilities().UnlockedCapabilities.Contains("cap-mb"),
                "Expected recipe grant preserved at MaxGrants capacity.");
        }

        // Case B: 4094 perm grants + exp-0 (until 3) + exp-1 (until 4): unlock evicts exp-0 at 5, then updating exp-0 at 10 evicts exp-1 keeping 4096 total!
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
            smg2.EnqueueFacilityItem(new("me-1", 0, "it-mu", "fac-m", "rec-mu"));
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
            se.EnqueueFacilityItem(new("ee-u", 0, "it-eu", "fac-e", "rec-eu"));
            Reject<InvalidOperationException>(() => se.SetCapabilityGrant(new("ge-over", 5, "ge-over", "global", null, "cap-p", true)),
                "Maximum capability grant count");
            Require(se.QueueStatus().Tick == 0 && se.QueueStatus().Items.Single().Status == "running" &&
                    se.QueueStatus().Grants.Length == 4_095,
                "Failed SetCapabilityGrant (4095 + pending unlocker) did not roll back atomically.");
        }

        // 2) Grant exhaustion before item settlement rolls back atomically across AdvanceQueues & mutators without silent drop
        string slotExh = Path.Combine(root, "queues-grant-exhaustion.sim");
        var mfExh = Manifest("w-q-exh");
        using (var sr = EngineSession.Connect(mfExh, slotExh))
        {
            sr.BeginDeltaFeed(new DeltaFeedOptions(256, Categories: ["queues"]));
            sr.BindActor(new("hk-r", "worker-r", "unit"));
            sr.DefineCapability(new("cr-perm", 0, "cap-perm"));
            sr.DefineCapability(new("cr-u1", 0, "cap-u1"));
            sr.DefineFacility(new("fr-norm", 0, "fac-norm", "forge",
                ConcurrencySlots: 4, MaxQueueDepth: 8, BaseRateBps: 10_000, ActorId: "worker-r"));
            sr.DefineFacility(new("fr-unl", 0, "fac-unl", "forge",
                ConcurrencySlots: 4, MaxQueueDepth: 8, BaseRateBps: 10_000, ActorId: "worker-r"));
            sr.DefineQueueRecipe(new("rr-norm", 0, "rec-norm", "forge", WorkRequired: 2, EscrowCosts: [new("ore", 10)]));
            sr.DefineQueueRecipe(new("rr-u1", 0, "rec-u1", "forge", WorkRequired: 5,
                EscrowCosts: [new("ore", 20)], GrantsCapabilityId: "cap-u1", GrantsScope: "facility"));

            for (int i = 0; i < 4_096; i++)
                sr.SetCapabilityGrant(new($"gp-{i}", 0, $"g-{i:D4}", "global", null, "cap-perm", true));

            sr.EnqueueFacilityItem(new("en-norm", 0, "it-norm", "fac-norm", "rec-norm"));
            sr.EnqueueFacilityItem(new("en-u1", 0, "it-u1", "fac-unl", "rec-u1"));
            long seqBeforeFail = sr.QueueStatus().TransitionSequence;
            long deltaCursorBefore = sr.DeltaFeedStatus().LatestCursor;

            // Advancing past tick 5 must refuse grant exhaustion before settling it-u1 and roll back tick-2 it-norm too
            Reject<InvalidOperationException>(() => sr.AdvanceQueues(new("adv-exhaust", 5)),
                "Maximum capability grant count");
            var stAfterAdvFail = sr.QueueStatus(new(IncludeHistory: true));
            Require(stAfterAdvFail.Tick == 0 && stAfterAdvFail.TransitionSequence == seqBeforeFail,
                "Failed AdvanceQueues mutated clock or transitionSequence.");
            var normAfterFail = stAfterAdvFail.Items.Single(i => i.ItemId == "it-norm");
            var u1AfterFail = stAfterAdvFail.Items.Single(i => i.ItemId == "it-u1");
            Require(normAfterFail.Status == "running" && normAfterFail.WorkProgressBps == 0 && normAfterFail.Escrow[0].Consumed == 0,
                "Failed AdvanceQueues failed to roll back earlier item completion & escrow.");
            Require(u1AfterFail.Status == "running" && u1AfterFail.WorkProgressBps == 0 && u1AfterFail.Escrow[0].Consumed == 0,
                "Failed AdvanceQueues left unlocking item partially settled.");
            Require(!sr.EvaluateCapabilities(new(FacilityId: "fac-unl")).UnlockedCapabilities.Contains("cap-u1"),
                "Failed AdvanceQueues leaked cap-u1 unlock.");
            Require(sr.DeltaFeedStatus().LatestCursor == deltaCursorBefore && sr.PollDeltas(new(SinceCursor: deltaCursorBefore)).Entries.Length == 0,
                "Failed AdvanceQueues emitted DeltaFeed entries.");

            // Another mutator advancing clock across exhaustion must also fail and roll back atomically
            Reject<InvalidOperationException>(() => sr.SetFacilityRate(new("m-fail", 5, "mod-fail", "global", RateMultiplierBps: 15_000)),
                "Maximum capability grant count");
            Require(sr.QueueStatus().Tick == 0 && sr.QueueStatus().RateModifiers.Length == 0 &&
                    sr.QueueStatus().Items.Single(i => i.ItemId == "it-norm").Status == "running",
                "Failed SetFacilityRate did not roll back atomically.");

            // Revoke an existing permanent grant at tick 0 so it becomes evictable at tick 5 -> advance succeeds cleanly
            Require(sr.SetCapabilityGrant(new("gp-rev", 0, "g-0000", "global", null, "cap-perm", false)),
                "Revoking existing grant failed.");
            var advOk = sr.AdvanceQueues(new("adv-ok", 5));
            Require(advOk.Applied && advOk.Tick == 5, "Expected AdvanceQueues to succeed after evictable grant created.");
            var stOk = sr.QueueStatus(new(IncludeTerminal: true));
            Require(stOk.Grants.Length == 4_096 &&
                    stOk.Items.Single(i => i.ItemId == "it-norm").Status == "completed" &&
                    stOk.Items.Single(i => i.ItemId == "it-u1").Status == "completed" &&
                    sr.EvaluateCapabilities(new(FacilityId: "fac-unl")).UnlockedCapabilities.Contains("cap-u1"),
                "Expected completed items and cap-u1 grant after evicting g-0000.");
            sr.Save();
        }

        using (var reopened = EngineSession.Connect(mfExh, slotExh))
        {
            var stRe = reopened.QueueStatus(new(IncludeTerminal: true));
            Require(stRe.Tick == 5 && stRe.Grants.Length == 4_096 &&
                    reopened.EvaluateCapabilities(new(FacilityId: "fac-unl")).UnlockedCapabilities.Contains("cap-u1"),
                "Reopen after folded grant eviction failed parity.");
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
}
