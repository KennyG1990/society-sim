namespace SocietySim.Hosting;

public sealed record AutonomyResponseResult(
    bool Accepted,
    LifeEvent? Event = null,
    string? ErrorCode = null,
    string? Error = null,
    bool Replayed = false);

public sealed record HostFrameRequest(
    long Tick,
    ActorBinding[]? BindActors = null,
    TargetReconciliation[]? ReconcileTargets = null,
    NeedReconciliation[]? ReconcileNeeds = null,
    NeedDelta[]? NeedDeltas = null,
    Observation[]? Observations = null);

public sealed record HostFrameResult(
    long Tick,
    int ActorsBound,
    int TargetsReconciled,
    int NeedsReconciled,
    int NeedDeltasApplied,
    int ObservationsRecorded,
    int TotalApplied);

public sealed record AutonomyBatchQuery(
    string[]? ActorIds = null,
    bool IncludeSightings = false,
    bool IncludeNeedLevels = true,
    bool IncludeRetired = false);

public sealed record ActorAutonomySnapshot(
    string ActorId,
    string Place,
    long Due,
    long Turns,
    bool Waiting,
    string Executor,
    long? RetiredAt = null,
    ShelterState? Shelter = null,
    PendingStep? Step = null,
    string? LastResultKind = null,
    NeedLevel[]? NeedLevels = null,
    Sighting[]? Sightings = null);

public sealed record AutonomyBatchView(
    long Tick,
    long Batch,
    int Population,
    int Waiting,
    long? NextTick,
    ActorAutonomySnapshot[] Actors);

public sealed record BehaviorBatchQuery(
    string[]? ActorIds = null,
    string[]? TargetIds = null,
    bool IncludeDecisions = false);

public sealed record ActorBehaviorSnapshot(
    string ActorId,
    NeedLevel[] Levels,
    Decision? LastDecision = null);

public sealed record BehaviorBatchView(
    long Tick,
    int Actors,
    int Targets,
    int Pending,
    ActorBehaviorSnapshot[] ActorSnapshots,
    TargetStock[] TargetSnapshots);

public sealed partial class EngineSession
{
    private const int MaxBatchQueryIds = 4096;
    private const int MaxHostFrameItems = 4096;

    public bool TryGetNeedLevel(string actorId, string needId, out int level) =>
        TryGetNeedLevel(actorId, needId, out level, out _);

