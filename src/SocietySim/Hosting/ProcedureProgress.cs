namespace SocietySim.Hosting;

public sealed record OperationInputProgress(string ResourceId, int Units);

public sealed record OperationCheckpoint(
    string ActorId,
    string OrderId,
    string SubjectId,
    string Authority,
    long Assignment,
    long Identity,
    string Token,
    string CheckpointId,
    long Tick,
    string SiteId,
    string Source,
    string ProcedureId,
    int Version,
    string OperationId,
    int Progress,
    int RemainingDuration,
    string IntermediateCondition,
    string Reason,
    int ConsumedUnits = 0,
    int RemainingUnits = 0,
    OperationInputProgress[]? ConsumedInputs = null,
    OperationInputProgress[]? RemainingInputs = null,
    NeedEffect[]? AppliedEffects = null,
    NeedEffect[]? RemainingEffects = null,
    string? SessionId = null,
    long? Revision = null)
{
    public bool Equals(OperationCheckpoint? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        OrderId == other.OrderId &&
        SubjectId == other.SubjectId &&
        Authority == other.Authority &&
        Assignment == other.Assignment &&
        Identity == other.Identity &&
        Token == other.Token &&
        CheckpointId == other.CheckpointId &&
        Tick == other.Tick &&
        SiteId == other.SiteId &&
        Source == other.Source &&
        ProcedureId == other.ProcedureId &&
        Version == other.Version &&
        OperationId == other.OperationId &&
        Progress == other.Progress &&
        RemainingDuration == other.RemainingDuration &&
        IntermediateCondition == other.IntermediateCondition &&
        Reason == other.Reason &&
        ConsumedUnits == other.ConsumedUnits &&
        RemainingUnits == other.RemainingUnits &&
        SessionId == other.SessionId &&
        Revision == other.Revision &&
        (ConsumedInputs == null ? other.ConsumedInputs == null : other.ConsumedInputs != null && ConsumedInputs.SequenceEqual(other.ConsumedInputs)) &&
        (RemainingInputs == null ? other.RemainingInputs == null : other.RemainingInputs != null && RemainingInputs.SequenceEqual(other.RemainingInputs)) &&
        (AppliedEffects == null ? other.AppliedEffects == null : other.AppliedEffects != null && AppliedEffects.SequenceEqual(other.AppliedEffects)) &&
        (RemainingEffects == null ? other.RemainingEffects == null : other.RemainingEffects != null && RemainingEffects.SequenceEqual(other.RemainingEffects));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ActorId, StringComparer.Ordinal);
        hash.Add(OrderId, StringComparer.Ordinal);
        hash.Add(SubjectId, StringComparer.Ordinal);
        hash.Add(Authority, StringComparer.Ordinal);
        hash.Add(Assignment);
        hash.Add(Identity);
        hash.Add(Token, StringComparer.Ordinal);
        hash.Add(CheckpointId, StringComparer.Ordinal);
        hash.Add(Tick);
        hash.Add(SiteId, StringComparer.Ordinal);
        hash.Add(Source, StringComparer.Ordinal);
        hash.Add(ProcedureId, StringComparer.Ordinal);
        hash.Add(Version);
        hash.Add(OperationId, StringComparer.Ordinal);
        hash.Add(Progress);
        hash.Add(RemainingDuration);
        hash.Add(IntermediateCondition, StringComparer.Ordinal);
        hash.Add(Reason, StringComparer.Ordinal);
        hash.Add(ConsumedUnits);
        hash.Add(RemainingUnits);
        hash.Add(SessionId, StringComparer.Ordinal);
        hash.Add(Revision);
        if (ConsumedInputs != null) foreach (var x in ConsumedInputs) hash.Add(x);
        if (RemainingInputs != null) foreach (var x in RemainingInputs) hash.Add(x);
        if (AppliedEffects != null) foreach (var x in AppliedEffects) hash.Add(x);
        if (RemainingEffects != null) foreach (var x in RemainingEffects) hash.Add(x);
        return hash.ToHashCode();
    }
}

public sealed record OperationContinuation(
    string ActorId,
    string OrderId,
    string Authority,
    long Assignment,
    string CheckpointId,
    string Decision,
    long Tick,
    string? SessionId = null,
    long? Revision = null);

