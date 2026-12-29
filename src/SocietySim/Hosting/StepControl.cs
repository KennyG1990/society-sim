namespace SocietySim.Hosting;

public sealed record StepCancellation(
    string ActorId,
    string Token,
    long Tick,
    string EvidenceId,
    string Reason,
    string? SessionId = null,
    long? Revision = null)
{
    public string? Disposition { get; init; }
    public int? RetryAfterTicks { get; init; }
    public string? ReasonCode { get; init; }
}

internal sealed record StepCancellationRecord(StepCancellation Request, LifeEvent Result);

public sealed partial class EngineSession
{
    public LifeEvent CancelStep(StepCancellation request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        if (NetworkInTransit(request.ActorId))
            throw new ArgumentException("In-transit participant cannot cancel local steps.");
        if (request.Tick < NetworkTick)
            throw new ArgumentException("Step cancellation predates existing settlement network history.");
        var ev = Decisions.CancelStep(request, executionSession, identities!, out bool replayed);
        if (replayed) return ev;
        return RecordMutation(ev, request.Tick, "behavior", "cancelStep",
            eventId: request.EvidenceId,
            actorId: request.ActorId,
            siteId: ev.SiteId,
            subjectId: ev.Step?.ActionId ?? ev.Step?.Purpose,
            referenceId: request.Token);
    }
}

internal sealed partial class Behavior
{
    private const int MaxActionSuppressions = 32;
    private const int MaxStepAttributionCauses = 8;
    private const int MaxStepCancellationEvidenceIds = 4096;

    private static readonly HashSet<string> ValidAttributionPrimaryKinds = new(
        ["need", "goal", "right", "hazard", "order", "shortage", "asset", "sustained", "discretionary", "explore", "return"],
        StringComparer.Ordinal);

    private static readonly HashSet<string> ValidStepCauseKinds = new(
        ["need", "goal", "right", "hazard", "order", "shortage", "asset", "sustained", "discretionary", "explore", "return", "affect", "observation", "trait"],
        StringComparer.Ordinal);

    private readonly Dictionary<string, StepCancellationRecord> stepCancellations = new(StringComparer.Ordinal);
    private readonly HashSet<string> stepCancellationEvidenceSet = new(StringComparer.Ordinal);
    private readonly List<string> stepCancellationEvidenceOrder = [];
    internal Func<string, long, int, StepCause[]>? AffectCauses { get; set; }

    private HazardRecord? RelevantWalkHazard(HazardRecord? hereHazard, int hereSeverity, string destSiteId, Dictionary<string, Sighting> known)
    {
        if (hazards.Count == 0 || !AnyActiveHazards()) return null;
        int destSev = PerceivedHazardSeverity(destSiteId, known, out var destHazard);
        if (hereHazard == null) return destHazard;
        if (destHazard == null) return hereHazard;
        if (destSev > hereSeverity || (destSev == hereSeverity && string.CompareOrdinal(destHazard.ConditionId, hereHazard.ConditionId) < 0))
            return destHazard;
        return hereHazard;
    }

    // The need that counts most in Score, so with what is missing now.
    private StepCause DominantNeedCause(Participant actor, ActionRule rule, string? siteId)
    {
        string bestNeed = rule.Effects[0].NeedId;
        long bestGain = -1;
        foreach (var e in rule.Effects)
        {
            if (e.Delta <= 0) continue;
            var levelState = actor.Levels.FirstOrDefault(l => l.NeedId == e.NeedId);
            if (levelState == null || !needs.TryGetValue(e.NeedId, out var needRule)) continue;
            int level = Level(actor.ActorId, levelState, tick);
            long before = Math.Max(0, needRule.Capacity - level);
            long after = Math.Max(0, before - e.Delta);
            long gain = ScaleNeedUtility(actor.ActorId, e.NeedId, needRule.Weight * (before * before - after * after));
            if (gain > bestGain || (gain == bestGain && string.CompareOrdinal(e.NeedId, bestNeed) < 0))
            {
                bestGain = gain;
                bestNeed = e.NeedId;
            }
        }
        int weight = (int)Math.Min(int.MaxValue, Math.Max(0L, bestGain));
        return new("need", bestNeed, SiteId: siteId, Tick: tick, Weight: weight);
    }