    public bool TryGetNeedLevel(string actorId, string needId, out int level, out long? reconciliationRevision)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Decisions.TryGetNeedLevel(actorId, needId, out level, out reconciliationRevision);
    }

    public bool TryGetTargetStock(string targetId, out int units, out int reserved) =>
        TryGetTargetStock(targetId, out units, out reserved, out _, out _);

    public bool TryGetTargetStock(string targetId, out int units, out int reserved, out long revision,
        out long? reconciliationRevision)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Decisions.TryGetTargetStock(targetId, out units, out reserved, out revision, out reconciliationRevision);
    }

    public bool TryGetActorPlace(string actorId, out string? place)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Decisions.TryGetActorPlace(actorId, out place);
    }

    public AutonomyResponseResult TryRespondAutonomy(HostResult result)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(result);
        CheckForkMutation();
        var beh = Decisions;
        try
        {
            var ev = beh.Respond(result, identities!, memory, out bool replayed);
            if (!replayed)
                RecordMutation(ev, ev.Tick, "behavior", "respondAutonomy", actorId: ev.ActorId,
                    siteId: ev.SiteId, subjectId: ev.Kind);
            return new(true, ev, null, null, replayed);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            return new(false, null, ClassifyResponseError(ex), ex.Message, false);
        }
    }

    public AutonomyResponseResult TryRespondExecution(ExecutionReply reply)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(reply);
        CheckForkMutation();
        var beh = Decisions;
        try
        {
            var ev = beh.Reply(reply, executionSession, identities!, memory, out bool replayed);
            if (!replayed)
                RecordMutation(ev, ev.Tick, "behavior", "respondExecution", actorId: ev.ActorId,
                    siteId: ev.SiteId, subjectId: ev.Kind);
            return new(true, ev, null, null, replayed);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            return new(false, null, ClassifyResponseError(ex), ex.Message, false);
        }
    }

    private static string ClassifyResponseError(Exception ex)
    {
        if (ex is KeyNotFoundException) return "unknownActor";
        string m = ex.Message;
        if (m.Contains("Only fixed host worlds accept respondAutonomy.", StringComparison.Ordinal) ||
            m.Contains("Expected this mixed execution session.", StringComparison.Ordinal))
            return "wrongExecutionMode";
        if (m.Contains("Stale host ownership.", StringComparison.Ordinal))
            return "staleOwnership";
        if (m.Contains("Unknown, premature or stale host receipt.", StringComparison.Ordinal) ||
            m.Contains("Unknown or superseded intent.", StringComparison.Ordinal) ||
            m.Contains("Conflicting outcome.", StringComparison.Ordinal))
            return "staleReceipt";
        if (m.Contains("no longer eligible", StringComparison.Ordinal))
            return "missingRequiredTag";
        if (m.Contains("Insufficient level at completion", StringComparison.Ordinal) ||
            m.Contains("Insufficient reserve on completion", StringComparison.Ordinal))
            return "insufficientNeedLevel";
        if (m.Contains("Passage closed.", StringComparison.Ordinal))
            return "passageClosed";
        if (m.Contains("Target was detached.", StringComparison.Ordinal))
            return "targetDetached";
        if (m.Contains("Entitlement is no longer active.", StringComparison.Ordinal))
            return "entitlementInactive";
        if (m.Contains("Outside the authorized window.", StringComparison.Ordinal))
            return "windowClosed";
        if (m.Contains("Intent is not due.", StringComparison.Ordinal))
            return "notDue";
        if (m.Contains("Asset", StringComparison.Ordinal) ||
            m.Contains("asset return", StringComparison.Ordinal) ||
            m.Contains("Confirmed return requires", StringComparison.Ordinal) ||
            m.Contains("Missing failure must report", StringComparison.Ordinal) ||
            m.Contains("Non-missing refusal requires", StringComparison.Ordinal))
            return "assetRejection";
        if (m.Contains("Work ", StringComparison.Ordinal) ||
            m.Contains("Mismatched receipt.", StringComparison.Ordinal) ||
            m.Contains("confirmed refusal or changed input", StringComparison.Ordinal) ||
            m.Contains("Expired or unrecoverable batch", StringComparison.Ordinal) ||
            m.Contains("Changed permission, input, facility or outcome", StringComparison.Ordinal) ||
            m.Contains("Changed permission, capacity, facility or outcome", StringComparison.Ordinal) ||
            m.Contains("Lost reserved input.", StringComparison.Ordinal) ||
            m.Contains("Witness was not present.", StringComparison.Ordinal))
            return "workRejection";
        if (m.Contains("elapsed travel ticks", StringComparison.Ordinal) ||
            m.Contains("Rejection metadata", StringComparison.Ordinal) ||
            m.Contains("rejection disposition", StringComparison.Ordinal) ||
            m.Contains("RetryAfterTicks", StringComparison.Ordinal) ||
            m.Contains("clampNeedUnderflow", StringComparison.Ordinal) ||
            m.Contains("outcomePending", StringComparison.Ordinal) ||
            m.Contains("nonblank ID", StringComparison.Ordinal))
            return "invalidReceipt";
        return "validationFailed";
    }

    public HostFrameResult ApplyHostFrame(HostFrameRequest request)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(request);
        if (request.Tick is < 0 or > 1_000_000_000_000)
            throw new ArgumentException("Host frame tick is out of range.");
        CheckForkMutation(request.Tick);

        var bindActors = request.BindActors ?? [];
        var reconcileTargets = request.ReconcileTargets ?? [];
        var reconcileNeeds = request.ReconcileNeeds ?? [];
        var needDeltas = request.NeedDeltas ?? [];
        var observations = request.Observations ?? [];

        int totalItems = bindActors.Length + reconcileTargets.Length + reconcileNeeds.Length +
            needDeltas.Length + observations.Length;
        if (totalItems > MaxHostFrameItems)
            throw new ArgumentException($"Host frame exceeds maximum of {MaxHostFrameItems} items.");

        ActorIdentities? directory = bindActors.Length > 0 ? Enabled(identities, "identity") : identities;
        Behavior? beh = (reconcileTargets.Length > 0 || reconcileNeeds.Length > 0 || needDeltas.Length > 0)
            ? Decisions
            : behavior;
        PersonalMemory? store = observations.Length > 0 ? Enabled(memory, "memory") : memory;

        // Phase 1: Validate every item against uncommitted overlays before mutating any state.
        Dictionary<string, ActorIdentity>? pendingActors = null;
        Dictionary<string, string>? pendingHostKeys = null;
        HashSet<string>? pendingRegistered = null;
        if (bindActors.Length > 0)
        {
            pendingActors = new Dictionary<string, ActorIdentity>(StringComparer.Ordinal);
            pendingHostKeys = new Dictionary<string, string>(StringComparer.Ordinal);
            pendingRegistered = new HashSet<string>(StringComparer.Ordinal);
            var validateBinding = workday == null ? null : (Action<ActorIdentity>)workday.CheckBinding;
            for (int i = 0; i < bindActors.Length; i++)
            {
                var b = bindActors[i];
                ArgumentNullException.ThrowIfNull(b);
                if (economy?.Protected(b.ActorId) == true) throw new ArgumentException("Reserved treasury identity.");
                if (terminalActors.Contains(b.ActorId)) throw new ArgumentException("Retired identity.");
                directory!.ValidateBind(b, validateBinding, pendingActors, pendingHostKeys, out bool wouldChange, out var nextId);
                if (wouldChange)
                {
                    pendingActors[nextId.ActorId] = nextId;
                    pendingHostKeys[nextId.HostKey] = nextId.ActorId;
                }
                if (memory != null)
                    pendingRegistered.Add(b.ActorId);
            }
        }

        if (reconcileTargets.Length > 0)
        {
            var pendingStores = new Dictionary<string, Store>(StringComparer.Ordinal);
            for (int i = 0; i < reconcileTargets.Length; i++)
            {
                var rec = reconcileTargets[i];
                ArgumentNullException.ThrowIfNull(rec);
                if (rec.Tick != request.Tick)
                    throw new ArgumentException("Target reconciliation tick must match host frame tick.");
                if (beh!.ValidateReconcileTarget(rec, pendingStores, out var updated))
                    pendingStores[rec.TargetId] = updated;
            }
        }

        if (reconcileNeeds.Length > 0)
        {
            var pendingNeedRecs = new Dictionary<(string ActorId, string NeedId), NeedReconciliation>();
            for (int i = 0; i < reconcileNeeds.Length; i++)
            {
                var rec = reconcileNeeds[i];
                ArgumentNullException.ThrowIfNull(rec);
                if (rec.Tick != request.Tick)
                    throw new ArgumentException("Need reconciliation tick must match host frame tick.");
                if (beh!.ValidateReconcileNeedLevel(rec, Departed(rec.ActorId), NetworkInTransit(rec.ActorId), pendingNeedRecs))
                    pendingNeedRecs[(rec.ActorId, rec.NeedId)] = rec;
            }
        }

        if (needDeltas.Length > 0)
        {
            var pendingNeedDeltas = new Dictionary<string, NeedDelta>(StringComparer.Ordinal);
            var (simCount, simFolded) = beh!.GetNeedDeltaSimulationState();
            for (int i = 0; i < needDeltas.Length; i++)
            {
                var nd = needDeltas[i];
                ArgumentNullException.ThrowIfNull(nd);
                if (nd.Tick != request.Tick)
                    throw new ArgumentException("Need delta tick must match host frame tick.");
                if (beh.ValidateApplyNeedDelta(nd, Departed(nd.ActorId), NetworkInTransit(nd.ActorId),
                    pendingNeedDeltas, ref simCount, ref simFolded))
                    pendingNeedDeltas[nd.EventId] = nd;
            }
        }

        if (observations.Length > 0)
        {
            var pendingObs = new Dictionary<string, Observation>(StringComparer.Ordinal);
            for (int i = 0; i < observations.Length; i++)
            {
                var obs = observations[i];
                ArgumentNullException.ThrowIfNull(obs);
                if (obs.Tick != request.Tick)
                    throw new ArgumentException("Observation tick must match host frame tick.");
                bool alreadyKnown = store!.HasObservation(obs.EventId) || pendingObs.ContainsKey(obs.EventId);
                if (obs.Witnesses?.Any(Departed) == true && !alreadyKnown)
                    throw new ArgumentException("Witness has departed.");
                if (identities != null && obs.Witnesses != null)
                {
                    for (int w = 0; w < obs.Witnesses.Length; w++)
                    {
                        string witness = obs.Witnesses[w];
                        bool allowed = pendingActors != null && pendingActors.TryGetValue(witness, out var pId)
                            ? Array.BinarySearch(pId.Capabilities, "witness", StringComparer.Ordinal) >= 0
                            : identities.Allows(witness, "witness");
                        if (!allowed)
                            throw new InvalidOperationException($"Actor '{witness}' is unbound or lacks 'witness'.");
                    }
                }
                if (store.ValidateObserve(obs, pendingRegistered, pendingObs, out var stored))
                    pendingObs[stored.EventId] = stored;
            }
        }

        // Phase 2: Commit in canonical standalone order. All validations have already passed.
        int actorsBound = 0;
        if (bindActors.Length > 0)
        {
            var validateBinding = workday == null ? null : (Action<ActorIdentity>)workday.CheckBinding;
            for (int i = 0; i < bindActors.Length; i++)
            {
                var b = bindActors[i];
                bool changed = directory!.Bind(b, validateBinding);
                memory?.Register(b.ActorId);
                if (changed)
                {
                    behavior?.OnActorIdentityChanged(b.ActorId, directory);
                    actorsBound++;
                    EmitDelta(CurrentMaxTick(), "identity", "bindActor", actorId: b.ActorId, subjectId: b.Kind);
                }
            }
        }

        int targetsReconciled = 0;
        if (reconcileTargets.Length > 0)
        {
            for (int i = 0; i < reconcileTargets.Length; i++)
            {
                var rec = reconcileTargets[i];
                if (beh!.ReconcileTarget(rec))
                {
                    targetsReconciled++;
                    EmitDelta(rec.Tick, "behavior", "reconcileTarget",
                        siteId: deltaFeed != null ? beh.SiteOfTarget(rec.TargetId) : null,
                        subjectId: rec.TargetId, referenceId: rec.Source, amount: rec.Units);
                }
            }
        }

        int needsReconciled = 0;
        if (reconcileNeeds.Length > 0)
        {
            for (int i = 0; i < reconcileNeeds.Length; i++)
            {
                var rec = reconcileNeeds[i];
                if (beh!.ReconcileNeedLevel(rec, Departed(rec.ActorId), NetworkInTransit(rec.ActorId)))
                {
                    needsReconciled++;
                    EmitDelta(rec.Tick, "behavior", "reconcileNeedLevel",
                        actorId: rec.ActorId,
                        siteId: deltaFeed != null ? beh.SiteOfActor(rec.ActorId) : null,
                        subjectId: rec.NeedId, referenceId: rec.Source, amount: rec.Level);
                }
            }
        }

        int needDeltasApplied = 0;
        if (needDeltas.Length > 0)
        {
            for (int i = 0; i < needDeltas.Length; i++)
            {
                var nd = needDeltas[i];
                if (beh!.ApplyNeedDelta(nd, Departed(nd.ActorId), NetworkInTransit(nd.ActorId)))
                {
                    needDeltasApplied++;
                    EmitDelta(nd.Tick, "behavior", "needDelta",
                        eventId: nd.EventId, actorId: nd.ActorId,
                        siteId: deltaFeed != null ? beh.SiteOfActor(nd.ActorId) : null,
                        subjectId: nd.NeedId, referenceId: nd.Source, amount: nd.Delta);
                }
            }
        }

        int observationsRecorded = 0;
        if (observations.Length > 0)
        {
            for (int i = 0; i < observations.Length; i++)
            {
                var obs = observations[i];
                if (store!.Observe(obs))
                {
                    store.NoteObservationTick(obs.Tick);
                    observationsRecorded++;
                    EmitDelta(obs.Tick, "memory", "observe", eventId: obs.EventId,
                        actorId: obs.Witnesses.FirstOrDefault(), siteId: obs.Site,
                        subjectId: obs.Subject, isPrivate: true);
                }
            }
        }

        int totalApplied = actorsBound + targetsReconciled + needsReconciled + needDeltasApplied + observationsRecorded;
        if (totalApplied > 0)
            CommitForkMutation();

        return new(request.Tick, actorsBound, targetsReconciled, needsReconciled,
            needDeltasApplied, observationsRecorded, totalApplied);
    }

    public AutonomyBatchView ReadAutonomyStatuses(AutonomyBatchQuery? query = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Decisions.BatchStatus(query);
    }

    public BehaviorBatchView ReadBehaviorStatuses(BehaviorBatchQuery? query = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Decisions.BatchBehaviorView(query);
    }
}

