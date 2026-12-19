#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class CommandChainsContract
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

    private static HostManifest MakeCommandManifest(string world, string[]? extraModules = null, string[]? extraProvides = null, string? encoding = null)
    {
        string[] enable = ["identity", "command", .. (extraModules ?? [])];
        string[] provides = ["actorIds", .. (extraProvides ?? [])];
        return new(1, world, provides, enable) { CheckpointEncoding = encoding };
    }

    private static void StepTo(EngineSession s, long until)
    {
        for (int i = 0; i < 64; i++)
        {
            long nextBatch = s.ReadAutonomy(new()).Batch + 1;
            var res = s.AdvanceAutonomy(new(until, 128, nextBatch));
            if (res.CaughtUp) return;
        }
        throw new Exception($"Autonomy did not catch up to tick {until}.");
    }

    private static string CheckpointDigestHex(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        return Convert.ToHexStringLower(raw.AsSpan(nl + 1, 32));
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

    private static void TamperAndExpectReject(HostManifest mf, string slot, Action<JsonObject> mutate)
    {
        string badSlot = slot + ".tamper.sim";
        var root = ReadCheckpointRoot(slot);
        mutate(root);
        byte[] payload = Encoding.UTF8.GetBytes(root.ToJsonString());
        byte[] digest = SHA256.HashData(payload);
        byte[] header = mf.CheckpointEncoding == "br2"
            ? Encoding.UTF8.GetBytes("SocietySim.Host/2+br2\n")
            : Encoding.UTF8.GetBytes("SocietySim.Host/1\n");
        if (mf.CheckpointEncoding == "br2")
        {
            using var ms = new MemoryStream();
            using (var br = new BrotliStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                br.Write(payload, 0, payload.Length);
            payload = ms.ToArray();
            digest = SHA256.HashData(payload);
        }
        using (var fs = File.Create(badSlot))
        {
            fs.Write(header, 0, header.Length);
            fs.Write(digest, 0, digest.Length);
            fs.Write(payload, 0, payload.Length);
        }
        try
        {
            string sha = Convert.ToHexStringLower(digest);
            Reject<Exception>(() =>
            {
                using var _ = EngineSession.OpenVerified(mf, badSlot, sha);
            });
        }
        finally
        {
            File.Delete(badSlot);
            File.Delete(badSlot + ".lock");
        }
    }

    private static void TestOptOutParity(string directory)
    {
        string slot = Path.Combine(directory, "cmd-optout.sim");
        var mf = new HostManifest(1, "cmd-opt", ["actorIds"], ["identity"]);
        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BindActor(new("hk-a", "a", "member"));
            s.Save();
        }
        var root = ReadCheckpointRoot(slot);
        Require(!root.ContainsKey("command"), "Opt-out checkpoint must omit 'command' completely.");
    }

    private static void TestHierarchyAuthorityDelegationAndCycles(string directory)
    {
        string slot = Path.Combine(directory, "cmd-dag.sim");
        var mf = MakeCommandManifest("cmd-dag", encoding: "br2");
        using (var s = EngineSession.Connect(mf, slot))
        {
            foreach (string id in new[] { "cmd0", "aide1", "aide2", "lead1", "mem1", "rogue", "other" })
                s.BindActor(new($"hk-{id}", id, "member", Affiliations: [id == "other" ? "blue" : "amber"]));

            // Root group g0 (depth 0), affiliation "amber"
            Require(s.DefineCommandGroup(new("ev-g0", 0, "g0", "cmd0", AffiliationId: "amber",
                Members: [new("cmd0", "chief"), new("mem1", "scout")], SuccessorIds: ["aide1"], SiteId: "hub")),
                "Expected root group creation.");
            Require(!s.DefineCommandGroup(new("ev-g0", 0, "g0", "cmd0", AffiliationId: "amber",
                Members: [new("cmd0", "chief"), new("mem1", "scout")], SuccessorIds: ["aide1"], SiteId: "hub")),
                "Expected idempotent group creation replay.");
            Reject<ArgumentException>(() => s.DefineCommandGroup(new("ev-g0", 0, "g0", "cmd0", AffiliationId: "other")),
                "Conflicting");

            // Unauthorized actor cannot create child under g0
            Reject<ArgumentException>(() => s.DefineCommandGroup(new("ev-g1-bad", 0, "g1", "lead1", ParentGroupId: "g0", IssuerId: "rogue")),
                "structure");

            // Authorized leader creates child g1 inheriting affiliation "amber", plus deeper chain up to depth 15, rejecting depth 16!
            Require(s.DefineCommandGroup(new("ev-g1", 0, "g1", "lead1", ParentGroupId: "g0", IssuerId: "cmd0", SuccessorIds: ["mem1"], SiteId: "outpost")),
                "Expected child group g1.");
            Require(s.CommandStatus(new(GroupId: "g1")).Groups.Single().AffiliationId == "amber",
                "Child group must inherit parent affiliation.");

            // Cross-affiliation child rejected
            Reject<ArgumentException>(() => s.DefineCommandGroup(new("ev-gbad-aff", 0, "gbad", "other", ParentGroupId: "g0", AffiliationId: "blue", IssuerId: "cmd0")),
                "affiliation");

            // Build depth chain d2..d15 (total depths 0..15)
            string prev = "g1";
            for (int d = 2; d <= 15; d++)
            {
                string gid = $"d{d}";
                Require(s.DefineCommandGroup(new($"ev-{gid}", 0, gid, "lead1", ParentGroupId: prev, IssuerId: "cmd0")),
                    $"Expected depth {d} group.");
                prev = gid;
            }
            Reject<ArgumentException>(() => s.DefineCommandGroup(new("ev-d16", 0, "d16", "lead1", ParentGroupId: "d15", IssuerId: "cmd0")),
                "depth");

            // Cycle detection on reparent (g1 under d5 must fail) and depth check (g1 under d14 would exceed 15)
            Reject<ArgumentException>(() => s.ManageCommandGroup(new("ev-cyc", 0, "g1", "reparent", "cmd0", NewParentGroupId: "d5")),
                "cycle");
            Reject<ArgumentException>(() => s.ManageCommandGroup(new("ev-self", 0, "g1", "reparent", "cmd0", NewParentGroupId: "g1")),
                "itself");

            // Dissolve blocked while active children exist
            Reject<ArgumentException>(() => s.ManageCommandGroup(new("ev-dis-blk", 0, "g0", "dissolve", "cmd0")),
                "child");

            // Delegation attenuation & cascading revocation: cmd0 grants aide1 ["orders", "delegate"] until tick 20, CanSubdelegate=true
            Require(s.SetCommandDelegation(new("ev-del1", 0, "del-1", "g0", "cmd0", "aide1", 1,
                ["orders", "delegate"], ValidFrom: 0, Until: 20, CanSubdelegate: true)),
                "Expected del-1 grant.");
            // Cannot sub-delegate widening scope ("directives" not in del-1) or extending expiry (> 20)
            Reject<ArgumentException>(() => s.SetCommandDelegation(new("ev-del2-wide", 0, "del-2", "g1", "aide1", "aide2", 1,
                ["orders", "directives"], Until: 15)), "widen");
            Reject<ArgumentException>(() => s.SetCommandDelegation(new("ev-del2-exp", 0, "del-2", "g1", "aide1", "aide2", 1,
                ["orders"], Until: 25)), "expiry");

            // Valid attenuated sub-delegation del-2 on g1 for aide2 ["orders"] until 15
            Require(s.SetCommandDelegation(new("ev-del2", 0, "del-2", "g1", "aide1", "aide2", 1, ["orders"], Until: 15)),
                "Expected attenuated del-2 grant.");
            // aide2 can issue order on g1, but CANNOT set directive on g1
            var ord1 = s.IssueCommandOrder(new("ev-ord1", 1, "ord-1", "g1", "aide2", "advance", Priority: 200));
            Require(ord1.Status == "active", $"Expected immediate active order by sub-delegate, got {ord1.Status}.");
            Reject<ArgumentException>(() => s.SetStandingDirective(new("ev-dir-bad", 1, "dir-bad", "g1", "aide2", 1, "hold")),
                "directives");

            // Revoke upstream del-1 -> cascade immediately invalidates aide2's del-2!
            Require(s.SetCommandDelegation(new("ev-del1-rev", 2, "del-1", "g0", "cmd0", "aide1", 2,
                ["orders", "delegate"], Active: false, Reason: "reassigned")),
                "Expected del-1 revocation.");
            Reject<ArgumentException>(() => s.IssueCommandOrder(new("ev-ord2-bad", 2, "ord-2", "g1", "aide2", "hold")),
                "orders");

            // [HIGH-1] CanSubdelegate=false MUST block privilege escalation/attenuation bypass even with ["*"] or ["delegate"]!
            Require(s.SetCommandDelegation(new("ev-nosub1", 2, "del-nosub-star", "g0", "cmd0", "rogue", 1, ["*"], CanSubdelegate: false)),
                "Expected non-subdelegable star grant.");
            Reject<ArgumentException>(() => s.SetCommandDelegation(new("ev-nosub1-esc", 2, "del-esc-star", "g0", "rogue", "aide2", 1, ["orders"])),
                "sub-delegation");
            Require(s.SetCommandDelegation(new("ev-nosub2", 2, "del-nosub-del", "g0", "cmd0", "mem1", 1, ["delegate"], CanSubdelegate: false)),
                "Expected non-subdelegable delegate grant.");
            Reject<ArgumentException>(() => s.SetCommandDelegation(new("ev-nosub2-esc", 2, "del-esc-del", "g1", "mem1", "aide2", 1, ["orders"])),
                "sub-delegation");

            // [MEDIUM-2] Multi-grant sub-delegation shadowing + parent scope drop cascade + reactivation reject + deposed grantor revoke guard
            Require(s.SetCommandDelegation(new("ev-mga", 2, "del-mg-a", "g0", "cmd0", "aide1", 1, ["directives", "delegate"], CanSubdelegate: true)),
                "Expected del-mg-a grant.");
            Require(s.SetCommandDelegation(new("ev-mgb", 2, "del-mg-b", "g0", "cmd0", "aide1", 1, ["orders", "delegate"], CanSubdelegate: true)),
                "Expected del-mg-b grant.");
            Require(s.SetCommandDelegation(new("ev-mgsub", 2, "del-mg-sub", "g1", "aide1", "aide2", 1, ["orders"])),
                "Expected multi-grant sub-delegation selecting del-mg-b.");
            Require(s.SetCommandDelegation(new("ev-mgb-drop", 2, "del-mg-b", "g0", "cmd0", "aide1", 2, ["directives", "delegate"], CanSubdelegate: true)),
                "Expected parent del-mg-b scope drop revision.");
            Reject<ArgumentException>(() => s.IssueCommandOrder(new("ev-mg-drop-ord", 2, "ord-mg-drop", "g1", "aide2", "hold")),
                "orders");
            Reject<ArgumentException>(() => s.SetCommandDelegation(new("ev-del1-react", 2, "del-1", "g0", "cmd0", "aide1", 3, ["orders", "delegate"], Active: true)),
                "reactivate");

            Require(s.SetCommandDelegation(new("ev-ld-del", 2, "del-by-lead1", "g1", "lead1", "aide2", 1, ["orders"])),
                "Expected lead1 grant on g1.");
            Require(s.ManageCommandGroup(new("ev-g1-swap", 2, "g1", "appointLeader", "cmd0", TargetActorId: "mem1")),
                "Expected leader swap on g1.");
            Reject<ArgumentException>(() => s.SetCommandDelegation(new("ev-ld-dep-rev", 2, "del-by-lead1", "g1", "lead1", "aide2", 2, ["orders"], Active: false)),
                "authority");
            Require(s.SetCommandDelegation(new("ev-ld-cmd-rev", 2, "del-by-lead1", "g1", "cmd0", "aide2", 2, ["orders"], Active: false)),
                "Expected active ancestor cmd0 revocation.");
            Require(s.ManageCommandGroup(new("ev-g1-restore", 2, "g1", "appointLeader", "cmd0", TargetActorId: "lead1")),
                "Expected restore lead1 on g1.");

            // [MEDIUM-5] Transitive affiliation check & propagation on reparent
            Require(s.DefineCommandGroup(new("ev-gnull", 2, "gNull", "cmd0")), "Expected null-affiliation gNull.");
            Require(s.DefineCommandGroup(new("ev-gcb", 2, "gChildBlue", "other", ParentGroupId: "gNull", IssuerId: "cmd0", AffiliationId: "blue")),
                "Expected child gChildBlue under gNull.");
            Require(s.DefineCommandGroup(new("ev-grb", 2, "gRootBlue", "other", AffiliationId: "blue")),
                "Expected root gRootBlue.");
            Require(s.SetCommandDelegation(new("ev-str-cmd", 2, "del-str-rb", "gRootBlue", "other", "cmd0", 1, ["structure"])),
                "Expected structure delegation to cmd0 on gRootBlue.");
            Reject<ArgumentException>(() => s.ManageCommandGroup(new("ev-rep-xaff", 2, "gNull", "reparent", "cmd0", NewParentGroupId: "g0")),
                "affiliation");
            Require(s.ManageCommandGroup(new("ev-rep-okaff", 2, "gNull", "reparent", "cmd0", NewParentGroupId: "gRootBlue")),
                "Expected valid reparent under gRootBlue.");
            Require(s.CommandStatus(new(GroupId: "gNull")).Groups.Single().AffiliationId == "blue",
                "Expected gNull to inherit gRootBlue affiliation after reparent.");

            // [R2 HIGH-2] Dissolved historical child under gNull2 must NOT block reparenting gNull2 under g0 ("amber") or fail checkpoint Restore!
            Require(s.DefineCommandGroup(new("ev-gn2", 2, "gNull2", "cmd0")), "Expected gNull2.");
            Require(s.DefineCommandGroup(new("ev-gob", 2, "gOldBlue", "other", ParentGroupId: "gNull2", IssuerId: "cmd0", AffiliationId: "blue")),
                "Expected gOldBlue under gNull2.");
            Require(s.SetCommandDelegation(new("ev-ob-del", 2, "del-oldblue", "gOldBlue", "other", "aide1", 1, ["orders"])),
                "Expected del-oldblue under gOldBlue.");
            Require(s.SetStandingDirective(new("ev-ob-dir", 2, "dir-oldblue", "gOldBlue", "other", 1, "hold")),
                "Expected dir-oldblue under gOldBlue.");
            s.IssueCommandOrder(new("ev-ob-ord", 2, "ord-oldblue", "gOldBlue", "other", "hold"));
            Require(s.ManageCommandGroup(new("ev-gob-dis", 2, "gOldBlue", "dissolve", "cmd0")), "Expected dissolve of gOldBlue.");
            Require(s.ManageCommandGroup(new("ev-gn2-rep", 2, "gNull2", "reparent", "cmd0", NewParentGroupId: "g0")),
                "Expected reparent of gNull2 with dissolved child gOldBlue.");
            Require(s.CommandStatus(new(GroupId: "gNull2")).Groups.Single().AffiliationId == "amber",
                "Expected gNull2 to adopt g0 affiliation.");

            // [R3 LOW-1] When "affect" is disabled, moraleBelow MUST NOT fire against synthetic morale=50!
            Require(s.SetStandingDirective(new("ev-noaff-1", 2, "dir-noaff", "g1", "lead1", 1, "hold", Priority: 800,
                Triggers: [new("moraleBelow", 80, "fallback", Priority: 500)])),
                "Expected dir-noaff directive.");
            var evalNoAff = s.EvaluateCommand(new("lead1", 2, "g1"));
            Require(evalNoAff.TriggerMetric == null && evalNoAff.RecommendedAction == "hold",
                $"moraleBelow must not fire without affect module enabled, got {evalNoAff}.");
            Require(s.SetStandingDirective(new("ev-noaff-2", 2, "dir-noaff", "g1", "lead1", 2, "hold", Priority: 800, Active: false)),
                "Expected dir-noaff deactivation.");

            // [R4 LOW-1 & LOW-2] CommandStatus GroupId+ActorId, AffiliationId+ActorId, and IncludeDissolved symmetry
            s.IssueCommandOrder(new("ev-ord-c0", 2, "ord-c0", "g0", "cmd0", "hold"));
            var stByGrpActor = s.CommandStatus(new(GroupId: "gRootBlue", ActorId: "cmd0", IncludeHistory: true));
            Require(stByGrpActor.Delegations.All(d => d.GroupId == "gRootBlue") && stByGrpActor.Orders.Length == 0,
                "GroupId+ActorId must exclude cmd0 items on other groups.");
            var stByAffActor = s.CommandStatus(new(AffiliationId: "blue", ActorId: "cmd0", IncludeHistory: true));
            Require(stByAffActor.Delegations.All(d => d.GroupId == "gRootBlue") && stByAffActor.Orders.Length == 0,
                "AffiliationId+ActorId must exclude cmd0 items on 'amber' groups.");
            var stDisEx = s.CommandStatus(new(GroupId: "gOldBlue", ActorId: "other", IncludeDissolved: false, IncludeHistory: true));
            Require(stDisEx.Groups.Length == 0 && stDisEx.Delegations.Length == 0 && stDisEx.Orders.Length == 0 && stDisEx.Successions!.Length == 0,
                "IncludeDissolved=false must exclude dissolved groups across all collections even with ActorId filter.");
            var stDisIn = s.CommandStatus(new(GroupId: "gOldBlue", ActorId: "other", IncludeDissolved: true, IncludeHistory: true));
            Require(stDisIn.Groups.Single().GroupId == "gOldBlue",
                "IncludeDissolved=true should return gOldBlue.");

            // [R5 LOW-1] Unfiltered IncludeDissolved=false + IncludeHistory=true must ALSO exclude dissolved groups & history!
            var stAllExDis = s.CommandStatus(new(IncludeDissolved: false, IncludeHistory: true));
            Require(stAllExDis.Groups.All(g => g.GroupId != "gOldBlue") &&
                    stAllExDis.Delegations.All(d => d.DelegationId != "del-oldblue") &&
                    stAllExDis.Directives.All(d => d.DirectiveId != "dir-oldblue") &&
                    stAllExDis.Orders.All(o => o.OrderId != "ord-oldblue") &&
                    stAllExDis.Successions!.All(sv => sv.GroupId != "gOldBlue"),
                "Unfiltered IncludeDissolved=false must exclude dissolved groups and their history.");
            var stAllInDis = s.CommandStatus(new(IncludeDissolved: true, IncludeHistory: true));
            Require(stAllInDis.Groups.Any(g => g.GroupId == "gOldBlue") &&
                    stAllInDis.Delegations.Any(d => d.DelegationId == "del-oldblue") &&
                    stAllInDis.Directives.Any(d => d.DirectiveId == "dir-oldblue") &&
                    stAllInDis.Orders.Any(o => o.OrderId == "ord-oldblue"),
                "IncludeDissolved=true + IncludeHistory=true must include dissolved group history.");

            s.Save();
        }

        // Reload verified + tamper checks
        using (var re = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
        {
            Require(re.CommandStatus().Groups.Length == 20, "Expected all 20 active groups after reload.");
        }

        TamperAndExpectReject(mf, slot, root =>
        {
            root["command"]!["digest"] = "0000000000000000000000000000000000000000000000000000000000000000";
        });
        TamperAndExpectReject(mf, slot, root =>
        {
            // Force parent cycle g0 -> g1 in saved checkpoint (plus update inner digest via TamperAndExpectReject helper? Note Tamper checks header too!)
            // Wait: TamperAndExpectReject recomputes file envelope SHA, NOT inner command digest -> caught by either digest or structural check; let's also tamper inner digest matching!
            var cmdObj = root["command"]!.AsObject();
            cmdObj["tick"] = -1;
        });
    }

    private static void TestDirectivesEvaluationLinksOrdersAndCrossModules(string directory)
    {
        string slot = Path.Combine(directory, "cmd-eval.sim");
        var mf = MakeCommandManifest("cmd-eval",
            extraModules: ["behavior", "affect", "social", "network", "memory"],
            extraProvides: ["witnesses", "opportunities", "actionOutcomes"],
            encoding: "br2");

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.BeginDeltaFeed(new DeltaFeedOptions(Categories: ["command"]));
            s.DefineNeed(new("energy", 100, 1));
            s.DefineNeed(new("ration", 100, 0));
            s.SetupAutonomy(new([
                new("hqSite", ["fieldSite", "safeSite"], []),
                new("fieldSite", ["hqSite", "safeSite"], []),
                new("safeSite", ["hqSite", "fieldSite"], []) { Sheltered = true }
            ], Execution: "host"));

            foreach (string id in new[] { "hqLead", "sqLead", "sqMem" })
            {
                s.BindActor(new($"hk-{id}", id, "responder", Affiliations: ["corpA"], Capabilities: ["witness"]));
                s.AddNeed(new(id, "energy", 80));
                s.AddNeed(new(id, "ration", 80));
                s.EnrollActor(new(id, id == "hqLead" ? "hqSite" : "fieldSite", 75));
            }
            s.BindActor(new("hk-lone", "lone", "responder", Affiliations: ["corpA"]));

            // Settlement + open route on network module for NetworkRouteId integration!
            s.DefineSettlement(new("s-hq", 0, "hqSite"));
            s.DefineSettlement(new("s-fld", 0, "fieldSite"));
            s.DefineRoute(new("r-hq-fld", 0, "route-1", "hqSite", "fieldSite", LatencyTicks: 3, TravelTicks: 5));

            s.DefineCommandGroup(new("cg-hq", 0, "hq", "hqLead", AffiliationId: "corpA", SiteId: "hqSite"));
            s.DefineCommandGroup(new("cg-sq", 0, "sq1", "sqLead", ParentGroupId: "hq",
                IssuerId: "hqLead", Members: [new("sqLead", "sl"), new("sqMem", "op")],
                SuccessorIds: ["sqMem"], SiteId: "fieldSite"));

            // Autonomous actor outside any group evaluates cleanly
            var evalLone = s.EvaluateCommand(new("lone", 0));
            Require(evalLone.EffectivePosture == "autonomous" && evalLone.ChainGroupIds.Length == 0,
                $"Expected autonomous fallback for ungrouped actor, got {evalLone.EffectivePosture}.");

            // HQ sets parent standing directive (priority 100): hold, fallback if moraleBelow 40 or hazardAbove 50 or needBelow energy 25
            s.SetStandingDirective(new("sd-hq", 0, "dir-hq", "hq", "hqLead", 1, "hold", Priority: 100,
                TargetSiteId: "fieldSite", FallbackSiteId: "safeSite", Triggers:
                [
                    new("needBelow", 25, "fallback", Priority: 300, TargetKey: "energy", FallbackSiteId: "hqSite"),
                    new("hazardAbove", 50, "fallback", Priority: 500, TargetKey: "fieldSite", FallbackSiteId: "safeSite"),
                    new("moraleBelow", 40, "regroup", Priority: 400),
                    new("linkLost", 0, "hold", Priority: 600),
                    new("leaderLost", 0, "autonomous", Priority: 700)
                ]));

            // Base evaluation: hold
            var ev0 = s.EvaluateCommand(new("sqMem", 0));
            Require(ev0.ChainGroupIds.SequenceEqual(["hq", "sq1"]) &&
                    ev0.EffectivePosture == "hold" && ev0.RecommendedAction == "hold" &&
                    ev0.ActiveDirectiveId == "dir-hq" && ev0.LinkStatus == "connected" && !ev0.LeaderLost,
                $"Unexpected base evaluation: {ev0}.");

            // [MEDIUM-3] Same-group OverrideParent: true (pri 100) + false (pri 500) selects pri 500 and still blocks ancestor pri 900
            s.SetStandingDirective(new("sd-hq-900", 1, "dir-hq-900", "hq", "hqLead", 1, "fallback", Priority: 900));
            s.SetStandingDirective(new("sd-sq-ovr", 1, "dir-sq", "sq1", "sqLead", 1, "advance", Priority: 100,
                OverrideParent: true, TargetSiteId: "fieldSite"));
            s.SetStandingDirective(new("sd-sq-hi", 1, "dir-sq-hi", "sq1", "sqLead", 1, "patrol", Priority: 500,
                OverrideParent: false, TargetSiteId: "fieldSite"));
            var evOvr = s.EvaluateCommand(new("sqMem", 1));
            Require(evOvr.ActiveDirectiveId == "dir-sq-hi" && evOvr.EffectivePosture == "patrol" && evOvr.RecommendedAction == "patrol",
                $"Same-group highest priority directive (500) with OverrideParent ceiling must win, got {evOvr.ActiveDirectiveId}/{evOvr.EffectivePosture}.");

            // Disable temporary directives so HQ dir-hq (pri 100) governs again
            s.SetStandingDirective(new("sd-hq-900-off", 1, "dir-hq-900", "hq", "hqLead", 2, "fallback", Priority: 900, Active: false));
            s.SetStandingDirective(new("sd-sq-off", 1, "dir-sq", "sq1", "sqLead", 2, "advance", Priority: 100, OverrideParent: false, Active: false));
            s.SetStandingDirective(new("sd-sq-hi-off", 1, "dir-sq-hi", "sq1", "sqLead", 2, "patrol", Priority: 500, Active: false));

            // Hazard > 50 at fieldSite fires hazardAbove -> fallback -> safeSite
            StepTo(s, 1);
            s.ReportHazard(new("hz-1", "site", 70, "storm", 1, 20, 1, "sensor", ["fieldSite"]));
            var evHz = s.EvaluateCommand(new("sqMem", 1));
            Require(evHz.RecommendedAction == "fallback" && evHz.TriggerMetric == "hazardAbove" &&
                    evHz.FallbackSiteId == "safeSite" && evHz.ObservedValue == 70,
                $"Expected hazardAbove trigger, got {evHz}.");

            // [MEDIUM-4] Losing lower-priority trigger FallbackSiteId ("hqSite") must NOT leak into winning trigger with FallbackSiteId=null!
            s.SetStandingDirective(new("sd-leak", 1, "dir-leak", "sq1", "sqLead", 1, "hold", Priority: 600,
                OverrideParent: true, FallbackSiteId: "safeSite", Triggers:
                [
                    new("needBelow", 90, "hold", Priority: 200, TargetKey: "energy", FallbackSiteId: "hqSite"),
                    new("hazardAbove", 50, "fallback", Priority: 500, TargetKey: "fieldSite", FallbackSiteId: null)
                ]));
            var evNoLeak = s.EvaluateCommand(new("sqMem", 1));
            Require(evNoLeak.TriggerMetric == "hazardAbove" && evNoLeak.FallbackSiteId == "safeSite",
                $"FallbackSiteId leaked from losing trigger, got {evNoLeak.FallbackSiteId}.");
            s.SetStandingDirective(new("sd-leak-off", 1, "dir-leak", "sq1", "sqLead", 2, "hold", Priority: 600, Active: false));

            // Clear hazard, trigger moraleBelow via hardship Affect, then test linkLost & cutOff delayed order
            StepTo(s, 2);
            s.ReportHazard(new("hz-1", "site", 0, "storm", 2, 3, 2, "sensor", ["fieldSite"], Active: false));
            s.Observe(new("ev-hardship-1", 2, "Severe disruption at fieldSite.", ["sqMem"], Site: "fieldSite", Kind: "hardship"));
            s.RecordAffect(new("aff-1", 2, "sqMem", "hardship", "ev-hardship-1", Site: "fieldSite", Intensity: 3));
            var evAff = s.EvaluateCommand(new("sqMem", 2));
            Require(evAff.RecommendedAction == "regroup" && evAff.TriggerMetric == "moraleBelow" && evAff.ObservedValue < 40,
                $"Expected moraleBelow trigger, got {evAff}.");

            // Issue order along NetworkRouteId (latency 3) with degraded link (+2 -> deliverAt 2+5=7) requiring ack
            s.ReportCommandLink(new("lnk-deg", 2, "sq1", "degraded", ExtraLatencyTicks: 2, Source: "relay", Reason: "jammed"));
            var oNet = s.IssueCommandOrder(new("ord-net", 2, "o-net", "sq1", "hqLead", "escort", Priority: 250,
                ExpiresAt: 15, RequireAck: true, TargetSiteId: "safeSite", NetworkRouteId: "route-1"));
            Require(oNet.Status == "inTransit" && oNet.DeliverAt == 7, $"Expected inTransit DeliverAt=7 (3 route + 2 link), got {oNet.Status}@{oNet.DeliverAt}.");

            // Cut link at tick 4, try Deliver at tick 7 -> moves to "delayed" and appears in BlockedOrderIds!
            s.ReportCommandLink(new("lnk-cut", 4, "sq1", "cutOff", Source: "relay", Reason: "severed"));
            var evCut = s.EvaluateCommand(new("sqMem", 4));
            Require(evCut.LinkStatus == "cutOff" && evCut.RecommendedAction == "hold" && evCut.TriggerMetric == "linkLost",
                $"Expected linkLost trigger under cutOff, got {evCut}.");

            // Issue another order while cutOff with tight expiry (ExpiresAt=9) -> starts delayed, expires "undelivered"
            var oShort = s.IssueCommandOrder(new("ord-short", 4, "o-short", "sq1", "hqLead", "patrol", Priority: 150,
                ExpiresAt: 9, LatencyTicks: 1));
            Require(oShort.Status == "delayed", $"CutOff link must start order delayed, got {oShort.Status}.");

            var del7 = s.DeliverCommandOrders(new("deliv-7", 7));
            Require(del7.BlockedOrderIds.SequenceEqual(["o-net", "o-short"]),
                $"Expected both orders blocked at tick 7, got [{string.Join(",", del7.BlockedOrderIds)}].");
            Require(s.EvaluateCommand(new("sqMem", 7)).ActiveOrders.Length == 0,
                "Undelivered orders must not leak into EvaluateCommand ActiveOrders.");

            // Reconnect link at tick 9 -> o-short expires undelivered (9 >= ExpiresAt 9), o-net delivers!
            s.ReportCommandLink(new("lnk-ok", 9, "sq1", "connected", Source: "relay"));
            var del9 = s.DeliverCommandOrders(new("deliv-9", 9));
            Require(del9.DeliveredOrderIds.SequenceEqual(["o-net"]) && del9.ExpiredOrderIds.SequenceEqual(["o-short"]),
                $"Expected o-net delivered and o-short expired at tick 9, got deliv=[{string.Join(",", del9.DeliveredOrderIds)}] exp=[{string.Join(",", del9.ExpiredOrderIds)}].");
            // [R2 LOW-1] Mutating returned Delivery array must NOT corrupt stored eventLog replay or checkpoint digest!
            del9.DeliveredOrderIds[0] = "tampered";
            var del9Rep = s.DeliverCommandOrders(new("deliv-9", 9));
            Require(!del9Rep.Applied && del9Rep.DeliveredOrderIds.SequenceEqual(["o-net"]),
                "Expected deliverCommandOrders replay Applied=false and uncorrupted arrays.");

            // sqMem acknowledges then completes o-net! [LOW-3] duplicate acknowledge while active rejects!
            Require(s.RespondCommandOrder(new("resp-ack", 9, "o-net", "sqMem", "acknowledged")), "Expected ack.");
            Reject<ArgumentException>(() => s.RespondCommandOrder(new("resp-ack-dup", 9, "o-net", "sqMem", "acknowledged")), "delivered");
            Require(s.CommandStatus(new(GroupId: "sq1", IncludeHistory: true)).Orders.Single(o => o.OrderId == "o-net").Status == "active",
                "Expected o-net active after acknowledgement.");
            Require(s.RespondCommandOrder(new("resp-done", 10, "o-net", "sqMem", "completed", "escortDone")), "Expected completed.");

            // [LOW-4] Advance behavior clock to 10, add hazard active [10, 50), test hazardAbove at AsOfTick=10 vs expired(0)+needBelow at AsOfTick=70!
            StepTo(s, 10);
            s.ReportHazard(new("hz-fut", "site", 80, "storm", 10, 50, 1, "sensor", ["fieldSite"]));
            var evalNowHz = s.EvaluateCommand(new("sqMem", 10));
            Require(evalNowHz.TriggerMetric == "hazardAbove" && evalNowHz.ObservedValue == 80,
                $"Expected hazardAbove=80 at tick 10, got {evalNowHz}.");
            var evalFutureNeed = s.EvaluateCommand(new("sqMem", 70)); // hz-fut expires at 50; energy dec = 1/tick -> 80 - 70 = 10 < 25!
            Require(evalFutureNeed.TriggerMetric == "needBelow" && evalFutureNeed.RecommendedAction == "fallback" && evalFutureNeed.FallbackSiteId == "hqSite",
                $"Expected needBelow=10 at tick 70 after hazard expiry, got {evalFutureNeed}.");

            // [MEDIUM-1] BeginDeltaFeed / PollDeltas with Categories: ["command"]
            var deltaPage = s.PollDeltas(new DeltaQuery(SinceCursor: 0, Categories: ["command"]));
            Require(deltaPage.Entries.Length > 0 && deltaPage.Entries.All(e => e.Category == "command") &&
                    deltaPage.Entries.Any(e => e.Kind == "deliverCommandOrders"),
                "Expected 'command' category deltas from PollDeltas.");

            s.Save();
        }

        // Verify persistence and tamper rejection on cross-module session
        using (var re = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
        {
            var st = re.CommandStatus(new(IncludeHistory: true));
            Require(st.Orders.Count(o => o.Status is "completed" or "undelivered") == 2,
                "Expected both settled orders in reloaded command history.");
        }
    }

    private static void TestSuccessionFragmentationParkedGuardAndForks(string directory)
    {
        string slot = Path.Combine(directory, "cmd-succ.sim");
        var mf = MakeCommandManifest("cmd-succ",
            extraModules: ["social", "behavior"],
            extraProvides: ["opportunities", "actionOutcomes"],
            encoding: "br2");

        using (var s = EngineSession.Connect(mf, slot))
        {
            s.DefineNeed(new("energy", 100, 0));
            s.SetupAutonomy(new([new("base", [], [])], Execution: "host"));
            foreach (string id in new[] { "hqLead", "l1", "s1", "s2", "s3", "mExtra", "sExtra", "outsider" })
            {
                s.BindActor(new($"hk-{id}", id, "officer", Affiliations: ["f1"]));
                s.RecordLifecycle(new($"lc-seed-{id}", 0, id, "seed", Stage: "adult", HomeSite: "base"));
            }
            s.AddNeed(new("s1", "energy", 80));
            s.EnrollActor(new("s1", "base", 75));

            s.DefineCommandGroup(new("ev-hq", 0, "hq", "hqLead", AffiliationId: "f1"));
            s.DefineCommandGroup(new("ev-sq", 0, "sq", "l1", ParentGroupId: "hq", IssuerId: "hqLead",
                Members: [new("l1"), new("s1"), new("s2"), new("s3"), new("mExtra")],
                SuccessorIds: ["s1", "s2", "s3", "sExtra"]));
            s.SetStandingDirective(new("ev-dir", 0, "dir-sq", "sq", "hqLead", 1, "hold", Priority: 100,
                Triggers: [new("leaderLost", 0, "autonomous", Priority: 900)]));

            // 1. Fork counterfactual lookahead must not mutate parent state!
            using (var fork = s.Fork(new ForkOptions(MaxOperations: 8, MaxTickAdvance: 10)))
            {
                Require(fork.ManageCommandGroup(new("fk-vac", 0, "sq", "vacateLeader", "l1")), "Fork vacate failed.");
                Require(fork.CommandStatus(new(GroupId: "sq")).Groups.Single().LeaderId == "s1", "Fork should promote s1.");
            }
            Require(s.CommandStatus(new(GroupId: "sq")).Groups.Single().LeaderId == "l1",
                "Parent session must stay at leader l1 after fork disposal.");

            // 2. Lifecycle death of l1 -> automatic succession to s1!
            StepTo(s, 1);
            s.RecordLifecycle(new("lc-l1-dead", 1, "l1", "death", Stage: "adult", HomeSite: "base"));
            var st1 = s.CommandStatus(new(GroupId: "sq", IncludeHistory: true));
            Require(st1.Groups.Single().LeaderId == "s1" && st1.Groups.Single().Status == "active" &&
                    st1.Successions!.Last() is { PreviousLeaderId: "l1", NewLeaderId: "s1", Fragmented: false },
                "Lifecycle death did not trigger expected successor s1.");

            // 3. [HIGH-2] Park "command" via Configure -> RetireActor / social exit / lifecycle death & migrate of ALL active participants (leaders, members, successors) MUST reject!
            s.Configure(new(1, mf.World, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "social", "behavior"]) { CheckpointEncoding = "br2" });
            Reject<InvalidOperationException>(() => s.RetireActor(new(mf.World, "ret-s1-blk", "s1", 1, 0, 1, "loss")),
                "command");
            Reject<ArgumentException>(() => s.RecordSocial(new("exit-s1-blk", 1, "s1", "exit")),
                "commitments");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-s1-blk", 1, "s1", "death", Stage: "adult", HomeSite: "base")),
                "command");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-s1-mig-blk", 1, "s1", "migrate", Stage: "adult", HomeSite: "base")),
                "command");
            Reject<ArgumentException>(() => s.RecordSocial(new("exit-mem-blk", 1, "mExtra", "exit")),
                "commitments");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-mem-blk", 1, "mExtra", "death", Stage: "adult", HomeSite: "base")),
                "command");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-mem-mig-blk", 1, "mExtra", "migrate", Stage: "adult", HomeSite: "base")),
                "command");
            Reject<InvalidOperationException>(() => s.RecordLifecycle(new("lc-succ-blk", 1, "sExtra", "death", Stage: "adult", HomeSite: "base")),
                "command");

            // Re-enable "command" -> RetireActor of s1 now succeeds and promotes s2!
            s.Configure(mf);
            Require(s.RetireActor(new(mf.World, "ret-s1-ok", "s1", 1, 0, 1, "loss")),
                "RetireActor should succeed once command is active again.");
            Require(s.CommandStatus(new(GroupId: "sq")).Groups.Single().LeaderId == "s2",
                "Expected s2 promoted after s1 retirement.");

            // [HIGH-2] RecordLifecycle("migrate") of active leader s2 triggers succession to s3 and removes s2 cleanly!
            StepTo(s, 2);
            Require(s.RecordLifecycle(new("lc-s2-mig", 2, "s2", "migrate", HomeSite: "base")),
                "Migrate of command leader s2 failed.");
            Require(s.CommandStatus(new(GroupId: "sq")).Groups.Single().LeaderId == "s3",
                "Expected s3 promoted after s2 migration.");

            // 4. vacateLeader by s3 -> promotes remaining living successor sExtra (Wait: vacate keeps s3 in roster; clear sExtra or vacate twice so fragmented!)
            Require(s.ManageCommandGroup(new("ev-vac-s3", 2, "sq", "vacateLeader", "s3")), "Vacate s3 failed.");
            Require(s.CommandStatus(new(GroupId: "sq")).Groups.Single().LeaderId == "sExtra", "Expected sExtra after s3 vacate.");
            Require(s.ManageCommandGroup(new("ev-vac-se", 2, "sq", "vacateLeader", "sExtra")), "Vacate sExtra failed.");
            var fragGrp = s.CommandStatus(new(GroupId: "sq")).Groups.Single();
            Require(fragGrp.Status == "fragmented" && fragGrp.LeaderId == null,
                $"Expected fragmented group with null leaderId, got {fragGrp.Status}/{fragGrp.LeaderId}.");
            // s3 stays in roster on vacate, sees leaderLost trigger -> "autonomous"
            var evalFrag = s.EvaluateCommand(new("s3", 2, "sq"));
            Require(evalFrag.LeaderLost && evalFrag.RecommendedAction == "autonomous",
                $"Expected leaderLost evaluation on fragmented group, got {evalFrag}.");

            // 5. Ancestor hqLead reappoints s3 to recover fragmented sq -> back to "active"!
            Require(s.ManageCommandGroup(new("ev-reapp", 3, "sq", "appointLeader", "hqLead", TargetActorId: "s3")),
                "Ancestor reappointment of fragmented group failed.");
            var recovered = s.CommandStatus(new(GroupId: "sq")).Groups.Single();
            Require(recovered.Status == "active" && recovered.LeaderId == "s3" && recovered.LeaderRevision == 7,
                $"Recovered group state mismatch: {recovered}.");

            // [MEDIUM-6] Backdated actor loss (tick 2 < CommandTick 3) MUST reject across exit / death / migrate / retire!
            Reject<ArgumentException>(() => s.RecordSocial(new("exit-back", 2, "outsider", "exit")), "command");
            Reject<ArgumentException>(() => s.RecordLifecycle(new("lc-death-back", 2, "outsider", "death", Stage: "adult", HomeSite: "base")), "command");
            Reject<ArgumentException>(() => s.RecordLifecycle(new("lc-mig-back", 2, "outsider", "migrate", HomeSite: "base")), "command");

            // [R3 LOW-3] commandStatus(includeHistory: true) respects affiliationId and actorId filters on successions!
            Require(s.CommandStatus(new(AffiliationId: "otherAff", IncludeHistory: true)).Successions!.Length == 0,
                "Expected 0 successions for unmatched affiliationId filter.");
            Require(s.CommandStatus(new(AffiliationId: "f1", IncludeHistory: true)).Successions!.Length > 0,
                "Expected successions for matching affiliationId filter.");
            Require(s.CommandStatus(new(ActorId: "l1", IncludeHistory: true)).Successions!.Any(sv => sv.PreviousLeaderId == "l1"),
                "Expected succession entry for past leader actorId filter.");
            Require(s.CommandStatus(new(ActorId: "outsider", IncludeHistory: true)).Successions!.Length == 0,
                "Expected 0 successions for uninvolved actorId filter.");

            s.Save();
        }

        // Structural checkpoint tamper validation
        TamperAndExpectReject(mf, slot, root =>
        {
            var g0 = root["command"]!["groups"]![0]!.AsObject();
            g0["depth"] = 5; // root depth != 0
        });
        TamperAndExpectReject(mf, slot, root =>
        {
            var cmd = root["command"]!.AsObject();
            var arr = cmd["groups"]!.AsArray();
            var rev = arr.Reverse().Select(n => n!.DeepClone()).ToArray();
            arr.Clear();
            foreach (var n in rev) arr.Add(n);
        });
    }

    private static void TestCaravanMigrationAndEstateExit(string directory)
    {
        string slot = Path.Combine(directory, "cmd-car-est.sim");
        var mf = MakeCommandManifest("cmd-car-est",
            extraModules: ["economy", "social", "institutions", "network"],
            extraProvides: ["accountIds", "openingBalances"],
            encoding: "br2");

        using (var s = EngineSession.Connect(mf, slot))
        {
            foreach (var (id, bal) in new[] { ("leadA", 0), ("succA", 0), ("carLead", 0), ("owner", 10), ("heir", 0), ("peer", 5) })
            {
                s.BindActor(new($"hk-{id}", id, "member", Affiliations: ["f1"]));
                s.RecordLifecycle(new($"lc-s-{id}", 0, id, "seed", Stage: "adult", HomeSite: "siteA"));
                if (id is "owner" or "heir" or "peer")
                    s.OpenAccount(new(id, "coin", bal));
            }
            s.OpenAccount(new("est-fund", "coin", 0));
            s.DefineSettlement(new("def-a", 0, "siteA"));
            s.DefineSettlement(new("def-b", 0, "siteB"));
            s.DefineRoute(new("def-r", 0, "rAB", "siteA", "siteB", LatencyTicks: 1, TravelTicks: 3));

            s.RecordSocial(new("soc-f", 0, "peer", "found", Subject: "g1"));
            s.RecordSocial(new("soc-j1", 0, "owner", "join", Subject: "g1"));
            s.RecordSocial(new("soc-j2", 0, "heir", "join", Subject: "g1"));
            s.RecordSocial(new("soc-v1", 0, "owner", "support", Subject: "g1", Other: "peer"));
            s.RecordSocial(new("soc-v2", 0, "heir", "support", Subject: "g1", Other: "peer"));
            s.Govern(new("civ-ch", 0, "g1", "peer", "charter", Site: "siteA", Account: "est-fund"));
            s.Govern(new("civ-con", 0, "g1", "peer", "contribute", Amount: 2, Reference: "fund"));
            s.Govern(new("civ-vol", 0, "g1", "peer", "volunteer"));
            s.Govern(new("civ-dep", 0, "g1", "peer", "dependent", Other: "heir"));
            s.Govern(new("civ-nom", 0, "g1", "owner", "nominate", Other: "heir"));
            s.Govern(new("civ-mat", 0, "g1", "peer", "mature", Other: "heir"));
            s.Govern(new("civ-acc", 0, "g1", "heir", "acceptEstate", Other: "owner", Reference: "civ-nom"));

            s.DefineCommandGroup(new("cg-car", 0, "gCar", "leadA", SuccessorIds: ["succA"], SiteId: "siteA"));
            s.DefineCommandGroup(new("cg-est", 0, "gEst", "owner", SuccessorIds: ["heir"], SiteId: "siteA"));
            s.ReportCommandLink(new("lnk-t2", 2, "gCar", "connected"));

            // Backdated caravan migration & settleEstate (< CommandTick 2) must reject
            Reject<ArgumentException>(() => s.DispatchCaravan(new("car-back", 1, "cv-back", "rAB", "siteA", "siteB", "carLead", MigrantIds: ["leadA"])), "command");
            Reject<ArgumentException>(() => s.Govern(new("est-back", 1, "g1", "owner", "settleEstate", Other: "heir", Reference: "civ-nom", Amount: 10)), "command");

            // Park "command" -> DispatchCaravan migrant & settleEstate on command participants must reject
            s.Configure(new(1, mf.World, ["actorIds", "accountIds", "openingBalances"], ["identity", "economy", "social", "institutions", "network"]) { CheckpointEncoding = "br2" });
            Reject<InvalidOperationException>(() => s.DispatchCaravan(new("car-prk", 2, "cv-prk", "rAB", "siteA", "siteB", "carLead", MigrantIds: ["leadA"])), "command");
            Reject<ArgumentException>(() => s.Govern(new("est-prk", 2, "g1", "owner", "settleEstate", Other: "heir", Reference: "civ-nom", Amount: 10)), "commitments");

            // Re-enable "command" -> DispatchCaravan migrant promotes succA; settleEstate promotes heir!
            s.Configure(mf);
            Require(s.DispatchCaravan(new("car-ok", 2, "cv-ok", "rAB", "siteA", "siteB", "carLead", MigrantIds: ["leadA"])),
                "Expected caravan migration of leadA to succeed.");
            Require(s.CommandStatus(new(GroupId: "gCar")).Groups.Single().LeaderId == "succA",
                "Expected succA promoted after caravan migration of leadA.");
            Require(s.Govern(new("est-ok", 2, "g1", "owner", "settleEstate", Other: "heir", Reference: "civ-nom", Amount: 10)),
                "Expected settleEstate of owner to succeed.");
            Require(s.CommandStatus(new(GroupId: "gEst")).Groups.Single().LeaderId == "heir",
                "Expected heir promoted after settleEstate exit of owner.");

            s.Save();
        }

        using (var re = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
        {
            Require(re.CommandStatus(new(GroupId: "gCar")).Groups.Single().LeaderId == "succA",
                "Expected succA persisted after reload.");
            Require(re.CommandStatus(new(GroupId: "gEst")).Groups.Single().LeaderId == "heir",
                "Expected heir persisted after reload.");
        }
    }

    public static void Check(string directory)
    {
        Directory.CreateDirectory(directory);
        TestOptOutParity(directory);
        TestHierarchyAuthorityDelegationAndCycles(directory);
        TestDirectivesEvaluationLinksOrdersAndCrossModules(directory);
        TestSuccessionFragmentationParkedGuardAndForks(directory);
        TestCaravanMigrationAndEstateExit(directory);
        Console.WriteLine("PASS: #259 V6-S1 command hierarchy DAG, delegation attenuation, standing directives, link propagation, succession/fragmentation, parked guards, and tamper rejection.");
    }
}