    private StepAttribution? BuildPlanAttribution(Mind mind, Participant actor, ActionRule rule, string target,
        string? rightProposalId, string? rightId, HazardRecord? activeHazard, PersonalMemory? memory,
        string[]? decisiveTraits = null)
    {
        if (World.AttributeCauses != true) return null;
        string primaryKind;
        string? primaryId;
        StepCause primaryCause;
        if (mind.Choice?.Reason == "commitment" && mind.Choice.Tick == tick && mind.Choice.GoalId is string goalId)
        {
            primaryKind = "goal";
            primaryId = goalId;
            primaryCause = new("goal", goalId, SubjectId: rule.ActionId, SiteId: target, Tick: tick);
        }
        else if (rightProposalId != null)
        {
            primaryKind = "right";
            primaryId = rightId ?? rightProposalId;
            primaryCause = new("right", rightProposalId, SubjectId: rightId, SiteId: target, Tick: tick);
        }
        else if (mind.Choice?.Reason == "discretionary" && mind.Choice.Tick == tick && mind.Discretionary?.Active?.Kind == "selfMaintenance")
        {
            primaryKind = "discretionary";
            primaryId = rule.ActionId;
            primaryCause = new("discretionary", rule.ActionId, SubjectId: target, SiteId: mind.Place, Tick: tick);
        }
        else
        {
            primaryCause = DominantNeedCause(actor, rule, target);
            primaryKind = "need";
            primaryId = primaryCause.ReferenceId;
        }
        return BuildAttribution(mind.Profile.ActorId, primaryKind, primaryId, primaryCause, activeHazard, memory, decisiveTraits: decisiveTraits);
    }