internal sealed partial class Behavior
{
    private const int MaxBatchQueryIds = 4096;

    internal Action<long, string, string, string, string>? PlacementDelta { get; set; }

    private static void ValidateClampNeedUnderflow(bool success, bool? clamp)
    {
        Require(clamp != false, "Omit clampNeedUnderflow or set it to true.");
        Require(clamp != true || success, "clampNeedUnderflow applies only to successful outcomes.");
    }

    internal (int Count, int Folded) GetNeedDeltaSimulationState() => (needDeltas.Count, foldedNeedDeltaHashes.Count);

    internal bool TryGetNeedLevel(string actorId, string needId, out int level, out long? reconciliationRevision)
    {
        ModuleCatalog.CheckId(actorId, "actorId");
        ModuleCatalog.CheckId(needId, "needId");
        level = 0;
        reconciliationRevision = null;
        if (!actors.TryGetValue(actorId, out var actor) || !needs.ContainsKey(needId))
            return false;
        var levels = actor.Levels;
        for (int i = 0; i < levels.Length; i++)
        {
            var s = levels[i];
            if (s.NeedId == needId)
            {
                level = Level(s, tick);
                reconciliationRevision = s.LastReconciliation?.Revision;
                return true;
            }
        }
        return false;
    }

    internal bool TryGetTargetStock(string targetId, out int units, out int reserved, out long revision,
        out long? reconciliationRevision)
    {
        ModuleCatalog.CheckId(targetId, "targetId");
        if (!targets.TryGetValue(targetId, out var store))
        {
            units = 0;
            reserved = 0;
            revision = 0;
            reconciliationRevision = null;
            return false;
        }
        units = EffectiveTargetUnits(targetId, store, tick);
        reserved = store.Reserved;
        revision = store.Last.Revision;
        reconciliationRevision = store.LastReconciliation?.Revision;
        return true;
    }