public sealed record OperationProgressView(
    string OperationId,
    string ProcedureId,
    int Version,
    string CheckpointId,
    string Token,
    string SiteId,
    string Source,
    int Progress,
    int RemainingDuration,
    string IntermediateCondition,
    string Reason,
    string State,
    long Tick,
    long Assignment,
    int ConsumedUnits = 0,
    int RemainingUnits = 0,
    OperationInputProgress[]? ConsumedInputs = null,
    OperationInputProgress[]? RemainingInputs = null,
    NeedEffect[]? AppliedEffects = null,
    NeedEffect[]? RemainingEffects = null)
{
    public bool Equals(OperationProgressView? other) =>
        other is not null &&
        OperationId == other.OperationId &&
        ProcedureId == other.ProcedureId &&
        Version == other.Version &&
        CheckpointId == other.CheckpointId &&
        Token == other.Token &&
        SiteId == other.SiteId &&
        Source == other.Source &&
        Progress == other.Progress &&
        RemainingDuration == other.RemainingDuration &&
        IntermediateCondition == other.IntermediateCondition &&
        Reason == other.Reason &&
        State == other.State &&
        Tick == other.Tick &&
        Assignment == other.Assignment &&
        ConsumedUnits == other.ConsumedUnits &&
        RemainingUnits == other.RemainingUnits &&
        (ConsumedInputs == null ? other.ConsumedInputs == null : other.ConsumedInputs != null && ConsumedInputs.SequenceEqual(other.ConsumedInputs)) &&
        (RemainingInputs == null ? other.RemainingInputs == null : other.RemainingInputs != null && RemainingInputs.SequenceEqual(other.RemainingInputs)) &&
        (AppliedEffects == null ? other.AppliedEffects == null : other.AppliedEffects != null && AppliedEffects.SequenceEqual(other.AppliedEffects)) &&
        (RemainingEffects == null ? other.RemainingEffects == null : other.RemainingEffects != null && RemainingEffects.SequenceEqual(other.RemainingEffects));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(OperationId, StringComparer.Ordinal);
        hash.Add(ProcedureId, StringComparer.Ordinal);
        hash.Add(Version);
        hash.Add(CheckpointId, StringComparer.Ordinal);
        hash.Add(Token, StringComparer.Ordinal);
        hash.Add(SiteId, StringComparer.Ordinal);
        hash.Add(Source, StringComparer.Ordinal);
        hash.Add(Progress);
        hash.Add(RemainingDuration);
        hash.Add(IntermediateCondition, StringComparer.Ordinal);
        hash.Add(Reason, StringComparer.Ordinal);
        hash.Add(State, StringComparer.Ordinal);
        hash.Add(Tick);
        hash.Add(Assignment);
        hash.Add(ConsumedUnits);
        hash.Add(RemainingUnits);
        if (ConsumedInputs != null) foreach (var x in ConsumedInputs) hash.Add(x);
        if (RemainingInputs != null) foreach (var x in RemainingInputs) hash.Add(x);
        if (AppliedEffects != null) foreach (var x in AppliedEffects) hash.Add(x);
        if (RemainingEffects != null) foreach (var x in RemainingEffects) hash.Add(x);
        return hash.ToHashCode();
    }
}

internal sealed record OperationProgressState(
    OperationProgressView View,
    long Survey,
    string OriginalInput,
    OperationCheckpoint LastCheckpoint,
    LifeEvent LastCheckpointEvent,
    OperationContinuation? LastContinuation = null,
    long? CapacityRevision = null);

public sealed partial class EngineSession
{
    public LifeEvent CheckpointOperation(OperationCheckpoint request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        if ((request.ConsumedInputs ?? []).Concat(request.RemainingInputs ?? []).Contains(null!) || (request.AppliedEffects ?? []).Concat(request.RemainingEffects ?? []).Contains(null!))
            throw new ArgumentException("A row is empty.");
        if (!Decisions.IsOperationCheckpointReplay(request))
        {
            if (NetworkInTransit(request.ActorId))
                throw new ArgumentException("In-transit participant cannot checkpoint local operations.");
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Operation checkpoint predates existing settlement network history.");
            if (behavior != null && behavior.Now < NetworkTick)
                throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        }
        var ev = Decisions.CheckpointOperation(request, executionSession, identities!, out bool replayed);
        if (replayed) return ev;
        return RecordMutation(ev, request.Tick, "behavior", "checkpointOperation", eventId: request.CheckpointId,
            actorId: request.ActorId, siteId: ev.SiteId, referenceId: request.OrderId);
    }

    public bool ContinueOperation(OperationContinuation input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (!Decisions.IsOperationContinuationReplay(input))
        {
            if (NetworkInTransit(input.ActorId))
                throw new ArgumentException("In-transit participant cannot continue local operations.");
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Operation continuation predates existing settlement network history.");
            if (behavior != null && behavior.Now < NetworkTick)
                throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        }
        return RecordApplied(Decisions.ContinueOperation(input, executionSession), input.Tick, "behavior",
            "continueOperation", actorId: input.ActorId, subjectId: input.Decision, referenceId: input.OrderId);
    }
}

internal sealed partial class Behavior
{
    private readonly HashSet<string> usedOperationCheckpoints = new(StringComparer.Ordinal);

    private static OperationInputProgress[]? CopyInputProgress(OperationInputProgress[]? items)
    {
        if (items == null) return null;
        var copy = new OperationInputProgress[items.Length];
        for (int i = 0; i < items.Length; i++) copy[i] = items[i] with { };
        return copy;
    }

    private static NeedEffect[]? CopyNeedEffects(NeedEffect[]? effects)
    {
        if (effects == null) return null;
        var copy = new NeedEffect[effects.Length];
        for (int i = 0; i < effects.Length; i++) copy[i] = effects[i] with { };
        return copy;
    }