    private StepAttribution? BuildWalkAttribution(Mind mind, Participant actor, string purpose, Route route,
        bool discretionaryWalk, string? heldOrderKey, AssetReturnOffer? assetOffer, SustainedCandidate? bestSus,
        Plan? plan, HazardRecord? activeHazard, PersonalMemory? memory, ActorIdentity? identity = null,
        string? exploreNeedId = null, string? searchGoalId = null, string[]? decisiveTraits = null)
    {
        if (World.AttributeCauses != true) return null;
        string primaryKind;
        string? primaryId;
        StepCause primaryCause;
        StepCause? secondaryCause = null;
        if (discretionaryWalk)
        {
            var act = mind.Discretionary?.Active;
            primaryKind = "discretionary";
            primaryId = act?.PeerActorId ?? act?.ActionId ?? act?.TargetSiteId ?? route.Place;
            primaryCause = new("discretionary", act?.Kind ?? "discretionary", SubjectId: primaryId, SiteId: route.Place, Tick: tick);
        }
        else if (heldOrderKey != null && batches.TryGetValue(heldOrderKey, out var heldBatch))
        {
            primaryKind = heldBatch.ShortageTicketId != null ? "shortage" : "order";
            primaryId = heldBatch.ShortageTicketId ?? heldOrderKey;
            primaryCause = new(primaryKind, primaryId, SubjectId: heldBatch.Order.SubjectId, SiteId: route.Place, Tick: tick, Weight: heldBatch.Order.Importance);
        }
        else if (bestSus != null)
        {
            primaryKind = "sustained";
            primaryId = bestSus.Rule.ActivityId;
            primaryCause = new("sustained", bestSus.Rule.ActivityId, SiteId: route.Place, Tick: tick, Weight: bestSus.Rule.Importance);
        }
        else if (assetOffer != null)
        {
            primaryKind = "asset";
            primaryId = assetOffer.AssetId;
            primaryCause = new("asset", assetOffer.AssetId, SiteId: route.Place, Tick: tick);
        }
        else if (mind.Choice?.Reason == "investigate" && mind.Choice.Tick == tick && mind.Choice.GoalId is string investigateGoalId)
        {
            primaryKind = "goal";
            primaryId = investigateGoalId;
            primaryCause = new("goal", investigateGoalId, SubjectId: "investigate", SiteId: route.Place, Tick: tick);
        }
        else if (plan != null)
        {
            if (mind.Choice?.Reason == "commitment" && mind.Choice.Tick == tick && mind.Choice.GoalId is string goalId)
            {
                primaryKind = "goal";
                primaryId = goalId;
                primaryCause = new("goal", goalId, SubjectId: plan.First.Rule.ActionId, SiteId: route.Place, Tick: tick);
            }
            else if (mind.Choice?.Reason == "right" && mind.Choice.Tick == tick && mind.Choice.GoalId is string linkedRef)
            {
                primaryKind = "right";
                primaryId = linkedRef;
                primaryCause = new("right", linkedRef, SubjectId: plan.First.Rule.ActionId, SiteId: route.Place, Tick: tick);
            }
            else if (plan.First.Rule.AgreementOnly == true && identity != null &&
                     FindLiveLinkedRight(mind.Profile.ActorId, plan.First.Rule.ActionId, plan.First.Rule.Version,
                         plan.First.Target.TargetId, tick + route.Distance,
                         tick + route.Distance + plan.First.Rule.Duration, route.Place,
                         out var rightAgreement, out var linkedRight, identity))
            {
                primaryKind = "right";
                primaryId = linkedRight.RightId ?? rightAgreement.Terms.ProposalId;
                primaryCause = new("right", rightAgreement.Terms.ProposalId, SubjectId: linkedRight.RightId, SiteId: route.Place, Tick: tick);
            }
            else
            {
                primaryCause = DominantNeedCause(actor, plan.First.Rule, route.Place);
                primaryKind = "need";
                primaryId = primaryCause.ReferenceId;
            }
        }
        else
        {
            primaryKind = purpose == "return" ? "return" : "explore";
            primaryId = route.Place;
            primaryCause = new(primaryKind, route.Place, SiteId: route.First, Tick: tick);
            if (purpose == "explore" && exploreNeedId != null)
                secondaryCause = new("need", exploreNeedId, Tick: tick);
            else if (searchGoalId != null)
                secondaryCause = new("goal", searchGoalId, SubjectId: "search", Tick: tick);
        }
        return BuildAttribution(mind.Profile.ActorId, primaryKind, primaryId, primaryCause, activeHazard, memory, secondaryCause, decisiveTraits);
    }

    private StepAttribution? BuildAttribution(string actorId, string primaryKind, string? primaryId, StepCause? primaryCause,
        HazardRecord? activeHazard, PersonalMemory? memory, StepCause? secondaryCause = null, string[]? decisiveTraits = null)
    {
        if (World.AttributeCauses != true) return null;
        var seen = new HashSet<(string Kind, string Ref)>();
        var affectRefs = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<StepCause>(MaxStepAttributionCauses);

        void TryAdd(StepCause? c)
        {
            if (c == null || list.Count >= MaxStepAttributionCauses) return;
            if (!seen.Add((c.Kind, c.ReferenceId))) return;
            if (c.Kind == "affect") affectRefs.Add(c.ReferenceId);
            list.Add(c);
        }

        TryAdd(primaryCause);
        TryAdd(secondaryCause);
        if (decisiveTraits != null)
        {
            foreach (string tid in decisiveTraits)
                TryAdd(new("trait", tid, Tick: tick));
        }
        if (AffectCauses != null)
        {
            foreach (var ac in AffectCauses(actorId, tick, 4))
                TryAdd(ac);
        }
        if (activeHazard != null)
        {
            TryAdd(new("hazard", activeHazard.ConditionId,
                SubjectId: activeHazard.Kind,
                SiteId: activeHazard.SiteIds?.FirstOrDefault(),
                Tick: activeHazard.Tick,
                Weight: activeHazard.Severity));
        }
        if (memory != null)
        {
            foreach (var mc in memory.RecentStepCauses(actorId, tick, 2))
            {
                if (affectRefs.Contains(mc.ReferenceId)) continue;
                TryAdd(mc);
            }
        }
        return new(primaryKind, [.. list], primaryId);
    }