    internal bool TryGetActorPlace(string actorId, out string? place)
    {
        ModuleCatalog.CheckId(actorId, "actorId");
        if (!minds.TryGetValue(actorId, out var mind))
        {
            place = null;
            return false;
        }
        place = mind.Place;
        return true;
    }

    public AutonomyBatchView BatchStatus(AutonomyBatchQuery? query = null)
    {
        query ??= new AutonomyBatchQuery();
        _ = World;
        List<Mind> selected;
        if (query.ActorIds != null)
        {
            Require(query.ActorIds.Length <= MaxBatchQueryIds, $"Supply up to {MaxBatchQueryIds} actor IDs.");
            selected = new List<Mind>(query.ActorIds.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < query.ActorIds.Length; i++)
            {
                string aid = query.ActorIds[i];
                ModuleCatalog.CheckId(aid, "actorId");
                Require(seen.Add(aid), "Duplicate actorId in batch query.");
                if (!minds.TryGetValue(aid, out var m))
                    throw new ArgumentException($"Unknown actor '{aid}'.");
                selected.Add(m);
            }
        }
        else
        {
            selected = new List<Mind>(minds.Count);
            foreach (var m in minds.Values)
                if (query.IncludeRetired || m.RetiredAt == null)
                    selected.Add(m);
            selected.Sort((a, b) => string.CompareOrdinal(a.Profile.ActorId, b.Profile.ActorId));
        }

        var snapshots = new ActorAutonomySnapshot[selected.Count];
        for (int i = 0; i < selected.Count; i++)
        {
            var mind = selected[i];
            string aid = mind.Profile.ActorId;
            string executor = mind.Owner?.Executor ?? World.Execution;
            ShelterState? shelter = mind.Shelter is { } sh
                ? sh with { CheckedSites = sh.CheckedSites?.ToArray() }
                : null;
            PendingStep? step = mind.Step is { } st
                ? st with
                {
                    Work = st.Work is { } w
                        ? w with
                        {
                            Tools = w.Tools?.ToArray(),
                            InputReservations = w.InputReservations?.ToArray()
                        }
                        : null,
                    Attribution = st.Attribution is { } attr
                        ? attr with { Causes = [.. attr.Causes] }
                        : null
                }
                : null;
            NeedLevel[]? needLevels = null;
            if (query.IncludeNeedLevels && actors.TryGetValue(aid, out var actor))
                needLevels = BuildNeedLevels(actor);
            Sighting[]? sightings = null;
            if (query.IncludeSightings)
            {
                var src = mind.Sightings;
                sightings = new Sighting[src.Length];
                for (int j = 0; j < src.Length; j++)
                {
                    var s = src[j];
                    sightings[j] = s with
                    {
                        Exits = [.. s.Exits],
                        Targets = [.. s.Targets],
                        Costs = s.Costs?.ToArray(),
                        Closed = s.Closed?.ToArray(),
                        Removed = s.Removed?.ToArray(),
                        Tags = s.Tags?.ToArray()
                    };
                }
            }
            snapshots[i] = new ActorAutonomySnapshot(
                aid,
                mind.Place,
                mind.Due,
                mind.Turns,
                mind.Waiting,
                executor,
                mind.RetiredAt,
                shelter,
                step,
                mind.LastResult?.Kind,
                needLevels,
                sightings);
        }
        return new(tick, lastRequest?.Batch ?? 0, minds.Count, waiting, queue.Count == 0 ? null : queue.Min.Due, snapshots);
    }

