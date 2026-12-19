#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class LinkedAgreementsContract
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

    private static HostManifest MakeManifest(string world, string? encoding = null, bool withMemory = false, bool withSocial = false) =>
        new(1, world,
            withMemory ? ["actorIds", "witnesses", "opportunities", "actionOutcomes"] : ["actorIds", "opportunities", "actionOutcomes"],
            withSocial
                ? (withMemory ? ["identity", "behavior", "social", "memory"] : ["identity", "behavior", "social"])
                : (withMemory ? ["identity", "behavior", "memory"] : ["identity", "behavior"]))
        {
            CheckpointEncoding = encoding
        };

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

            byte[] nextPayload;
            if (!compressed)
            {
                nextPayload = Encoding.UTF8.GetBytes(root.ToJsonString());
            }
            else
            {
                using var ms = new MemoryStream();
                using (var br = new BrotliStream(ms, CompressionMode.Compress, leaveOpen: true))
                    br.Write(Encoding.UTF8.GetBytes(root.ToJsonString()));
                nextPayload = ms.ToArray();
            }
            byte[] digest = SHA256.HashData(nextPayload);
            using (var fs = File.Create(slot))
            {
                var hdrBytes = Encoding.UTF8.GetBytes(header);
                fs.Write(hdrBytes);
                fs.Write(digest);
                fs.Write(nextPayload);
            }
            Reject<InvalidDataException>(() =>
            {
                using var _ = EngineSession.Connect(manifest, slot);
            });
        }
        finally
        {
            File.WriteAllBytes(slot, original);
        }
    }

    private static void SetupLabWorld(EngineSession s, string execution = "sim")
    {
        s.DefineNeed(new("access", 100, 1, Weight: 2));
        s.DefineNeed(new("energy", 100, 0, Weight: 1));
        s.DefineNeed(new("duty", 100, 0, Weight: 1));
        s.DefineResource(new("slot", 50));
        s.DefineResource(new("labSlot", 50));
        s.DefineAction(new("shift", 1, "slot", 1, 2, [new("duty", 1), new("energy", -5)], Cost: 10)
        {
            AgreementOnly = true,
            Family = "research"
        });
        s.DefineAction(new("useLab", 1, "labSlot", 1, 2, [new("access", 30)])
        {
            AgreementOnly = true,
            Family = "analysis"
        });
        s.SupplyTarget(new("shiftBoard", "slot", 30, 1));
        s.SupplyTarget(new("labBay", "labSlot", 30, 1));
        s.SetupAutonomy(new([new("campus", [], ["shiftBoard", "labBay"])], Execution: execution));
    }

    private static void EnrollActor(EngineSession s, string actorId, string role = "researcher",
        int accessLevel = 60, int energyLevel = 100, int dutyLevel = 100, string[]? tags = null, bool withWitness = false)
    {
        s.BindActor(new(actorId, actorId, role, Tags: tags, Capabilities: withWitness ? ["witness"] : null));
        if (withWitness) s.RegisterActor(actorId);
        s.AddNeed(new(actorId, "access", accessLevel));
        s.AddNeed(new(actorId, "energy", energyLevel));
        s.AddNeed(new(actorId, "duty", dutyLevel));
        s.EnrollActor(new(actorId, "campus", Threshold: 95));
    }

    public static void Check(string root)
    {
        Directory.CreateDirectory(root);
        CheckCapabilitiesAndOptOutParity(root);
        CheckRecurringOverlapOracle();
        CheckAccessOnlyOffer(root);
        CheckLinkedExchangeCounterAndDefensiveCopies(root);
        CheckAntiHalfActivation(root);
        CheckExclusiveContentionAndRetirement(root);
        CheckHostDenialAndVerification(root);
        CheckWithdrawalNoticeAndEntitlementLossTermination(root);
        CheckPersistenceBr2ForkAndTamper(root);
        CheckChallengerEdgeCases(root);
        CheckRound2ChallengerFixes(root);
        CheckRound3ChallengerFixes(root);
        Console.WriteLine("PASS: LinkedAgreements contract (#192) all 12 scenarios verified.");
    }

    private static void CheckCapabilitiesAndOptOutParity(string root)
    {
        var caps = ModuleCatalog.Capabilities();
        Require(caps["linkedAgreement"].Module == "behavior" && caps["linkedAgreement"].Version == 1,
            "Expected linkedAgreement capability v1 on behavior.");
        var beh = ModuleCatalog.Describe().Single(m => m.Id == "behavior");
        Require(beh.LinkedAgreementVersion == 1 &&
            beh.Operations.Contains("reportEntitlement") &&
            beh.Operations.Contains("withdrawAgreement") &&
            beh.Operations.Contains("entitlementStatus"),
            "Behavior module missing linked agreement capability or operations.");

        string slotA = Path.Combine(root, "optout-a.sim");
        string slotB = Path.Combine(root, "optout-b.sim");
        byte[] BuildLegacy(string path)
        {
            var cfg = MakeManifest("optout-world");
            using (var s = EngineSession.Connect(cfg, path))
            {
                SetupLabWorld(s, "sim");
                EnrollActor(s, "alice", dutyLevel: 80);
                EnrollActor(s, "broker");
                var p = new Proposal("leg-1", 1, "alice", "broker", "council", 5,
                    [new OfferTerm("t0", "shift", 1, "shiftBoard", 0, 6)]);
                Require(s.SubmitOffer(p), "Legacy submit failed.");
                var d = s.ConsiderOffer(new("leg-1", 1, "alice", "council"));
                Require(d.Decision == "accept" && d.TermId == "t0", "Legacy accept expected.");
                Require(s.AuthorizeOffer(new("leg-1", 1, "alice", "council", "t0", d.Token!, true)),
                    "Legacy authorize failed.");
                var st = s.OfferStatus(new("leg-1", 1, "alice", "council"));
                Require(st.Status == "authorized" && st.GoalIds == null && st.RightIds == null && st.Rights == null,
                    "Legacy OfferStatus leaked linked fields.");
                s.AdvanceAutonomy(new(6, 32, 1));
                s.Save();
            }
            return File.ReadAllBytes(path);
        }
        Require(BuildLegacy(slotA).SequenceEqual(BuildLegacy(slotB)), "Legacy agreement checkpoint is not deterministic.");
    }

    private static void CheckRecurringOverlapOracle()
    {
        static bool Brute(long sA, long eA, int pA, long uA, long sB, long eB, int pB, long uB, long fromTick)
        {
            var pts = new HashSet<long>();
            void Enum(long s, long e, int p, long u, Action<long, long> emit)
            {
                if (s >= e || u <= fromTick) return;
                long dur = e - s;
                if (p == 0)
                {
                    long cs = Math.Max(s, fromTick), ce = Math.Min(e, u);
                    if (cs < ce) emit(cs, ce);
                    return;
                }
                for (long k = 0; ; k++)
                {
                    long ws = s + k * p;
                    if (ws >= u) break;
                    long we = Math.Min(ws + dur, u);
                    long cs = Math.Max(ws, fromTick);
                    if (cs < we) emit(cs, we);
                }
            }
            var aList = new List<(long s, long e)>();
            Enum(sA, eA, pA, uA, (x, y) => aList.Add((x, y)));
            bool hit = false;
            Enum(sB, eB, pB, uB, (bx, by) =>
            {
                foreach (var (ax, ay) in aList)
                    if (ax < by && bx < ay) hit = true;
            });
            return hit;
        }

        var rng = new Random(192_2026);
        for (int i = 0; i < 600; i++)
        {
            long sA = rng.Next(0, 40);
            int pA = rng.Next(0, 4) == 0 ? 0 : rng.Next(2, 25);
            long dA = pA == 0 ? rng.Next(1, 30) : rng.Next(1, pA + 1);
            long eA = sA + dA;
            long uA = rng.Next((int)eA, (int)eA + 80);

            long sB = rng.Next(0, 40);
            int pB = rng.Next(0, 4) == 0 ? 0 : rng.Next(2, 25);
            long dB = pB == 0 ? rng.Next(1, 30) : rng.Next(1, pB + 1);
            long eB = sB + dB;
            long uB = rng.Next((int)eB, (int)eB + 80);

            long fromTick = rng.Next(0, 45);
            bool expected = Brute(sA, eA, pA, uA, sB, eB, pB, uB, fromTick);
            bool actual = Behavior.RecurringOverlap(sA, eA, pA, uA, sB, eB, pB, uB, fromTick);
            Require(actual == expected,
                $"Oracle mismatch i={i}: A=({sA},{eA},{pA},{uA}) B=({sB},{eB},{pB},{uB}) from={fromTick} exp={expected} got={actual}");
        }

        // Specific tricky edge cases + MaxTick-scale O(log P) check:
        Require(Behavior.RecurringOverlap(0, 10, 20, 25, 22, 24, 0, 30, 5), "Trailing clipped partial must overlap.");
        Require(!Behavior.RecurringOverlap(0, 10, 20, 22, 22, 30, 0, 30, 5), "Exact boundary touch must not overlap.");
        Require(Behavior.RecurringOverlap(0, 1, 7, 1_000_000_000_000L, 4, 5, 11, 1_000_000_000_000L, 0),
            "Coprime huge horizon (4 mod 7 * j vs 0 mod 7) must overlap fast.");
        Require(!Behavior.RecurringOverlap(0, 2, 6, 1_000_000_000_000L, 2, 5, 6, 1_000_000_000_000L, 0),
            "Congruent non-intersecting huge horizon must not overlap.");

        // Challenger #1 exact counterexamples + exhaustive small-period congruence grid
        Require(Behavior.RecurringOverlap(0, 1, 7, 30, 3, 4, 5, 30, 0),
            "Challenger #1 false-negative counterexample (28 collides).");
        Require(!Behavior.RecurringOverlap(0, 1, 4, 30, 3, 4, 11, 30, 0),
            "Challenger #1 false-positive counterexample (disjoint below 30).");

        for (int pA = 1; pA <= 16; pA++)
        for (int pB = 1; pB <= 16; pB++)
        foreach (int sB in new[] { 0, 1, pB / 2, pB - 1 })
        foreach (int uMax in new[] { 25, 42 })
        {
            long dA = pA == 1 ? 1 : Math.Max(1, pA / 3);
            long dB = pB == 1 ? 1 : Math.Max(1, pB / 3);
            bool expected = Brute(0, dA, pA, uMax, sB, sB + dB, pB, uMax, 0);
            bool actual = Behavior.RecurringOverlap(0, dA, pA, uMax, sB, sB + dB, pB, uMax, 0);
            Require(actual == expected,
                $"Congruence oracle mismatch pA={pA} dA={dA} pB={pB} sB={sB} dB={dB} u={uMax}: exp={expected} got={actual}");
        }
    }

    private static void CheckAccessOnlyOffer(string root)
    {
        string slot = Path.Combine(root, "access-only.sim");
        var cfg = MakeManifest("w-access-only");
        using var s = EngineSession.Connect(cfg, slot);
        SetupLabWorld(s, "sim");
        EnrollActor(s, "alice", accessLevel: 60, dutyLevel: 100);
        EnrollActor(s, "director");

        Require(s.ReportEntitlement(new("w-access-only", "ent-lab", "board", 1, 0, 20, true, Exclusive: false, SiteId: "campus", TargetId: "labBay")),
            "Entitlement registration failed.");

        var proposal = new Proposal("p-access", 1, "alice", "director", "board", 5,
            [new OfferTerm("accessOnly")
            {
                Rights = [new LinkedRight("r-lab", "ent-lab", 0, 15, Exclusive: false, ActionId: "useLab", Version: 1, TargetId: "labBay", MaxUses: 1)],
                ValidUntil = 20
            }]);
        Require(s.SubmitOffer(proposal), "Access-only offer submit failed.");
        var dec = s.ConsiderOffer(new("p-access", 1, "alice", "board"));
        Require(dec.Decision == "accept" && dec.TermId == "accessOnly" && dec.Token != null, "Expected access-only accept.");
        Require(s.AuthorizeOffer(new("p-access", 1, "alice", "board", "accessOnly", dec.Token!, true)),
            "Expected access-only authorization.");

        var status = s.OfferStatus(new("p-access", 1, "alice", "board"));
        Require(status.Status == "authorized" && status.GoalId == null && status.GoalIds is { Length: 0 } &&
            status.RightIds!.SequenceEqual(["r-lab"]),
            "Access-only offer should activate zero goals and one right.");

        s.AdvanceAutonomy(new(6, 32, 1));
        var statusAfter = s.OfferStatus(new("p-access", 1, "alice", "board"));
        Require(statusAfter.Rights!.Single().Uses == 1, "Expected exactly 1 lab access use (MaxUses = 1).");
        var beh = s.ReadBehavior(new("alice", "labBay"));
        Require(beh.Stock!.Units == 29 && beh.Levels!.Single(l => l.NeedId == "access").Level > 80,
            "Expected lab access action effect.");
        Require(s.ReadBehavior(new(TargetId: "shiftBoard")).Stock!.Units == 30,
            "Ungoverned duty action must remain untouched when only access was accepted.");
    }

    private static void CheckLinkedExchangeCounterAndDefensiveCopies(string root)
    {
        string slot = Path.Combine(root, "linked-exchange.sim");
        var cfg = MakeManifest("w-exchange");
        using var s = EngineSession.Connect(cfg, slot);
        SetupLabWorld(s, "sim");
        EnrollActor(s, "alice", accessLevel: 50, energyLevel: 100, dutyLevel: 100);
        EnrollActor(s, "director");

        // Standalone shift (without lab access) has Cost=10 and 0 deficit at duty=100 -> declined!
        var shiftOnly = new Proposal("p-shift-only", 1, "alice", "director", "board", 5,
            [new OfferTerm("justShift", "shift", 1, "shiftBoard", 0, 6)]);
        s.SubmitOffer(shiftOnly);
        var aloneDec = s.ConsiderOffer(new("p-shift-only", 1, "alice", "board"));
        Require(aloneDec.Decision == "decline", $"Shift alone should decline, got {aloneDec.Decision}.");

        s.ReportEntitlement(new("w-exchange", "ent-bay", "board", 1, 0, 40, true, Exclusive: true,
            SiteId: "campus", TargetId: "labBay", EligibleActors: ["director", "alice"]));

        // Term 0: 3 overly expensive recurring shifts (EstimatedCost = 2000 * 3 -> net negative even with lab right)
        // Term 1: 3 balanced recurring shifts (Period=10, windows [0,4), [10,14), [20,24) <= ValidUntil 30) + lab access [0, 30)
        var linkedOffer = new Proposal("p-exchange", 1, "alice", "director", "board", 5,
            [
                new OfferTerm("heavy")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4, Period: 10, EstimatedCost: 2000)],
                    Rights = [new LinkedRight("r1", "ent-bay", 0, 30, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay", MaxUses: 2)],
                    ValidUntil = 30
                },
                new OfferTerm("balanced")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4, Period: 10, Importance: 80, EstimatedCost: 5)],
                    Rights = [new LinkedRight("r1", "ent-bay", 0, 30, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay", MaxUses: 2)],
                    ValidUntil = 30
                }
            ]);

        Require(s.SubmitOffer(linkedOffer), "Linked offer submit failed.");
        var dec = s.ConsiderOffer(new("p-exchange", 1, "alice", "board"));
        Require(dec.Decision == "counter" && dec.TermId == "balanced" && dec.Token != null,
            $"Expected counter picking balanced term, got {dec.Decision}:{dec.TermId}.");
        Require(s.AuthorizeOffer(new("p-exchange", 1, "alice", "board", "balanced", dec.Token!, true)),
            "Expected linked counter authorization.");

        // Defensive copying checks
        var pv = s.OfferStatus(new("p-exchange", 1, "alice", "board"));
        pv.GoalIds![0] = "tampered";
        pv.RightIds![0] = "tampered";
        pv.Rights![0] = pv.Rights[0] with { RightId = "tampered" };
        var pv2 = s.OfferStatus(new("p-exchange", 1, "alice", "board"));
        Require(pv2.GoalIds![0] != "tampered" && pv2.RightIds![0] == "r1" && pv2.Rights![0].RightId == "r1",
            "OfferStatus leaked mutable arrays.");

        var ev = s.EntitlementStatus(new("ent-bay"));
        ev.Entitlements[0].Report.EligibleActors![0] = "intruder";
        ev.Entitlements[0].ActiveClaims[0] = ev.Entitlements[0].ActiveClaims[0] with { ActorId = "intruder" };
        var ev2 = s.EntitlementStatus(new("ent-bay"));
        Require(ev2.Entitlements[0].Report.EligibleActors!.SequenceEqual(["alice", "director"]) &&
            ev2.Entitlements[0].ActiveClaims[0].ActorId == "alice",
            "EntitlementStatus leaked mutable arrays or unsorted EligibleActors.");

        s.AdvanceAutonomy(new(25, 64, 1));
        var m = s.ReadAutonomy(new("alice")).Actor!;
        Require(m.Goals!.Single().Fulfilled == 20, $"Expected 3rd recurring shift fulfilled at tick 20, got {m.Goals!.Single().Fulfilled}.");
        var pvEnd = s.OfferStatus(new("p-exchange", 1, "alice", "board"));
        Require(pvEnd.Rights!.Single().Uses >= 1 && pvEnd.Rights!.Single().Uses <= 2,
            "Expected lab right exercised within MaxUses.");
        Require(s.ReadBehavior(new(TargetId: "shiftBoard")).Stock!.Units == 27,
            "Expected exactly 3 shift units consumed across ticks 0, 10, 20.");
    }

    private static void CheckAntiHalfActivation(string root)
    {
        // Case A: conflicting window inserted between ConsiderOffer and AuthorizeOffer (on Duty #2!)
        {
            string slot = Path.Combine(root, "half-conflict.sim");
            using var s = EngineSession.Connect(MakeManifest("w-half-c"), slot);
            SetupLabWorld(s, "sim");
            EnrollActor(s, "alice", accessLevel: 50);
            EnrollActor(s, "director");
            s.ReportEntitlement(new("w-half-c", "ent-bay", "board", 1, 0, 40, true, Exclusive: true, TargetId: "labBay"));

            var offer = new Proposal("p-half-c", 1, "alice", "director", "board", 5,
                [new OfferTerm("bundle")
                {
                    Duties =
                    [
                        new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4),
                        new LinkedDuty("d2", "shift", 1, "shiftBoard", 10, 14)
                    ],
                    Rights = [new LinkedRight("r1", "ent-bay", 0, 40, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                    ValidUntil = 40
                }]);
            s.SubmitOffer(offer);
            var dec = s.ConsiderOffer(new("p-half-c", 1, "alice", "board"));
            Require(dec.Decision == "accept", "Expected accept before conflict.");

            // Host injects another commitment overlapping ONLY Duty #2 [10, 14)
            s.DefineAction(new("audit", 1, "slot", 1, 2, [new("duty", 1)]));
            s.SetCommitment(new("alice", "blocker", "admin", 1, "audit", 10, 14, 80, "shiftBoard"));

            Reject<ArgumentException>(() => s.AuthorizeOffer(new("p-half-c", 1, "alice", "board", "bundle", dec.Token!, true)),
                "Circumstances changed");
            var m = s.ReadAutonomy(new("alice")).Actor!;
            Require(m.Goals!.Select(g => g.Rule.GoalId).SequenceEqual(["blocker"]),
                "Half-activation added Duty #1 when Duty #2 conflicted.");
            Require(s.EntitlementStatus(new("ent-bay")).Entitlements.Single().ActiveClaims.Length == 0,
                "Half-activation allocated exclusive right when authorization failed.");
        }

        // Case B: loss of entitlement between ConsiderOffer and AuthorizeOffer
        foreach (var mode in new[] { "unavailable", "narrowUntil", "ineligible", "facilityDenied", "tagLost" })
        {
            string slot = Path.Combine(root, $"half-{mode}.sim");
            using var s = EngineSession.Connect(MakeManifest("w-half-e"), slot);
            SetupLabWorld(s, "sim");
            EnrollActor(s, "alice", accessLevel: 50, tags: mode == "tagLost" ? ["certified"] : null);
            EnrollActor(s, "director");
            s.ReportEntitlement(new("w-half-e", "ent-bay", "board", 1, 0, 40, true, Exclusive: true,
                SiteId: "campus", TargetId: "labBay", EligibleActors: ["alice"],
                RequiredTag: mode == "tagLost" ? "certified" : null));

            var offer = new Proposal("p-half-e", 1, "alice", "director", "board", 5,
                [new OfferTerm("bundle")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4)],
                    Rights = [new LinkedRight("r1", "ent-bay", 0, 30, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                    ValidUntil = 40
                }]);
            s.SubmitOffer(offer);
            var dec = s.ConsiderOffer(new("p-half-e", 1, "alice", "board"));
            Require(dec.Decision == "accept", $"Expected accept before {mode}.");

            if (mode == "unavailable")
                s.ReportEntitlement(new("w-half-e", "ent-bay", "board", 2, 0, 40, false, Exclusive: true, SiteId: "campus", TargetId: "labBay", EligibleActors: ["alice"]));
            else if (mode == "narrowUntil")
                s.ReportEntitlement(new("w-half-e", "ent-bay", "board", 2, 0, 20, true, Exclusive: true, SiteId: "campus", TargetId: "labBay", EligibleActors: ["alice"]));
            else if (mode == "ineligible")
                s.ReportEntitlement(new("w-half-e", "ent-bay", "board", 2, 0, 40, true, Exclusive: true, SiteId: "campus", TargetId: "labBay", EligibleActors: ["director"]));
            else if (mode == "facilityDenied")
                s.ReportFacility(new("alice", "campus", "gate", 1, 0, Access: false, Accepting: false, Tools: []));
            else if (mode == "tagLost")
                s.BindActor(new("alice", "alice", "researcher", Tags: [], ExpectedRevision: 1));

            Reject<ArgumentException>(() => s.AuthorizeOffer(new("p-half-e", 1, "alice", "board", "bundle", dec.Token!, true)));
            Require(s.ReadAutonomy(new("alice")).Actor!.Goals == null, $"Half-activated goal under {mode}.");
            Require(s.EntitlementStatus(new("ent-bay")).Entitlements.Single().ActiveClaims.Length == 0,
                $"Half-activated exclusive claim under {mode}.");
        }
    }

    private static void CheckExclusiveContentionAndRetirement(string root)
    {
        string slot = Path.Combine(root, "exclusive.sim");
        using var s = EngineSession.Connect(MakeManifest("w-excl"), slot);
        SetupLabWorld(s, "host");
        EnrollActor(s, "alice", accessLevel: 50);
        EnrollActor(s, "bob", accessLevel: 50);
        EnrollActor(s, "carol", accessLevel: 50);
        EnrollActor(s, "director");

        s.ReportEntitlement(new("w-excl", "bay-1", "board", 1, 0, 80, true, Exclusive: true, TargetId: "labBay"));

        Proposal MakeOffer(string pid, string who, long rStart, long rEnd) =>
            new(pid, 1, who, "director", "board", 5,
                [new OfferTerm("opt")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", rStart, rStart + 4)],
                    Rights = [new LinkedRight("r1", "bay-1", rStart, rEnd, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                    ValidUntil = rEnd
                }]);

        s.SubmitOffer(MakeOffer("p-alice", "alice", 0, 30));
        s.SubmitOffer(MakeOffer("p-bob", "bob", 10, 40));
        s.SubmitOffer(MakeOffer("p-carol", "carol", 30, 60));

        var dAlice = s.ConsiderOffer(new("p-alice", 1, "alice", "board"));
        var dBob = s.ConsiderOffer(new("p-bob", 1, "bob", "board"));
        var dCarol = s.ConsiderOffer(new("p-carol", 1, "carol", "board"));
        Require(dAlice.Decision == "accept" && dBob.Decision == "accept" && dCarol.Decision == "accept",
            "All three candidates valid before authorization.");

        Require(s.AuthorizeOffer(new("p-alice", 1, "alice", "board", "opt", dAlice.Token!, true)),
            "First exclusive authorization should succeed.");
        Reject<ArgumentException>(() => s.AuthorizeOffer(new("p-bob", 1, "bob", "board", "opt", dBob.Token!, true)),
            "Circumstances changed");
        Require(s.ReadAutonomy(new("bob")).Actor!.Goals == null, "Bob should have zero half-activated duties.");
        Require(s.AuthorizeOffer(new("p-carol", 1, "carol", "board", "opt", dCarol.Token!, true)),
            "Non-overlapping Carol exclusive window [30, 60) should succeed.");

        var claims = s.EntitlementStatus(new("bay-1")).Entitlements.Single().ActiveClaims;
        Require(claims.Select(c => c.ActorId).SequenceEqual(["alice", "carol"]), "Expected Alice and Carol claims.");

        // Cannot retire Alice while holding an active exclusive agreement!
        Reject<ArgumentException>(() => s.RetireActor(new("w-excl", "ret-1", "alice", 1, 0, 0, "departed")));
        Require(s.WithdrawAgreement(new("w-excl", "p-alice", 1, "alice", "board", "director", 0, "released")),
            "Withdrawal of Alice agreement failed.");
        Require(s.RetireActor(new("w-excl", "ret-1", "alice", 1, 0, 0, "departed")),
            "Retirement should succeed after exclusive agreement withdrawal.");
    }

    private static void CheckHostDenialAndVerification(string root)
    {
        string slot = Path.Combine(root, "host-deny.sim");
        using var s = EngineSession.Connect(MakeManifest("w-host"), slot);
        SetupLabWorld(s, "host");
        EnrollActor(s, "alice", accessLevel: 50, dutyLevel: 80);
        EnrollActor(s, "director");
        s.ReportEntitlement(new("w-host", "ent-lab", "board", 1, 0, 40, true, Exclusive: true, TargetId: "labBay"));

        var p = new Proposal("p-host", 1, "alice", "director", "board", 5,
            [new OfferTerm("opt")
            {
                Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4, Period: 10, Importance: 90)],
                Rights = [new LinkedRight("r1", "ent-lab", 0, 30, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                ValidUntil = 30
            }]);
        s.SubmitOffer(p);
        var d = s.ConsiderOffer(new("p-host", 1, "alice", "board"));
        s.AuthorizeOffer(new("p-host", 1, "alice", "board", "opt", d.Token!, true));

        // 1) Duty step [0..2)
        var b1 = s.AdvanceAutonomy(new(2, 16, 1));
        var st1 = b1.Events.Single(e => e.Kind == "act").Step!;
        Require(st1.ActionId == "shift" && st1.RightProposalId == null, "First step should be shift duty.");
        s.AdvanceAutonomy(new(2, 16, 2)); // awaiting at tick 2
        Require(s.RespondAutonomy(new("alice", st1.Token, true)).Kind == "completed", "Duty verification failed.");

        // 2) Right step [2..4)
        var b3 = s.AdvanceAutonomy(new(4, 16, 3));
        var st2 = b3.Events.Single(e => e.Kind == "act").Step!;
        Require(st2.ActionId == "useLab" && st2.RightProposalId == "p-host" && st2.RightId == "r1",
            "Expected host step bound to RightProposalId + RightId.");
        s.AdvanceAutonomy(new(4, 16, 4));
        Require(s.RespondAutonomy(new("alice", st2.Token, true)).Kind == "completed", "Right verification failed.");
        Require(s.OfferStatus(new("p-host", 1, "alice", "board")).Rights!.Single().Uses == 1, "Right use count must increment.");

        // 3) Second Right step starts [4..6), then host revokes entitlement BEFORE RespondAutonomy!
        var b5 = s.AdvanceAutonomy(new(6, 16, 5));
        var st3 = b5.Events.Single(e => e.Kind == "act").Step!;
        Require(st3.RightId == "r1", "Expected second right step.");
        s.AdvanceAutonomy(new(6, 16, 6));
        Require(s.ReportEntitlement(new("w-host", "ent-lab", "board", 2, 6, 40, false, Exclusive: true, TargetId: "labBay", Reason: "denied")),
            "Host entitlement denial failed.");
        Reject<ArgumentException>(() => s.RespondAutonomy(new("alice", st3.Token, true)), "Entitlement is no longer active");
        Require(s.RespondAutonomy(new("alice", st3.Token, false)).Kind == "declined",
            "Host must decline blocked right execution.");
        Require(s.OfferStatus(new("p-host", 1, "alice", "board")).Status == "suspended",
            "Without TerminateOnEntitlementLoss, denied entitlement should show suspended.");
        Require(s.ReadBehavior(new(TargetId: "labBay")).Stock!.Units == 29 &&
            s.OfferStatus(new("p-host", 1, "alice", "board")).Rights!.Single().Uses == 1,
            "Declined right execution must preserve settled stock and uses.");

        // Advance through tick 14: next recurring shift at 10 MUST stay blocked while entitlement is denied!
        var b7 = s.AdvanceAutonomy(new(14, 64, 7));
        Require(!b7.Events.Any(e => e.Kind == "act"), "No duty or right may execute while linked entitlement is denied.");
        Require(s.ReadAutonomy(new("alice")).Actor!.Goals!.Single().Fulfilled == 0,
            "Settled shift at tick 0 must be preserved while tick 10 remained blocked.");

        // 4) Immediate withdrawal (NoticeTicks = 0) while a host step is Waiting rejects Success=true and accepts Success=false without charge
        string slot2 = Path.Combine(root, "host-withdraw-wait.sim");
        using var s2 = EngineSession.Connect(MakeManifest("w-host-w"), slot2);
        SetupLabWorld(s2, "host");
        EnrollActor(s2, "alice", accessLevel: 50, dutyLevel: 80);
        EnrollActor(s2, "director");
        s2.ReportEntitlement(new("w-host-w", "ent-lab", "board", 1, 0, 40, true, Exclusive: true, TargetId: "labBay"));
        var pw = new Proposal("p-hw", 1, "alice", "director", "board", 5,
            [new OfferTerm("opt")
            {
                Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4, Period: 10, Importance: 90)],
                Rights = [new LinkedRight("r1", "ent-lab", 0, 30, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                ValidUntil = 30
            }]);
        s2.SubmitOffer(pw);
        var dw = s2.ConsiderOffer(new("p-hw", 1, "alice", "board"));
        s2.AuthorizeOffer(new("p-hw", 1, "alice", "board", "opt", dw.Token!, true));
        var wb1 = s2.AdvanceAutonomy(new(2, 16, 1));
        var wst1 = wb1.Events.Single(e => e.Kind == "act").Step!;
        s2.AdvanceAutonomy(new(2, 16, 2)); // awaiting at tick 2
        Require(s2.WithdrawAgreement(new("w-host-w", "p-hw", 1, "alice", "board", "director", 2, "immediateStop")),
            "Immediate withdrawal while host Waiting failed.");
        Reject<ArgumentException>(() => s2.RespondAutonomy(new("alice", wst1.Token, true)), "Outside the authorized window");
        Require(s2.RespondAutonomy(new("alice", wst1.Token, false)).Kind == "declined",
            "Host must decline immediately withdrawn duty.");
        Require(s2.ReadBehavior(new(TargetId: "shiftBoard")).Stock!.Units == 30,
            "Declined withdrawn duty must not charge stock.");

        // 5) Legacy offer overlaps inside a live recurring linked duty's [0, 30) horizon -> defer; outside [32, 38) -> accept!
        string slot3 = Path.Combine(root, "legacy-after-horizon.sim");
        using var s3 = EngineSession.Connect(MakeManifest("w-leg-h"), slot3);
        SetupLabWorld(s3, "sim");
        EnrollActor(s3, "alice", accessLevel: 50, dutyLevel: 80);
        EnrollActor(s3, "director");
        s3.ReportEntitlement(new("w-leg-h", "ent-lab", "board", 1, 0, 50, true, Exclusive: false, TargetId: "labBay"));
        var pActive = new Proposal("p-act-h", 1, "alice", "director", "board", 5,
            [new OfferTerm("opt")
            {
                Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4, Period: 10)],
                Rights = [new LinkedRight("r1", "ent-lab", 0, 30, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                ValidUntil = 30
            }]);
        s3.SubmitOffer(pActive);
        var dActive = s3.ConsiderOffer(new("p-act-h", 1, "alice", "board"));
        s3.AuthorizeOffer(new("p-act-h", 1, "alice", "board", "opt", dActive.Token!, true));
        s3.SubmitOffer(new("p-leg-in", 1, "alice", "director", "board", 5, [new OfferTerm("in", "shift", 1, "shiftBoard", 20, 26)]));
        Require(s3.ConsiderOffer(new("p-leg-in", 1, "alice", "board")).Decision == "defer",
            "Legacy offer inside active linked recurring horizon must defer.");
        s3.SubmitOffer(new("p-leg-after", 1, "alice", "director", "board", 35, [new OfferTerm("after", "shift", 1, "shiftBoard", 32, 38)]));
        var dLeg = s3.ConsiderOffer(new("p-leg-after", 1, "alice", "board"));
        Require(dLeg.Decision == "accept", $"Expected legacy post-horizon accept, got {dLeg.Decision}.");
    }

    private static void CheckWithdrawalNoticeAndEntitlementLossTermination(string root)
    {
        // A. Policy enforcement + NoticeTicks > 0 + claim release after notice expires
        {
            string slot = Path.Combine(root, "notice.sim");
            using var s = EngineSession.Connect(MakeManifest("w-notice"), slot);
            SetupLabWorld(s, "sim");
            EnrollActor(s, "alice", accessLevel: 50, dutyLevel: 80);
            EnrollActor(s, "bob", accessLevel: 50);
            EnrollActor(s, "director");
            s.ReportEntitlement(new("w-notice", "bay-n", "board", 1, 0, 50, true, Exclusive: true, TargetId: "labBay"));

            var p = new Proposal("p-notice", 1, "alice", "director", "board", 5,
                [new OfferTerm("opt")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4, Period: 10, Importance: 90)],
                    Rights = [new LinkedRight("r1", "bay-n", 0, 40, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                    ValidUntil = 40,
                    Withdrawal = new WithdrawalPolicy(ActorCanWithdraw: false, CounterpartyCanWithdraw: true, AuthorityCanWithdraw: true, NoticeTicks: 5)
                }]);
            s.SubmitOffer(p);
            var d = s.ConsiderOffer(new("p-notice", 1, "alice", "board"));
            s.AuthorizeOffer(new("p-notice", 1, "alice", "board", "opt", d.Token!, true));

            s.AdvanceAutonomy(new(4, 32, 1)); // Duty [0..2) + Right [2..4) complete!
            Require(s.ReadAutonomy(new("alice")).Actor!.Goals!.Single().Fulfilled == 0, "Expected settled shift at 0.");

            // Policy check: actor cannot withdraw; random outsider cannot withdraw
            Reject<ArgumentException>(() => s.WithdrawAgreement(new("w-notice", "p-notice", 1, "alice", "board", "alice", 4, "no")),
                "not permitted");
            Reject<ArgumentException>(() => s.WithdrawAgreement(new("w-notice", "p-notice", 1, "alice", "board", "bob", 4, "stranger")),
                "Unauthorized");

            // Counterparty withdraws at tick 4 with NoticeTicks = 5 -> effective at tick 9
            Require(s.WithdrawAgreement(new("w-notice", "p-notice", 1, "alice", "board", "director", 4, "end-of-week")),
                "Counterparty withdrawal failed.");
            var pvNotice = s.OfferStatus(new("p-notice", 1, "alice", "board"));
            Require(pvNotice.Status == "withdrawing" && pvNotice.WithdrawnEffectiveAt == 9, "Expected withdrawing status through tick 9.");

            // Inside notice [4..9), exclusive claim stays held and labBay still usable [4..6)
            s.AdvanceAutonomy(new(9, 64, 2));
            var pvAfter = s.OfferStatus(new("p-notice", 1, "alice", "board"));
            Require(pvAfter.Status == "withdrawn", "At tick 9, notice expires -> withdrawn.");
            Require(s.EntitlementStatus(new("bay-n")).Entitlements.Single().ActiveClaims.Length == 0,
                "Exclusive claim must be released once withdrawal notice expires.");

            // Settled history preserved; tick 10 recurring duty must NOT run; bob can claim bay-n from [9..30)
            s.AdvanceAutonomy(new(14, 64, 3));
            Require(s.ReadAutonomy(new("alice")).Actor!.Goals!.Single().Fulfilled == 0, "Settled tick 0 shift lost or tick 10 ran illegally.");

            var pBob = new Proposal("p-bob-next", 1, "bob", "director", "board", 16,
                [new OfferTerm("opt")
                {
                    Rights = [new LinkedRight("rb", "bay-n", 14, 30, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                    ValidUntil = 30
                }]);
            s.SubmitOffer(pBob);
            var dBob = s.ConsiderOffer(new("p-bob-next", 1, "bob", "board"));
            Require(dBob.Decision == "accept" && s.AuthorizeOffer(new("p-bob-next", 1, "bob", "board", "opt", dBob.Token!, true)),
                "Bob must be able to claim released exclusive right.");
        }

        // B. TerminateOnEntitlementLoss = true permanently ends agreement even if entitlement returns later!
        {
            string slot = Path.Combine(root, "term-loss.sim");
            using var s = EngineSession.Connect(MakeManifest("w-term"), slot);
            SetupLabWorld(s, "sim");
            EnrollActor(s, "alice", accessLevel: 50);
            EnrollActor(s, "director");
            s.ReportEntitlement(new("w-term", "bay-t", "board", 1, 0, 50, true, Exclusive: true, TargetId: "labBay"));

            var p = new Proposal("p-term", 1, "alice", "director", "board", 5,
                [new OfferTerm("opt")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4, Period: 10)],
                    Rights = [new LinkedRight("r1", "bay-t", 0, 30, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                    ValidUntil = 30,
                    Withdrawal = new WithdrawalPolicy(TerminateOnEntitlementLoss: true)
                }]);
            s.SubmitOffer(p);
            var d = s.ConsiderOffer(new("p-term", 1, "alice", "board"));
            s.AuthorizeOffer(new("p-term", 1, "alice", "board", "opt", d.Token!, true));
            s.ReportEntitlement(new("w-term", "bay-t", "board", 2, 0, 50, false, Exclusive: true, TargetId: "labBay"));
            var st = s.OfferStatus(new("p-term", 1, "alice", "board"));
            Require(st.Status == "terminated" && st.TerminatedAt == 0, "Expected permanent termination on entitlement loss.");
            s.ReportEntitlement(new("w-term", "bay-t", "board", 3, 0, 50, true, Exclusive: true, TargetId: "labBay"));
            Require(s.OfferStatus(new("p-term", 1, "alice", "board")).Status == "terminated",
                "Terminated agreement must remain terminated after entitlement restoration.");
        }
    }

    private static void CheckPersistenceBr2ForkAndTamper(string root)
    {
        string slot = Path.Combine(root, "br2-tamper.sim");
        var cfg = MakeManifest("w-br2", encoding: "br2");
        ProposalRef refP = new("p-br2", 1, "alice", "board");
        Endorsement auth;
        AgreementWithdrawal wReq = new("w-br2", "p-br2", 1, "alice", "board", "director", 4, "audit");
        EntitlementReport entRev1 = new("w-br2", "bay-b", "board", 1, 0, 40, true, Exclusive: true,
            SiteId: "campus", TargetId: "labBay", EligibleActors: ["director", "alice"]);

        using (var s = EngineSession.Connect(cfg, slot))
        {
            SetupLabWorld(s, "sim");
            EnrollActor(s, "alice", accessLevel: 50, dutyLevel: 80);
            EnrollActor(s, "director");
            s.ReportEntitlement(entRev1);
            var p = new Proposal("p-br2", 1, "alice", "director", "board", 5,
                [new OfferTerm("opt")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4, Period: 10, Importance: 90)],
                    Rights = [new LinkedRight("r1", "bay-b", 0, 30, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                    ValidUntil = 30,
                    Withdrawal = new WithdrawalPolicy(NoticeTicks: 2)
                }]);
            s.SubmitOffer(p);
            var d = s.ConsiderOffer(refP);
            auth = new("p-br2", 1, "alice", "board", "opt", d.Token!, true);
            s.AuthorizeOffer(auth);
            s.AdvanceAutonomy(new(4, 32, 1));

            // Fork isolation: withdrawing in fork leaves live state authorized!
            using (var forkSess = s.Fork(new(MaxOperations: 8, MaxTickAdvance: 10)))
            {
                Require(forkSess.WithdrawAgreement(wReq), "Fork withdraw failed.");
                Require(forkSess.OfferStatus(refP).Status == "withdrawing", "Expected withdrawing in fork.");
            }
            Require(s.OfferStatus(refP).Status == "authorized", "Fork leaked withdrawal to live world.");
            s.Save();
        }

        // Reopen idempotency checks (never duplicate duties!)
        using (var s = EngineSession.Connect(cfg, slot))
        {
            Require(!s.ReportEntitlement(entRev1), "Entitlement replay should return false.");
            Require(!s.AuthorizeOffer(auth), "Authorize replay should return false.");
            var goals = s.ReadAutonomy(new("alice")).Actor!.Goals!;
            Require(goals.Length == 1, "Replay must not duplicate duty goals.");
            Require(s.WithdrawAgreement(wReq), "Expected withdrawal on reopened save.");
            s.Save();
        }

        using (var s = EngineSession.Connect(cfg, slot))
        {
            Require(!s.WithdrawAgreement(wReq), "Withdrawal replay should return false.");
            Require(s.OfferStatus(refP).WithdrawnEffectiveAt == 6, "WithdrawnEffectiveAt not persisted.");
        }

        // Checkpoint tamper suite
        TamperBehaviorAndExpectReject(cfg, slot, b =>
        {
            b["autonomy"]!["agreements"]!["entitlements"]![0]!["available"] = false;
        });
        TamperBehaviorAndExpectReject(cfg, slot, b =>
        {
            b["autonomy"]!["agreements"]!["entries"]![0]!["withdrawnEffectiveAt"] = 10;
        });
        TamperBehaviorAndExpectReject(cfg, slot, b =>
        {
            var uses = new JsonArray { new JsonObject { ["rightId"] = "r1", ["uses"] = 99 } };
            b["autonomy"]!["agreements"]!["entries"]![0]!["rightUses"] = uses;
        });
        TamperBehaviorAndExpectReject(cfg, slot, b =>
        {
            b["autonomy"]!["minds"]![0]!.AsObject().Remove("goals");
        });
        TamperBehaviorAndExpectReject(cfg, slot, b =>
        {
            var e0 = b["autonomy"]!["agreements"]!["entries"]![0]!.DeepClone();
            var cloned = JsonNode.Parse(e0.ToJsonString())!.AsObject();
            var pObj = cloned["terms"]!.AsObject();
            pObj["proposalId"] = "p-dup";
            cloned["withdrawal"] = null;
            cloned["withdrawnEffectiveAt"] = null;
            b["autonomy"]!["agreements"]!["entries"]!.AsArray().Add(cloned);
        });
    }

    private static void CheckChallengerEdgeCases(string root)
    {
        // Findings #2 & #6: Mixed OfferTerm (linked + legacy) approving legacy term works cleanly in OfferStatus;
        // deactivated personal goal (Active = false) does not block linked offer on same window.
        {
            string slot = Path.Combine(root, "mixed-and-inactive.sim");
            using var s = EngineSession.Connect(MakeManifest("w-mix"), slot);
            SetupLabWorld(s, "sim");
            EnrollActor(s, "alice", accessLevel: 50, dutyLevel: 80);
            EnrollActor(s, "director");
            s.ReportEntitlement(new("w-mix", "ent-m", "board", 1, 0, 40, true, Exclusive: false, TargetId: "labBay"));

            // Deactivated personal commitment at [0, 4) should NOT block linked offer at [0, 4)
            s.DefineAction(new("idleTask", 1, "slot", 1, 1, [new("duty", 1)]));
            s.SetCommitment(new("alice", "inactive-p", "admin", 1, "idleTask", 0, 4, 50, "shiftBoard"));
            s.SetCommitment(new("alice", "inactive-p", "admin", 2, "idleTask", 0, 4, 50, "shiftBoard", Active: false));

            // Mixed proposal: Term 0 linked (costly -> unattractive), Term 1 legacy useLab [0, 6)
            var mixed = new Proposal("p-mix", 1, "alice", "director", "board", 5,
                [
                    new OfferTerm("linked-bad")
                    {
                        Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4, EstimatedCost: 5000)],
                        ValidUntil = 10
                    },
                    new OfferTerm("leg-good", "useLab", 1, "labBay", 0, 6)
                ]);
            s.SubmitOffer(mixed);
            var dec = s.ConsiderOffer(new("p-mix", 1, "alice", "board"));
            Require(dec.Decision == "counter" && dec.TermId == "leg-good",
                $"Mixed offer should counter with leg-good even with inactive commitment, got {dec.Decision}:{dec.TermId}.");
            Require(s.AuthorizeOffer(new("p-mix", 1, "alice", "board", "leg-good", dec.Token!, true)),
                "Mixed offer legacy term authorization failed.");
            var st = s.OfferStatus(new("p-mix", 1, "alice", "board"));
            Require(st.Status == "authorized" && st.GoalId != null && st.GoalIds == null && st.RightIds == null,
                "Mixed OfferStatus approval of legacy term must return legacy ProposalView without crashing.");
        }

        // Findings #3 & #4: RequiredTag termination (#3) andRequiredTag removal suspension across Discretionary / Procurement / HelpSeeking (#4)
        {
            string slot = Path.Combine(root, "reqtag-suspend.sim");
            var cfg = new HostManifest(1, "w-tag",
                ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
                ["identity", "social", "economy", "commerce", "behavior"]);
            using var s = EngineSession.Connect(cfg, slot);
            SetupLabWorld(s, "sim");
            // Add leisure site/action for discretionary check and buyer/freight setup for CanHire/FreightReady check
            s.BindActor(new("alice", "alice", "researcher", Tags: ["certified"], Capabilities: ["paidWork"]));
            s.BindActor(new("director", "director", "director"));
            s.BindActor(new("buyer", "buyer", "buyer"));
            s.OpenAccount(new("alice", "coin", 0));
            s.OpenAccount(new("director", "coin", 0));
            s.OpenAccount(new("buyer", "coin", 50));
            foreach (var n in new[] { ("access", 90), ("energy", 100), ("duty", 100) })
            {
                s.AddNeed(new("alice", n.Item1, n.Item2));
                s.AddNeed(new("director", n.Item1, n.Item2));
            }
            s.EnrollActor(new("alice", "campus", Threshold: 70) { Discretionary = new(Enabled: true, SelfMaintenanceWeight: 50) });
            s.EnrollActor(new("director", "campus", Threshold: 95));
            s.DefineAction(new("relax", 1, "labSlot", 1, 2, [new("access", 5)]) { Discretionary = true });

            // Terminating agreement via RequiredTag addition (#3)
            s.ReportEntitlement(new("w-tag", "ent-term-tag", "board", 1, 0, 40, true, Exclusive: true, TargetId: "labBay"));
            var pTerm = new Proposal("p-t-tag", 1, "director", "alice", "board", 5,
                [new OfferTerm("opt")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4)],
                    Rights = [new LinkedRight("r1", "ent-term-tag", 0, 30, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                    ValidUntil = 30,
                    Withdrawal = new WithdrawalPolicy(TerminateOnEntitlementLoss: true)
                }]);
            s.SubmitOffer(pTerm);
            var dT = s.ConsiderOffer(new("p-t-tag", 1, "director", "board"));
            s.AuthorizeOffer(new("p-t-tag", 1, "director", "board", "opt", dT.Token!, true));
            Require(s.ReportEntitlement(new("w-tag", "ent-term-tag", "board", 2, 0, 40, true, Exclusive: true,
                TargetId: "labBay", RequiredTag: "director-only")), "Expected RequiredTag revision.");
            var stTerm = s.OfferStatus(new("p-t-tag", 1, "director", "board"));
            Require(stTerm.Status == "terminated" && stTerm.TerminatedAt == 0 &&
                s.EntitlementStatus(new("ent-term-tag")).Entitlements.Single().ActiveClaims.Length == 0,
                "#3 Adding unmet RequiredTag must terminate TerminateOnEntitlementLoss agreement and release exclusive claim.");

            // Suspending agreement via BindActor removing RequiredTag (#4) -> FreightReady, Discretionary, and HelpConcerns consistent
            s.ReportEntitlement(new("w-tag", "ent-susp-tag", "board", 1, 0, 50, true, Exclusive: false,
                TargetId: "labBay", RequiredTag: "certified"));
            var pSusp = new Proposal("p-s-tag", 1, "alice", "director", "board", 5,
                [new OfferTerm("opt")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4, Importance: 90)],
                    Rights = [new LinkedRight("r1", "ent-susp-tag", 0, 30, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                    ValidUntil = 30
                }]);
            s.SubmitOffer(pSusp);
            var dS = s.ConsiderOffer(new("p-s-tag", 1, "alice", "board"));
            s.AuthorizeOffer(new("p-s-tag", 1, "alice", "board", "opt", dS.Token!, true));
            var suspGoalId = s.OfferStatus(new("p-s-tag", 1, "alice", "board")).GoalId!;

            // With tag present at tick 0, procurement sourcing cannot hire Alice because FreightReady sees active commitment!
            s.Trade(new("stock-tag", "stock", "director", 0, Site: "campus", Good: "kit", Units: 1));
            s.Trade(new("offer-tag", "offer", "director", 0, "stock-tag", Units: 1, Price: 1));
            s.Trade(new("mandate-tag", "procure", "buyer", 0, Site: "campus", Good: "kit", Units: 1, Price: 1, Wage: 1, Due: 10));
            s.Trade(new Trade("bid-ok", "freightBid", "alice", 0, Site: "campus", Good: "kit", Units: 1, Wage: 1, Due: 10)
                { Destination = "campus", Transit = 1 });
            s.Trade(new("src-before", "source", "buyer", 0, "mandate-tag"));
            Require(s.ReadTrade().Procurement!.Single().State == "noCarrier",
                "#4 With RequiredTag active, FreightReady must block hiring Alice.");

            // Remove "certified" tag via BindActor -> FreightReady becomes true ("ordered"), Discretionary isn't blocked by "commitment",
            // and past [0, 4) Alice is NOT marked as missedDuty!
            s.BindActor(new("alice", "alice", "researcher", Tags: [], Capabilities: ["paidWork"], ExpectedRevision: 1));
            Require(s.OfferStatus(new("p-s-tag", 1, "alice", "board")).Status == "suspended", "Tag loss must show suspended.");
            s.Trade(new("src-after", "source", "buyer", 0, "mandate-tag"));
            var procAfter = s.ReadTrade().Procurement!.Single();
            Require(procAfter.State == "ordered" && procAfter.OrderId != null,
                $"#4 Tag-suspended agreement duty must allow FreightReady, got {procAfter.State}.");

            s.SetHelpConcern(new("alice", "hc-tag", 1, 0, 20, 1, "helpMe", [new HelpContact("director", "helpMe", true)],
                GoalId: suspGoalId));
            s.AdvanceAutonomy(new(5, 32, 1));
            Require(s.ReadHelpIntent(new("alice")) == null,
                "#4 Suspended agreement due to missing RequiredTag must not raise missedDuty help intent.");
            var mTag = s.ReadAutonomy(new("alice")).Actor!;
            Require(mTag.Choice?.Reason != "commitment",
                $"#4 Suspended agreement must allow discretionary instead of blocking on commitment, got {mTag.Choice?.Reason}.");
        }

        // Finding #5: Succession settleEstate refuses retiring active exclusive right holder until withdrawn
        {
            string slot = Path.Combine(root, "succession-excl.sim");
            var cfg = new HostManifest(1, "w-succ",
                ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
                ["identity", "social", "economy", "institutions", "behavior"]);
            using var s = EngineSession.Connect(cfg, slot);
            SetupLabWorld(s, "sim");
            s.BindActor(new("alice", "alice", "researcher"));
            s.BindActor(new("heir", "heir", "researcher"));
            s.BindActor(new("m2", "m2", "researcher"));
            s.BindActor(new("m3", "m3", "researcher"));
            s.OpenAccount(new("alice", "coin", 20));
            s.OpenAccount(new("heir", "coin", 0));
            s.OpenAccount(new("m2", "coin", 0));
            s.OpenAccount(new("m3", "coin", 0));
            s.OpenAccount(new("fund", "coin", 0));
            foreach (var who in new[] { "alice", "heir", "m2", "m3" })
            {
                s.AddNeed(new(who, "access", 50));
                s.AddNeed(new(who, "energy", 100));
                s.AddNeed(new(who, "duty", 100));
                s.EnrollActor(new(who, "campus", Threshold: 95));
            }
            s.RecordSocial(new("grp", 0, "alice", "found", Subject: "guild"));
            foreach (var mem in new[] { "heir", "m2", "m3" })
            {
                s.RecordSocial(new($"join-{mem}", 0, mem, "join", Subject: "guild"));
                s.RecordSocial(new($"vote-{mem}", 0, mem, "support", Subject: "guild", Other: "alice"));
            }
            s.Govern(new("char", 0, "guild", "alice", "charter", Account: "fund", Site: "campus"));
            s.Govern(new("dep", 0, "guild", "alice", "dependent", Other: "heir"));
            s.Govern(new("nom", 0, "guild", "alice", "nominate", Other: "heir"));
            s.Govern(new("mat", 0, "guild", "alice", "mature", Other: "heir"));
            s.Govern(new("acc", 0, "guild", "heir", "acceptEstate", Other: "alice", Reference: "nom"));

            s.ReportEntitlement(new("w-succ", "ent-s", "board", 1, 0, 50, true, Exclusive: true, TargetId: "labBay"));
            var ps = new Proposal("p-s", 1, "alice", "heir", "board", 5,
                [new OfferTerm("opt")
                {
                    Rights = [new LinkedRight("rs", "ent-s", 0, 40, Exclusive: true, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                    ValidUntil = 40
                }]);
            s.SubmitOffer(ps);
            var ds = s.ConsiderOffer(new("p-s", 1, "alice", "board"));
            s.AuthorizeOffer(new("p-s", 1, "alice", "board", "opt", ds.Token!, true));

            Reject<ArgumentException>(() => s.Govern(new("settle1", 0, "guild", "alice", "settleEstate", Other: "heir", Reference: "nom", Amount: 20)),
                "Settle work and return execution before retiring");
            Require(s.WithdrawAgreement(new("w-succ", "p-s", 1, "alice", "board", "heir", 0, "retiring")),
                "Expected withdrawal before settleEstate.");
            Require(s.Govern(new("settle2", 0, "guild", "alice", "settleEstate", Other: "heir", Reference: "nom", Amount: 20)),
                "#5 settleEstate should succeed once exclusive right claim is released.");
        }

        // Findings #7 & #8: Clipped final recurring window [20, 22) recognized by Missed/Urgency (#7);
        // ReportFacility Access=true wakes sleeping actor with active linked right at that site (#8).
        {
            string slot = Path.Combine(root, "clip-and-wake.sim");
            using var s = EngineSession.Connect(MakeManifest("w-cw", withSocial: true), slot);
            SetupLabWorld(s, "sim");
            EnrollActor(s, "alice", accessLevel: 50, energyLevel: 50);
            EnrollActor(s, "director", accessLevel: 100);
            s.ReportEntitlement(new("w-cw", "ent-cw", "board", 1, 0, 50, true, Exclusive: false, SiteId: "campus", TargetId: "labBay"));

            var pWake = new Proposal("p-wake", 1, "alice", "director", "board", 5,
                [new OfferTerm("opt")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 4, Period: 10, Importance: 80)],
                    Rights = [new LinkedRight("r1", "ent-cw", 0, 22, ActionId: "useLab", Version: 1, TargetId: "labBay", MaxUses: 1)],
                    ValidUntil = 22
                }]);
            s.SubmitOffer(pWake);
            var dw = s.ConsiderOffer(new("p-wake", 1, "alice", "board"));
            s.AuthorizeOffer(new("p-wake", 1, "alice", "board", "opt", dw.Token!, true));
            var wakeGoalId = s.OfferStatus(new("p-wake", 1, "alice", "board")).GoalId!;

            // Drain energy at tick 0 (so shift duty is unaffordable) and deny Facility Access; Alice sleeps past tick 1 waiting on right
            s.ReportNeedDelta(new("w-cw", "drain-e", "alice", "energy", -50, 0, "fatigue", "exhausted"));
            s.ReportFacility(new("alice", "campus", "gate", 1, 0, Access: false, Accepting: false, Tools: []));
            s.AdvanceAutonomy(new(1, 16, 1));
            var asleepDue = s.ReadAutonomy(new("alice")).Actor!.Due;
            Require(asleepDue > 1, $"Expected sleeping actor when facility access denied, got Due={asleepDue}.");
            // Restoring Access=true at tick 1 MUST wake Alice immediately to tick 1 (#8)!
            s.ReportFacility(new("alice", "campus", "gate", 2, 1, Access: true, Accepting: true, Tools: []));
            Require(s.ReadAutonomy(new("alice")).Actor!.Due == 1,
                $"#8 ReportFacility(Access=true) must wake sleeping linked-agreement actor at tick 1, got {s.ReadAutonomy(new("alice")).Actor!.Due}.");
            s.AdvanceAutonomy(new(4, 16, 2));
            Require(s.OfferStatus(new("p-wake", 1, "alice", "board")).Rights!.Single().Uses == 1,
                "#8 Woken actor should exercise lab access.");

            // Check #7: advance through clipped horizon 22 with HelpConcern on duty; missed clipped window [20, 22) must raise help intent cleanly!
            s.SetHelpConcern(new("alice", "hc-clip", 1, 4, 30, 1, "shiftHelp", [new HelpContact("director", "shiftHelp", true)],
                GoalId: wakeGoalId));
            s.AdvanceAutonomy(new(24, 128, 3));
            var help = s.ReadHelpIntent(new("alice"));
            Require(help is { Reason: "missedDuty" },
                $"#7 Clipped final window [20, 22) must trigger missedDuty urgency without horizon overflow, got {help?.Reason}.");
        }
    }

    private static void CheckRound2ChallengerFixes(string root)
    {
        // R2 #1 [HIGH]: Retired site referenced by saved EntitlementReport survives Save/reopen & allows update while rejecting new registrations.
        {
            string slot = Path.Combine(root, "r2-retired-ent.sim");
            var mf = MakeManifest("w-ret", "br2");
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.DefineNeed(new("access", 100, 1, Weight: 2));
                s.DefineNeed(new("energy", 100, 0, Weight: 1));
                s.DefineNeed(new("duty", 100, 0, Weight: 1));
                s.DefineResource(new("slot", 50));
                s.DefineResource(new("labSlot", 50));
                s.DefineAction(new("shift", 1, "slot", 1, 2, [new("duty", 1), new("energy", -5)], Cost: 10)
                {
                    AgreementOnly = true,
                    Family = "research"
                });
                s.DefineAction(new("useLab", 1, "labSlot", 1, 2, [new("access", 30)])
                {
                    AgreementOnly = true,
                    Family = "analysis"
                });
                s.SupplyTarget(new("shiftBoard", "slot", 30, 1));
                s.SupplyTarget(new("labBay", "labSlot", 30, 1));
                s.SupplyTarget(new("auxBay", "labSlot", 10, 1));
                s.SetupAutonomy(new([new("campus", ["aux"], ["shiftBoard", "labBay"]), new("aux", ["campus"], ["auxBay"])], Execution: "sim"));
                EnrollActor(s, "alice", accessLevel: 50, energyLevel: 50);
                Require(s.ReportEntitlement(new("w-ret", "ent-aux", "board", 1, 0, 50, true, SiteId: "aux", TargetId: "auxBay")),
                    "Initial aux entitlement failed.");
                Require(s.ReviseHabitat(new(1, "retire", "aux")), "Retire aux failed.");
                s.Save();
            }
            using (var reopened = EngineSession.Connect(mf, slot))
            {
                Require(reopened.ReportEntitlement(new("w-ret", "ent-aux", "board", 2, 0, 50, false, SiteId: "aux", TargetId: "auxBay")),
                    "R2 #1 Updating existing entitlement on retired site must succeed.");
                Reject<ArgumentException>(() => reopened.ReportEntitlement(new("w-ret", "ent-aux-new", "board", 1, 0, 50, true, SiteId: "aux", TargetId: "auxBay")),
                    "retired");
            }
        }

        // R2 #2A [MEDIUM]: BindActor removing RequiredTag triggers TerminateOnEntitlementLoss, frees exclusive claims & retirement, and stays permanently terminated on re-add.
        {
            string slot = Path.Combine(root, "r2-bind-term.sim");
            var mf = new HostManifest(1, "w-bind-t",
                ["actorIds", "accountIds", "openingBalances", "opportunities", "actionOutcomes"],
                ["identity", "social", "economy", "institutions", "behavior"])
            { CheckpointEncoding = "br2" };
            using var s = EngineSession.Connect(mf, slot);
            SetupLabWorld(s, "sim");
            EnrollActor(s, "alice", tags: ["certified"]);
            EnrollActor(s, "bob", tags: ["certified"]);
            EnrollActor(s, "m2", accessLevel: 100);
            EnrollActor(s, "director", accessLevel: 100);
            s.OpenAccount(new("alice", "coin", 20));
            s.OpenAccount(new("bob", "coin", 0));
            s.OpenAccount(new("m2", "coin", 0));
            s.OpenAccount(new("director", "coin", 0));
            s.OpenAccount(new("fund", "coin", 0));
            s.RecordSocial(new("grp", 0, "alice", "found", Subject: "guild"));
            foreach (var mem in new[] { "bob", "m2", "director" })
            {
                s.RecordSocial(new($"join-{mem}", 0, mem, "join", Subject: "guild"));
                s.RecordSocial(new($"vote-{mem}", 0, mem, "support", Subject: "guild", Other: "alice"));
            }
            s.Govern(new("char", 0, "guild", "alice", "charter", Account: "fund", Site: "campus"));
            s.Govern(new("dep", 0, "guild", "alice", "dependent", Other: "bob"));
            s.Govern(new("nom", 0, "guild", "alice", "nominate", Other: "bob"));
            s.Govern(new("mat", 0, "guild", "alice", "mature", Other: "bob"));
            s.Govern(new("acc", 0, "guild", "bob", "acceptEstate", Other: "alice", Reference: "nom"));

            s.ReportEntitlement(new("w-bind-t", "ent-cert", "board", 1, 0, 50, true, Exclusive: true,
                SiteId: "campus", TargetId: "labBay", RequiredTag: "certified"));

            var pAlice = new Proposal("p-cert-a", 1, "alice", "director", "board", 5,
                [new OfferTerm("opt")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 2, 6, Period: 10, Importance: 80)],
                    Rights = [new LinkedRight("r1", "ent-cert", 0, 30, ActionId: "useLab", Version: 1, TargetId: "labBay", Exclusive: true)],
                    ValidUntil = 30,
                    Withdrawal = new WithdrawalPolicy(TerminateOnEntitlementLoss: true)
                }]);
            s.SubmitOffer(pAlice);
            var decA = s.ConsiderOffer(new("p-cert-a", 1, "alice", "board"));
            Require(s.AuthorizeOffer(new("p-cert-a", 1, "alice", "board", "opt", decA.Token!, true)),
                "Alice authorize failed.");
            Require(s.EntitlementStatus(new("ent-cert")).Entitlements.Single().ActiveClaims.Length == 1,
                "Expected active exclusive claim.");
            Reject<ArgumentException>(() => s.Govern(new("settle-blocked", 0, "guild", "alice", "settleEstate", Other: "bob", Reference: "nom", Amount: 20)),
                "Settle work and return execution before retiring");

            // Rebind removing "certified" must immediately terminate & release exclusive claim!
            Require(s.BindActor(new("alice", "alice", "researcher", Tags: [], ExpectedRevision: 1)),
                "Rebind removing tag failed.");
            Require(s.OfferStatus(new("p-cert-a", 1, "alice", "board")).Status == "terminated",
                "R2 #2 BindActor tag loss must immediately terminate agreement.");
            Require(s.EntitlementStatus(new("ent-cert")).Entitlements.Single().ActiveClaims.Length == 0,
                "R2 #2 Terminated agreement must release exclusive claim.");

            // Re-adding the tag via BindActor must NOT reactivate the permanently terminated agreement.
            Require(s.BindActor(new("alice", "alice", "researcher", Tags: ["certified"], ExpectedRevision: 2)),
                "Rebind restoring tag failed.");
            Require(s.OfferStatus(new("p-cert-a", 1, "alice", "board")).Status == "terminated",
                "R2 #2 Re-adding RequiredTag must not resurrect a terminated agreement.");

            // Bob can claim the freed exclusive entitlement cleanly, and Alice is no longer blocked by exclusive custody.
            var pBob = new Proposal("p-cert-b", 1, "bob", "director", "board", 5,
                [new OfferTerm("opt")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 2, 6, Period: 10, Importance: 80)],
                    Rights = [new LinkedRight("r1", "ent-cert", 0, 30, ActionId: "useLab", Version: 1, TargetId: "labBay", Exclusive: true)],
                    ValidUntil = 30
                }]);
            s.SubmitOffer(pBob);
            var decB = s.ConsiderOffer(new("p-cert-b", 1, "bob", "board"));
            Require(s.AuthorizeOffer(new("p-cert-b", 1, "bob", "board", "opt", decB.Token!, true)),
                "R2 #2 Bob exclusive authorization after termination failed.");
            Require(s.Govern(new("settle-a", 0, "guild", "alice", "settleEstate", Other: "bob", Reference: "nom", Amount: 20)),
                "R2 #2 Exclusive retirement block should be released after BindActor tag termination.");
        }

        // R2 #2B [MEDIUM] & #3 [LOW]:
        // - BindActor granting RequiredTag wakes sleeping actor with TerminateOnEntitlementLoss=false (#2B).
        // - Rights-only ActivateLinkedTerm (built.Length == 0) wakes sleeping actor immediately (#3).
        {
            string slot = Path.Combine(root, "r2-wake-tag-and-rightsonly.sim");
            var mf = MakeManifest("w-wake2", "br2");
            using var s = EngineSession.Connect(mf, slot);
            SetupLabWorld(s, "sim");
            EnrollActor(s, "alice", accessLevel: 50, energyLevel: 100, dutyLevel: 100, tags: ["certified"]);
            EnrollActor(s, "bob", accessLevel: 50, energyLevel: 100, dutyLevel: 100);
            EnrollActor(s, "director", accessLevel: 100);

            // #2B: Suspend on tag loss -> advance to sleep -> re-add tag -> immediately wake to tick 1
            s.ReportEntitlement(new("w-wake2", "ent-w", "board", 1, 0, 30, true, SiteId: "campus", TargetId: "labBay", RequiredTag: "certified"));
            var pS = new Proposal("p-susp-wake", 1, "alice", "director", "board", 5,
                [new OfferTerm("opt")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 10, 14, Period: 10, Importance: 80)],
                    Rights = [new LinkedRight("r1", "ent-w", 0, 20, ActionId: "useLab", Version: 1, TargetId: "labBay", MaxUses: 1)],
                    ValidUntil = 20,
                    Withdrawal = new WithdrawalPolicy(TerminateOnEntitlementLoss: false)
                }]);
            s.SubmitOffer(pS);
            var ds = s.ConsiderOffer(new("p-susp-wake", 1, "alice", "board"));
            s.AuthorizeOffer(new("p-susp-wake", 1, "alice", "board", "opt", ds.Token!, true));
            s.BindActor(new("alice", "alice", "researcher", Tags: [], ExpectedRevision: 1));
            Require(s.OfferStatus(new("p-susp-wake", 1, "alice", "board")).Status == "suspended", "Expected suspended.");

            // #3 setup: Bob sleeps because no open access-restoring action exists yet
            s.AdvanceAutonomy(new(1, 32, 1));
            var aliceDue = s.ReadAutonomy(new("alice")).Actor!.Due;
            var bobDue = s.ReadAutonomy(new("bob")).Actor!.Due;
            Require(aliceDue > 1, $"Expected alice sleeping while tag missing, got {aliceDue}.");
            Require(bobDue > 1, $"Expected bob sleeping without lab right, got {bobDue}.");

            // Grant alice's missing tag at tick 1 -> must wake to tick 1
            Require(s.BindActor(new("alice", "alice", "researcher", Tags: ["certified"], ExpectedRevision: 2)),
                "BindActor restoring certified failed.");
            Require(s.ReadAutonomy(new("alice")).Actor!.Due == 1,
                $"R2 #2B BindActor tag restoration must wake sleeping actor at tick 1, got {s.ReadAutonomy(new("alice")).Actor!.Due}.");

            // Authorize rights-only offer (built.Length == 0) for bob at tick 1 -> must wake to tick 1
            s.ReportEntitlement(new("w-wake2", "ent-ro", "board", 1, 1, 20, true, SiteId: "campus", TargetId: "labBay"));
            var pRo = new Proposal("p-ro", 1, "bob", "director", "board", 5,
                [new OfferTerm("opt")
                {
                    Rights = [new LinkedRight("r1", "ent-ro", 1, 10, ActionId: "useLab", Version: 1, TargetId: "labBay", MaxUses: 1)],
                    ValidUntil = 10
                }]);
            s.SubmitOffer(pRo);
            var dro = s.ConsiderOffer(new("p-ro", 1, "bob", "board"));
            Require(s.AuthorizeOffer(new("p-ro", 1, "bob", "board", "opt", dro.Token!, true)), "Rights-only authorize failed.");
            Require(s.ReadAutonomy(new("bob")).Actor!.Due == 1,
                $"R2 #3 ActivateLinkedTerm must wake sleeping rights-only actor at tick 1, got {s.ReadAutonomy(new("bob")).Actor!.Due}.");

            s.AdvanceAutonomy(new(4, 32, 2));
            Require(s.OfferStatus(new("p-susp-wake", 1, "alice", "board")).Rights!.Single().Uses == 1,
                "R2 #2B Woken alice should exercise right.");
            Require(s.OfferStatus(new("p-ro", 1, "bob", "board")).Rights!.Single().Uses == 1,
                "R2 #3 Woken bob should exercise rights-only offer.");
        }

        // R2 #4 [LOW] & #6 [LOW]:
        // - Termination/withdrawal immediately withdraws NeedId+GoalId & GoalId-only HelpConcerns (#4) and stops WatchCrossingTick (#4B).
        // - ResolveIdentity fallback handles CheckRelief(directory: null) when NeedDelta runs (#6).
        {
            string slot = Path.Combine(root, "r2-help-cleanup-and-watch.sim");
            var mf = MakeManifest("w-hcw", "br2", withMemory: true, withSocial: true);
            using (var s = EngineSession.Connect(mf, slot))
            {
                SetupLabWorld(s, "sim");
                EnrollActor(s, "alice", accessLevel: 40, energyLevel: 50, dutyLevel: 100);
                EnrollActor(s, "helper", accessLevel: 100, energyLevel: 100, dutyLevel: 100, withWitness: true);
                s.ReportEntitlement(new("w-hcw", "ent-h", "board", 1, 0, 40, true, SiteId: "campus", TargetId: "labBay"));
                var p = new Proposal("p-hc", 1, "alice", "helper", "board", 5,
                    [new OfferTerm("opt")
                    {
                        Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 2, Period: 10, Importance: 80)],
                        Rights = [new LinkedRight("r1", "ent-h", 10, 40, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                        ValidUntil = 40,
                        Withdrawal = new WithdrawalPolicy(NoticeTicks: 0)
                    }]);
                s.SubmitOffer(p);
                var d = s.ConsiderOffer(new("p-hc", 1, "alice", "board"));
                s.AuthorizeOffer(new("p-hc", 1, "alice", "board", "opt", d.Token!, true));
                string goalId = s.OfferStatus(new("p-hc", 1, "alice", "board")).GoalId!;
                s.SetHelpConcern(new("alice", "hc-need", 1, 0, 40, 1, "aidNeed", [new HelpContact("helper", "aidNeed", true)],
                    NeedId: "access", Below: 60, GoalId: goalId));
                s.SetHelpConcern(new("alice", "hc-miss", 1, 0, 40, 1, "aidMiss", [new HelpContact("helper", "aidMiss", true)],
                    GoalId: goalId));
                s.ReportNeedDelta(new("w-hcw", "drain-e", "alice", "energy", -50, 0, "fatigue", "exhausted"));

                s.AdvanceAutonomy(new(3, 64, 1));
                Require(s.ReadHelpIntent(new("alice")) != null, "Expected active help intent before withdrawal.");

                // NoticeTicks = 0 withdrawal must immediately move both GoalId concerns to "withdrawn"
                Require(s.WithdrawAgreement(new("w-hcw", "p-hc", 1, "alice", "board", "alice", 3, "done")),
                    "Withdraw failed.");
                var concerns = s.ReadAutonomy(new("alice")).Actor!.HelpConcerns!;
                Require(concerns.All(c => c.State == "withdrawn" && c.Signal == null),
                    $"R2 #4 Immediate withdrawal must withdraw all GoalId concerns, got [{string.Join(",", concerns.Select(c => c.State))}].");
                Require(s.ReadHelpIntent(new("alice")) == null, "R2 #4 ReadHelpIntent must be null after withdrawal.");
                Reject<ArgumentException>(() => s.SetHelpConcern(new("alice", "hc-new", 1, 3, 40, 1, "aidNew",
                    [new HelpContact("helper", "aidNew", true)], GoalId: goalId)));
            }

            // #4B: WatchCrossingTick clamps at WithdrawnEffectiveAt (notice withdrawal at tick 2 -> don't wake at tick 3)
            string slotWatch = Path.Combine(root, "r2-watch-clamp.sim");
            using (var sw = EngineSession.Connect(mf, slotWatch))
            {
                sw.DefineNeed(new("focus", 100, 10, Weight: 1));
                sw.DefineNeed(new("duty", 100, 0, Weight: 1));
                sw.DefineResource(new("slot", 20));
                sw.DefineAction(new("shift", 1, "slot", 1, 2, [new("duty", 1)]) { AgreementOnly = true });
                sw.SupplyTarget(new("shiftBoard", "slot", 10, 1));
                sw.SetupAutonomy(new([new("campus", [], ["shiftBoard"])], Execution: "sim"));
                sw.BindActor(new("alice", "alice", "researcher"));
                sw.AddNeed(new("alice", "focus", 95));
                sw.AddNeed(new("alice", "duty", 80));
                sw.EnrollActor(new("alice", "campus", Threshold: 50));
                sw.BindActor(new("helper", "helper", "researcher", Capabilities: ["witness"]));
                sw.RegisterActor("helper");
                sw.AddNeed(new("helper", "focus", 100));
                sw.AddNeed(new("helper", "duty", 100));
                sw.EnrollActor(new("helper", "campus", Threshold: 50));

                var pw = new Proposal("p-wc", 1, "alice", "helper", "board", 5,
                    [new OfferTerm("opt")
                    {
                        Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 20, 24, Period: 20, Importance: 80)],
                        ValidUntil = 40,
                        Withdrawal = new WithdrawalPolicy(NoticeTicks: 2)
                    }]);
                sw.SubmitOffer(pw);
                var dw = sw.ConsiderOffer(new("p-wc", 1, "alice", "board"));
                sw.AuthorizeOffer(new("p-wc", 1, "alice", "board", "opt", dw.Token!, true));
                string goalId = sw.OfferStatus(new("p-wc", 1, "alice", "board")).GoalId!;
                sw.SetHelpConcern(new("alice", "hc-watch", 1, 0, 40, 1, "aidFocus",
                    [new HelpContact("helper", "aidFocus", true)], NeedId: "focus", Below: 70, GoalId: goalId));
                sw.WithdrawAgreement(new("w-hcw", "p-wc", 1, "alice", "board", "alice", 0, "ending-soon"));
                sw.AdvanceAutonomy(new(0, 16, 1));
                // focus crosses 70 at tick 3 (after WithdrawnEffectiveAt=2) and crosses baseCutoff 50 at tick 5 -> Due MUST be 5!
                long due = sw.ReadAutonomy(new("alice")).Actor!.Due;
                Require(due == 5, $"R2 #4B Expected WatchCrossingTick to ignore crossing at tick 3 after notice tick 2 and sleep until base threshold tick 5, got Due={due}.");
            }

            // #6: ResolveIdentity fallback cleanly supports CheckRelief(directory: null) from ReportNeedDelta while agreement is suspended
            string slotRes = Path.Combine(root, "r2-resolve-fallback.sim");
            using (var sr = EngineSession.Connect(mf, slotRes))
            {
                SetupLabWorld(sr, "sim");
                EnrollActor(sr, "alice", accessLevel: 50, energyLevel: 50, tags: ["certified"]);
                EnrollActor(sr, "helper", accessLevel: 100, energyLevel: 100, withWitness: true);
                sr.ReportEntitlement(new("w-hcw", "ent-res", "board", 1, 0, 40, true, SiteId: "campus", TargetId: "labBay", RequiredTag: "certified"));
                var pr = new Proposal("p-res", 1, "alice", "helper", "board", 5,
                    [new OfferTerm("opt")
                    {
                        Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 2, Period: 10, Importance: 80)],
                        Rights = [new LinkedRight("r1", "ent-res", 0, 40, ActionId: "useLab", Version: 1, TargetId: "labBay")],
                        ValidUntil = 40,
                        Withdrawal = new WithdrawalPolicy(TerminateOnEntitlementLoss: false)
                    }]);
                sr.SubmitOffer(pr);
                var dr = sr.ConsiderOffer(new("p-res", 1, "alice", "board"));
                sr.AuthorizeOffer(new("p-res", 1, "alice", "board", "opt", dr.Token!, true));
                string gId = sr.OfferStatus(new("p-res", 1, "alice", "board")).GoalId!;
                sr.SetHelpConcern(new("alice", "hc-r", 1, 0, 40, 1, "aidShift",
                    [new HelpContact("helper", "aidShift", true)], NeedId: "access", Below: 60, GoalId: gId));
                sr.BindActor(new("alice", "alice", "researcher", Tags: [], ExpectedRevision: 1));
                Require(sr.ReportNeedDelta(new("w-hcw", "drop-acc", "alice", "access", -20, 0, "host", "drop")),
                    "ReportNeedDelta failed.");
                var hcState = sr.ReadAutonomy(new("alice")).Actor!.HelpConcerns!.Single().State;
                Require(hcState == "watching", $"Expected watching with ResolveIdentity fallback, got {hcState}.");
            }
        }

        // R2 #5 [LOW]: 2-step Search pair expansion applies Option.FamilyOverride instead of ActionRule.Family.
        {
            string slot = Path.Combine(root, "r2-pair-family-override.sim");
            var mf = MakeManifest("w-pair", "br2");
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("energy", 100, 0, Weight: 10));
            s.DefineNeed(new("chargeB", 100, 0, Weight: 1));
            s.DefineNeed(new("chargeA", 100, 0, Weight: 1));
            s.DefineResource(new("prepResB", 20));
            s.DefineResource(new("prepResA", 20));
            s.DefineResource(new("labResA", 20));
            s.DefineResource(new("labResB", 20));
            s.DefineAction(new("prepAlpha", 1, "prepResB", 1, 1, [new("chargeB", 40)]) { Family = "neutral" });
            s.DefineAction(new("prepZeta", 1, "prepResA", 1, 1, [new("chargeA", 40)]) { Family = "neutral" });
            s.DefineAction(new("useLabB", 1, "labResB", 1, 1, [new("energy", 60), new("chargeB", -20)]) { AgreementOnly = true, Family = "baseline" });
            s.DefineAction(new("useLabA", 1, "labResA", 1, 1, [new("energy", 60), new("chargeA", -20)]) { AgreementOnly = true, Family = "baseline" });
            s.SupplyTarget(new("deskB", "prepResB", 10, 1));
            s.SupplyTarget(new("deskA", "prepResA", 10, 1));
            s.SupplyTarget(new("bayB", "labResB", 10, 1));
            s.SupplyTarget(new("bayA", "labResA", 10, 1));
            s.SetupAutonomy(new([new("hub", [], ["deskB", "deskA", "bayB", "bayA"])], Execution: "sim"));
            s.BindActor(new("alice", "alice", "researcher"));
            s.BindActor(new("director", "director", "director"));
            s.AddNeed(new("alice", "energy", 20));
            s.AddNeed(new("alice", "chargeB", 30));
            s.AddNeed(new("alice", "chargeA", 30));
            s.AddNeed(new("director", "energy", 100));
            s.AddNeed(new("director", "chargeB", 100));
            s.AddNeed(new("director", "chargeA", 100));
            s.EnrollActor(new("alice", "hub", Threshold: 95));
            s.EnrollActor(new("director", "hub", Threshold: 95));

            Require(s.SetInclination(new("alice", "preferred", 90, 1, 0, "profile")), "Set preferred inclination failed.");
            Require(s.SetInclination(new("alice", "baseline", -50, 1, 0, "profile")), "Set baseline inclination failed.");

            s.ReportEntitlement(new("w-pair", "ent-b", "board", 1, 0, 20, true));
            s.ReportEntitlement(new("w-pair", "ent-a", "board", 1, 0, 20, true));
            var pPair = new Proposal("p-pair", 1, "alice", "director", "board", 5,
                [new OfferTerm("opt")
                {
                    Rights = [
                        new LinkedRight("rB", "ent-b", 0, 20, ActionId: "useLabB", Version: 1, TargetId: "bayB"),
                        new LinkedRight("rA", "ent-a", 0, 20, ActionId: "useLabA", Version: 1, TargetId: "bayA") { Family = "preferred" }
                    ],
                    ValidUntil = 20
                }]);
            s.SubmitOffer(pPair);
            var dp = s.ConsiderOffer(new("p-pair", 1, "alice", "board"));
            s.AuthorizeOffer(new("p-pair", 1, "alice", "board", "opt", dp.Token!, true));
            s.ReportNeedDelta(new("w-pair", "drain-cb", "alice", "chargeB", -25, 0, "host", "drain"));
            s.ReportNeedDelta(new("w-pair", "drain-ca", "alice", "chargeA", -25, 0, "host", "drain"));
            // Advance tick 0: Search expands 2-step pairs (prepAlpha -> useLabB vs prepZeta -> useLabA).
            // "prepAlpha" wins lexicographically on tie, so "prepZeta" ONLY wins if 2-step Search applies useLabA's FamilyOverride="preferred"!
            s.AdvanceAutonomy(new(0, 16, 1));
            var step = s.ReadAutonomy(new("alice")).Actor!.Step!;
            Require(step.ActionId == "prepZeta",
                $"R2 #5 2-step Search must prefer prepZeta->useLabA via Right.Family='preferred', got action={step.ActionId}.");
        }
    }

    private static void CheckRound3ChallengerFixes(string root)
    {
        // R3 #1 [MEDIUM] & #2 [LOW]:
        // - ReportEntitlement & EntitlementStatus reject calls before SetupAutonomy (_ = World) so saves/forks cannot drop entitlements (#1).
        // - SiteId == null & TargetId != null respects target attachment and site retirement (#2).
        {
            string slot = Path.Combine(root, "r3-world-and-nullsite.sim");
            var mf = MakeManifest("w-r3", "br2");
            using (var s = EngineSession.Connect(mf, slot))
            {
                Reject<InvalidOperationException>(() => s.ReportEntitlement(new("w-r3", "ent-early", "board", 1, 0, 20, true)),
                    "autonomy");
                Reject<InvalidOperationException>(() => s.EntitlementStatus(), "autonomy");

                s.DefineNeed(new("access", 100, 0, Weight: 1));
                s.DefineNeed(new("energy", 100, 0, Weight: 1));
                s.DefineNeed(new("duty", 100, 0, Weight: 1));
                s.DefineResource(new("slot", 20));
                s.DefineAction(new("shift", 1, "slot", 1, 1, [new("duty", 1)]) { AgreementOnly = true });
                s.SupplyTarget(new("shiftBoard", "slot", 10, 1));
                s.SupplyTarget(new("auxBay", "slot", 10, 1));
                s.SupplyTarget(new("orphanBay", "slot", 10, 1));
                s.SetupAutonomy(new([new("campus", ["aux"], ["shiftBoard"]), new("aux", ["campus"], ["auxBay"])], Execution: "sim"));
                s.BindActor(new("alice", "alice", "researcher"));
                s.AddNeed(new("alice", "access", 100));
                s.AddNeed(new("alice", "energy", 100));
                s.AddNeed(new("alice", "duty", 100));
                s.EnrollActor(new("alice", "campus", Threshold: 95));

                Require(s.ReportEntitlement(new("w-r3", "ent-snull", "board", 1, 0, 50, true, SiteId: null, TargetId: "auxBay")),
                    "ent-snull registration failed.");
                Require(s.ReportEntitlement(new("w-r3", "ent-orphan", "board", 1, 0, 50, true, SiteId: null, TargetId: "orphanBay")),
                    "ent-orphan registration failed.");
                Require(s.EntitlementStatus(new("ent-snull")).Entitlements.Single().Live,
                    "R3 #2 Active target entitlement should report Live=true before retirement.");
                Require(!s.EntitlementStatus(new("ent-orphan")).Entitlements.Single().Live,
                    "R3 #2 Unattached target entitlement must report Live=false.");

                Require(s.ReviseHabitat(new(1, "retire", "aux")), "Retire aux failed.");
                Require(!s.EntitlementStatus(new("ent-snull")).Entitlements.Single().Live,
                    "R3 #2 Retired target entitlement with SiteId=null must report Live=false.");
                Reject<ArgumentException>(() => s.ReportEntitlement(new("w-r3", "ent-nullsite-retired", "board", 1, 0, 50, true, SiteId: null, TargetId: "auxBay")),
                    "retired");
                Require(s.ReportEntitlement(new("w-r3", "ent-snull", "board", 2, 0, 50, false, SiteId: null, TargetId: "auxBay")),
                    "R3 #2 Updating existing SiteId=null entitlement after target site retirement must succeed.");
                s.Save();
            }
            using (var reopened = EngineSession.Connect(mf, slot))
            {
                Require(!reopened.EntitlementStatus(new("ent-snull")).Entitlements.Single().Live,
                    "Reopened retired SiteId=null entitlement should remain not live.");
            }
        }

        // R3 #3 [LOW]: Legacy m.Help (HelpFor & ReportHelp) respects DutyWatchActive when linked agreement expires naturally before Policy.Until.
        {
            string slot = Path.Combine(root, "r3-legacy-help-expiry.sim");
            var mf = MakeManifest("w-r3lh", "br2", withMemory: true);
            using var s = EngineSession.Connect(mf, slot);
            s.DefineNeed(new("access", 100, 0, Weight: 1));
            s.DefineNeed(new("energy", 100, 0, Weight: 1));
            s.DefineNeed(new("duty", 100, 0, Weight: 1));
            s.DefineNeed(new("tickPulse", 100, 10, Weight: 1));
            s.DefineResource(new("slot", 20));
            s.DefineResource(new("pulseRes", 50));
            s.DefineAction(new("shift", 1, "slot", 1, 1, [new("duty", 1)]) { AgreementOnly = true });
            s.DefineAction(new("pulse", 1, "pulseRes", 1, 1, [new("tickPulse", 5)]));
            s.SupplyTarget(new("shiftBoard", "slot", 10, 1));
            s.SupplyTarget(new("pulseBoard", "pulseRes", 50, 1));
            s.SetupAutonomy(new([new("campus", [], ["shiftBoard", "pulseBoard"])], Execution: "sim"));

            EnrollActor(s, "alice", accessLevel: 50, energyLevel: 50, dutyLevel: 80);
            EnrollActor(s, "helper", accessLevel: 100, energyLevel: 100, dutyLevel: 100, withWitness: true);
            s.BindActor(new("clock", "clock", "timer"));
            s.AddNeed(new("clock", "tickPulse", 90));
            s.EnrollActor(new("clock", "campus", Threshold: 99, Importance: 1000));

            var p = new Proposal("p-r3lh", 1, "alice", "helper", "board", 5,
                [new OfferTerm("opt")
                {
                    Duties = [new LinkedDuty("d1", "shift", 1, "shiftBoard", 0, 2, Period: 0, Importance: 80)],
                    ValidUntil = 10
                }]);
            s.SubmitOffer(p);
            var dec = s.ConsiderOffer(new("p-r3lh", 1, "alice", "board"));
            s.AuthorizeOffer(new("p-r3lh", 1, "alice", "board", "opt", dec.Token!, true));
            string goalId = s.OfferStatus(new("p-r3lh", 1, "alice", "board")).GoalId!;
            Require(s.SetHelpPolicy(new("alice", 1, 0, 20, "access", 60, 1, "aid", [new HelpContact("helper", "aid", true)], GoalId: goalId)),
                "SetHelpPolicy failed.");

            // Tick 0..9: alice has pending HelpIntent (Signal != null); Budget=1 at tick 10 pops only clock (Stage 0 / Importance 1000)
            // advancing Decisions.Now to 10 before alice runs her tick-10 CheckRelief.
            s.AdvanceAutonomy(new(9, 128, 1));
            var sig9 = s.ReadHelpIntent(new("alice"));
            Require(sig9 != null, "Expected pending legacy HelpIntent at tick 9.");

            s.AdvanceAutonomy(new(10, 1, 2));
            Require(s.ReadAutonomy(new()).Tick == 10, "Clock failed to advance Decisions.Now to tick 10.");
            Require(s.ReadAutonomy(new("alice")).Actor!.Help!.State == "pending",
                "Expected alice still pending before her tick-10 turn.");
            Require(s.ReadHelpIntent(new("alice")) == null,
                "R3 #3 HelpFor must suppress legacy HelpIntent once linked agreement ValidUntil expires naturally at tick 10.");
            Reject<ArgumentException>(() => s.RespondHelp(new("alice", sig9!.EpisodeId, sig9.Revision, "helper", 10, "delivered")),
                "Stale");
        }
    }
}