    private void ValidateStepAttribution(PendingStep step)
    {
        Require(step.Worth is null || step is { Worth: > 0, ActionId: null, Purpose: "seek", TargetId: not null, NextAction: not null }, "Invalid worth of a trip.");
        if (step.Attribution is not { } attr) return;
        Require(World.AttributeCauses == true, "Unexpected step attribution.");
        Require(attr.PrimaryKind != null && ValidAttributionPrimaryKinds.Contains(attr.PrimaryKind),
            "Invalid attribution primary kind.");
        if (attr.PrimaryId != null) ModuleCatalog.CheckId(attr.PrimaryId, "primaryId");
        Require(attr.Causes is { Length: > 0 and <= MaxStepAttributionCauses }, "Invalid attribution cause list.");
        var seen = new HashSet<(string Kind, string Ref)>();
        foreach (var c in attr.Causes)
        {
            ArgumentNullException.ThrowIfNull(c);
            ModuleCatalog.CheckId(c.ReferenceId, "referenceId");
            Require(c.Kind != null && ValidStepCauseKinds.Contains(c.Kind) && seen.Add((c.Kind, c.ReferenceId)),
                "Invalid or duplicate step cause.");
            if (c.SubjectId != null) ModuleCatalog.CheckId(c.SubjectId, "subjectId");
            if (c.SiteId != null) ModuleCatalog.CheckId(c.SiteId, "siteId");
            if (c.Tick is long ct) Require(ct >= 0 && ct <= tick, "Invalid step cause tick.");
            if (c.Weight is int cw) Require(cw >= 0, "Invalid step cause weight.");
            if (c.Kind == "trait")
                Require(Traits?.HasDefinition(c.ReferenceId) == true, $"Unknown saved trait '{c.ReferenceId}'.");
        }
    }

    private static void ValidateRejectionMetadata(bool success, string? disposition, int? retryAfterTicks, string? reasonCode)
    {
        if (success)
        {
            Require(disposition == null && retryAfterTicks == null && reasonCode == null,
                "Rejection metadata is only allowed on failed host results.");
            return;
        }
        if (disposition != null)
            Require(disposition is "transient" or "structural", "Invalid rejection disposition.");
        if (retryAfterTicks != null)
            Require(disposition != null && retryAfterTicks is >= 1 and <= MaxCost,
                "RetryAfterTicks requires a valid disposition and bounds in 1..MaxCost.");
        if (reasonCode != null)
            ModuleCatalog.CheckId(reasonCode, "reasonCode");
    }

    private bool IsSuppressionActive(ActionSuppression sup)
    {
        if (sup.Until is long u && tick >= u) return false;
        if (sup.Disposition == "structural")
        {
            if (CurrentMapRevision != sup.MapRevision) return false;
            if (!targets.TryGetValue(sup.TargetId, out var store) ||
                detached.Contains(sup.TargetId) ||
                store.Last.Revision != sup.TargetSupplyRevision ||
                store.LastReconciliation?.Revision != sup.TargetReconciliationRevision)
                return false;
        }
        return true;
    }

    private bool IsSuppressed(Mind mind, string actionId, int version, string targetId)
    {
        if (mind.Suppressions == null) return false;
        foreach (var s in mind.Suppressions)
        {
            if (s.ActionId == actionId && s.Version == version && s.TargetId == targetId && IsSuppressionActive(s))
                return true;
        }
        return false;
    }

    private Mind PruneInactiveSuppressions(Mind mind)
    {
        if (mind.Suppressions is not { Length: > 0 } existing) return mind;
        List<ActionSuppression>? kept = null;
        for (int i = 0; i < existing.Length; i++)
        {
            if (!IsSuppressionActive(existing[i]))
            {
                if (kept == null)
                {
                    kept = new List<ActionSuppression>(existing.Length - 1);
                    for (int j = 0; j < i; j++) kept.Add(existing[j]);
                }
            }
            else
            {
                kept?.Add(existing[i]);
            }
        }
        if (kept == null) return mind;
        return mind with { Suppressions = kept.Count == 0 ? null : [.. kept] };
    }

