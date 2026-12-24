namespace SocietySim.Hosting;

public sealed record ExecutionPreemption(
    string SessionId,
    string EventId,
    string ActorId,
    string Executor,
    long Revision,
    long Tick,
    string Reason)
{
    public bool ReleaseSustained { get; init; }
    public int? SustainedElapsed { get; init; }
    public bool SettleDueStep { get; init; }
    public string? Disposition { get; init; }
    public int? RetryAfterTicks { get; init; }
    public string? ReasonCode { get; init; }
}

public sealed record ExecutionPreemptionResult(
    bool Applied,
    string ActorId,
    string Executor,
    long Revision,
    long Tick,
    string Place,
    SustainedActivityDecision? SustainedRelease = null,
    LifeEvent? SettledStep = null,
    PendingStep? ActiveStep = null);

internal sealed record ExecutionPreemptionRecord(
    ExecutionPreemption Request,
    ExecutionPreemptionResult Result);

public sealed partial class EngineSession
{
    public ExecutionPreemptionResult PreemptExecution(ExecutionPreemption request)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var beh = Decisions;
        if (!beh.HasPreemptionEvent(request.EventId))
        {
            if (NetworkInTransit(request.ActorId))
                throw new ArgumentException("In-transit participant cannot preempt local execution.");
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Execution preemption predates existing settlement network history.");
        }
        var res = beh.PreemptExecution(request, executionSession, identities!, memory, out bool replayed);
        if (replayed) return res;
        return RecordMutation(res, request.Tick, "behavior", "preemptExecution",
            eventId: request.EventId,
            actorId: request.ActorId,
            siteId: res.Place,
            subjectId: request.Executor,
            referenceId: request.ReasonCode ?? res.SustainedRelease?.OccurrenceId ?? res.SettledStep?.Step?.Token);
    }
}

internal sealed partial class Behavior
{
    private const int MaxExecutionPreemptions = 4096;
    private readonly Dictionary<string, ExecutionPreemptionRecord> executionPreemptionsByEventId = new(StringComparer.Ordinal);
    private readonly List<string> executionPreemptionOrder = [];

    internal bool HasPreemptionEvent(string? eventId) =>
        eventId != null && executionPreemptionsByEventId.ContainsKey(eventId);