    public BehaviorBatchView BatchBehaviorView(BehaviorBatchQuery? query = null)
    {
        query ??= new BehaviorBatchQuery();
        List<Participant> selectedActors;
        if (query.ActorIds != null)
        {
            Require(query.ActorIds.Length <= MaxBatchQueryIds, $"Supply up to {MaxBatchQueryIds} actor IDs.");
            selectedActors = new List<Participant>(query.ActorIds.Length);
            var seenActors = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < query.ActorIds.Length; i++)
            {
                string aid = query.ActorIds[i];
                ModuleCatalog.CheckId(aid, "actorId");
                Require(seenActors.Add(aid), "Duplicate actorId in batch query.");
                if (!actors.TryGetValue(aid, out var actor))
                    throw new ArgumentException($"Unknown actor '{aid}'.");
                selectedActors.Add(actor);
            }
        }
        else
        {
            selectedActors = new List<Participant>(actors.Values);
            selectedActors.Sort((a, b) => string.CompareOrdinal(a.ActorId, b.ActorId));
        }

        List<Store> selectedTargets;
        if (query.TargetIds != null)
        {
            Require(query.TargetIds.Length <= MaxBatchQueryIds, $"Supply up to {MaxBatchQueryIds} target IDs.");
            selectedTargets = new List<Store>(query.TargetIds.Length);
            var seenTargets = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < query.TargetIds.Length; i++)
            {
                string tid = query.TargetIds[i];
                ModuleCatalog.CheckId(tid, "targetId");
                Require(seenTargets.Add(tid), "Duplicate targetId in batch query.");
                if (!targets.TryGetValue(tid, out var store))
                    throw new ArgumentException($"Unknown target '{tid}'.");
                selectedTargets.Add(store);
            }
        }
        else
        {
            selectedTargets = new List<Store>(targets.Values);
            selectedTargets.Sort((a, b) => string.CompareOrdinal(a.Last.TargetId, b.Last.TargetId));
        }

        var actorSnaps = new ActorBehaviorSnapshot[selectedActors.Count];
        for (int i = 0; i < selectedActors.Count; i++)
        {
            var actor = selectedActors[i];
            actorSnaps[i] = new ActorBehaviorSnapshot(
                actor.ActorId,
                BuildNeedLevels(actor),
                query.IncludeDecisions ? actor.Last : null);
        }

        var targetSnaps = new TargetStock[selectedTargets.Count];
        for (int i = 0; i < selectedTargets.Count; i++)
        {
            var store = selectedTargets[i];
            targetSnaps[i] = new TargetStock(
                store.Last.TargetId,
                store.Last.ResourceId,
                EffectiveTargetUnits(store.Last.TargetId, store, tick),
                store.Reserved,
                store.Last.Revision,
                store.LastReconciliation?.Revision)
            {
                Replenishment = ToReplenishmentRule(store.Replenishment),
                ReplenishmentRevision = store.LastReplenishmentChange?.Revision
            };
        }

        return new(tick, actors.Count, targets.Count, pending, actorSnaps, targetSnaps);
    }

    private NeedLevel[] BuildNeedLevels(Participant actor)
    {
        var levels = actor.Levels;
        var arr = new NeedLevel[levels.Length];
        for (int i = 0; i < levels.Length; i++)
        {
            var l = levels[i];
            arr[i] = new NeedLevel(l.NeedId, Level(l, tick))
            {
                ReconciliationRevision = l.LastReconciliation?.Revision
            };
        }
        return arr;
    }
}