    private Mind RecordActionSuppression(Mind mind, string actionId, int version, string targetId,
        string disposition, int? retryAfterTicks, string? reasonCode)
    {
        var store = targets[targetId];
        long? until = disposition == "transient"
            ? Math.Min(MaxTick, tick + (retryAfterTicks ?? (actions[actionId].RetryDelay > 0 ? actions[actionId].RetryDelay : 1)))
            : retryAfterTicks is int r ? Math.Min(MaxTick, tick + r) : null;
        var entry = new ActionSuppression(
            actionId,
            version,
            targetId,
            disposition,
            tick,
            CurrentMapRevision,
            store.Last.Revision,
            until,
            store.LastReconciliation?.Revision,
            reasonCode);

        var list = new List<ActionSuppression>((mind.Suppressions?.Length ?? 0) + 1);
        if (mind.Suppressions != null)
        {
            foreach (var s in mind.Suppressions)
            {
                if (s.ActionId == actionId && s.Version == version && s.TargetId == targetId) continue;
                if (IsSuppressionActive(s)) list.Add(s);
            }
        }
        if (list.Count >= MaxActionSuppressions)
        {
            list = list
                .OrderByDescending(s => s.RecordedAt)
                .ThenBy(s => s.ActionId, StringComparer.Ordinal)
                .ThenBy(s => s.Version)
                .ThenBy(s => s.TargetId, StringComparer.Ordinal)
                .Take(MaxActionSuppressions - 1)
                .ToList();
        }
        list.Add(entry);
        list.Sort((a, b) =>
        {
            int c = string.CompareOrdinal(a.ActionId, b.ActionId);
            if (c != 0) return c;
            c = a.Version.CompareTo(b.Version);
            return c != 0 ? c : string.CompareOrdinal(a.TargetId, b.TargetId);
        });
        return mind with { Suppressions = [.. list] };
    }

    private void ValidateSuppressions(Mind mind)
    {
        if (mind.Suppressions is not { } sups) return;
        Require(mind.RetiredAt == null && sups.Length is > 0 and <= MaxActionSuppressions,
            "Invalid saved action suppressions.");
        var seen = new HashSet<(string, int, string)>();
        foreach (var s in sups)
        {
            ArgumentNullException.ThrowIfNull(s);
            ModuleCatalog.CheckId(s.ActionId, "actionId");
            ModuleCatalog.CheckId(s.TargetId, "targetId");
            Require(actions.TryGetValue(s.ActionId, out var rule) && s.Version > 0 && s.Version <= rule.Version &&
                targets.TryGetValue(s.TargetId, out var supTarget) && seen.Add((s.ActionId, s.Version, s.TargetId)) &&
                s.Disposition is "transient" or "structural" &&
                s.RecordedAt >= 0 && s.RecordedAt <= tick &&
                (s.Disposition == "structural"
                    ? (s.Until == null || ((s.Until > s.RecordedAt || (s.RecordedAt == MaxTick && s.Until == MaxTick)) &&
                        s.Until <= Math.Min(MaxTick, s.RecordedAt + MaxCost)))
                    : (s.Until is long tu && (tu > s.RecordedAt || (s.RecordedAt == MaxTick && tu == MaxTick)) &&
                        tu <= Math.Min(MaxTick, s.RecordedAt + MaxCost))) &&
                s.MapRevision >= 0 && s.MapRevision <= CurrentMapRevision &&
                s.TargetSupplyRevision >= 1 && s.TargetSupplyRevision <= supTarget.Last.Revision &&
                (s.TargetReconciliationRevision == null ||
                    (supTarget.LastReconciliation is { } supRec && s.TargetReconciliationRevision >= 1 &&
                        s.TargetReconciliationRevision <= supRec.Revision)),
                "Invalid saved action suppression.");
            if (s.ReasonCode != null) ModuleCatalog.CheckId(s.ReasonCode, "reasonCode");
        }
    }

