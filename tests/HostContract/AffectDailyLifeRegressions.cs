#nullable enable
using System;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

internal static class AffectDailyLifeRegressions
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
        new(1, world, ["actorIds", .. (extraProvides ?? [])], ["identity", "affect", .. (extraModules ?? [])])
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

    /// <summary>Runs the eight targeted regression suites requested on PR #461 without altering runtime behavior.</summary>
    internal static void Run(string root)
    {
        CheckLegacyMoraleKnotsStepInvariance(root);
        CheckPublicStageStatesPersistedIndependently(root);
        CheckGoodLegacyMoodDecaysToBaseline(root);
        CheckPublicStageTimerAdvanceSegmentInvariance(root);
        CheckPartlySecretLegacyMoodIsolation(root);
        CheckPublicStageDeltaWithheldWhenOwnAndPublicMoraleDiffer(root);
        CheckPrivateOnlyStageDeltaWithheld(root);
        CheckQuickCacheRespectsTickWithoutMoodMutations(root);
    }

    // 1. CollectLegacyMoraleKnots: single large AdvanceMood step matches tick-by-tick stepping while decaying legacy morale.
    private static void CheckLegacyMoraleKnotsStepInvariance(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            var mf = Manifest($"reg-knots-{tag}", ["memory"], ["witnesses"], enc,
                enc == "br2" ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4) : null);

            ActorAffectView RunWorld(string slot, bool singleJump)
            {
                using (var s = EngineSession.Connect(mf, slot))
                {
                    s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
                    s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1));
                    s.Observe(new("ev-r1", 0, "Rescued from storm.", ["ada"], Kind: "rescue"));
                    s.RecordAffect(new("af-r1", 0, "ada", "rescue", "ev-r1", Intensity: 2));

                    if (singleJump)
                    {
                        s.AdvanceMood(new(25));
                    }
                    else
                    {
                        for (long t = 1; t <= 25; t++)
                            s.AdvanceMood(new(t));
                    }
                    s.Save();
                }
                using var reopened = EngineSession.OpenVerified(mf, slot, DigestHex(slot));
                return reopened.AffectStatus(new("ada", 25)).Actors.Single();
            }

            var big = RunWorld(Path.Combine(root, $"reg-knots-big-{tag}.sim"), singleJump: true);
            var step = RunWorld(Path.Combine(root, $"reg-knots-step-{tag}.sim"), singleJump: false);
            Require(big.Morale == step.Morale &&
                    big.TargetMorale == step.TargetMorale &&
                    big.UncappedTargetMorale == step.UncappedTargetMorale &&
                    big.Morale == 50 && big.TargetMorale == 50,
                $"CollectLegacyMoraleKnots divergence ({tag}): big=({big.Morale},{big.TargetMorale}) step=({step.Morale},{step.TargetMorale}).");
        }
    }

    // 2. PublicStageStates: persisted separately from own StageStates so reopening never leaks private stages to listeners.
    private static void CheckPublicStageStatesPersistedIndependently(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"reg-pubstage-{tag}.sim");
            var mf = Manifest($"reg-pubstage-{tag}", encoding: enc,
                compaction: enc == "br2" ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4) : null);

            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("ada", "ada", "person"));
                s.BindActor(new("bob", "bob", "person"));
                s.DefineMoodCause(new("secret_dread", -30, 20, Private: true));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 10, FallPerWindow: 10, SpeedWindowTicks: 1,
                    Stages: [new("s_low", ThresholdMorale: 30, MinDurationTicks: 2, WarningAfterTicks: 1, ExitMorale: 40, Direction: "atOrBelow")]));
                s.RecordMoodCause(new("mc-priv", 0, "ada", "secret_dread"));
                s.AdvanceMood(new(5));

                var own5 = s.AffectStatus(new("ada", 5, ListenerId: "ada")).Actors.Single().Stages!.Single();
                var peer5 = s.AffectStatus(new("ada", 5, ListenerId: "bob")).Actors.Single().Stages!.Single();
                Require(own5.State == "active" && own5.EnteredAtTick == 4,
                    $"Expected owner stage active at tick 4 before save, got {own5}.");
                Require(peer5.State == "inactive" && peer5.EnteredAtTick == null,
                    $"Private stage leaked to listener before save: {peer5}.");
                s.Save();
            }

            using var reopened = EngineSession.OpenVerified(mf, slot, DigestHex(slot));
            var ownRe5 = reopened.AffectStatus(new("ada", 5, ListenerId: "ada")).Actors.Single().Stages!.Single();
            var peerRe5 = reopened.AffectStatus(new("ada", 5, ListenerId: "bob")).Actors.Single().Stages!.Single();
            Require(ownRe5.State == "active" && ownRe5.EnteredAtTick == 4,
                $"Owner stage lost after reopen ({tag}): {ownRe5}.");
            Require(peerRe5.State == "inactive" && peerRe5.EnteredAtTick == null,
                $"PublicStageStates overwritten by own StageStates on save/reopen ({tag}): {peerRe5}.");

            reopened.AdvanceMood(new(6));
            var ownRe6 = reopened.AffectStatus(new("ada", 6, ListenerId: "ada")).Actors.Single().Stages!.Single();
            var peerRe6 = reopened.AffectStatus(new("ada", 6, ListenerId: "bob")).Actors.Single().Stages!.Single();
            Require(ownRe6.State == "active" && peerRe6.State == "inactive" && peerRe6.EnteredAtTick == null,
                $"Listener stage leaked after advancing reopened world ({tag}): own={ownRe6}, peer={peerRe6}.");
        }
    }

    // 3. Positive legacy mood (> 50) fades back toward baseline 50 rather than keeping someone elevated forever.
    private static void CheckGoodLegacyMoodDecaysToBaseline(string root)
    {
        foreach (string? enc in new string?[] { null, "br2" })
        {
            string tag = enc ?? "plain";
            string slot = Path.Combine(root, $"reg-goodfade-{tag}.sim");
            var mf = Manifest($"reg-goodfade-{tag}", ["memory"], ["witnesses"], enc,
                enc == "br2" ? new CompactionPolicy(RetainObservations: 4, RetainTransfers: 4, RetainUses: 4) : null);

            using (var s = EngineSession.Connect(mf, slot))
            {
                s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
                s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1));
                s.Observe(new("obs-res", 0, "Pulled clear of danger.", ["ada"], Kind: "rescue"));
                s.RecordAffect(new("af-res", 0, "ada", "rescue", "obs-res", Intensity: 2, Private: false));

                s.AdvanceMood(new(2));
                var early = s.AffectStatus(new("ada", 2)).Actors.Single();
                Require(early.Morale > 50 && early.TargetMorale > 50 &&
                        early.Reasons!.Any(r => r.Code == "affect:morale" && r.Contribution > 0),
                    $"Expected elevated good mood at tick 2, got morale={early.Morale}, target={early.TargetMorale}.");

                s.AdvanceMood(new(30));
                s.Save();
            }

            using var reopened = EngineSession.OpenVerified(mf, slot, DigestHex(slot));
            var own30 = reopened.AffectStatus(new("ada", 30, ListenerId: "ada")).Actors.Single();
            var peer30 = reopened.AffectStatus(new("ada", 30, ListenerId: "bob")).Actors.Single();
            Require(own30.Morale == 50 && own30.TargetMorale == 50 && own30.UncappedTargetMorale == 50 &&
                    own30.Reasons!.Length == 0,
                $"Positive legacy mood failed to fade back to 50 ({tag}): own={own30}.");
            Require(peer30.Morale == 50 && peer30.TargetMorale == 50 && peer30.UncappedTargetMorale == 50 &&
                    peer30.Reasons!.Length == 0,
                $"Positive public legacy mood failed to fade back to 50 ({tag}): peer={peer30}.");
        }
    }

    // 4. AdvanceSegment considers PublicStages timers so big jumps match step-by-step public stage activation ticks.
    private static void CheckPublicStageTimerAdvanceSegmentInvariance(string root)
    {
        var mf = Manifest("reg-pubtimer");

        MoodStageView RunWorld(string slot, bool singleJump)
        {
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("ada", "ada", "person"));
            s.BindActor(new("bob", "bob", "person"));
            s.DefineMoodCause(new("secret_dread", -30, 50, Private: true));
            s.DefineMoodCause(new("pub_dread", -30, 50, Private: false));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 30, FallPerWindow: 30, SpeedWindowTicks: 1,
                Stages: [new("s_low", ThresholdMorale: 30, MinDurationTicks: 4, WarningAfterTicks: 2, ExitMorale: 40, Direction: "atOrBelow")]));

            // Own stage reaches "active" during 0..10 so only PublicStages has an active timer after tick 10.
            s.RecordMoodCause(new("mc-priv", 0, "ada", "secret_dread"));
            s.AdvanceMood(new(10));
            Require(s.AffectStatus(new("ada", 10, ListenerId: "ada")).Actors.Single().Stages!.Single().State == "active",
                "Expected own stage active by tick 10.");

            s.RecordMoodCause(new("mc-pub", 10, "ada", "pub_dread"));
            if (singleJump)
            {
                s.AdvanceMood(new(20));
            }
            else
            {
                for (long t = 11; t <= 20; t++)
                    s.AdvanceMood(new(t));
            }
            return s.AffectStatus(new("ada", 20, ListenerId: "bob")).Actors.Single().Stages!.Single();
        }

        var big = RunWorld(Path.Combine(root, "reg-pubtimer-big.sim"), singleJump: true);
        var step = RunWorld(Path.Combine(root, "reg-pubtimer-step.sim"), singleJump: false);
        Require(big.State == "active" && step.State == "active" &&
                big.EnteredAtTick == 15 && step.EnteredAtTick == 15,
            $"Public stage timer divergence: big=({big.State},{big.EnteredAtTick}) step=({step.State},{step.EnteredAtTick}).");
    }

    // 5. ComputeTargets checks legacyDiffers so a partly secret legacy mood cannot pull a listener's public morale.
    private static void CheckPartlySecretLegacyMoodIsolation(string root)
    {
        var mf = Manifest("reg-legdiff", ["memory"], ["witnesses"]);

        (ActorAffectView Own, ActorAffectView Peer) RunWorld(string slot, bool includePrivateHardship)
        {
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("ada", "ada", "person", Capabilities: ["witness"]));
            s.BindActor(new("bob", "bob", "person", Capabilities: ["witness"]));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 5, FallPerWindow: 5, SpeedWindowTicks: 1));
            s.Observe(new("obs-pub", 0, "Public rescue commendation.", ["ada"], Kind: "rescue"));
            s.RecordAffect(new("af-pub", 0, "ada", "rescue", "obs-pub", Intensity: 2, Private: false));
            if (includePrivateHardship)
            {
                s.Observe(new("obs-prv", 0, "Private financial loss.", ["ada"], Kind: "insolvency"));
                s.RecordAffect(new("af-prv", 0, "ada", "insolvency", "obs-prv", Intensity: 3, Private: true));
            }
            s.AdvanceMood(new(4));
            var own = s.AffectStatus(new("ada", 4, ListenerId: "ada")).Actors.Single();
            var peer = s.AffectStatus(new("ada", 4, ListenerId: "bob")).Actors.Single();
            return (own, peer);
        }

        var (withPrivOwn, withPrivPeer) = RunWorld(Path.Combine(root, "reg-legdiff-priv.sim"), includePrivateHardship: true);
        var (_, controlPeer) = RunWorld(Path.Combine(root, "reg-legdiff-ctrl.sim"), includePrivateHardship: false);

        Require(withPrivOwn.Morale < 50 && withPrivOwn.TargetMorale < 50,
            $"Expected private legacy hardship to depress owner morale, got {withPrivOwn.Morale}->{withPrivOwn.TargetMorale}.");
        Require(withPrivPeer.Morale > 50 &&
                withPrivPeer.Morale == controlPeer.Morale &&
                withPrivPeer.TargetMorale == controlPeer.TargetMorale &&
                withPrivPeer.UncappedTargetMorale == controlPeer.UncappedTargetMorale &&
                withPrivPeer.Reasons!.Length == controlPeer.Reasons!.Length,
            $"Partly secret legacy mood leaked into public listener view: privPeer={withPrivPeer} vs ctrlPeer={controlPeer}.");
    }

    // 6. Stage delta is marked private whenever own CurrentMorale != PublicMorale, even if own and public enter together.
    private static void CheckPublicStageDeltaWithheldWhenOwnAndPublicMoraleDiffer(string root)
    {
        foreach (bool includePrivate in new[] { false, true })
        {
            string slot = Path.Combine(root, $"reg-stagedelta-diff-{includePrivate}.sim");
            using var s = EngineSession.Connect(Manifest($"reg-sdd-{includePrivate}"), slot);
            s.BeginDeltaFeed(new(256, Categories: ["affect"], IncludePrivate: includePrivate));
            s.BindActor(new("ada", "ada", "person"));
            s.DefineMoodCause(new("pub_loss", -25, 20, Private: false));
            s.DefineMoodCause(new("priv_loss", -15, 20, Private: true));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 40, FallPerWindow: 40, SpeedWindowTicks: 1,
                Stages: [new("s_low", ThresholdMorale: 30, MinDurationTicks: 0, Direction: "atOrBelow")]));

            // At tick 1 both PublicMorale (25) and CurrentMorale (10) cross <= 30 together, yet their values differ.
            s.RecordMoodCause(new("mc-pub", 0, "ada", "pub_loss"));
            s.RecordMoodCause(new("mc-priv", 0, "ada", "priv_loss"));
            s.AdvanceMood(new(1));

            var entered = s.PollDeltas(new(0, 256)).Entries
                .Where(d => d.Kind == "moodStageEntered" && d.ActorId == "ada" && d.SubjectId == "s_low")
                .ToArray();
            if (!includePrivate)
            {
                Require(entered.Length == 0,
                    $"Public delta feed leaked private CurrentMorale on simultaneous stage entry: count={entered.Length}, amount={entered.FirstOrDefault()?.Amount}.");
            }
            else
            {
                Require(entered.Length == 1 && entered[0].Private && entered[0].Amount == 10,
                    $"Expected private=true stage delta with amount 10, got count={entered.Length}, priv={entered.FirstOrDefault()?.Private}, amt={entered.FirstOrDefault()?.Amount}.");
            }
        }
    }

    // 7. Stage delta is marked private whenever only the own stage transitions (both distinct-morale and equal-morale catch-up).
    private static void CheckPrivateOnlyStageDeltaWithheld(string root)
    {
        // 7a. Distinct morale: pure private stage warning & entry never appear in public delta feed.
        foreach (bool includePrivate in new[] { false, true })
        {
            string slot = Path.Combine(root, $"reg-privonly-distinct-{includePrivate}.sim");
            using var s = EngineSession.Connect(Manifest($"reg-pod-{includePrivate}"), slot);
            s.BeginDeltaFeed(new(256, Categories: ["affect"], IncludePrivate: includePrivate));
            s.BindActor(new("ada", "ada", "person"));
            s.DefineMoodCause(new("priv_dread", -30, 20, Private: true));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 40, FallPerWindow: 40, SpeedWindowTicks: 1,
                Stages: [new("s_low", ThresholdMorale: 30, MinDurationTicks: 2, WarningAfterTicks: 1, ExitMorale: 40, Direction: "atOrBelow")]));
            s.RecordMoodCause(new("mc-priv", 0, "ada", "priv_dread"));
            s.AdvanceMood(new(4));

            var stageDeltas = s.PollDeltas(new(0, 256)).Entries
                .Where(d => d.Kind is "moodStageWarning" or "moodStageEntered" && d.ActorId == "ada")
                .ToArray();
            if (!includePrivate)
            {
                Require(stageDeltas.Length == 0,
                    $"Public feed leaked pure-private stage deltas: {stageDeltas.Length}.");
            }
            else
            {
                Require(stageDeltas.Any(d => d.Kind == "moodStageWarning" && d.Private) &&
                        stageDeltas.Any(d => d.Kind == "moodStageEntered" && d.Private),
                    "Private feed missed pure-private stage warning/entry deltas.");
            }
        }

        // 7b. Equal morale (CurrentMorale == PublicMorale == 0 at entry tick): only own stage enters while public stays pending.
        foreach (bool includePrivate in new[] { false, true })
        {
            string slot = Path.Combine(root, $"reg-privonly-equal-{includePrivate}.sim");
            using var s = EngineSession.Connect(Manifest($"reg-poe-{includePrivate}"), slot);
            s.BeginDeltaFeed(new(256, Categories: ["affect"], IncludePrivate: includePrivate));
            s.BindActor(new("ada", "ada", "person"));
            s.BindActor(new("bob", "bob", "person"));
            s.DefineMoodCause(new("priv_early", -60, 20, Private: true));
            s.DefineMoodCause(new("pub_catchup", -60, 20, Private: false));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 50, FallPerWindow: 50, SpeedWindowTicks: 1,
                Stages: [new("s_low", ThresholdMorale: 30, MinDurationTicks: 3, WarningAfterTicks: 2, ExitMorale: 40, Direction: "atOrBelow")]));

            // Own reaches 0 at tick 1 (pending->warning at tick 3); public joins at tick 2 so both have morale 0 at ticks 3..4.
            s.RecordMoodCause(new("mc-priv", 0, "ada", "priv_early"));
            s.AdvanceMood(new(2));
            s.RecordMoodCause(new("mc-pub", 2, "ada", "pub_catchup"));
            s.AdvanceMood(new(4));

            var own4 = s.AffectStatus(new("ada", 4, ListenerId: "ada")).Actors.Single();
            var peer4 = s.AffectStatus(new("ada", 4, ListenerId: "bob")).Actors.Single();
            Require(own4.Morale == 0 && peer4.Morale == 0 &&
                    own4.Stages!.Single().State == "active" && peer4.Stages!.Single().State == "pending",
                $"Expected equal morale 0 with own active and public pending at tick 4, got own=({own4.Morale},{own4.Stages![0].State}) peer=({peer4.Morale},{peer4.Stages![0].State}).");

            var entered = s.PollDeltas(new(0, 256)).Entries
                .Where(d => d.Kind == "moodStageEntered" && d.ActorId == "ada" && d.Tick == 4)
                .ToArray();
            if (!includePrivate)
            {
                Require(entered.Length == 0,
                    "Public feed leaked own-only moodStageEntered delta when CurrentMorale == PublicMorale.");
            }
            else
            {
                Require(entered.Length == 1 && entered[0].Private && entered[0].Amount == 0,
                    $"Expected private=true moodStageEntered delta at tick 4, got count={entered.Length}, priv={entered.FirstOrDefault()?.Private}.");
            }
        }
    }

    // 8. quickCache respects asOfTick even when zero mood mutations happen between early warm-up and later reads/decisions.
    private static void CheckQuickCacheRespectsTickWithoutMoodMutations(string root)
    {
        // 8a. EvaluateCommand across falling need-rule drift and rising cause-expiry recovery with zero intervening calls.
        {
            string slot = Path.Combine(root, "reg-qcache-cmd-fall.sim");
            var mf = Manifest("reg-qcache-cmd", ["behavior", "command"], ["opportunities", "actionOutcomes"]);
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("a", "a", "person", Affiliations: ["red"]));
            s.DefineNeed(new("rest", 100, 1));
            s.AddNeed(new("a", "rest", 80));
            s.DefineCommandGroup(new("ev-g1", 0, "g1", "a", AffiliationId: "red",
                Members: [new("a", "chief")]));
            s.SetStandingDirective(new("ev-sd1", 0, "dir1", "g1", "a", 1, "hold", Priority: 100,
                Triggers: [new("moraleBelow", 40, "regroup", Priority: 500)]));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                NeedRules: [new("rest", 0, 50, -30)]));

            var earlyA = s.EvaluateCommand(new("a", 10, "g1"));
            Require(earlyA.RecommendedAction == "hold" && earlyA.TriggerMetric == null,
                $"Expected hold at tick 10 before need drops, got {earlyA}.");

            // No mood mutations in between: by tick 60 rest=20 <= 50 and morale drifted down to 20 < 40.
            var lateA = s.EvaluateCommand(new("a", 60, "g1"));
            Require(lateA.RecommendedAction == "regroup" && lateA.ObservedValue == 20,
                $"Stale quickCache returned tick-10 morale at tick 60: {lateA}.");
        }
        {
            string slot = Path.Combine(root, "reg-qcache-cmd-rise.sim");
            var mf = Manifest("reg-qcache-rec", ["command"]);
            using var s = EngineSession.Connect(mf, slot);
            s.BindActor(new("b", "b", "person", Affiliations: ["red"]));
            s.DefineCommandGroup(new("ev-g1", 0, "g1", "b", AffiliationId: "red",
                Members: [new("b", "chief")]));
            s.SetStandingDirective(new("ev-sd1", 0, "dir1", "g1", "b", 1, "hold", Priority: 100,
                Triggers: [new("moraleBelow", 40, "regroup", Priority: 500)]));
            s.DefineMoodCause(new("temp_down", -30, 20));
            s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1));

            // Recovery direction: temp_down recorded at tick 60 expires at tick 80; query 75 -> query 105 with zero mutations.
            s.RecordMoodCause(new("mc-b-down", 60, "b", "temp_down"));
            var downB = s.EvaluateCommand(new("b", 75, "g1"));
            Require(downB.RecommendedAction == "regroup" && downB.ObservedValue == 20,
                $"Expected regroup at tick 75 during temp_down, got {downB}.");

            var recB = s.EvaluateCommand(new("b", 105, "g1"));
            Require(recB.RecommendedAction == "hold" && recB.TriggerMetric == null,
                $"Stale quickCache kept depressed morale at tick 105 after expiry: {recB}.");
        }

        // 8b. Autonomous decisions (PrepareDecision & ChooseAction -> ScoreMultiplierBps) reflect updated tick morale vs cold twin.
        {
            (long DecisionScore, long ActionScore, int Morale) RunDecisionWorld(string slot, bool warmAtTick10)
            {
                var mf = Manifest("reg-qcache-dec", ["memory", "social", "behavior", "deliberation"],
                    ["witnesses", "opportunities", "actionOutcomes"]);
                using var s = EngineSession.Connect(mf, slot);
                s.BindActor(new("clk", "clk", "person"));
                s.BindActor(new("a", "a", "person", Capabilities: ["witness"]));
                s.DefineNeed(new("rest", 100, 1));
                s.DefineResource(new("bed", 10));
                s.DefineAction(new("rest_act", 1, "bed", 1, 1, [new("rest", 20)]));
                s.AddNeed(new("clk", "rest", 50));
                s.AddNeed(new("a", "rest", 80));
                s.SupplyTarget(new("bed-1", "bed", 10, 1));
                s.SetMoodPolicy(new(0, BaselineMorale: 50, RisePerWindow: 2, FallPerWindow: 2, SpeedWindowTicks: 1,
                    NeedRules: [new("rest", 0, 50, -30)]));

                s.ChooseAction(new("clk", 1, 10, []));
                if (warmAtTick10)
                {
                    var p10 = s.PrepareDecision(new("a", 10));
                    Require(p10.Affect!.Morale == 50, $"Expected baseline morale 50 at tick 10, got {p10.Affect.Morale}.");
                }

                // Zero mood mutations before advancing behavior clock and querying tick 60 (rest=20 <= 50 -> morale drifted to 20).
                s.ChooseAction(new("clk", 2, 60, []));
                var p60 = s.PrepareDecision(new("a", 60));
                var ch60 = s.ChooseAction(new("a", 1, 60, [new("bed-1", 0)]));
                return (p60.LegalMoves!.Single().DeterministicScore, ch60.Intent!.Score, p60.Affect!.Morale);
            }

            var warm = RunDecisionWorld(Path.Combine(root, "reg-qcache-dec-warm.sim"), warmAtTick10: true);
            var cold = RunDecisionWorld(Path.Combine(root, "reg-qcache-dec-cold.sim"), warmAtTick10: false);
            Require(warm.Morale == 20 && cold.Morale == 20 &&
                    warm.DecisionScore == cold.DecisionScore &&
                    warm.ActionScore == cold.ActionScore,
                $"Warmed tick-10 quickCache corrupted tick-60 decisions: warm={warm} vs cold={cold}.");
        }
    }
}