    private static OperationProgressView? CopyOperationProgressView(OperationProgressView? v) => v == null ? null : v with
    {
        ConsumedInputs = CopyInputProgress(v.ConsumedInputs),
        RemainingInputs = CopyInputProgress(v.RemainingInputs),
        AppliedEffects = CopyNeedEffects(v.AppliedEffects),
        RemainingEffects = CopyNeedEffects(v.RemainingEffects)
    };

    private static OperationCheckpoint CopyCheckpoint(OperationCheckpoint r) => r with
    {
        ConsumedInputs = CopyInputProgress(r.ConsumedInputs),
        RemainingInputs = CopyInputProgress(r.RemainingInputs),
        AppliedEffects = CopyNeedEffects(r.AppliedEffects),
        RemainingEffects = CopyNeedEffects(r.RemainingEffects)
    };

    internal bool IsOperationCheckpointReplay(OperationCheckpoint r)
    {
        if (string.IsNullOrWhiteSpace(r.OrderId) || !batches.TryGetValue(r.OrderId, out var b)) return false;
        var durable = r with { SessionId = null };
        return b.OperationProgress?.LastCheckpoint == durable;
    }

    internal bool IsOperationContinuationReplay(OperationContinuation r)
    {
        if (string.IsNullOrWhiteSpace(r.OrderId) || !batches.TryGetValue(r.OrderId, out var b)) return false;
        var durable = r with { SessionId = null };
        return b.OperationProgress?.LastContinuation == durable;
    }

    private static void CheckOperationCheckpointIds(OperationCheckpoint r)
    {
        ModuleCatalog.CheckId(r.ActorId, "actor");
        ModuleCatalog.CheckId(r.OrderId, "order");
        ModuleCatalog.CheckId(r.SubjectId, "subject");
        ModuleCatalog.CheckId(r.Authority, "authority");
        ModuleCatalog.CheckId(r.CheckpointId, "checkpointId");
        ModuleCatalog.CheckId(r.SiteId, "site");
        ModuleCatalog.CheckId(r.Source, "source");
        ModuleCatalog.CheckId(r.ProcedureId, "procedure");
        ModuleCatalog.CheckId(r.OperationId, "operation");
        ModuleCatalog.CheckId(r.IntermediateCondition, "condition");
        ModuleCatalog.CheckId(r.Reason, "reason");
        Require(!string.IsNullOrWhiteSpace(r.Token), "Expected operation step token.");
    }