    internal LifeEvent CancelStep(StepCancellation r, string session, ActorIdentities ids, out bool replayed)
    {
        replayed = false;
        ArgumentNullException.ThrowIfNull(r);
        ModuleCatalog.CheckId(r.ActorId, "actorId");
        ModuleCatalog.CheckId(r.EvidenceId, "evidenceId");
        Require(!string.IsNullOrWhiteSpace(r.Reason) && r.Reason.Length <= 256,
            "Supply a cancellation reason up to 256 characters.");
        ValidateRejectionMetadata(false, r.Disposition, r.RetryAfterTicks, r.ReasonCode);

        if (!minds.TryGetValue(r.ActorId, out var m))
            throw new ArgumentException("Unknown autonomous actor.");
        Require(m.RetiredAt == null && HostExecutes(m), "Actor must be active under host execution.");
        if (World.Execution == "mixed")
        {
            CheckSession(session, r.SessionId);
            Require(r.Revision == m.Owner?.Revision, "Stale execution owner.");
        }
        else
        {
            Require(r.SessionId == null && r.Revision == null, "Unexpected execution session or revision.");
        }

        var durable = r with { SessionId = null };
        if (stepCancellations.TryGetValue(r.ActorId, out var prior))
        {
            if (prior.Request == durable)
            {
                replayed = true;
                return prior.Result;
            }
            if (prior.Request.Token == r.Token)
                throw new ArgumentException("Stale or conflicting step cancellation.");
        }
        if (stepCancellationEvidenceSet.Contains(r.EvidenceId))
            throw new ArgumentException("Stale or conflicting step cancellation.");

        var step = m.Step ?? throw new ArgumentException("No scheduled step.");
        Require(step.Work == null, "Use cancelOperation for procedure work steps.");
        Require(step.Asset == null, "Use respondAutonomy or respondExecution for borrowed asset steps.");
        Require(r.Token == step.Token && r.Tick == tick && r.Tick < step.DueTick && !m.Waiting && queue.Contains(Key(m)),
            "Expected a pre-due active step token at the current tick.");

        var oldKey = Key(m);
        var kept = m.Suppressions;
        if (step.ActionId != null)
        {
            var intent = actors[r.ActorId].Last!.Intent!;
            m = CancelIntent(m);
            if (r.Disposition != null)
                m = RecordActionSuppression(m, intent.ActionId, intent.Version, intent.TargetId, r.Disposition, r.RetryAfterTicks, r.ReasonCode);
        }
        else if (r.Disposition != null)
        {
            var activeSelfMaint = step.Purpose == "discretionary" &&
                m.Discretionary?.Active is { Kind: "selfMaintenance", ActionId: not null, TargetId: not null } sm ? sm : null;
            string? supAction = step.NextAction ?? activeSelfMaint?.ActionId;
            string? supTarget = step.TargetId ?? activeSelfMaint?.TargetId;
            if (supAction != null && supTarget != null &&
                actions.TryGetValue(supAction, out var nextRule) && targets.ContainsKey(supTarget))
            {
                m = RecordActionSuppression(m, nextRule.ActionId, nextRule.Version, supTarget, r.Disposition, r.RetryAfterTicks, r.ReasonCode);
            }
        }

        if (m.Discretionary?.Active != null)
            m = ClearDiscretionaryForPreemption(m, "cancelled");

        // They think again at once, because something may have changed. If that's taken back in the same tick as well, it hasn't helped. Then they think again in the next one. Otherwise the clock would never move on (#615).
        // With a disposition they do think of something else, as long as they can keep all of it in mind. It has to be about something they could do, and still count: for goods that are gone it doesn't.
        bool aside = !(kept?.Length == MaxActionSuppressions && m.Suppressions?.Length == MaxActionSuppressions) && !ReferenceEquals(m.Suppressions, kept) &&
            m.Suppressions!.Any(s => kept?.Contains(s) != true && IsSuppressionActive(s));
        long again = prior?.Request.Tick == tick && !aside ? tick + 1 : tick;
        var result = new LifeEvent(r.ActorId, tick, "stepCancelled", m.Place, step);
        Require(queue.Remove(oldKey), "Missing scheduler entry.");
        Schedule(m with
        {
            Step = null,
            Waiting = false,
            Due = again,
            Priority = Urgency(m.Profile, again),
            Choice = null,
            LastResult = result,
            LastReceipt = null
        }, ids);
        stepCancellations[r.ActorId] = new(durable, result);
        RecordStepCancellationEvidenceId(r.EvidenceId);
        return result;
    }

