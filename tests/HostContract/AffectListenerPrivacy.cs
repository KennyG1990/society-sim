#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

internal static class AffectListenerPrivacyContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(
        string world,
        string[]? extraModules = null,
        string[]? extraProvides = null,
        string? encoding = null,
        CompactionPolicy? compaction = null) =>
        new(1, world, ["actorIds", .. (extraProvides ?? [])], ["identity", "memory", "social", "affect", .. (extraModules ?? [])])
        {
            CheckpointEncoding = encoding,
            Compaction = compaction
        };

    private static string DigestHex(string slot)
    {
        byte[] raw = File.ReadAllBytes(slot);
        int nl = Array.IndexOf(raw, (byte)'\n');
        return Convert.ToHexStringLower(raw.AsSpan(nl + 1, 32));
    }

    private static void AssertSameAffectView(ActorAffectView a, ActorAffectView b, string label)
    {
        Require(a.ActorId == b.ActorId &&
                a.Tick == b.Tick &&
                a.Stress == b.Stress &&
                a.Grief == b.Grief &&
                a.Resentment == b.Resentment &&
                a.Morale == b.Morale &&
                a.Mood == b.Mood &&
                a.BaselineMorale == b.BaselineMorale &&
                a.TargetMorale == b.TargetMorale &&
                a.UncappedTargetMorale == b.UncappedTargetMorale,
            $"{label}: scalar affect mismatch: A=({a.Stress},{a.Grief},{a.Resentment},{a.Morale},{a.Mood},T={a.TargetMorale},U={a.UncappedTargetMorale}) vs B=({b.Stress},{b.Grief},{b.Resentment},{b.Morale},{b.Mood},T={b.TargetMorale},U={b.UncappedTargetMorale}).");
        Require(a.VisibleCauses.SequenceEqual(b.VisibleCauses),
            $"{label}: VisibleCauses mismatch ({a.VisibleCauses.Length} vs {b.VisibleCauses.Length}).");
        Require((a.Reasons ?? []).SequenceEqual(b.Reasons ?? []),
            $"{label}: Reasons mismatch.");
        Require((a.Stages ?? []).SequenceEqual(b.Stages ?? []),
            $"{label}: Stages mismatch.");
    }

    private static void AssertSameAffectSnapshot(AffectSnapshot? a, AffectSnapshot? b, string label)
    {
        if (a == null || b == null)
        {
            Require(a == null && b == null, $"{label}: null snapshot mismatch.");
            return;
        }
        Require(a.Stress == b.Stress &&
                a.Grief == b.Grief &&
                a.Resentment == b.Resentment &&
                a.Morale == b.Morale &&
                a.Mood == b.Mood &&
                a.BaselineMorale == b.BaselineMorale &&
                a.TargetMorale == b.TargetMorale &&
                a.UncappedTargetMorale == b.UncappedTargetMorale,
            $"{label}: snapshot scalar mismatch.");
        Require(a.VisibleCauses.SequenceEqual(b.VisibleCauses), $"{label}: snapshot VisibleCauses mismatch.");
        Require((a.Reasons ?? []).SequenceEqual(b.Reasons ?? []), $"{label}: snapshot Reasons mismatch.");
        Require((a.Stages ?? []).SequenceEqual(b.Stages ?? []), $"{label}: snapshot Stages mismatch.");
    }

    private static void AssertListenerTwinParity(
        EngineSession withPrivate,
        EngineSession withoutPrivate,
        string subjectId,
        string listenerId,
        long[] queryTicks,
        long? decisionTick,
        string label,
        string? extraListener = null)
    {
        foreach (long t in queryTicks)
        {
            var aSingle = withPrivate.AffectStatus(new(subjectId, t, listenerId)).Actors.Single();
            var bSingle = withoutPrivate.AffectStatus(new(subjectId, t, listenerId)).Actors.Single();
            AssertSameAffectView(aSingle, bSingle, $"{label} single tick={t}");
            Require(withPrivate.AffectStatus(new(subjectId, t, listenerId)).Tick == withoutPrivate.AffectStatus(new(subjectId, t, listenerId)).Tick,
                $"{label} answer dated differently at tick={t}.");

            var aBulk = withPrivate.AffectStatus(new(AsOfTick: t, ListenerId: listenerId)).Actors;
            var bBulk = withoutPrivate.AffectStatus(new(AsOfTick: t, ListenerId: listenerId)).Actors;
            var aOther = aBulk.Where(x => x.ActorId != listenerId).ToArray();
            var bOther = bBulk.Where(x => x.ActorId != listenerId).ToArray();
            Require(aOther.Length == bOther.Length,
                $"{label} bulk count leak at tick={t}: A=[{string.Join(",", aOther.Select(x => x.ActorId))}] vs B=[{string.Join(",", bOther.Select(x => x.ActorId))}]");
            for (int i = 0; i < aOther.Length; i++)
                AssertSameAffectView(aOther[i], bOther[i], $"{label} bulk[{aOther[i].ActorId}] tick={t}");
            if (aBulk.FirstOrDefault(x => x.ActorId == listenerId) is { } aSelf)
                AssertSameAffectView(aSelf, withPrivate.AffectStatus(new(listenerId, t, listenerId)).Actors.Single(), $"{label} bulk self tick={t}");

            var aInspFull = withPrivate.InspectActor(new(subjectId, View: "actor", ObserverId: listenerId, AsOfTick: t));
            var bInspFull = withoutPrivate.InspectActor(new(subjectId, View: "actor", ObserverId: listenerId, AsOfTick: t));
            AssertSameAffectView(aInspFull.Epistemic.Affect!, bInspFull.Epistemic.Affect!, $"{label} inspectActor tick={t}");
            Require(JsonSerializer.Serialize(aInspFull.Epistemic.Inclinations) == JsonSerializer.Serialize(bInspFull.Epistemic.Inclinations),
                $"{label} inspectActor inclinations mismatch tick={t}.");

            var aNullInsp = withPrivate.ReadAccount(new(subjectId, t, new("persona", $"affect/{subjectId}/summary")));
            var bNullInsp = withoutPrivate.ReadAccount(new(subjectId, t, new("persona", $"affect/{subjectId}/summary")));
            Require(Equals(aNullInsp, bNullInsp), $"{label} readAccount(null listener) mismatch at tick={t}: '{aNullInsp?.Text}' vs '{bNullInsp?.Text}'.");

            var aRead = withPrivate.ReadAccount(new(subjectId, t, new("persona", $"affect/{subjectId}/summary"), ListenerId: listenerId));
            var bRead = withoutPrivate.ReadAccount(new(subjectId, t, new("persona", $"affect/{subjectId}/summary"), ListenerId: listenerId));
            Require(Equals(aRead, bRead), $"{label} readAccount({listenerId}) mismatch at tick={t}: '{aRead?.Text}' vs '{bRead?.Text}'.");

            var aSearch = withPrivate.SearchContext(new(subjectId, "affect mood stress grief resentment", t, ListenerId: listenerId, Domain: "persona")).Hits
                .Where(h => h.Evidence.Id == $"affect/{subjectId}/summary")
                .Select(h => (h.Evidence.Id, h.Evidence.Tick, h.Evidence.Text))
                .ToArray();
            var bSearch = withoutPrivate.SearchContext(new(subjectId, "affect mood stress grief resentment", t, ListenerId: listenerId, Domain: "persona")).Hits
                .Where(h => h.Evidence.Id == $"affect/{subjectId}/summary")
                .Select(h => (h.Evidence.Id, h.Evidence.Tick, h.Evidence.Text))
                .ToArray();
            Require(aSearch.SequenceEqual(bSearch), $"{label} searchContext mismatch at tick={t}.");
        }

        if (decisionTick is long curTick)
        {
            var aPkt = withPrivate.PrepareDecision(new(subjectId, curTick, ListenerId: listenerId));
            var bPkt = withoutPrivate.PrepareDecision(new(subjectId, curTick, ListenerId: listenerId));
            AssertSameAffectSnapshot(aPkt.Affect, bPkt.Affect, $"{label} prepareDecision tick={curTick}");
            var aEv = aPkt.VisibleEvidence.Where(e => e.Id == $"affect/{subjectId}/summary").ToArray();
            var bEv = bPkt.VisibleEvidence.Where(e => e.Id == $"affect/{subjectId}/summary").ToArray();
            Require(aEv.SequenceEqual(bEv), $"{label} prepareDecision VisibleEvidence mismatch tick={curTick}.");
            if (extraListener != null)
            {
                var aGrp = withPrivate.PrepareDecision(new(subjectId, curTick, ListenerId: listenerId) { AdditionalListeners = [extraListener] });
                var bGrp = withoutPrivate.PrepareDecision(new(subjectId, curTick, ListenerId: listenerId) { AdditionalListeners = [extraListener] });
                Require(aGrp.Affect == null && bGrp.Affect == null, $"{label} multi-listener decision packet must omit affect.");
                var aGrpEv = aGrp.VisibleEvidence.Where(e => e.Id == $"affect/{subjectId}/summary").ToArray();
                var bGrpEv = bGrp.VisibleEvidence.Where(e => e.Id == $"affect/{subjectId}/summary").ToArray();
                Require(aGrpEv.SequenceEqual(bGrpEv), $"{label} multi-listener VisibleEvidence mismatch tick={curTick}.");
            }
        }
    }

    public static void Check(string directory)
    {
        CheckLegacyTwinWorlds(directory);
        CheckDailyMoodTwinWorlds(directory);
        CheckPostPolicyPrivateOnlyActor(directory);
        CheckDecayAndHistoricalBoundaryParity(directory);
        CheckCheckpointCompatibilityAndReopen(directory);
        CheckHysteresisPublicStagePersistence(directory);
        CheckSeededRandomTwinWorlds(directory);
        Console.WriteLine("PASS: #469 listener affect isolation across legacy, daily mood, post-policy actors, boundary decay, hysteresis, save reopen, and 50 random twin worlds.");
    }

    private static void CheckLegacyTwinWorlds(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            var mf = Manifest($"lp-leg-{tag}", ["behavior", "deliberation", "retrieval"], ["witnesses", "opportunities", "actionOutcomes"], enc,
                enc == "br2" ? new CompactionPolicy(RetainObservations: 2, RetainTransfers: 4, RetainUses: 4) : null);

            (string Slot, string Tone) BuildWorld(string name, bool includePrivate)
            {
                string slot = Path.Combine(root, $"{name}-{tag}.sim");
                using var s = EngineSession.Connect(mf, slot);
                s.BeginDeltaFeed(new(128, Categories: ["social"]));
                s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                foreach (string a in new[] { "alice", "peer", "bystander", "liar", "shadow", "griever" })
                    s.BindActor(new(a, a, "person", Capabilities: ["witness"]));
                s.DefineNeed(new("rest", 100, 1));
                s.DefineResource(new("bench", 8));
                s.DefineAction(new("sit", 1, "bench", 1, 1, [new("rest", 15)], Cost: 1));
                s.AddNeed(new("alice", "rest", 40));
                s.AddNeed(new("peer", "rest", 40));
                s.AddNeed(new("shadow", "rest", 40));
                s.SupplyTarget(new("b1", "bench", 4, 1));

                foreach (string speaker in new[] { "alice", "peer", "bystander" })
                    s.RecordSocial(new($"talk-{speaker}", 0, speaker, "talk", Value: "on"));
                s.RecordSocial(new("p-liar", 0, "liar", "personality") { Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10) });
                s.Observe(new("obs-pub-hard", 0, "Storm broke fence.", ["alice", "peer"], Site: "hub", Kind: "hardship"));
                s.Observe(new("obs-truth", 0, "Gate was locked.", ["alice"], Site: "hub", Kind: "audit"));
                s.Observe(new("obs-priv-1", 0, "Secret debt.", ["alice"], Site: "hub", Kind: "insolvency"));
                s.Observe(new("obs-priv-2", 2, "Quiet loss.", ["alice"], Site: "hub", Kind: "bereavement"));
                s.Observe(new("obs-shadow", 4, "Shadow secret shock.", ["shadow"], Site: "hub", Kind: "betrayal"));
                s.Observe(new("obs-griever", 4, "Private grief.", ["griever"], Site: "hub", Kind: "bereavement"));

                s.RecordAffect(new("af-pub-hard", 0, "alice", "hardship", "obs-pub-hard", Site: "hub", Intensity: 2, Private: false));
                s.RecordSocial(new("see-truth", 0, "alice", "see", Subject: "gate", Predicate: "state", Value: "locked", Until: 30));
                s.RecordSocial(new("lie-liar", 0, "liar", "lie", Other: "alice", Subject: "gate", Predicate: "state", Value: "open", Until: 30));
                s.RecordSocial(new("see-rep", 0, "peer", "see", Subject: "alice", Predicate: "merit", Value: "steady", Until: 30));
                s.RecordSocial(new("tell-rep", 0, "peer", "tell", Other: "alice", Reference: "see-rep"));
                s.RecordSocial(new("see-wd", 0, "peer", "see", Subject: "alice", Predicate: "merit", Value: "promoted", Until: 30));
                s.RecordSocial(new("tell-wd", 0, "peer", "tell", Other: "alice", Reference: "see-wd"));
                s.RecordSocial(new("wd-rep", 0, "peer", "withdraw", Reference: "see-wd"));

                if (includePrivate)
                    s.RecordAffect(new("af-priv-ins", 0, "alice", "insolvency", "obs-priv-1", Site: "hub", Intensity: 2, Private: true));

                s.AdvanceAutonomy(new(1, 8, 1));
                if (includePrivate)
                    s.RecordSocial(new("exp-liar", 1, "alice", "expose", Other: "liar", Reference: "lie-liar"));

                s.AdvanceAutonomy(new(2, 8, 2));
                if (includePrivate)
                    s.RecordAffect(new("af-priv-ber", 2, "alice", "bereavement", "obs-priv-2", Site: "hub", Intensity: 3, Private: true));

                s.AdvanceAutonomy(new(4, 8, 3));
                if (includePrivate)
                {
                    s.RecordAffect(new("af-shadow", 4, "shadow", "betrayal", "obs-shadow", Site: "hub", Intensity: 3, Private: true));
                    s.RecordAffect(new("af-griever", 4, "griever", "bereavement", "obs-griever", Site: "hub", Intensity: 3, Private: true));
                }

                s.AdvanceAutonomy(new(6, 8, 4));
                s.Observe(new("obs-pub-late", 6, "Public roof praise.", ["alice", "peer"], Site: "hub", Kind: "recognition"));
                s.RecordAffect(new("af-pub-rec", 6, "alice", "recognition", "obs-pub-late", Site: "hub", Intensity: 1, Private: false));
                s.RecordAffect(new("af-pub-tell", 6, "alice", "recognition", "tell-rep", OtherActorId: "peer", Intensity: 1, Private: false));
                s.SupportAffect(new("sup-pa", 6, "peer", "alice", Strength: 1));
                s.EnrollActor(new("alice", "hub"));
                s.EnrollActor(new("peer", "hub"));
                s.RecordSocial(new("hlp-ap", 6, "alice", "help", Other: "peer"));
                string tone = s.PollDeltas(new(0, 64) { Kinds = ["socialExchange"] }).Entries.Last().Tone!;
                s.Save();
                return (slot, tone);
            }

            var (slotPriv, tonePriv) = BuildWorld("leg-priv", includePrivate: true);
            var (slotCtrl, toneCtrl) = BuildWorld("leg-ctrl", includePrivate: false);

            using var sPriv = EngineSession.OpenVerified(mf, slotPriv, DigestHex(slotPriv));
            using var sCtrl = EngineSession.OpenVerified(mf, slotCtrl, DigestHex(slotCtrl));

            long[] ticks = [0, 1, 2, 3, 4, 6, 10, 20];
            AssertListenerTwinParity(sPriv, sCtrl, "alice", "bystander", ticks, decisionTick: 6, $"leg-{tag}-bystander", extraListener: "peer");
            AssertListenerTwinParity(sPriv, sCtrl, "alice", "peer", ticks, decisionTick: 6, $"leg-{tag}-peer", extraListener: "bystander");
            AssertListenerTwinParity(sPriv, sCtrl, "shadow", "bystander", ticks, decisionTick: null, $"leg-{tag}-shadow");
            AssertListenerTwinParity(sPriv, sCtrl, "griever", "bystander", ticks, decisionTick: null, $"leg-{tag}-griever");

            var shadowBulk = sPriv.AffectStatus(new(AsOfTick: 6, ListenerId: "bystander")).Actors;
            Require(!shadowBulk.Any(x => x.ActorId is "shadow" or "griever"), $"Private-only actor leaked into bulk listener status ({tag}).");
            var shadowCard = sPriv.SearchContext(new("shadow", "betrayal resentment", 6, ListenerId: "bystander", Domain: "persona")).Hits;
            Require(shadowCard.All(h => h.Evidence.Id != "affect/shadow/summary"), $"Private-only actor emitted summary card to listener ({tag}).");
            var peerVisible6 = sPriv.AffectStatus(new("alice", 6, ListenerId: "peer")).Actors.Single().VisibleCauses.Select(c => c.EvidenceId).ToArray();
            Require(peerVisible6.SequenceEqual(["obs-pub-hard", "obs-pub-late", "tell-rep", "sup-pa"]),
                $"Expected mixed peer visible causes only, got [{string.Join(", ", peerVisible6)}].");

            // Host without listenerId and self-views retain full private state.
            var ownAlice2 = sPriv.AffectStatus(new("alice", 2, ListenerId: "alice")).Actors.Single();
            var hostAlice2 = sPriv.AffectStatus(new("alice", 2)).Actors.Single();
            var inspWorld2 = sPriv.InspectActor(new("alice", View: "world", AsOfTick: 2)).Epistemic.Affect!;
            var peerAlice2 = sPriv.AffectStatus(new("alice", 2, ListenerId: "peer")).Actors.Single();
            Require(ownAlice2.Grief > 0 && ownAlice2.Resentment > 0 && ownAlice2.Stress > peerAlice2.Stress && ownAlice2.Morale < peerAlice2.Morale,
                $"Owner failed to observe own private affect ({tag}).");
            Require(ownAlice2.Mood == "distressed" && peerAlice2.Mood == "steady",
                $"Mood label leaked distress to peer ({tag}): own={ownAlice2.Mood}, peer={peerAlice2.Mood}.");
            Require(sPriv.AffectStatus(new("shadow", 4, ListenerId: "shadow")).Actors.Single().Mood == "resentful" &&
                    sPriv.AffectStatus(new("shadow", 4, ListenerId: "bystander")).Actors.Single().Mood == "steady" &&
                    sPriv.AffectStatus(new("griever", 4, ListenerId: "griever")).Actors.Single().Mood == "grieving" &&
                    sPriv.AffectStatus(new("griever", 4, ListenerId: "bystander")).Actors.Single().Mood == "steady",
                $"Private resentful/grieving mood leaked or lost ({tag}).");
            Require(hostAlice2.Stress == ownAlice2.Stress && hostAlice2.Grief == ownAlice2.Grief && hostAlice2.Resentment == ownAlice2.Resentment &&
                    inspWorld2.Stress == ownAlice2.Stress && inspWorld2.Grief == ownAlice2.Grief && inspWorld2.Resentment == ownAlice2.Resentment,
                $"Host/world view lost real affect axes ({tag}).");

            // Verify public exchange delta tone reflects only public axes (public uplifted vs own distressed).
            var ownAlice6 = sPriv.AffectStatus(new("alice", 6, ListenerId: "alice")).Actors.Single();
            Require(ownAlice6.Mood == "distressed" && tonePriv == toneCtrl && tonePriv == "uplifted",
                $"SocialExchange Tone leaked private state ({tag}): own6={ownAlice6.Mood}, tonePriv={tonePriv} vs {toneCtrl}.");
        }
    }

    private static void CheckDailyMoodTwinWorlds(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            var mf = Manifest($"lp-daily-{tag}", ["behavior", "deliberation", "retrieval"], ["witnesses", "opportunities", "actionOutcomes"], enc,
                enc == "br2" ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4) : null);

            (string Slot, string Tone) BuildWorld(string name, bool includePrivate)
            {
                string slot = Path.Combine(root, $"{name}-{tag}.sim");
                using var s = EngineSession.Connect(mf, slot);
                s.BeginDeltaFeed(new(128, Categories: ["social"]));
                s.SetupAutonomy(new([new("camp", [], [])], Execution: "host"));
                foreach (string a in new[] { "ada", "bob", "carol", "liar", "dshadow" })
                    s.BindActor(new(a, a, "person", Capabilities: ["witness"]));
                s.DefineNeed(new("rest", 100, 1));
                s.DefineResource(new("cot", 4));
                s.DefineAction(new("rest", 1, "cot", 1, 1, [new("rest", 15)], Cost: 1));
                s.AddNeed(new("ada", "rest", 50));
                s.AddNeed(new("carol", "rest", 50));
                s.SupplyTarget(new("c1", "cot", 2, 1));

                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 8, FallPerWindow: 8, SpeedWindowTicks: 1,
                    Stages: [new("low_mood", 35, 2, WarningAfterTicks: 1, ExitMorale: 42, Direction: "atOrBelow")]));
                s.DefineMoodCause(new("pub_cold", -8, 12, Private: false));
                s.DefineMoodCause(new("priv_dread", -25, 12, Private: true));
                s.RecordMoodCause(new("mc-pub", 0, "ada", "pub_cold"));

                s.Observe(new("obs-d-pub", 0, "Wet boots.", ["ada", "carol"], Site: "camp", Kind: "hardship"));
                s.RecordAffect(new("af-d-pub", 0, "ada", "hardship", "obs-d-pub", Site: "camp", Intensity: 1, Private: false));
                s.RecordSocial(new("p-liar", 0, "liar", "personality") { Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10) });
                s.RecordSocial(new("see-ok", 0, "ada", "see", Subject: "store", Predicate: "seal", Value: "tight", Until: 20));
                s.RecordSocial(new("lie-d", 0, "liar", "lie", Other: "ada", Subject: "store", Predicate: "seal", Value: "broken", Until: 20));

                if (includePrivate)
                {
                    s.RecordMoodCause(new("mc-priv", 0, "ada", "priv_dread"));
                    s.RecordMoodCause(new("mc-dshadow", 0, "dshadow", "priv_dread"));
                }

                s.AdvanceAutonomy(new(1, 8, 1));
                if (includePrivate)
                {
                    s.Observe(new("obs-d-priv", 1, "Private shame.", ["ada"], Site: "camp", Kind: "betrayal"));
                    s.RecordAffect(new("af-d-priv", 1, "ada", "betrayal", "obs-d-priv", Site: "camp", Intensity: 3, Private: true));
                }

                s.AdvanceAutonomy(new(2, 8, 2));
                if (includePrivate)
                    s.RecordSocial(new("exp-d", 2, "ada", "expose", Other: "liar", Reference: "lie-d"));

                s.AdvanceAutonomy(new(6, 8, 3));
                s.AdvanceMood(new(6));
                s.EnrollActor(new("ada", "camp"));
                s.EnrollActor(new("carol", "camp"));
                s.RecordSocial(new("hlp-ac", 6, "ada", "help", Other: "carol"));
                string tone = s.PollDeltas(new(0, 64) { Kinds = ["socialExchange"] }).Entries.Last().Tone!;
                s.Save();
                return (slot, tone);
            }

            var (slotPriv, tonePriv) = BuildWorld("daily-priv", includePrivate: true);
            var (slotCtrl, toneCtrl) = BuildWorld("daily-ctrl", includePrivate: false);

            using var sPriv = EngineSession.OpenVerified(mf, slotPriv, DigestHex(slotPriv));
            using var sCtrl = EngineSession.OpenVerified(mf, slotCtrl, DigestHex(slotCtrl));

            long[] ticks = [6, 8, 12];
            AssertListenerTwinParity(sPriv, sCtrl, "ada", "bob", ticks, decisionTick: 6, $"daily-{tag}-bob", extraListener: "carol");
            AssertListenerTwinParity(sPriv, sCtrl, "ada", "carol", ticks, decisionTick: 6, $"daily-{tag}-carol", extraListener: "bob");
            AssertListenerTwinParity(sPriv, sCtrl, "dshadow", "bob", ticks, decisionTick: null, $"daily-{tag}-dshadow");

            // Pre-daily historical ReadAccount & SearchContext plus InclinationStatus listener parity.
            foreach (long ht in new long[] { 1, 2 })
            {
                Require(Equals(
                    sPriv.ReadAccount(new("ada", ht, new("persona", "affect/ada/summary"), ListenerId: "bob")),
                    sCtrl.ReadAccount(new("ada", ht, new("persona", "affect/ada/summary"), ListenerId: "bob"))),
                    $"Pre-daily historical ReadAccount mismatch at tick={ht} ({tag}).");
                var pHits = sPriv.SearchContext(new("ada", "affect mood", ht, ListenerId: "bob", Domain: "persona")).Hits
                    .Where(h => h.Evidence.Id == "affect/ada/summary").Select(h => (h.Evidence.Tick, h.Evidence.Text)).ToArray();
                var cHits = sCtrl.SearchContext(new("ada", "affect mood", ht, ListenerId: "bob", Domain: "persona")).Hits
                    .Where(h => h.Evidence.Id == "affect/ada/summary").Select(h => (h.Evidence.Tick, h.Evidence.Text)).ToArray();
                Require(pHits.SequenceEqual(cHits), $"Pre-daily historical SearchContext mismatch at tick={ht} ({tag}).");
            }
            Require(JsonSerializer.Serialize(sPriv.InclinationStatus(new(ListenerId: "bob"))) ==
                    JsonSerializer.Serialize(sCtrl.InclinationStatus(new(ListenerId: "bob"))),
                $"Daily InclinationStatus listener mismatch ({tag}).");

            var own6 = sPriv.AffectStatus(new("ada", 6, ListenerId: "ada")).Actors.Single();
            var host6 = sPriv.AffectStatus(new("ada", 6)).Actors.Single();
            var bob6 = sPriv.AffectStatus(new("ada", 6, ListenerId: "bob")).Actors.Single();
            var dshadowOwn6 = sPriv.AffectStatus(new("dshadow", 6, ListenerId: "dshadow")).Actors.Single();
            var dshadowBob6 = sPriv.AffectStatus(new("dshadow", 6, ListenerId: "bob")).Actors.Single();
            Require(own6.Resentment > 0 && bob6.Resentment == 0 && own6.Stress > bob6.Stress &&
                    own6.Morale < bob6.Morale && own6.TargetMorale < bob6.TargetMorale &&
                    own6.Stages!.Single().State == "active" && bob6.Stages!.Single().State == "inactive",
                $"Daily twin world owner/listener contrast broken ({tag}): own={own6}, bob={bob6}.");
            Require(dshadowOwn6.Morale < 50 && dshadowBob6.Morale == 50 && dshadowBob6.Reasons!.Length == 0,
                $"Daily private-only actor contrast broken ({tag}).");
            Require(host6.Stress == own6.Stress && host6.Resentment == own6.Resentment && host6.Morale == own6.Morale,
                $"Daily host view lost private axes ({tag}).");
            Require(tonePriv == toneCtrl && tonePriv == "steady",
                $"Daily socialExchange Tone leaked private state ({tag}): {tonePriv} vs {toneCtrl}.");
        }
    }

    private static void CheckPostPolicyPrivateOnlyActor(string root)
    {
        static void ForgeDailyDigest(JsonObject doc)
        {
            var dailyNode = doc["affect"]!["daily"]!.AsObject();
            var parsed = JsonSerializer.Deserialize<AffectDailyImage>(dailyNode.ToJsonString(), EngineSession.Json)!;
            var clean = parsed with { Digest = "" };
            dailyNode["digest"] = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(clean, EngineSession.Json)));
        }

        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            var mf = Manifest($"lp-postpol-{tag}", extraProvides: ["witnesses"], encoding: enc,
                compaction: enc == "br2" ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4) : null);

            string BuildWorld(string name, bool includePrivate)
            {
                string slot = Path.Combine(root, $"{name}-{tag}.sim");
                using var s = EngineSession.Connect(mf, slot);
                foreach (string a in new[] { "alice", "bob", "liar" })
                    s.BindActor(new(a, a, "person", Capabilities: ["witness"]));
                s.DefineMoodCause(new("priv_dread", -25, 20, Private: true));
                s.DefineMoodCause(new("pub_warm", +10, 20, Private: false));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1));
                s.RecordMoodCause(new("mc-alice", 0, "alice", "pub_warm"));

                foreach (string late in new[] { "late1", "late2", "late3" })
                    s.BindActor(new(late, late, "person", Capabilities: ["witness"]));
                s.Observe(new("obs-late2", 0, "Secret shock.", ["late2"], Site: "hub", Kind: "betrayal"));
                s.RecordSocial(new("p-liar", 0, "liar", "personality") { Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10) });
                s.RecordSocial(new("see-l3", 0, "late3", "see", Subject: "gate", Predicate: "status", Value: "shut", Until: 20));
                s.RecordSocial(new("lie-l3", 0, "liar", "lie", Other: "late3", Subject: "gate", Predicate: "status", Value: "open", Until: 20));

                if (includePrivate)
                {
                    s.RecordMoodCause(new("mc-l1", 0, "late1", "priv_dread"));
                    s.RecordAffect(new("af-l2", 0, "late2", "betrayal", "obs-late2", Site: "hub", Intensity: 3, Private: true));
                    s.RecordSocial(new("exp-l3", 0, "late3", "expose", Other: "liar", Reference: "lie-l3"));
                }

                s.AdvanceMood(new(1, ActorIds: ["alice"]));

                var liveBob = s.AffectStatus(new(AsOfTick: 1, ListenerId: "bob")).Actors;
                Require(liveBob.Select(x => x.ActorId).SequenceEqual(["alice", "bob", "liar"]),
                    $"Live bulk listener leaked post-policy private actors ({tag}): [{string.Join(",", liveBob.Select(x => x.ActorId))}].");

                s.Save();
                return slot;
            }

            string slotPriv = BuildWorld("post-priv", includePrivate: true);
            string slotCtrl = BuildWorld("post-ctrl", includePrivate: false);

            using (var rPriv = EngineSession.OpenVerified(mf, slotPriv, DigestHex(slotPriv)))
            using (var rCtrl = EngineSession.OpenVerified(mf, slotCtrl, DigestHex(slotCtrl)))
            {
                var bulkP = rPriv.AffectStatus(new(AsOfTick: 1, ListenerId: "bob")).Actors;
                var bulkC = rCtrl.AffectStatus(new(AsOfTick: 1, ListenerId: "bob")).Actors;
                Require(bulkP.Select(x => x.ActorId).SequenceEqual(["alice", "bob", "liar"]) &&
                        bulkC.Select(x => x.ActorId).SequenceEqual(["alice", "bob", "liar"]),
                    $"Reopened bulk listener leaked post-policy private actors ({tag}): A=[{string.Join(",", bulkP.Select(x => x.ActorId))}] vs B=[{string.Join(",", bulkC.Select(x => x.ActorId))}].");
                for (int i = 0; i < bulkP.Length; i++)
                    AssertSameAffectView(bulkP[i], bulkC[i], $"post-policy-reopen-{tag}[{bulkP[i].ActorId}]");

                var hostRows = rPriv.AffectStatus(new(AsOfTick: 1)).Actors;
                Require(hostRows.Select(x => x.ActorId).SequenceEqual(["alice", "bob", "late1", "late2", "late3", "liar"]),
                    $"Host lost post-policy private actors ({tag}).");
                Require(rPriv.AffectStatus(new("late1", 1, ListenerId: "late1")).Actors.Single().TargetMorale == 25 &&
                        rPriv.AffectStatus(new("late2", 1, ListenerId: "late2")).Actors.Single().Resentment > 0 &&
                        rPriv.AffectStatus(new("late3", 1, ListenerId: "late3")).Actors.Single().Resentment > 0,
                    $"Self views lost post-policy private state ({tag}).");

                rPriv.AdvanceMood(new(2));
                rCtrl.AdvanceMood(new(2));
                var fullP = rPriv.AffectStatus(new(AsOfTick: 2, ListenerId: "bob")).Actors;
                var fullC = rCtrl.AffectStatus(new(AsOfTick: 2, ListenerId: "bob")).Actors;
                Require(fullP.Length == fullC.Length && fullP.Length == 6,
                    $"Expected all 6 actors visible after full AdvanceMood ({tag}).");
                for (int i = 0; i < fullP.Length; i++)
                    AssertSameAffectView(fullP[i], fullC[i], $"post-policy-full-{tag}[{i}]");
            }

            if (enc == null)
            {
                SaveEdits.Refuse(mf, slotPriv, "Invalid privateOnly flag", doc =>
                {
                    var aliceNode = doc["affect"]!["daily"]!["actors"]!.AsArray()
                        .Select(n => n!.AsObject())
                        .Single(o => o["actorId"]!.GetValue<string>() == "alice");
                    aliceNode["privateOnly"] = false;
                    ForgeDailyDigest(doc);
                });
                SaveEdits.Refuse(mf, slotPriv, "Inconsistent privateOnly flag", doc =>
                {
                    var aliceNode = doc["affect"]!["daily"]!["actors"]!.AsArray()
                        .Select(n => n!.AsObject())
                        .Single(o => o["actorId"]!.GetValue<string>() == "alice");
                    aliceNode["privateOnly"] = true;
                    ForgeDailyDigest(doc);
                });
            }
        }
    }

    private static void CheckDecayAndHistoricalBoundaryParity(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            var mf = Manifest($"lp-hist-{tag}", extraModules: ["retrieval"], extraProvides: ["witnesses"], encoding: enc,
                compaction: enc == "br2" ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4) : null);

            string BuildWorld(string name, bool includePrivate)
            {
                string slot = Path.Combine(root, $"{name}-{tag}.sim");
                using var s = EngineSession.Connect(mf, slot);
                foreach (string a in new[] { "guard", "alice", "bob" })
                    s.BindActor(new(a, a, "person", Capabilities: ["witness"]));
                s.RecordLifecycle(new("lc-g", 0, "guard", "arrive", HomeSite: "hub"));
                s.RecordLifecycle(new("lc-a", 0, "alice", "arrive", Stage: "child", NeedsCare: true, GuardianId: "guard", HomeSite: "hub"));
                s.Observe(new("h-p0", 0, "Public hardship.", ["alice", "bob"], Site: "hub", Kind: "hardship"));
                s.Observe(new("h-p4", 4, "Public argument.", ["alice", "bob"], Site: "hub", Kind: "betrayal"));
                s.Observe(new("h-p10", 10, "Public praise.", ["alice", "bob"], Site: "hub", Kind: "recognition"));
                s.Observe(new("h-s1", 1, "Secret slight.", ["alice"], Site: "hub", Kind: "betrayal"));
                s.Observe(new("h-s3", 3, "Secret grief.", ["alice"], Site: "hub", Kind: "bereavement"));
                s.Observe(new("h-s4", 4, "Secret fine.", ["alice"], Site: "hub", Kind: "insolvency"));
                s.Observe(new("h-s5", 5, "Secret strain.", ["alice"], Site: "hub", Kind: "hardship"));

                // Public guardian death bereavement (bob lacks shared bereavement bond if not guardian/ward, guard dies publicly at tick 0)
                s.RecordLifecycle(new("lc-g-die", 0, "guard", "death", Reason: "illness", HomeSite: "hub"));
                s.RecordAffect(new("p0-hard", 0, "alice", "hardship", "h-p0", Site: "hub", Intensity: 1, Private: false));
                if (includePrivate)
                {
                    s.RecordAffect(new("s1-bet", 1, "alice", "betrayal", "h-s1", Site: "hub", Intensity: 3, Private: true));
                    s.RecordAffect(new("s3-ber", 3, "alice", "bereavement", "h-s3", Site: "hub", Intensity: 2, Private: true));
                }
                s.RecordAffect(new("p4-bet", 4, "alice", "betrayal", "h-p4", Site: "hub", Intensity: 2, Private: false));
                if (includePrivate)
                {
                    s.RecordAffect(new("s4-ins", 4, "alice", "insolvency", "h-s4", Site: "hub", Intensity: 2, Private: true));
                    s.RecordAffect(new("s5-hard", 5, "alice", "hardship", "h-s5", Site: "hub", Intensity: 3, Private: true));
                }
                s.RecordAffect(new("p10-rec", 10, "alice", "recognition", "h-p10", Site: "hub", Intensity: 1, Private: false));
                s.Save();
                return slot;
            }

            string slotPriv = BuildWorld("hist-priv", includePrivate: true);
            string slotCtrl = BuildWorld("hist-ctrl", includePrivate: false);

            using var sPriv = EngineSession.OpenVerified(mf, slotPriv, DigestHex(slotPriv));
            using var sCtrl = EngineSession.OpenVerified(mf, slotCtrl, DigestHex(slotCtrl));

            long[] ticks = [0, 1, 2, 3, 4, 5, 9, 10, 11, 25, 1500];
            AssertListenerTwinParity(sPriv, sCtrl, "alice", "bob", ticks, decisionTick: null, $"hist-{tag}-bob");

            var own4 = sPriv.AffectStatus(new("alice", 4, ListenerId: "alice")).Actors.Single();
            var bob4 = sPriv.AffectStatus(new("alice", 4, ListenerId: "bob")).Actors.Single();
            Require(own4.Grief > bob4.Grief && own4.Resentment > bob4.Resentment && own4.Stress > bob4.Stress,
                $"Historical same-tick boundary tick=4 failed to separate own vs listener ({tag}).");
            var bob1500 = sPriv.AffectStatus(new("alice", 1500, ListenerId: "bob")).Actors.Single();
            Require(bob1500.Stress == 0 && bob1500.Grief == 0 && bob1500.Resentment == 0 && bob1500.Morale == 50 && bob1500.Mood == "steady",
                $">1000 tick decay cap failed ({tag}): {bob1500}.");
        }
    }

    private static void CheckCheckpointCompatibilityAndReopen(string root)
    {
        string[] expectedProps = ["actorId", "lastTick", "stress", "grief", "resentment", "morale"];
        string plainSlot = Path.Combine(root, "compat-plain.sim");
        string br2Slot = Path.Combine(root, "compat-br2.sim");

        void SeedAndVerify(string slot, string? enc, bool verifyJsonSchema)
        {
            var mf = Manifest($"lp-compat-{enc ?? "plain"}", extraProvides: ["witnesses"], encoding: enc,
                compaction: enc == "br2" ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4) : null);
            ActorAffectView ownPre, hostPre, bobPre;
            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
                s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]));
                s.Observe(new("o-pub", 0, "Public rainstorm.", ["ada"], Site: "hub", Kind: "hardship"));
                s.Observe(new("o-prv", 0, "Secret breach.", ["ada"], Site: "hub", Kind: "betrayal"));
                s.RecordAffect(new("a-pub", 0, "ada", "hardship", "o-pub", Site: "hub", Intensity: 1, Private: false));
                s.RecordAffect(new("a-prv", 0, "ada", "betrayal", "o-prv", Site: "hub", Intensity: 3, Private: true));
                ownPre = s.AffectStatus(new("ada", 2, ListenerId: "ada")).Actors.Single();
                hostPre = s.AffectStatus(new("ada", 2)).Actors.Single();
                bobPre = s.AffectStatus(new("ada", 2, ListenerId: "bob")).Actors.Single();
                s.Save();
            }

            if (verifyJsonSchema)
            {
                byte[] raw = File.ReadAllBytes(slot);
                int nl = Array.IndexOf(raw, (byte)'\n');
                using var doc = JsonDocument.Parse(raw.AsMemory(nl + 33));
                foreach (var stEl in doc.RootElement.GetProperty("affect").GetProperty("states").EnumerateArray())
                {
                    var names = stEl.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
                    Require(names.SequenceEqual(expectedProps.Order(StringComparer.Ordinal)),
                        $"AffectImage.States schema drifted: [{string.Join(", ", names)}]");
                }
            }

            using var reopened = EngineSession.OpenVerified(mf, slot, DigestHex(slot));
            AssertSameAffectView(ownPre, reopened.AffectStatus(new("ada", 2, ListenerId: "ada")).Actors.Single(), "reopen own");
            AssertSameAffectView(hostPre, reopened.AffectStatus(new("ada", 2)).Actors.Single(), "reopen host");
            AssertSameAffectView(bobPre, reopened.AffectStatus(new("ada", 2, ListenerId: "bob")).Actors.Single(), "reopen bob");

            // Further decay after reopen preserves strict separation: owner still has decayed resentment > 0 while bob has 0.
            var ownLater = reopened.AffectStatus(new("ada", 15, ListenerId: "ada")).Actors.Single();
            var bobLater = reopened.AffectStatus(new("ada", 15, ListenerId: "bob")).Actors.Single();
            Require(ownLater.Resentment > 0 && bobLater.Resentment == 0 && bobLater.Stress == 0 && bobLater.Morale == 50,
                $"Post-reopen decay leaked private affect: own={ownLater}, bob={bobLater}.");
        }

        SeedAndVerify(plainSlot, null, verifyJsonSchema: true);
        SeedAndVerify(br2Slot, "br2", verifyJsonSchema: false);
    }

    private static void CheckHysteresisPublicStagePersistence(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"lp-hyst-{tag}.sim");
            var mf = Manifest($"lp-hyst-{tag}", extraProvides: ["witnesses"], encoding: enc,
                compaction: enc == "br2" ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4) : null);

            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
                s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 10, FallPerWindow: 10, SpeedWindowTicks: 1,
                    Stages: [new("slump", ThresholdMorale: 30, ExitMorale: 40, MinDurationTicks: 1, Direction: "atOrBelow")]));
                s.DefineMoodCause(new("pub_worry", -15, 40, Private: false));
                s.DefineMoodCause(new("secret_dread", -15, 40, Private: true));
                s.RecordMoodCause(new("mc-pub", 0, "ada", "pub_worry"));
                s.RecordMoodCause(new("mc-priv", 0, "ada", "secret_dread"));
                s.AdvanceMood(new(4));

                var own4 = s.AffectStatus(new("ada", 4, ListenerId: "ada")).Actors.Single();
                var bob4 = s.AffectStatus(new("ada", 4, ListenerId: "bob")).Actors.Single();
                Require(own4.Morale == 20 && bob4.Morale == 35 &&
                        own4.Stages!.Single().State == "active" && bob4.Stages!.Single().State == "inactive",
                    $"Hysteresis setup unexpected ({tag}): own=({own4.Morale},{own4.Stages!.Single().State}) bob=({bob4.Morale},{bob4.Stages!.Single().State}).");
                s.Save();
            }

            using var reopened = EngineSession.OpenVerified(mf, slot, DigestHex(slot));
            var ownRe = reopened.AffectStatus(new("ada", 4, ListenerId: "ada")).Actors.Single();
            var bobRe = reopened.AffectStatus(new("ada", 4, ListenerId: "bob")).Actors.Single();
            Require(ownRe.Stages!.Single().State == "active" && bobRe.Stages!.Single().State == "inactive",
                $"Hysteresis reopen stage leaked ({tag}): own={ownRe.Stages!.Single()}, bob={bobRe.Stages!.Single()}.");

            reopened.AdvanceMood(new(6));
            var ownAdv = reopened.AffectStatus(new("ada", 6, ListenerId: "ada")).Actors.Single();
            var bobAdv = reopened.AffectStatus(new("ada", 6, ListenerId: "bob")).Actors.Single();
            Require(ownAdv.Morale == 20 && bobAdv.Morale == 35 &&
                    ownAdv.Stages!.Single().State == "active" && bobAdv.Stages!.Single().State == "inactive",
                $"Hysteresis post-reopen advance leaked ({tag}): own={ownAdv.Stages!.Single()}, bob={bobAdv.Stages!.Single()}.");
        }
    }

    private static void CheckSeededRandomTwinWorlds(string root)
    {
        string[] kinds = ["bereavement", "insolvency", "betrayal", "hardship", "rescue", "recognition"];
        string[] actors = ["a1", "a2", "a3"];

        for (int seed = 1; seed <= 50; seed++)
        {
            var rng = new Random(seed * 997 + 13);
            string? enc = seed % 2 == 0 ? "br2" : null;
            bool useDaily = seed % 3 == 0;
            string tag = $"s{seed}-{(enc ?? "p")}";
            var mf = Manifest($"lp-rnd-{tag}", ["behavior", "deliberation", "retrieval"],
                ["witnesses", "opportunities", "actionOutcomes"], enc,
                enc == "br2" ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4) : null);

            string slotPriv = Path.Combine(root, $"rnd-{seed}-priv.sim");
            string slotCtrl = Path.Combine(root, $"rnd-{seed}-ctrl.sim");
            long maxTick = 0;

            using (var sPriv = EngineSession.Connect(mf, slotPriv))
            using (var sCtrl = EngineSession.Connect(mf, slotCtrl))
            {
                foreach (var s in new[] { sPriv, sCtrl })
                {
                    s.SetupAutonomy(new([new("hub", [], [])], Execution: "host"));
                    foreach (string a in actors)
                        s.BindActor(new(a, a, "person", Capabilities: ["witness"]));
                    s.BindActor(new("liar", "liar", "person", Capabilities: ["witness"]));
                    s.DefineNeed(new("rest", 100, 1));
                    s.DefineResource(new("chair", 4));
                    s.DefineAction(new("sit", 1, "chair", 1, 1, [new("rest", 10)], Cost: 1));
                    foreach (string a in actors) s.AddNeed(new(a, "rest", 50));
                    s.SupplyTarget(new("t1", "chair", 4, 1));
                    s.RecordSocial(new("p-liar", 0, "liar", "personality") { Personality = new(Honesty: 10, SelfInterest: 90, Loyalty: 10, Caution: 10) });
                    s.RecordSocial(new("see-liar", 0, "a1", "see", Subject: "well", Predicate: "state", Value: "full", Until: 40));
                    s.RecordSocial(new("lie-0", 0, "liar", "lie", Other: "a1", Subject: "well", Predicate: "state", Value: "dry", Until: 40));
                    if (useDaily)
                    {
                        s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 6, FallPerWindow: 6, SpeedWindowTicks: 1,
                            Stages: [new("warn_low", 38, 2, WarningAfterTicks: 1, ExitMorale: 44, Direction: "atOrBelow")]));
                        s.DefineMoodCause(new("pub_c", -6, 10, RepeatMode: "replace", Private: false));
                        s.DefineMoodCause(new("prv_c", -18, 10, RepeatMode: "replace", Private: true));
                    }
                }

                long t = 0;
                long prevBehTick = 0;
                int autoStep = 1;
                bool exposed = false;
                for (int step = 0; step < 8; step++)
                {
                    t += rng.Next(0, 3);
                    maxTick = Math.Max(maxTick, t);
                    if (t > prevBehTick)
                    {
                        int advId = autoStep++;
                        sPriv.AdvanceAutonomy(new(t, 8, advId));
                        sCtrl.AdvanceAutonomy(new(t, 8, advId));
                        prevBehTick = t;
                    }
                    string actor = actors[rng.Next(actors.Length)];
                    string kind = kinds[rng.Next(kinds.Length)];
                    int intensity = rng.Next(1, 4);
                    bool isPrivate = rng.Next(2) == 0;
                    string evId = $"ev-{step}";
                    string afId = $"af-{step}";

                    string[] wit = isPrivate ? [actor] : [actor, actor == "a3" ? "a2" : "a3"];
                    sPriv.Observe(new(evId, t, $"Note {step}.", wit, Site: "hub", Kind: kind));
                    sCtrl.Observe(new(evId, t, $"Note {step}.", wit, Site: "hub", Kind: kind));

                    if (!isPrivate)
                    {
                        sPriv.RecordAffect(new(afId, t, actor, kind, evId, Site: "hub", Intensity: intensity, Private: false));
                        sCtrl.RecordAffect(new(afId, t, actor, kind, evId, Site: "hub", Intensity: intensity, Private: false));
                    }
                    else
                    {
                        sPriv.RecordAffect(new(afId, t, actor, kind, evId, Site: "hub", Intensity: intensity, Private: true));
                    }

                    if (!exposed && step == 3)
                    {
                        exposed = true;
                        sPriv.RecordSocial(new("exp-0", t, "a1", "expose", Other: "liar", Reference: "lie-0"));
                    }

                    if (useDaily && step % 2 == 1)
                    {
                        if (rng.Next(2) == 0)
                        {
                            sPriv.RecordMoodCause(new($"mc-p-{step}", t, actor, "pub_c"));
                            sCtrl.RecordMoodCause(new($"mc-p-{step}", t, actor, "pub_c"));
                        }
                        else
                        {
                            sPriv.RecordMoodCause(new($"mc-s-{step}", t, actor, "prv_c"));
                        }
                        sPriv.AdvanceMood(new(t));
                        sCtrl.AdvanceMood(new(t));
                    }
                }

                long finalBehTick2 = maxTick + 1;
                int finalStep = autoStep++;
                sPriv.AdvanceAutonomy(new(finalBehTick2, 8, finalStep));
                sCtrl.AdvanceAutonomy(new(finalBehTick2, 8, finalStep));
                sPriv.Save();
                sCtrl.Save();
            }

            long finalBehTick = maxTick + 1;

            using var rPriv = EngineSession.OpenVerified(mf, slotPriv, DigestHex(slotPriv));
            using var rCtrl = EngineSession.OpenVerified(mf, slotCtrl, DigestHex(slotCtrl));

            long[] queryTicks = useDaily ? [maxTick, maxTick + 3] : [0, maxTick / 2, maxTick, maxTick + 4];
            AssertListenerTwinParity(rPriv, rCtrl, "a1", "a2", queryTicks, decisionTick: null, $"rnd-{tag}-a1-by-a2");
            AssertListenerTwinParity(rPriv, rCtrl, "a1", "a3", queryTicks, decisionTick: null, $"rnd-{tag}-a1-by-a3");
            var pktP = rPriv.PrepareDecision(new("a1", finalBehTick, ListenerId: "a2")).Affect;
            var pktC = rCtrl.PrepareDecision(new("a1", finalBehTick, ListenerId: "a2")).Affect;
            AssertSameAffectSnapshot(pktP, pktC, $"rnd-{tag}-pkt");
        }
    }
}