    internal LifeEvent CheckpointOperation(OperationCheckpoint r, string session, ActorIdentities ids, out bool replayed)
    {
        replayed = false;
        ArgumentNullException.ThrowIfNull(r);
        CheckOperationCheckpointIds(r);
        var m = minds[r.ActorId];
        if (World.Execution == "mixed") CheckSession(session, r.SessionId);
        else Require(r.SessionId == null, "Unexpected execution session.");
        var b = batches[r.OrderId];
        Require(r.Revision == m.Owner?.Revision, "Stale execution owner.");

        var durable = CopyCheckpoint(r with { SessionId = null });
        if (b.OperationProgress?.LastCheckpoint == durable)
        {
            replayed = true;
            return b.OperationProgress.LastCheckpointEvent;
        }

        Require(!usedOperationCheckpoints.Contains(r.CheckpointId) &&
            (b.CheckpointHistory == null || !b.CheckpointHistory.Contains(r.CheckpointId, StringComparer.Ordinal)),
            "Conflicting or duplicate operation checkpoint.");
        CheckpointLimit.Require(b.CheckpointHistory?.Length ?? 0, r.OrderId);

        Require(b.Unclaimed != true && HostExecutes(m) && b.Holder == r.ActorId &&
            carrying.GetValueOrDefault(r.ActorId) == r.OrderId &&
            r.Authority == b.Order.Authority && r.Assignment == b.Assignment &&
            ids.Resolve(new(ActorId: r.ActorId))?.Revision == r.Identity,
            "Stale, unauthorized, or mismatched checkpoint owner.");

        if (m.Step is not { Purpose: "operate", Work: { Operation: not null, Pickup: null } w } step ||
            step.Token != r.Token || step.Destination != m.Place || r.SiteId != m.Place ||
            r.Source != w.Source || r.SubjectId != w.SubjectId ||
            r.ProcedureId != w.ProcedureId || r.Version != w.Version || r.OperationId != w.Operation)
            throw new ArgumentException("No matching in-flight operation for checkpoint.");

        CheckWork(m, step, b);
        Require(r.Tick == tick && tick >= w.Started && (m.Waiting ? tick >= step.DueTick : tick < step.DueTick),
            "Invalid checkpoint tick or step timing.");

        var op = procedures[(w.ProcedureId, w.Version)].Operations.First(x => x.Id == w.Operation);
        Require(op.Resumable == true, "Operation does not support partial checkpoints.");
        Require(b.ConditionTerminal != true && (b.ConditionExpiresAt is not long ce || tick < ce) &&
            r.IntermediateCondition != b.Order.Final && r.IntermediateCondition != op.Output,
            "Invalid intermediate checkpoint condition.");

        var prior = b.OperationProgress;
        OperationProgressState? activePrior = null;
        if (w.CheckpointId != null)
        {
            Require(prior?.View.CheckpointId == w.CheckpointId && prior.View.State == "ready",
                "Active operation resume checkpoint mismatch.");
            activePrior = prior;
        }
        else
        {
            Require(prior == null || prior.View.State == "abandoned",
                "Unexpected unlinked prior operation progress.");
        }

        Require(r.Progress > (activePrior?.View.Progress ?? 0) && r.Progress <= 100000 &&
            r.RemainingDuration is >= 1 and <= 10000,
            "Invalid or regressive operation progress.");

        // 1. Validate inputs & stock deltas
        OperationInputProgress[]? normConsInputs = null;
        OperationInputProgress[]? normRemInputs = null;
        int singleDelta = 0;
        Dictionary<string, int>? bomDeltas = null;

        if (op.Inputs is { } bomInputs)
        {
            Require(r.ConsumedUnits == 0 && r.RemainingUnits == 0 &&
                r.ConsumedInputs != null && r.ConsumedInputs.Length == bomInputs.Length,
                "Supply per-resource consumedInputs matching operation bill of materials.");
            var consMap = new Dictionary<string, int>(bomInputs.Length, StringComparer.Ordinal);
            foreach (var entry in r.ConsumedInputs!)
            {
                ArgumentNullException.ThrowIfNull(entry);
                ModuleCatalog.CheckId(entry.ResourceId, "resource");
                Require(consMap.TryAdd(entry.ResourceId, entry.Units), "Duplicate resource in consumedInputs.");
            }
            Dictionary<string, int>? remMap = null;
            if (r.RemainingInputs != null)
            {
                Require(r.RemainingInputs.Length == bomInputs.Length, "Mismatched remainingInputs length.");
                remMap = new Dictionary<string, int>(bomInputs.Length, StringComparer.Ordinal);
                foreach (var entry in r.RemainingInputs)
                {
                    ArgumentNullException.ThrowIfNull(entry);
                    ModuleCatalog.CheckId(entry.ResourceId, "resource");
                    Require(remMap.TryAdd(entry.ResourceId, entry.Units), "Duplicate resource in remainingInputs.");
                }
            }

            normConsInputs = new OperationInputProgress[bomInputs.Length];
            normRemInputs = new OperationInputProgress[bomInputs.Length];
            bomDeltas = new Dictionary<string, int>(bomInputs.Length, StringComparer.Ordinal);

            for (int i = 0; i < bomInputs.Length; i++)
            {
                var req = bomInputs[i];
                int totalReq = req.Units * b.Order.Quantity;
                int priorCons = activePrior?.View.ConsumedInputs?[i].Units ?? 0;
                Require(consMap.TryGetValue(req.ResourceId, out int cons), "Missing resource in consumedInputs.");
                int rem = remMap != null
                    ? (remMap.TryGetValue(req.ResourceId, out int rUnits) ? rUnits : -1)
                    : totalReq - cons;
                Require(cons >= priorCons && cons <= totalReq && rem >= 0 && cons + rem == totalReq,
                    "Invalid or non-conserving bill-of-materials consumption.");
                int delta = cons - priorCons;
                var resEntry = w.InputReservations?.FirstOrDefault(x => x.ResourceId == req.ResourceId);
                int reservedUnits = resEntry?.Units ?? 0;
                Require(delta <= reservedUnits, "Consumed delta exceeds active input reservation.");
                if (resEntry != null)
                {
                    Require(targets.TryGetValue(resEntry.TargetId, out var stock) &&
                        stock.Reserved >= resEntry.Units && stock.Units >= delta,
                        "Unavailable reserved input for checkpoint debit.");
                    bomDeltas[resEntry.TargetId] = delta;
                }
                normConsInputs[i] = new(req.ResourceId, cons);
                normRemInputs[i] = new(req.ResourceId, rem);
            }
        }
        else if (op.Resource != null)
        {
            Require(r.ConsumedInputs == null && r.RemainingInputs == null,
                "Single-resource operation must not supply consumedInputs/remainingInputs.");
            int totalReq = op.Units * b.Order.Quantity;
            int priorCons = activePrior?.View.ConsumedUnits ?? 0;
            Require(r.ConsumedUnits >= priorCons && r.ConsumedUnits <= totalReq &&
                r.RemainingUnits >= 0 && r.ConsumedUnits + r.RemainingUnits == totalReq,
                "Invalid or non-conserving operation unit consumption.");
            singleDelta = r.ConsumedUnits - priorCons;
            Require(singleDelta <= w.Units, "Consumed delta exceeds active unit reservation.");
            if (w.Target != null)
            {
                Require(targets.TryGetValue(w.Target, out var stock) &&
                    stock.Reserved >= w.Units && stock.Units >= singleDelta,
                    "Unavailable reserved stock for checkpoint debit.");
            }
        }
        else
        {
            Require(r.ConsumedUnits == 0 && r.RemainingUnits == 0 &&
                r.ConsumedInputs == null && r.RemainingInputs == null,
                "Zero-resource operation cannot record consumed units.");
        }

        // 2. Validate need effects & compute step deltas
        NeedEffect[]? normAppliedEffects = null;
        NeedEffect[]? normRemainingEffects = null;
        LevelState[]? updatedLevels = null;

        if (op.Effects == null)
        {
            Require(r.AppliedEffects == null && r.RemainingEffects == null,
                "Operation without effects cannot report applied/remaining effects.");
        }
        else
        {
            var opEffects = op.Effects;
            Require(r.AppliedEffects != null && r.AppliedEffects.Length == opEffects.Length,
                "Supply appliedEffects matching operation effects.");
            var appMap = new Dictionary<string, int>(opEffects.Length, StringComparer.Ordinal);
            foreach (var ef in r.AppliedEffects!)
            {
                ArgumentNullException.ThrowIfNull(ef);
                ModuleCatalog.CheckId(ef.NeedId, "need");
                Require(appMap.TryAdd(ef.NeedId, ef.Delta), "Duplicate needId in appliedEffects.");
            }
            Dictionary<string, int>? remEfMap = null;
            if (r.RemainingEffects != null)
            {
                Require(r.RemainingEffects.Length == opEffects.Length, "Mismatched remainingEffects length.");
                remEfMap = new Dictionary<string, int>(opEffects.Length, StringComparer.Ordinal);
                foreach (var ef in r.RemainingEffects)
                {
                    ArgumentNullException.ThrowIfNull(ef);
                    ModuleCatalog.CheckId(ef.NeedId, "need");
                    Require(remEfMap.TryAdd(ef.NeedId, ef.Delta), "Duplicate needId in remainingEffects.");
                }
            }

            normAppliedEffects = new NeedEffect[opEffects.Length];
            var remNonZero = new List<NeedEffect>(opEffects.Length);
            var deltaEffects = new List<NeedEffect>(opEffects.Length);

            for (int i = 0; i < opEffects.Length; i++)
            {
                var req = opEffects[i];
                int totalDelta = req.Delta;
                int priorDelta = activePrior?.View.AppliedEffects?[i].Delta ?? 0;
                Require(appMap.TryGetValue(req.NeedId, out int appDelta), "Missing needId in appliedEffects.");
                int remDelta = remEfMap != null
                    ? (remEfMap.TryGetValue(req.NeedId, out int rDelta) ? rDelta : int.MinValue)
                    : totalDelta - appDelta;
                bool signOk = (appDelta == 0 || Math.Sign(appDelta) == Math.Sign(totalDelta)) &&
                    (remDelta == 0 || Math.Sign(remDelta) == Math.Sign(totalDelta));
                Require(signOk && Math.Abs((long)appDelta) >= Math.Abs((long)priorDelta) &&
                    Math.Abs((long)appDelta) <= Math.Abs((long)totalDelta) &&
                    (long)appDelta + remDelta == totalDelta,
                    "Invalid or non-conserving need effect progress.");
                int stepDelta = appDelta - priorDelta;
                if (stepDelta != 0) deltaEffects.Add(new(req.NeedId, stepDelta));
                if (remDelta != 0) remNonZero.Add(new(req.NeedId, remDelta));
                normAppliedEffects[i] = new(req.NeedId, appDelta);
            }

            normRemainingEffects = remNonZero.Count == 0 ? null : remNonZero.ToArray();
            if (deltaEffects.Count > 0)
            {
                updatedLevels = ApplyNeedEffects(r.ActorId, actors[r.ActorId].Levels, deltaEffects.ToArray(), tick)
                    ?? throw new ArgumentException("Insufficient reserve for checkpointed effects.");
            }
        }

        // 3. Commit mutations atomically
        if (replenishingTargets.Count > 0)
        {
            if (w.InputReservations is { } repRes)
                foreach (var res in repRes)
                    MaterializeTargetAt(res.TargetId, tick);
            if (w.Target is string repTarget)
                MaterializeTargetAt(repTarget, tick);
        }
        if (w.InputReservations is { } reservations)
        {
            foreach (var res in reservations)
            {
                int debit = bomDeltas![res.TargetId];
                var stock = targets[res.TargetId];
                targets[res.TargetId] = stock with
                {
                    Reserved = stock.Reserved - res.Units,
                    Units = stock.Units - debit
                };
            }
        }
        if (w.Target is string targetId)
        {
            var stock = targets[targetId];
            targets[targetId] = stock with
            {
                Reserved = stock.Reserved - w.Units,
                Units = stock.Units - singleDelta
            };
        }
        if (updatedLevels != null)
        {
            BeforeNeedMutation?.Invoke(r.ActorId, tick);
            actors[r.ActorId] = actors[r.ActorId] with { Levels = updatedLevels };
        }

        long? capRev = null;
        if (w.CapacityClaim is { } wc)
        {
            capRev = capacityReports[(wc.SiteId, wc.CapacityId)].Revision;
            capacityClaims.Remove(wc.ClaimId);
            WakeCapacityWaiters(wc.SiteId);
        }

        if (b.ShortageTicketId is string tid && shortages[tid].ClaimExpiresAt != null)
            shortages[tid] = shortages[tid] with { ClaimExpiresAt = null };

        var result = new LifeEvent(r.ActorId, tick, "checkpointed", m.Place, step);
        var proof = new WorkProof(w.OrderId, w.SubjectId, w.Quantity, r.IntermediateCondition, m.Place, w.Source,
            Failure: r.Reason);
        var view = new OperationProgressView(
            op.Id, w.ProcedureId, w.Version, r.CheckpointId, step.Token, m.Place, w.Source,
            r.Progress, r.RemainingDuration, r.IntermediateCondition, r.Reason, "paused",
            tick, b.Assignment, r.ConsumedUnits, r.RemainingUnits,
            normConsInputs, normRemInputs, normAppliedEffects, normRemainingEffects);
        var progressState = new OperationProgressState(
            view,
            reports[(r.ActorId, m.Place)].Revision,
            activePrior?.OriginalInput ?? op.Input,
            durable,
            result,
            null,
            capRev);

        bool clearPassive = r.IntermediateCondition != b.Condition;
        batches[r.OrderId] = b with
        {
            Condition = r.IntermediateCondition,
            Last = result,
            Proof = proof,
            Cancellation = null,
            OperationProgress = progressState,
            CheckpointHistory = [..(b.CheckpointHistory ?? []), r.CheckpointId],
            ConditionExpiresAt = clearPassive ? null : b.ConditionExpiresAt,
            ConditionTerminal = clearPassive ? null : b.ConditionTerminal,
            LastPassiveChange = clearPassive ? null : b.LastPassiveChange
        };
        usedOperationCheckpoints.Add(r.CheckpointId);

        if (m.Waiting) waiting--;
        else queue.Remove(Key(m));
        Schedule(m with
        {
            Step = null,
            Waiting = false,
            Due = tick,
            Priority = Urgency(m.Profile, tick),
            Choice = null,
            LastResult = result,
            LastReceipt = null
        }, ids);

        if (shortages.Count > 0 && (w.Target != null || w.InputReservations != null))
            EvaluateThresholdShortages();
        return result;
    }