    // Ends an action that has begun without a result. What it had reserved is free again.
    private Mind CancelIntent(Mind m)
    {
        string id = m.Profile.ActorId;
        var actor = actors[id];
        var intent = actor.Last!.Intent!;
        var stock = targets[intent.TargetId];
        Require(actor.Last.State == "pending" && intent.IntentId == m.Step!.Token &&
            stock.Reserved >= intent.Units && pending > 0, "Invalid pending step reservation.");
        targets[intent.TargetId] = stock with { Reserved = stock.Reserved - intent.Units };
        activeRules[intent.ActionId]--;
        pending--;
        actors[id] = actor with { Last = actor.Last with { State = "cancelled", Outcome = null } };
        return intent.Offset != null && m.Progress is { State: "resuming" } prog ? m with { Progress = Transition(id, prog, "paused") } : m;
    }

    private void RecordStepCancellationEvidenceId(string evidenceId)
    {
        if (!stepCancellationEvidenceSet.Add(evidenceId)) return;
        stepCancellationEvidenceOrder.Add(evidenceId);
        while (stepCancellationEvidenceOrder.Count - stepCancellations.Count > MaxStepCancellationEvidenceIds)
        {
            var liveIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var sc in stepCancellations.Values)
                liveIds.Add(sc.Request.EvidenceId);
            bool removed = false;
            for (int i = 0; i < stepCancellationEvidenceOrder.Count; i++)
            {
                string cand = stepCancellationEvidenceOrder[i];
                if (!liveIds.Contains(cand))
                {
                    stepCancellationEvidenceOrder.RemoveAt(i);
                    stepCancellationEvidenceSet.Remove(cand);
                    removed = true;
                    break;
                }
            }
            if (!removed) break;
        }
    }

    private StepCancellationRecord[]? CaptureStepCancellations() =>
        stepCancellations.Count == 0 ? null : stepCancellations.Values
            .OrderBy(c => c.Request.ActorId, StringComparer.Ordinal)
            .ToArray();

    private string[]? CaptureStepCancellationEvidenceIds()
    {
        if (stepCancellationEvidenceOrder.Count == 0) return null;
        var defaultOrder = stepCancellations.Values
            .OrderBy(c => c.Request.Tick)
            .ThenBy(c => c.Request.ActorId, StringComparer.Ordinal)
            .Select(c => c.Request.EvidenceId);
        if (stepCancellationEvidenceOrder.SequenceEqual(defaultOrder, StringComparer.Ordinal))
            return null;
        return [.. stepCancellationEvidenceOrder];
    }

    private void ValidateStepCancellations(StepCancellationRecord[]? saved, string[]? savedEvidenceIds)
    {
        HashSet<string>? liveIds = null;
        if (saved != null)
        {
            Require(saved.Length > 0, "Invalid saved step cancellations.");
            liveIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rec in saved)
            {
                ArgumentNullException.ThrowIfNull(rec);
                var req = rec.Request ?? throw new ArgumentException("Missing step cancellation request.");
                var res = rec.Result ?? throw new ArgumentException("Missing step cancellation result.");
                ModuleCatalog.CheckId(req.ActorId, "actorId");
                ModuleCatalog.CheckId(req.EvidenceId, "evidenceId");
                Require(!string.IsNullOrWhiteSpace(req.Reason) && req.Reason.Length <= 256, "Invalid saved step cancellation reason.");
                ValidateRejectionMetadata(false, req.Disposition, req.RetryAfterTicks, req.ReasonCode);
                if (!minds.TryGetValue(req.ActorId, out var ownerMind) || World.Execution == "sim")
                    throw new ArgumentException("Unknown step cancellation actor.");
                if (res.Step is not { } cancelledStep)
                    throw new ArgumentException("Invalid saved step cancellation.");
                Require(req.SessionId == null &&
                    (World.Execution == "mixed"
                        ? req.Revision is > 0 && req.Revision % 2 == 1 && req.Revision <= ownerMind.Owner!.Revision
                        : req.Revision == null) &&
                    req.Tick >= 0 && req.Tick <= tick &&
                    res.Kind == "stepCancelled" && res.ActorId == req.ActorId && res.Tick == req.Tick &&
                    sites.ContainsKey(res.SiteId) &&
                    (ownerMind.Step == null || ownerMind.Step.Token != req.Token) &&
                    cancelledStep.Token == req.Token &&
                    req.Tick < cancelledStep.DueTick && cancelledStep.DueTick <= MaxTick &&
                    cancelledStep.Work == null && cancelledStep.Asset == null &&
                    cancelledStep.Token is { Length: 64 } && cancelledStep.Token.All(Uri.IsHexDigit),
                    "Invalid saved step cancellation.");
                if (cancelledStep.ActionId != null)
                {
                    Require(sites.ContainsKey(cancelledStep.Destination) && cancelledStep.Destination == res.SiteId &&
                        cancelledStep.Purpose is "act" or "test" &&
                        actions.ContainsKey(cancelledStep.ActionId) && cancelledStep.TargetId != null &&
                        targets.ContainsKey(cancelledStep.TargetId),
                        "Unknown step cancellation action or target.");
                }
                else
                {
                    Require(sites.ContainsKey(cancelledStep.Destination) &&
                        cancelledStep.Purpose is "seek" or "return" or "explore" or "discretionary" or "shelter",
                        "Unknown step cancellation destination.");
                }
                ValidateStepAttribution(cancelledStep);
                Require(stepCancellations.TryAdd(req.ActorId, rec), "Duplicate saved step cancellation.");
                Require(liveIds.Add(req.EvidenceId), "Duplicate saved step cancellation evidenceId.");
            }
        }
        if (savedEvidenceIds != null)
        {
            Require(saved is { Length: > 0 } && liveIds != null &&
                savedEvidenceIds.Length >= saved.Length &&
                savedEvidenceIds.Length <= MaxStepCancellationEvidenceIds + saved.Length,
                "Invalid saved step cancellation evidence history.");
            foreach (string eid in savedEvidenceIds)
            {
                ModuleCatalog.CheckId(eid, "evidenceId");
                Require(stepCancellationEvidenceSet.Add(eid), "Duplicate saved step cancellation evidenceId.");
                stepCancellationEvidenceOrder.Add(eid);
            }
            Require(liveIds!.IsSubsetOf(stepCancellationEvidenceSet),
                "Missing live step cancellation evidenceId in evidence history.");
        }
        else if (saved != null)
        {
            foreach (var rec in saved.OrderBy(r => r.Request.Tick).ThenBy(r => r.Request.ActorId, StringComparer.Ordinal))
            {
                Require(stepCancellationEvidenceSet.Add(rec.Request.EvidenceId), "Duplicate saved step cancellation evidenceId.");
                stepCancellationEvidenceOrder.Add(rec.Request.EvidenceId);
            }
        }

        foreach (var (id, m) in minds)
        {
            if (m.LastResult?.Kind == "stepCancelled")
            {
                Require(stepCancellations.TryGetValue(id, out var sc) && sc.Result == m.LastResult,
                    "Missing matching step cancellation record.");
            }
            if (actors[id].Last is { State: "cancelled", Outcome: null, Intent: { } cIntent } &&
                !(m.LastResult is { Kind: "unknown", Step: { } lost } && lost.Token == cIntent.IntentId))
            {
                Require(World.Execution != "sim" && stepCancellations.TryGetValue(id, out var sc) &&
                    (sc.Result.Step?.ActionId == null
                        ? sc.Request.Tick >= actors[id].Last!.Tick
                        : sc.Result.Step.Token == cIntent.IntentId),
                    "Missing step cancellation for cancelled intent.");
            }
        }
    }
}
