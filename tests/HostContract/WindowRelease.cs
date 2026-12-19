#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class WindowReleaseContract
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
        new(1, world, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"])
        {
            CheckpointEncoding = encoding
        };

    private static JsonObject ReadBehaviorJson(string slot)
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
        return JsonNode.Parse(jsonText)!.AsObject()["behavior"]!.AsObject();
    }

    private static void TamperBehaviorAndExpectReject(HostManifest manifest, string slot, Action<JsonObject> mutate)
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

            var root = JsonNode.Parse(jsonText)!.AsObject();
            var behaviorNode = root["behavior"]!.AsObject();
            mutate(behaviorNode);

            byte[] outBody;
            if (!compressed)
            {
                outBody = Encoding.UTF8.GetBytes(root.ToJsonString());
            }
            else
            {
                using var ms = new MemoryStream();
                using (var br = new BrotliStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
                    br.Write(Encoding.UTF8.GetBytes(root.ToJsonString()));
                outBody = ms.ToArray();
            }
            byte[] digest = SHA256.HashData(outBody);
            byte[] headBytes = Encoding.UTF8.GetBytes(header);
            byte[] tampered = new byte[headBytes.Length + digest.Length + outBody.Length];
            headBytes.CopyTo(tampered, 0);
            digest.CopyTo(tampered, headBytes.Length);
            outBody.CopyTo(tampered, headBytes.Length + digest.Length);
            File.WriteAllBytes(slot, tampered);
            string hex = Convert.ToHexStringLower(digest);

            bool rejected = false;
            try
            {
                using var s = EngineSession.OpenVerified(manifest, slot, hex);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
            {
                rejected = true;
            }
            Require(rejected, "Expected OpenVerified to reject tampered agreement release checkpoint.");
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

    private static void SetupBasicDomain(EngineSession s, string execution = "host")
    {
        s.DefineNeed(new("energy", 100, 0));
        s.DefineNeed(new("dutySat", 100, 0));
        s.DefineNeed(new("followSat", 100, 0));
        s.DefineResource(new("slot", 50));
        s.DefineAction(new("checkIn", 1, "slot", 1, 1, [new("dutySat", 10)]) { AgreementOnly = true });
        s.DefineAction(new("followUp", 1, "slot", 1, 1, [new("followSat", 10)]) { AgreementOnly = true });
        s.DefineAction(new("sideDuty", 1, "slot", 1, 1, [new("followSat", 10)]));
        s.SupplyTarget(new("bay", "slot", 20, 1));
        s.SetupAutonomy(new([new("hub", [], ["bay"])], Execution: execution, Retention: 100));
        s.BindActor(new("hk-w", "w", "tech"));
        s.BindActor(new("hk-c", "ctr", "disp"));
        foreach (var aid in new[] { "w", "ctr" })
        {
            s.AddNeed(new(aid, "energy", 100));
            s.AddNeed(new(aid, "dutySat", aid == "w" ? 80 : 100));
            s.AddNeed(new(aid, "followSat", aid == "w" ? 80 : 100));
            s.EnrollActor(new(aid, "hub", 75));
        }
    }

    private static void TestOptOutParity(string directory)
    {
        string slot = Path.Combine(directory, "wr-optout.sim");
        var mf = MakeManifest("wr-opt");
        using (var s = EngineSession.Connect(mf, slot))
        {
            SetupBasicDomain(s, "host");
            var prop = new Proposal("p-opt", 1, "w", "ctr", "desk", 4,
                [new("t1", "checkIn", 1, "bay", 0, 30)]);
            Require(s.SubmitOffer(prop), "Opt-out SubmitOffer failed.");
            var dec = s.ConsiderOffer(new("p-opt", 1, "w", "desk"));
            Require(dec.Decision == "accept" && dec.TermId == "t1", "Opt-out ConsiderOffer should accept.");
            Require(s.AuthorizeOffer(new("p-opt", 1, "w", "desk", dec.TermId!, dec.Token!, true)), "Opt-out AuthorizeOffer failed.");

            var b1 = s.AdvanceAutonomy(new(1, 16, 1));
            var st1 = b1.Events.Last(e => e.Kind == "act" && e.Step?.ActionId == "checkIn").Step!;
            Require(s.RespondAutonomy(new("w", st1.Token, true)).Kind == "completed", "Opt-out completion failed.");

            var view = s.OfferStatus(new("p-opt", 1, "w", "desk"));
            Require(view.Status == "authorized" && view.WindowPolicy == null &&
                view.ReservationActive == null && view.ReservedUntil == null && view.ReleasedAt == null,
                "Opt-out OfferStatus must leave new window-release fields null.");
            Reject<ArgumentException>(() => s.SetCommitment(
                new("w", "manual-1", "desk", 1, "sideDuty", 10, 20, 40, "bay")), "Conflicting");
            s.Save();
        }

        var beh = ReadBehaviorJson(slot);
        var entry = beh["autonomy"]!["agreements"]!["entries"]!.AsArray().Single()!.AsObject();
        Require(!entry.ContainsKey("releasedAt") && !entry.ContainsKey("dutyReleases"),
            "Opt-out agreement checkpoint must omit release metadata.");
        var mindW = beh["autonomy"]!["minds"]!.AsArray().Single(m => m!["profile"]!["actorId"]!.GetValue<string>() == "w")!.AsObject();
        var goal = mindW["goals"]!.AsArray().Single()!.AsObject();
        Require(!goal.ContainsKey("fulfilledAt") && !goal["rule"]!.AsObject().ContainsKey("releaseOnFulfillment"),
            "Opt-out goal checkpoint must omit ReleaseOnFulfillment and FulfilledAt.");
    }

    private static void TestEarlyReleaseAndExclusiveContrast(string directory, string? encoding)
    {
        string tag = encoding ?? "plain";
        // 1. ReleaseOnFulfillment: pending + failed keeps reservation; confirmed release frees [tick, 30) for SetCommitment & second offer
        string relSlot = Path.Combine(directory, $"wr-rel-{tag}.sim");
        var mfRel = MakeManifest($"wr-rel-{tag}", encoding);
        ExecutionReply confirmReply;
        Endorsement end2;
        using (var s = EngineSession.Connect(mfRel, relSlot))
        {
            SetupBasicDomain(s, "mixed");
            string sid = s.ReadExecution(new()).SessionId!;
            Require(s.SetExecutor(new(sid, "w", "host", 1, 0, 0)), "w host handoff failed.");

            var p1 = new Proposal("p1", 1, "w", "ctr", "desk", 10,
                [new("t1", "checkIn", 1, "bay", 0, 30) { WindowPolicy = "releaseOnFulfillment" }]);
            Require(s.SubmitOffer(p1), "p1 SubmitOffer failed.");
            var d1 = s.ConsiderOffer(new("p1", 1, "w", "desk"));
            Require(d1.Decision == "accept", "p1 ConsiderOffer should accept.");
            Require(s.AuthorizeOffer(new("p1", 1, "w", "desk", d1.TermId!, d1.Token!, true)), "p1 AuthorizeOffer failed.");

            var cPre = s.CheckCommitmentConflict(new("w", 10, 20));
            Require(cPre.Conflicts && cPre.ReservedUntil == 30 && cPre.FreedAt == null &&
                cPre.BlockingReservations.Length == 1 &&
                cPre.BlockingReservations[0] is
                {
                    ProposalId: "p1",
                    WindowPolicy: "releaseOnFulfillment",
                    Fulfilled: false,
                    ReservationActive: true,
                    ReservedUntil: 30,
                    FreedAt: null,
                    Status: "reserved"
                },
                $"Expected reserved blocking reservation before completion, got {cPre}.");

            // While pending or after ambiguous/failed completion: reservation stays!
            var ev0 = s.AdvanceAutonomy(new(0, 16, 1) { SessionId = sid }).Events.Single(e => e.Kind == "act");
            Require(s.CheckCommitmentConflict(new("w", 10, 20)).Conflicts, "Pending step must keep reservation.");
            s.AdvanceAutonomy(new(1, 16, 2) { SessionId = sid });
            var failEv = s.RespondExecution(new(sid, "w", 1, ev0.Step!.Token, false));
            Require(failEv.Kind == "declined", "Expected declined on ambiguous/failed reply.");
            Require(s.CheckCommitmentConflict(new("w", 10, 20)).Conflicts, "Failed outcome must keep reservation.");
            Reject<ArgumentException>(() => s.SetCommitment(
                new("w", "manual-block", "desk", 1, "sideDuty", 10, 20, 40, "bay")), "Conflicting");
            var p2Def = new Proposal("p2-def", 1, "w", "ctr", "desk", 12,
                [new("t2", "followUp", 1, "bay", 10, 20)]);
            Require(s.SubmitOffer(p2Def), "p2-def SubmitOffer failed.");
            Require(s.ConsiderOffer(new("p2-def", 1, "w", "desk")).Decision == "defer",
                "Overlapping second offer must defer while reservation active.");

            // Retry & confirm completion early at tick 2 -> unused [2, 30) released!
            var b2 = s.AdvanceAutonomy(new(2, 16, 3) { SessionId = sid });
            var stepOk = b2.Events.Last(e => e.Kind == "act" && e.Step?.ActionId == "checkIn").Step!;
            confirmReply = new ExecutionReply(sid, "w", 1, stepOk.Token, true);
            Require(s.RespondExecution(confirmReply).Kind == "completed", "Expected confirmed checkIn completion.");

            var v1 = s.OfferStatus(new("p1", 1, "w", "desk"));
            Require(v1 is { Status: "authorized", WindowPolicy: "releaseOnFulfillment", ReservationActive: false, ReservedUntil: 2, ReleasedAt: 2 },
                $"Unexpected OfferStatus after release: {v1}.");
            var cFreed = s.CheckCommitmentConflict(new("w", 10, 20));
            Require(!cFreed.Conflicts && cFreed.BlockingReservations.Length == 0 && cFreed.ReservedUntil == null &&
                cFreed.FreedAt == 2 && cFreed.RelevantReservations.Length == 1 &&
                cFreed.RelevantReservations[0] is
                {
                    ProposalId: "p1",
                    WindowPolicy: "releaseOnFulfillment",
                    Fulfilled: true,
                    FulfilledAt: 2,
                    ReservationActive: false,
                    ReservedUntil: 2,
                    FreedAt: 2,
                    Status: "releasedOnFulfillment"
                },
                $"Expected freed conflict view after confirmation, got {cFreed}.");

            // Now submit & authorize second one-shot agreement p2 in [10, 20) (also exercises goal pruning + preserved history!)
            var p2 = new Proposal("p2", 1, "w", "ctr", "desk", 12,
                [new("t2", "followUp", 1, "bay", 10, 20)]);
            Require(s.SubmitOffer(p2), "p2 SubmitOffer failed.");
            var d2 = s.ConsiderOffer(new("p2", 1, "w", "desk"));
            Require(d2.Decision == "accept" && d2.TermId == "t2", $"Expected p2 accept after release, got {d2}.");
            end2 = new Endorsement("p2", 1, "w", "desk", d2.TermId!, d2.Token!, true);
            Require(s.AuthorizeOffer(end2), "p2 AuthorizeOffer failed.");
            Require(s.ReadAutonomy(new("w")).Actor!.Goals!.Length == 1,
                "Expected released p1 goal pruned upon p2 authorization.");
            s.Save();
        }

        // Reopen, replay exact Confirm + Authorize receipts (no double charge!), then execute p2 cleanly in [10, 20)
        using (var re = EngineSession.OpenVerified(mfRel, relSlot, CheckpointDigestHex(relSlot)))
        {
            string reSid = re.ReadExecution(new()).SessionId!;
            Require(re.RespondExecution(confirmReply with { SessionId = reSid }).Kind == "completed", "Replay RespondExecution should return cached completed.");
            Require(!re.AuthorizeOffer(end2), "Replay AuthorizeOffer should return false.");
            Require(re.ReadBehavior(new(TargetId: "bay")).Stock!.Units == 19,
                "Receipt replay must not double-consume target stock.");
            var v1Re = re.OfferStatus(new("p1", 1, "w", "desk"));
            Require(v1Re is { ReleasedAt: 2, ReservedUntil: 2, ReservationActive: false },
                "Pruned p1 OfferStatus must survive reopen.");
            var cRe = re.CheckCommitmentConflict(new("w", 10, 20));
            Require(cRe.Conflicts && cRe.RelevantReservations.Any(r => r.ProposalId == "p1" && r.Status == "releasedOnFulfillment" && r.FreedAt == 2),
                "Historical released p1 must survive goal pruning and reload in RelevantReservations.");

            var bFollow = re.AdvanceAutonomy(new(11, 16, 4) { SessionId = reSid });
            var stFollow = bFollow.Events.Last(e => e.Kind == "act" && e.Step?.ActionId == "followUp").Step!;
            Require(re.RespondExecution(new(reSid, "w", 1, stFollow.Token, true)).Kind == "completed", "followUp completion failed.");
            Require(re.ReadBehavior(new(TargetId: "bay")).Stock!.Units == 18, "followUp should consume 1 unit cleanly.");
        }

        // Verify manual SetCommitment in [10, 20) also succeeds right after early release, prunes released goal,
        // retires DutyActive / DutyWatchActive help concerns, and unpins action definition.
        string manSlot = Path.Combine(directory, $"wr-man-{tag}.sim");
        var mfMan = MakeManifest($"wr-man-{tag}", encoding);
        using (var s = EngineSession.Connect(mfMan, manSlot))
        {
            SetupBasicDomain(s, "host");
            var p1 = new Proposal("p-man", 1, "w", "ctr", "desk", 10,
                [new("t1", "checkIn", 1, "bay", 0, 30) { WindowPolicy = "releaseOnFulfillment" }]);
            Require(s.SubmitOffer(p1), "p-man SubmitOffer failed.");
            var d1 = s.ConsiderOffer(new("p-man", 1, "w", "desk"));
            Require(s.AuthorizeOffer(new("p-man", 1, "w", "desk", d1.TermId!, d1.Token!, true)), "p-man AuthorizeOffer failed.");
            string manGoalId = s.OfferStatus(new("p-man", 1, "w", "desk")).GoalId!;
            Require(s.SetHelpConcern(new("w", "c-goal", 1, 0, 50, 2, "assist", [new("ctr", "assist", true)], GoalId: manGoalId)),
                "Expected active GoalId help concern registration before release.");
            Require(s.SetHelpConcern(new("w", "c-need", 1, 0, 50, 2, "assist", [new("ctr", "assist", true)], NeedId: "dutySat", Below: 90, GoalId: manGoalId)),
                "Expected active NeedId+GoalId help concern registration before release.");

            var b = s.AdvanceAutonomy(new(1, 16, 1));
            var st = b.Events.Last(e => e.Kind == "act").Step!;
            Require(s.RespondAutonomy(new("w", st.Token, true)).Kind == "completed", "p-man completion failed.");
            s.AdvanceAutonomy(new(2, 16, 2));

            var concerns = s.ReadAutonomy(new("w")).Actor!.HelpConcerns!;
            Require(concerns.All(c => c.State == "withdrawn"),
                "Early-released fulfilled duty must withdraw both GoalId and NeedId+GoalId help concerns.");
            Reject<ArgumentException>(() => s.SetHelpConcern(
                new("w", "c-late", 1, 2, 50, 2, "assist", [new("ctr", "assist", true)], GoalId: manGoalId)),
                "active subject");

            Require(s.DefineAction(new("checkIn", 2, "slot", 1, 1, [new("dutySat", 10)]) { AgreementOnly = true }).Applied,
                "Released agreement must unpin its action definition.");
            Reject<ArgumentException>(() => s.SetCommitment(new("w", manGoalId, "ops", 1, "sideDuty", 10, 20, 60, "bay")),
                "Conflicting");
            Require(s.SetCommitment(new("w", "manual-ok", "ops", 1, "sideDuty", 10, 20, 60, "bay")),
                "SetCommitment in freed [10, 20) must succeed.");
            var manGoals = s.ReadAutonomy(new("w")).Actor!.Goals!;
            Require(manGoals.Length == 1 && manGoals[0].Rule.GoalId == "manual-ok",
                "Manual SetCommitment must prune early-released fulfilled agreement goals.");
            Reject<ArgumentException>(() => s.SetCommitment(new("w", manGoalId, "ops", 1, "sideDuty", 21, 25, 60, "bay")),
                "Conflicting");
            s.Save();
        }
        using (var reMan = EngineSession.OpenVerified(mfMan, manSlot, CheckpointDigestHex(manSlot)))
        {
            Require(reMan.ReadAutonomy(new("w")).Actor!.Goals!.Single().Rule.GoalId == "manual-ok",
                "Expected manual-ok commitment preserved after verified reopen.");
        }

        // 2. Exclusive standby contrast (WindowPolicy = "exclusiveThroughEnd"): fulfilled early at tick 1 stays blocked until tick 30
        string exSlot = Path.Combine(directory, $"wr-excl-{tag}.sim");
        var mfEx = MakeManifest($"wr-excl-{tag}", encoding);
        using (var s = EngineSession.Connect(mfEx, exSlot))
        {
            SetupBasicDomain(s, "host");
            var pEx = new Proposal("p-ex", 1, "w", "ctr", "desk", 10,
                [new("t1", "checkIn", 1, "bay", 0, 30) { WindowPolicy = "exclusiveThroughEnd" }]);
            Require(s.SubmitOffer(pEx), "pEx SubmitOffer failed.");
            var dEx = s.ConsiderOffer(new("p-ex", 1, "w", "desk"));
            Require(s.AuthorizeOffer(new("p-ex", 1, "w", "desk", dEx.TermId!, dEx.Token!, true)), "pEx AuthorizeOffer failed.");

            var b = s.AdvanceAutonomy(new(1, 16, 1));
            var st = b.Events.Last(e => e.Kind == "act").Step!;
            Require(s.RespondAutonomy(new("w", st.Token, true)).Kind == "completed", "pEx completion failed.");

            var vEx = s.OfferStatus(new("p-ex", 1, "w", "desk"));
            Require(vEx is { WindowPolicy: "exclusiveThroughEnd", ReservationActive: true, ReservedUntil: 30, ReleasedAt: null },
                $"Expected exclusive OfferStatus, got {vEx}.");
            var cEx = s.CheckCommitmentConflict(new("w", 10, 20));
            Require(cEx.Conflicts && cEx.ReservedUntil == 30 && cEx.FreedAt == null &&
                cEx.BlockingReservations.Single() is
                {
                    WindowPolicy: "exclusiveThroughEnd",
                    Fulfilled: true,
                    FulfilledAt: null,
                    ReservationActive: true,
                    Status: "reserved"
                },
                $"Expected exclusive reservation still blocking at tick 1, got {cEx}.");

            Reject<ArgumentException>(() => s.SetCommitment(
                new("w", "manual-ex", "ops", 1, "sideDuty", 10, 20, 60, "bay")), "Conflicting");
            var p2Ex = new Proposal("p2-ex", 1, "w", "ctr", "desk", 12,
                [new("t2", "followUp", 1, "bay", 10, 20)]);
            Require(s.SubmitOffer(p2Ex), "p2Ex SubmitOffer failed.");
            Require(s.ConsiderOffer(new("p2-ex", 1, "w", "desk")).Decision == "defer",
                "Exclusive standby must defer overlapping second offer.");
            Reject<ArgumentException>(() => s.DefineAction(new("checkIn", 2, "slot", 1, 1, [new("dutySat", 10)]) { AgreementOnly = true }),
                "pinned");

            s.AdvanceAutonomy(new(30, 16, 2));
            var cExp = s.CheckCommitmentConflict(new("w", 10, 20));
            Require(!cExp.Conflicts && cExp.FreedAt == 30 && cExp.RelevantReservations.Single().Status == "expired",
                $"Expected expired standby at tick 30, got {cExp}.");
        }
    }

    private static void TestCrossedConsentPermitsAndLinkedDuty(string directory)
    {
        string slot = Path.Combine(directory, "wr-consent-linked.sim");
        var mf = MakeManifest("wr-cl", "br2");
        using (var s = EngineSession.Connect(mf, slot))
        {
            SetupBasicDomain(s, "host");
            s.BindActor(new("hk-ext", "ext", "external"));

            // Invalid WindowPolicy values and manual SetCommitment ReleaseOnFulfillment rejected
            Reject<ArgumentException>(() => s.SubmitOffer(new("p-bad", 1, "w", "ctr", "desk", 4,
                [new("t1", "checkIn", 1, "bay", 0, 30) { WindowPolicy = "earlyFree" }])), "term");
            Reject<ArgumentException>(() => s.SetCommitment(new("w", "bad-man", "desk", 1, "sideDuty", 0, 10, 50, "bay")
            {
                ReleaseOnFulfillment = true
            }), "Invalid commitment");

            // External PermitOffer binds exact WindowPolicy; mismatched WindowPolicy rejected on SubmitOffer
            var extPropExcl = new Proposal("p-ext", 1, "w", "ext", "desk", 4,
                [new("t1", "checkIn", 1, "bay", 0, 30) { WindowPolicy = "exclusiveThroughEnd" }])
            { IdentityRevision = 1 };
            var extPropRel = extPropExcl with
            {
                Terms = [new("t1", "checkIn", 1, "bay", 0, 30) { WindowPolicy = "releaseOnFulfillment" }]
            };
            Require(s.PermitOffer(new(mf.World, extPropExcl, 1, 0, 4, true)), "PermitOffer failed.");
            Reject<ArgumentException>(() => s.SubmitOffer(extPropRel), "Unavailable party");

            // Crossed consent: changing WindowPolicy across revisions invalidates prior consent token
            var propV1 = new Proposal("p-cross", 1, "w", "ctr", "desk", 5,
                [new("t1", "checkIn", 1, "bay", 0, 30) { WindowPolicy = "releaseOnFulfillment" }]);
            Require(s.SubmitOffer(propV1), "SubmitOffer v1 failed.");
            var d1 = s.ConsiderOffer(new("p-cross", 1, "w", "desk"));
            var propV2 = new Proposal("p-cross", 2, "w", "ctr", "desk", 5,
                [new("t1", "checkIn", 1, "bay", 0, 30) { WindowPolicy = "exclusiveThroughEnd" }]);
            Require(s.SubmitOffer(propV2), "SubmitOffer v2 failed.");
            Reject<ArgumentException>(() => s.AuthorizeOffer(new("p-cross", 2, "w", "desk", "t1", d1.Token!, true)),
                "Consent missing");
            Reject<ArgumentException>(() => s.AuthorizeOffer(new("p-cross", 1, "w", "desk", "t1", d1.Token!, true)),
                "Incorrect proposal");

            // Periodic LinkedDuty with ReleaseOnFulfillment rejected
            s.ReportEntitlement(new(mf.World, "ent-1", "desk", 1, 0, 60, true, false, "hub", "bay"));
            Reject<ArgumentException>(() => s.SubmitOffer(new("p-link-bad", 1, "w", "ctr", "desk", 5,
                [new("tb")
                {
                    ValidUntil = 30,
                    Duties = [new("d1", "checkIn", 1, "bay", 0, 5, Period: 10) { WindowPolicy = "releaseOnFulfillment" }],
                    Rights = [new("r1", "ent-1", 0, 20, false, "followUp", 1, "bay", MaxUses: 1)]
                }])), "linked duty");

            // Valid LinkedDuty one-shot with WindowPolicy = "releaseOnFulfillment" + right [0, 5)
            var linkedProp = new Proposal("p-link", 1, "w", "ctr", "desk", 5,
                [new("tb")
                {
                    ValidUntil = 30,
                    Duties = [new("d1", "checkIn", 1, "bay", 0, 30, Period: 0, Importance: 80) { WindowPolicy = "releaseOnFulfillment" }],
                    Rights = [new("r1", "ent-1", 0, 5, false, "followUp", 1, "bay", MaxUses: 1)]
                }]);
            Require(s.SubmitOffer(linkedProp), "Linked SubmitOffer failed.");
            var dl = s.ConsiderOffer(new("p-link", 1, "w", "desk"));
            Require(dl.Decision == "accept", $"Expected linked accept, got {dl}.");
            Require(s.AuthorizeOffer(new("p-link", 1, "w", "desk", "tb", dl.Token!, true)), "Linked AuthorizeOffer failed.");

            var b1 = s.AdvanceAutonomy(new(1, 16, 1));
            var stD1 = b1.Events.Last(e => e.Kind == "act" && e.Step?.ActionId == "checkIn").Step!;
            Require(s.RespondAutonomy(new("w", stD1.Token, true)).Kind == "completed", "Linked d1 completion failed.");

            var clFreed = s.CheckCommitmentConflict(new("w", 10, 20));
            Require(!clFreed.Conflicts && clFreed.FreedAt == 1 &&
                clFreed.RelevantReservations.Single() is
                {
                    ProposalId: "p-link",
                    WindowPolicy: "releaseOnFulfillment",
                    Fulfilled: true,
                    FulfilledAt: 1,
                    ReservationActive: false,
                    Status: "releasedOnFulfillment"
                },
                $"Expected linked duty release at tick 1, got {clFreed}.");
            Require(s.DefineAction(new("checkIn", 2, "slot", 1, 1, [new("dutySat", 10)]) { AgreementOnly = true }).Applied,
                "Released linked one-shot duty should unpin its action.");
            Require(s.SetCommitment(new("w", "manual-after-link", "ops", 1, "sideDuty", 10, 20, 40, "bay")),
                "Expected manual SetCommitment in freed [10, 20) after linked duty release.");
            string linkedDutyGoalId = clFreed.RelevantReservations.Single().GoalId;
            Reject<ArgumentException>(() => s.SetCommitment(new("w", linkedDutyGoalId, "ops", 1, "sideDuty", 21, 25, 40, "bay")),
                "Conflicting");
            s.Save();
        }
        using (var re = EngineSession.OpenVerified(mf, slot, CheckpointDigestHex(slot)))
        {
            var cRe = re.CheckCommitmentConflict(new("w", 10, 20));
            Require(!cRe.Conflicts && cRe.FreedAt == 1 && cRe.RelevantReservations.Single().Status == "releasedOnFulfillment",
                "Linked release state mismatch across reopen.");
        }
    }

    private static void TestTamperRejections(string directory)
    {
        // 1. Forge releasedAt on an exclusive agreement -> reject
        string exclSlot = Path.Combine(directory, "wr-tamper-ex.sim");
        var mfEx = MakeManifest("wr-tamper-ex");
        using (var s = EngineSession.Connect(mfEx, exclSlot))
        {
            SetupBasicDomain(s, "host");
            var prop = new Proposal("p-ex-t", 1, "w", "ctr", "desk", 4,
                [new("t1", "checkIn", 1, "bay", 0, 30) { WindowPolicy = "exclusiveThroughEnd" }]);
            s.SubmitOffer(prop);
            var dec = s.ConsiderOffer(new("p-ex-t", 1, "w", "desk"));
            s.AuthorizeOffer(new("p-ex-t", 1, "w", "desk", "t1", dec.Token!, true));
            var st = s.AdvanceAutonomy(new(1, 16, 1)).Events.Last(e => e.Kind == "act").Step!;
            s.RespondAutonomy(new("w", st.Token, true));
            s.Save();
        }
        TamperBehaviorAndExpectReject(mfEx, exclSlot, beh =>
        {
            beh["autonomy"]!["agreements"]!["entries"]![0]!.AsObject()["releasedAt"] = 1;
        });

        // 2. Forge fulfilledAt without releasedAt, and forge missing fulfilledAt when releasedAt set -> reject
        string relSlot = Path.Combine(directory, "wr-tamper-rel.sim");
        var mfRel = MakeManifest("wr-tamper-rel", "br2");
        using (var s = EngineSession.Connect(mfRel, relSlot))
        {
            SetupBasicDomain(s, "host");
            var prop = new Proposal("p-rel-t", 1, "w", "ctr", "desk", 4,
                [new("t1", "checkIn", 1, "bay", 0, 30) { WindowPolicy = "releaseOnFulfillment" }]);
            s.SubmitOffer(prop);
            var dec = s.ConsiderOffer(new("p-rel-t", 1, "w", "desk"));
            s.AuthorizeOffer(new("p-rel-t", 1, "w", "desk", "t1", dec.Token!, true));
            var st = s.AdvanceAutonomy(new(1, 16, 1)).Events.Last(e => e.Kind == "act").Step!;
            s.RespondAutonomy(new("w", st.Token, true));
            s.Save();
        }
        TamperBehaviorAndExpectReject(mfRel, relSlot, beh =>
        {
            var entry = beh["autonomy"]!["agreements"]!["entries"]![0]!.AsObject();
            entry.Remove("releasedAt");
        });
        TamperBehaviorAndExpectReject(mfRel, relSlot, beh =>
        {
            var mindW = beh["autonomy"]!["minds"]!.AsArray().Single(m => m!["profile"]!["actorId"]!.GetValue<string>() == "w")!.AsObject();
            mindW["goals"]![0]!.AsObject().Remove("fulfilledAt");
        });
        TamperBehaviorAndExpectReject(mfRel, relSlot, beh =>
        {
            var entry = beh["autonomy"]!["agreements"]!["entries"]![0]!.AsObject();
            entry.Remove("releasedAt");
            var mindW = beh["autonomy"]!["minds"]!.AsArray().Single(m => m!["profile"]!["actorId"]!.GetValue<string>() == "w")!.AsObject();
            mindW["goals"]!.AsArray().RemoveAt(0);
        });
    }

    public static void Check(string directory)
    {
        Directory.CreateDirectory(directory);
        TestOptOutParity(directory);
        TestEarlyReleaseAndExclusiveContrast(directory, null);
        TestEarlyReleaseAndExclusiveContrast(directory, "br2");
        TestCrossedConsentPermitsAndLinkedDuty(directory);
        TestTamperRejections(directory);
        Console.WriteLine("PASS: #212 window release on fulfillment, conflict view, exclusive standby, linked duties, reload/replay, crossed consent, and tamper rejection.");
    }
}