    internal bool ContinueOperation(OperationContinuation r, string session)
    {
        ArgumentNullException.ThrowIfNull(r);
        ModuleCatalog.CheckId(r.ActorId, "actor");
        ModuleCatalog.CheckId(r.OrderId, "order");
        ModuleCatalog.CheckId(r.Authority, "authority");
        ModuleCatalog.CheckId(r.CheckpointId, "checkpointId");
        Require(r.Decision is "resume" or "abandon", "Operation continuation decision must be resume or abandon.");
        var m = minds[r.ActorId];
        if (World.Execution == "mixed") CheckSession(session, r.SessionId);
        else Require(r.SessionId == null, "Unexpected execution session.");
        var b = batches[r.OrderId];
        Require(r.Revision == m.Owner?.Revision, "Stale execution owner.");

        var durable = r with { SessionId = null };
        if (b.OperationProgress?.LastContinuation == durable) return false;

        Require(r.Tick == tick && b.Unclaimed != true && HostExecutes(m) && b.Holder == r.ActorId &&
            carrying.GetValueOrDefault(r.ActorId) == r.OrderId &&
            r.Authority == b.Order.Authority && r.Assignment == b.Assignment &&
            m.Step?.Work == null && !m.Waiting,
            "Invalid Tick, custody, authority, or pending physical outcome.");

        if (b.OperationProgress is not { } prog || prog.View.CheckpointId != r.CheckpointId)
            throw new ArgumentException("Unknown or mismatched operation checkpoint.");

        string nextState = r.Decision == "resume" ? "ready" : "abandoned";
        Require(prog.View.State == "paused" || (prog.View.State == "ready" && nextState == "abandoned"),
            "Operation progress is already resolved.");

        batches[r.OrderId] = b with
        {
            OperationProgress = prog with
            {
                View = prog.View with { State = nextState },
                LastContinuation = durable
            }
        };
        WakeHolder(r.ActorId);
        if (r.Decision == "abandon")
            WakeDueAssetHoldersForOrder(r.OrderId, r.ActorId);
        return true;
    }