    internal ExecutionPreemptionResult PreemptExecution(
        ExecutionPreemption request,
        string session,
        ActorIdentities directory,
        PersonalMemory? memory,
        out bool replayed)
    {
        replayed = false;
        ArgumentNullException.ThrowIfNull(request);
        _ = World;
        CheckSession(session, request.SessionId);
        ModuleCatalog.CheckId(request.EventId, "eventId");
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        Require(request.Executor is "host" or "sim", "Expected host or sim executor.");
        Require(request.Revision > 0, "Execution revisions start at one.");
        Require(!string.IsNullOrWhiteSpace(request.Reason) && request.Reason.Length <= 256,
            "Supply a preemption reason up to 256 characters.");
        ValidateRejectionMetadata(false, request.Disposition, request.RetryAfterTicks, request.ReasonCode);
        Require(!(request.SettleDueStep && request.Executor == "host"),
            "settleDueStep applies only when returning execution to sim.");
        Require(!(request.SustainedElapsed != null && !request.ReleaseSustained),
            "sustainedElapsed requires releaseSustained.");

        var durable = request with { SessionId = "" };
        if (executionPreemptionsByEventId.TryGetValue(durable.EventId, out var prev))
        {
            Require(prev.Request == durable, "Conflicting execution preemption replay.");
            replayed = true;
            return prev.Result with { Applied = false };
        }

        Require(request.Tick == tick, "Preemption tick must match the behavior clock.");
        if (!minds.TryGetValue(request.ActorId, out var mind))
            throw new KeyNotFoundException($"Unknown actor '{request.ActorId}'.");
        Require(mind.RetiredAt == null, "Retired actor.");

        var owner = mind.Owner!;
        Require(request.Executor != owner.Executor && request.Revision - 1 == owner.Revision,
            "Expected the next execution owner and revision.");
        Require(!carrying.ContainsKey(request.ActorId), "Resolve or transfer custody first.");
        Require(!HasBorrowedAsset(request.ActorId), "Return or hand off borrowed assets before changing execution owner.");

        SustainedOccurrenceState? activeOcc = null;
        if (activeSustainedByActor.TryGetValue(request.ActorId, out activeOcc))
        {
            Require(request.ReleaseSustained, "Release sustained occupancy before changing execution owner.");
            if (activeOcc.State == "entering")
            {
                Require((request.SustainedElapsed ?? 0) == 0,
                    "Entry denial requires entering state and zero elapsed.");
            }
            else
            {
                ValidateSustainedElapsed(activeOcc, request.SustainedElapsed ?? activeOcc.ObservedElapsed);
            }
        }
        else
        {
            Require(request.SustainedElapsed == null, "Unexpected sustainedElapsed without active sustained occupancy.");
        }

        bool stepDue = owner.Executor == "host" && mind.Step != null && (mind.Waiting || tick >= mind.Due);
        if (stepDue)
        {
            Require(request.SettleDueStep, "Reconcile the due host step before returning control.");
            Require(mind.Step!.Work == null && mind.Step.Asset == null,
                "Work and borrowed-asset steps require explicit settlement receipts.");
        }
        else
        {
            Require(request.Disposition == null && request.RetryAfterTicks == null,
                "Rejection disposition applies only when settling a due host step.");
        }

        // Phase 2: Commit atomically. All validations have passed.
        SustainedActivityDecision? sustainedRelease = null;
        if (activeOcc != null)
            sustainedRelease = PreemptSustainedOccupancy(activeOcc, request.SustainedElapsed, request.ReasonCode ?? "hostPreempted", directory);

        mind = minds[request.ActorId];
        LifeEvent? settledStep = null;
        if (stepDue)
        {
            if (!mind.Waiting)
                Require(queue.Remove(Key(mind)), "Missing scheduler entry.");
            var declineReceipt = new HostResult(request.ActorId, mind.Step!.Token, false)
            {
                Disposition = request.Disposition,
                RetryAfterTicks = request.RetryAfterTicks,
                ReasonCode = request.ReasonCode
            };
            settledStep = Finish(mind, false, directory, memory, declineReceipt);
            mind = minds[request.ActorId];
        }

        bool unexecuted = request.Executor == "sim" && mind.Step != null;
        var nextOwner = new ExecutionOwner(
            request.Executor,
            request.Revision,
            lastRequest?.Batch ?? 0,
            mind.Turns,
            mind.Step?.Token,
            unexecuted);
        minds[request.ActorId] = mind with { Owner = nextOwner, LastReceipt = null };

        var storedResult = new ExecutionPreemptionResult(
            true,
            request.ActorId,
            request.Executor,
            request.Revision,
            tick,
            mind.Place,
            sustainedRelease,
            settledStep,
            mind.Step);
        RecordExecutionPreemption(new(durable, storedResult));
        return storedResult;
    }

    private void RecordExecutionPreemption(ExecutionPreemptionRecord record)
    {
        executionPreemptionsByEventId[record.Request.EventId] = record;
        executionPreemptionOrder.Add(record.Request.EventId);
        if (executionPreemptionOrder.Count > MaxExecutionPreemptions)
        {
            string oldest = executionPreemptionOrder[0];
            executionPreemptionOrder.RemoveAt(0);
            executionPreemptionsByEventId.Remove(oldest);
        }
    }

    private ExecutionPreemptionRecord[]? CaptureExecutionPreemptions() =>
        executionPreemptionsByEventId.Count == 0
            ? null
            : executionPreemptionsByEventId.Values.OrderBy(r => r.Request.EventId, StringComparer.Ordinal).ToArray();

    private void ValidateExecutionPreemptions(ExecutionPreemptionRecord[]? saved)
    {
        if (saved == null) return;
        Require(World.Execution == "mixed" && saved.Length is > 0 and <= MaxExecutionPreemptions,
            "Invalid saved execution preemptions.");
        string? prevEventId = null;
        var orderedForReplay = new List<ExecutionPreemptionRecord>(saved.Length);
        foreach (var rec in saved)
        {
            ArgumentNullException.ThrowIfNull(rec);
            var req = rec.Request ?? throw new ArgumentException("Missing preemption request.");
            var res = rec.Result ?? throw new ArgumentException("Missing preemption result.");
            ModuleCatalog.CheckId(req.EventId, "eventId");
            ModuleCatalog.CheckId(req.ActorId, "actorId");
            Require(prevEventId == null || string.CompareOrdinal(prevEventId, req.EventId) < 0,
                "Unordered or duplicate saved execution preemption.");
            prevEventId = req.EventId;
            Require(req.SessionId == "" && req.Executor is "host" or "sim" &&
                req.Revision > 0 && req.Revision % 2 == (req.Executor == "host" ? 1 : 0) &&
                req.Tick >= 0 && req.Tick <= tick &&
                !string.IsNullOrWhiteSpace(req.Reason) && req.Reason.Length <= 256 &&
                !(req.SettleDueStep && req.Executor == "host") &&
                !(req.SustainedElapsed != null && !req.ReleaseSustained) &&
                minds.TryGetValue(req.ActorId, out var ownerMind) &&
                req.Revision <= ownerMind.Owner!.Revision,
                "Invalid saved execution preemption request.");
            ValidateRejectionMetadata(false, req.Disposition, req.RetryAfterTicks, req.ReasonCode);
            Require(res.Applied && res.ActorId == req.ActorId && res.Executor == req.Executor &&
                res.Revision == req.Revision && res.Tick == req.Tick && sites.ContainsKey(res.Place) &&
                !(res.ActiveStep != null && res.SettledStep != null) &&
                !(res.ActiveStep != null && res.SustainedRelease != null) &&
                !(res.SettledStep != null && res.SustainedRelease != null) &&
                !(req.SettleDueStep && res.Executor == "host") &&
                (res.SettledStep == null
                    ? (req.Disposition == null && req.RetryAfterTicks == null)
                    : (req.SettleDueStep &&
                       res.SettledStep.Step != null &&
                       res.SettledStep.ActorId == req.ActorId &&
                       res.SettledStep.Tick == req.Tick &&
                       sites.ContainsKey(res.SettledStep.SiteId) &&
                       (res.SettledStep.Step.ActionId == null
                           ? res.SettledStep.Kind == "blocked"
                           : res.SettledStep.Kind == "declined"))),
                "Invalid saved execution preemption result.");
            if (res.SettledStep?.Step is { } settledStep)
                ValidatePreemptionStep(settledStep, res.SettledStep.SiteId, req.Tick, isSettled: true);
            if (res.ActiveStep is { } activeStep)
                ValidatePreemptionStep(activeStep, res.Place, req.Tick, isSettled: false);
            if (res.SustainedRelease is { } rel)
            {
                Require(req.ReleaseSustained && rel.ActorId == req.ActorId && rel.Tick == req.Tick &&
                    ModuleCatalog.ValidId(rel.OccurrenceId) && ModuleCatalog.ValidId(rel.ActivityId) &&
                    sites.ContainsKey(rel.SiteId) && rel.State is "denied" or "released" &&
                    rel.StartedAt >= 0 && rel.StartedAt <= rel.Tick &&
                    rel.ObservedElapsed >= 0 && rel.ObservedElapsed <= rel.Tick - rel.StartedAt &&
                    rel.CreditedIntervals >= 0 &&
                    (rel.State == "denied"
                        ? (req.SustainedElapsed ?? 0) == 0 && rel.ObservedElapsed == 0 && rel.CreditedIntervals == 0
                        : (req.SustainedElapsed == null || req.SustainedElapsed.Value == rel.ObservedElapsed)),
                    "Invalid saved sustained preemption release.");
            }
            else
            {
                Require(req.SustainedElapsed == null, "Unexpected saved sustainedElapsed without sustained release.");
            }
            Require(executionPreemptionsByEventId.TryAdd(req.EventId, rec), "Duplicate saved execution preemption.");
            orderedForReplay.Add(rec);
        }
        orderedForReplay.Sort(static (a, b) =>
        {
            int cmp = a.Request.Tick.CompareTo(b.Request.Tick);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.Request.EventId, b.Request.EventId);
        });
        foreach (var rec in orderedForReplay)
            executionPreemptionOrder.Add(rec.Request.EventId);
    }

    private void ValidatePreemptionStep(PendingStep step, string siteId, long reqTick, bool isSettled)
    {
        Require(step.Work == null && step.Asset == null &&
            step.Token is { Length: 64 } && step.Token.All(Uri.IsHexDigit) &&
            step.DueTick is >= 0 and <= MaxTick && (!isSettled || step.DueTick <= reqTick),
            "Invalid saved execution preemption step.");
        if (step.ActionId != null)
        {
            Require(sites.ContainsKey(step.Destination) && step.Destination == siteId &&
                step.Purpose is "act" or "test" &&
                actions.ContainsKey(step.ActionId) && step.TargetId != null &&
                targets.ContainsKey(step.TargetId),
                "Unknown execution preemption step action or target.");
        }
        else
        {
            Require(sites.ContainsKey(step.Destination) &&
                step.Purpose is "seek" or "return" or "explore" or "discretionary" or "shelter",
                "Unknown execution preemption step destination.");
        }
        ValidateStepAttribution(step);
    }
}