    private void ValidateOperationProgress(BatchState b)
    {
        if (b.CheckpointHistory is { } hist)
        {
            Require(hist.Length is > 0 and <= 64 && b.Last != null && b.Completed >= 0,
                "Invalid saved checkpoint history.");
            foreach (var cpId in hist)
            {
                ModuleCatalog.CheckId(cpId, "checkpointId");
                Require(usedOperationCheckpoints.Add(cpId), "Duplicate saved checkpointId.");
            }
        }
        else
        {
            Require(b.OperationProgress == null && b.Last?.Kind != "checkpointed",
                "Unexpected saved operation progress without checkpoint history.");
        }

        if (b.Returned != null || b.Last?.Kind == "delivered")
        {
            Require(b.OperationProgress == null,
                "Completed or returned order cannot retain active operation progress.");
            return;
        }

        if (b.OperationProgress is not { } prog) return;

        var v = prog.View;
        var cp = prog.LastCheckpoint;
        var ev = prog.LastCheckpointEvent;
        if (!procedures.TryGetValue((v.ProcedureId, v.Version), out var proc) ||
            proc.Operations.FirstOrDefault(x => x.Id == v.OperationId) is not { Resumable: true } op)
            throw new ArgumentException("Invalid saved operation progress procedure.");
        if (ev.Step?.Work is not { Operation: not null, Pickup: null } cw)
            throw new ArgumentException("Invalid saved operation progress event work.");
        ValidateStepAttribution(ev.Step);
        Require(b.CheckpointHistory is { Length: > 0 } h && h[^1] == v.CheckpointId &&
            v.State is "paused" or "ready" or "abandoned" &&
            v.Tick >= 0 && v.Tick <= tick &&
            v.Assignment == b.Assignment &&
            v.ProcedureId == b.Order.ProcedureId && v.Version == b.Order.Version &&
            prog.OriginalInput == op.Input &&
            v.IntermediateCondition != b.Order.Final && v.IntermediateCondition != op.Output &&
            (v.State == "abandoned" || v.IntermediateCondition == b.Condition) &&
            v.Progress is > 0 and <= 100000 && v.RemainingDuration is >= 1 and <= 10000 &&
            minds.ContainsKey(cp.ActorId) &&
            cp.SessionId == null && cp.CheckpointId == v.CheckpointId && cp.OrderId == b.Order.OrderId &&
            cp.SubjectId == b.Order.SubjectId && cp.Authority == b.Order.Authority &&
            cp.Assignment <= b.Assignment && cp.Tick == v.Tick && cp.SiteId == v.SiteId &&
            cp.Source == v.Source && cp.ProcedureId == v.ProcedureId && cp.Version == v.Version &&
            cp.OperationId == v.OperationId && cp.Progress == v.Progress &&
            cp.RemainingDuration == v.RemainingDuration && cp.IntermediateCondition == v.IntermediateCondition &&
            cp.Reason == v.Reason &&
            (World.Execution == "mixed" ? cp.Revision is > 0 : cp.Revision == null) &&
            ev.Kind == "checkpointed" && ev.Tick == v.Tick && ev.SiteId == v.SiteId &&
            ev.ActorId == cp.ActorId && ev.Step?.Token == v.Token &&
            cw.OrderId == b.Order.OrderId && cw.SubjectId == b.Order.SubjectId &&
            cw.ProcedureId == v.ProcedureId && cw.Version == v.Version &&
            cw.Operation == v.OperationId && cw.Source == v.Source &&
            prog.Survey >= cw.Survey &&
            reports.TryGetValue((cp.ActorId, v.SiteId), out var rep) && prog.Survey <= rep.Revision,
            "Invalid saved operation progress.");

        if (cw.CapacityClaim is { } wc)
        {
            Require(prog.CapacityRevision is long cr &&
                capacityReports.TryGetValue((wc.SiteId, wc.CapacityId), out var cap) &&
                cr >= wc.CapacityRevision && cr <= cap.Revision,
                "Invalid saved operation checkpoint capacity revision.");
        }
        else
        {
            Require(prog.CapacityRevision == null, "Unexpected saved operation checkpoint capacity revision.");
        }

        if (op.Inputs is { } bomInputs)
        {
            Require(v.ConsumedUnits == 0 && v.RemainingUnits == 0 &&
                v.ConsumedInputs != null && v.RemainingInputs != null &&
                v.ConsumedInputs.Length == bomInputs.Length && v.RemainingInputs.Length == bomInputs.Length,
                "Invalid saved BOM operation progress.");
            for (int i = 0; i < bomInputs.Length; i++)
            {
                int total = bomInputs[i].Units * b.Order.Quantity;
                var c = v.ConsumedInputs![i];
                var rem = v.RemainingInputs![i];
                Require(c.ResourceId == bomInputs[i].ResourceId && rem.ResourceId == bomInputs[i].ResourceId &&
                    c.Units >= 0 && rem.Units >= 0 && c.Units + rem.Units == total,
                    "Non-conserving saved BOM operation progress.");
            }
            CheckSavedInputMap(cp.ConsumedInputs, v.ConsumedInputs!, "Mismatched saved checkpoint consumedInputs.");
            if (cp.RemainingInputs != null)
                CheckSavedInputMap(cp.RemainingInputs, v.RemainingInputs!, "Mismatched saved checkpoint remainingInputs.");
            Require(cp.ConsumedUnits == 0 && cp.RemainingUnits == 0, "Invalid saved BOM checkpoint units.");
        }
        else if (op.Resource != null)
        {
            int total = op.Units * b.Order.Quantity;
            Require(v.ConsumedInputs == null && v.RemainingInputs == null &&
                v.ConsumedUnits >= 0 && v.RemainingUnits >= 0 && v.ConsumedUnits + v.RemainingUnits == total,
                "Non-conserving saved operation units.");
            Require(cp.ConsumedInputs == null && cp.RemainingInputs == null &&
                cp.ConsumedUnits == v.ConsumedUnits && cp.RemainingUnits == v.RemainingUnits,
                "Mismatched saved checkpoint units.");
        }
        else
        {
            Require(v.ConsumedUnits == 0 && v.RemainingUnits == 0 &&
                v.ConsumedInputs == null && v.RemainingInputs == null &&
                cp.ConsumedUnits == 0 && cp.RemainingUnits == 0 &&
                cp.ConsumedInputs == null && cp.RemainingInputs == null,
                "Invalid saved zero-resource operation progress.");
        }

        if (op.Effects == null)
        {
            Require(v.AppliedEffects == null && v.RemainingEffects == null &&
                cp.AppliedEffects == null && cp.RemainingEffects == null,
                "Unexpected saved operation effects.");
        }
        else
        {
            var opEffects = op.Effects;
            Require(v.AppliedEffects != null && v.AppliedEffects.Length == opEffects.Length,
                "Missing saved applied effects.");
            int remIdx = 0;
            for (int i = 0; i < opEffects.Length; i++)
            {
                var req = opEffects[i];
                var app = v.AppliedEffects![i];
                int expectedRem = req.Delta - app.Delta;
                Require(app.NeedId == req.NeedId &&
                    (app.Delta == 0 || Math.Sign(app.Delta) == Math.Sign(req.Delta)) &&
                    Math.Abs((long)app.Delta) <= Math.Abs((long)req.Delta),
                    "Non-conserving saved operation effects.");
                if (expectedRem != 0)
                {
                    Require(v.RemainingEffects != null && remIdx < v.RemainingEffects.Length &&
                        v.RemainingEffects[remIdx].NeedId == req.NeedId &&
                        v.RemainingEffects[remIdx].Delta == expectedRem,
                        "Mismatched saved remaining effects.");
                    remIdx++;
                }
            }
            Require((v.RemainingEffects?.Length ?? 0) == remIdx, "Excess saved remaining effects.");
            CheckSavedEffectMap(cp.AppliedEffects, v.AppliedEffects!, static (req, app) => app.Delta,
                opEffects, "Mismatched saved checkpoint appliedEffects.");
            if (cp.RemainingEffects != null)
                CheckSavedEffectMap(cp.RemainingEffects, v.AppliedEffects!, static (req, app) => req.Delta - app.Delta,
                    opEffects, "Mismatched saved checkpoint remainingEffects.");
        }

        if (prog.LastContinuation is { } cont)
        {
            string expectedState = cont.Decision == "resume" ? "ready" : "abandoned";
            Require(cont.SessionId == null && cont.OrderId == b.Order.OrderId &&
                cont.Authority == b.Order.Authority && cont.CheckpointId == v.CheckpointId &&
                cont.Assignment <= b.Assignment && cont.Tick >= v.Tick && cont.Tick <= tick &&
                cont.Decision is "resume" or "abandon" &&
                v.State == expectedState &&
                (World.Execution == "mixed" ? cont.Revision is > 0 : cont.Revision == null),
                "Invalid saved operation continuation.");
        }
        else
        {
            Require(v.State == "paused", "Active or abandoned operation progress requires continuation receipt.");
        }
    }

    private static void CheckSavedInputMap(OperationInputProgress[]? actual, OperationInputProgress[] expected, string message)
    {
        Require(actual != null && actual.Length == expected.Length, message);
        var map = new Dictionary<string, int>(expected.Length, StringComparer.Ordinal);
        foreach (var item in actual!)
        {
            ArgumentNullException.ThrowIfNull(item);
            Require(map.TryAdd(item.ResourceId, item.Units), message);
        }
        foreach (var exp in expected)
            Require(map.TryGetValue(exp.ResourceId, out int units) && units == exp.Units, message);
    }

    private static void CheckSavedEffectMap(NeedEffect[]? actual, NeedEffect[] applied,
        Func<NeedEffect, NeedEffect, int> expectedDelta, NeedEffect[] opEffects, string message)
    {
        Require(actual != null && actual.Length == opEffects.Length, message);
        var map = new Dictionary<string, int>(opEffects.Length, StringComparer.Ordinal);
        foreach (var item in actual!)
        {
            ArgumentNullException.ThrowIfNull(item);
            Require(map.TryAdd(item.NeedId, item.Delta), message);
        }
        for (int i = 0; i < opEffects.Length; i++)
            Require(map.TryGetValue(opEffects[i].NeedId, out int delta) &&
                delta == expectedDelta(opEffects[i], applied[i]), message);
    }
}
