namespace SocietySim.Hosting;

public sealed record ShortageOrder(
    string TicketId,
    string OrderId,
    string SubjectId,
    int Quantity,
    string Condition,
    string ProcedureId,
    int Version,
    string Final,
    string Destination,
    string Authority,
    long Deadline,
    int Importance = 50,
    string? Source = null,
    string? RequiredCapability = null,
    string? RequiredKnowledge = null,
    bool RequirePaidWork = false,
    string? ShortageTargetId = null,
    int? ShortageThreshold = null,
    string? CommerceReference = null,
    long? ClaimTimeout = null)
{
    public DeliveryEndpoint[]? Endpoints { get; init; }

    public bool Equals(ShortageOrder? other) =>
        other is not null &&
        TicketId == other.TicketId &&
        OrderId == other.OrderId &&
        SubjectId == other.SubjectId &&
        Quantity == other.Quantity &&
        Condition == other.Condition &&
        ProcedureId == other.ProcedureId &&
        Version == other.Version &&
        Final == other.Final &&
        Destination == other.Destination &&
        Authority == other.Authority &&
        Deadline == other.Deadline &&
        Importance == other.Importance &&
        Source == other.Source &&
        RequiredCapability == other.RequiredCapability &&
        RequiredKnowledge == other.RequiredKnowledge &&
        RequirePaidWork == other.RequirePaidWork &&
        ShortageTargetId == other.ShortageTargetId &&
        ShortageThreshold == other.ShortageThreshold &&
        CommerceReference == other.CommerceReference &&
        ClaimTimeout == other.ClaimTimeout &&
        (Endpoints == null ? other.Endpoints == null : other.Endpoints != null && Endpoints.SequenceEqual(other.Endpoints));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(TicketId, StringComparer.Ordinal);
        hash.Add(OrderId, StringComparer.Ordinal);
        hash.Add(SubjectId, StringComparer.Ordinal);
        hash.Add(Quantity);
        hash.Add(Condition, StringComparer.Ordinal);
        hash.Add(ProcedureId, StringComparer.Ordinal);
        hash.Add(Version);
        hash.Add(Final, StringComparer.Ordinal);
        hash.Add(Destination, StringComparer.Ordinal);
        hash.Add(Authority, StringComparer.Ordinal);
        hash.Add(Deadline);
        hash.Add(Importance);
        hash.Add(Source, StringComparer.Ordinal);
        hash.Add(RequiredCapability, StringComparer.Ordinal);
        hash.Add(RequiredKnowledge, StringComparer.Ordinal);
        hash.Add(RequirePaidWork);
        hash.Add(ShortageTargetId, StringComparer.Ordinal);
        hash.Add(ShortageThreshold);
        hash.Add(CommerceReference, StringComparer.Ordinal);
        hash.Add(ClaimTimeout);
        if (Endpoints != null) foreach (var ep in Endpoints) hash.Add(ep);
        return hash.ToHashCode();
    }
}

public sealed record ShortageClaim(string TicketId, string ActorId, string Authority, long ClaimRevision, long Tick);

public sealed record ShortageRelease(
    string TicketId,
    string ActorId,
    string Authority,
    long ClaimRevision,
    long Tick,
    string Reason,
    string? SiteId = null,
    long? DepositRevision = null,
    string? ReclaimedBy = null);

public sealed record ShortageCancel(
    string TicketId,
    string Authority,
    long Tick,
    string Reason,
    string? SiteId = null,
    long? DepositRevision = null,
    string? ReclaimedBy = null);

public sealed record ShortageQuery(string? TicketId = null, string? Status = null);

public sealed record ShortageTicketView(
    ShortageOrder Order,
    string Status,
    long ClaimRevision,
    string? Claimant,
    long? ClaimedAt,
    long? ClaimExpiresAt,
    string? LastReleaseReason,
    string Condition,
    int Completed,
    string? Blocker)
{
    public DeliveryEndpoint[]? Endpoints { get; init; }
    public long? EndpointRevision { get; init; }
    public long? EffectiveDeadline { get; init; }
    public string? DeliveredSiteId { get; init; }
}

public sealed record ShortageStatusView(ShortageTicketView[] Tickets);

internal sealed record ShortageTicketState(
    ShortageOrder Order,
    string Status,
    long ClaimRevision = 0,
    string? Claimant = null,
    long? ClaimedAt = null,
    long? ClaimExpiresAt = null,
    long BatchAssignment = 0,
    ShortageClaim? LastClaim = null,
    ShortageRelease? LastRelease = null,
    ShortageCancel? LastCancel = null,
    string? LastReleaseReason = null,
    string? LastTimeoutActor = null,
    long? LastTimeoutTick = null)
{
    public long? EndpointRevision { get; init; }
    public DeliveryEndpoint[]? Endpoints { get; init; }
    public long? EndpointDeadline { get; init; }
    public OrderEndpointsUpdate? LastEndpointUpdate { get; init; }
}

public sealed partial class EngineSession
{
    public bool PostShortageOrder(ShortageOrder input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation();
        ModuleCatalog.CheckId(input.TicketId, "ticketId");
        var decisions = Decisions;
        if (behavior != null && behavior.Now < NetworkTick)
            throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        if (input.CommerceReference != null && !decisions.HasShortageTicket(input.TicketId))
        {
            ModuleCatalog.CheckId(input.CommerceReference, "commerceReference");
            bool validCommerce = commerce?.HasOpenShortage(input.CommerceReference) == true ||
                markets?.HasShortageSignal(input.CommerceReference) == true;
            if (!validCommerce)
                throw new ArgumentException("Unknown or inactive commerce/market shortage reference.");
        }
        return RecordApplied(decisions.PostShortageOrder(input), CurrentMaxTick(), "behavior", "postShortageOrder",
            siteId: input.Destination, subjectId: input.SubjectId, referenceId: input.TicketId, amount: input.Quantity);
    }

    public bool ClaimShortageOrder(ShortageClaim input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        if (ScheduledActors(workday?.Capture().Setup ?? image.Workday?.Setup).Contains(input.ActorId))
            throw new ArgumentException("The workday owns this actor.");
        if (Departed(input.ActorId))
            throw new ArgumentException("Departed participant cannot claim local work orders.");
        if (!CanWorkLifecycle(input.ActorId))
            throw new ArgumentException("Actor lacks work eligibility in current lifecycle stage.");
        if (NetworkInTransit(input.ActorId))
            throw new ArgumentException("In-transit participant cannot claim local work orders.");
        if (input.Tick < NetworkTick)
            throw new ArgumentException("Shortage claim predates existing settlement network history.");
        return RecordApplied(Decisions.ClaimShortageOrder(input, identities!), input.Tick, "behavior", "claimShortageOrder",
            actorId: input.ActorId, referenceId: input.TicketId);
    }

    public bool ReleaseShortageOrder(ShortageRelease input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        if (NetworkInTransit(input.ActorId) || (input.ReclaimedBy != null && NetworkInTransit(input.ReclaimedBy)))
            throw new ArgumentException("In-transit participant cannot release local work orders.");
        if (input.Tick < NetworkTick)
            throw new ArgumentException("Shortage release predates existing settlement network history.");
        return RecordApplied(Decisions.ReleaseShortageOrder(input), input.Tick, "behavior", "releaseShortageOrder",
            actorId: input.ActorId, otherActorId: input.ReclaimedBy, siteId: input.SiteId, referenceId: input.TicketId);
    }

    public bool CancelShortageOrder(ShortageCancel input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (input.ReclaimedBy != null && NetworkInTransit(input.ReclaimedBy))
            throw new ArgumentException("In-transit participant cannot reclaim local shortage custody.");
        if (input.Tick < NetworkTick)
            throw new ArgumentException("Shortage cancellation predates existing settlement network history.");
        return RecordApplied(Decisions.CancelShortageOrder(input), input.Tick, "behavior", "cancelShortageOrder",
            otherActorId: input.ReclaimedBy, siteId: input.SiteId, referenceId: input.TicketId);
    }

    public ShortageStatusView ShortageStatus(ShortageQuery? query = null) =>
        Decisions.ShortageStatus(query ?? new(), identities!);
}

internal sealed partial class Behavior
{
    internal Func<string, bool>? WorkdayOwned { get; set; }
    internal Func<string, bool>? ActorDeparted { get; set; }
    /// <summary>The tick at which an actor died or left for good.</summary>
    internal Func<string, long?>? ActorEnded { get; set; }
    internal Func<string, bool>? ActorCanWork { get; set; }
    internal Action<long, string, string?, string?, string?>? ShortageDelta { get; set; }

    private readonly Dictionary<string, ShortageTicketState> shortages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> shortagesByOrderId = new(StringComparer.Ordinal);
    private readonly HashSet<string> shortageOrderIds = new(StringComparer.Ordinal);
    internal int ReservedBatchSlots => batches.Count + shortages.Values.Count(s => !batches.ContainsKey(s.Order.OrderId));

    internal bool HasShortageTicket(string ticketId) => shortages.ContainsKey(ticketId);

    internal bool HasShortageHistory(string actor) =>
        shortages.Values.Any(st => st.Claimant == actor || st.LastClaim?.ActorId == actor ||
            st.LastRelease?.ActorId == actor ||
            (batches.TryGetValue(st.Order.OrderId, out var b) && b.Holder == actor));

    private static bool MatchesShortageOrder(WorkOrder w, ShortageOrder s) =>
        w.OrderId == s.OrderId &&
        w.SubjectId == s.SubjectId &&
        w.Quantity == s.Quantity &&
        w.Condition == s.Condition &&
        w.ProcedureId == s.ProcedureId &&
        w.Version == s.Version &&
        w.Final == s.Final &&
        w.Destination == s.Destination &&
        w.Authority == s.Authority &&
        w.Deadline == s.Deadline &&
        w.Importance == s.Importance &&
        w.Source == s.Source &&
        (w.Endpoints == null ? s.Endpoints == null : s.Endpoints != null && w.Endpoints.SequenceEqual(s.Endpoints));

    private string CurrentShortageCondition(ShortageTicketState st) =>
        batches.TryGetValue(st.Order.OrderId, out var b) ? b.Condition : st.Order.Condition;

    private void ValidateShortageOrder(ShortageOrder input, bool allowDetached = false)
    {
        ModuleCatalog.CheckId(input.TicketId, "ticketId");
        ModuleCatalog.CheckId(input.OrderId, "orderId");
        ModuleCatalog.CheckId(input.SubjectId, "subjectId");
        ModuleCatalog.CheckId(input.Condition, "condition");
        ModuleCatalog.CheckId(input.ProcedureId, "procedureId");
        ModuleCatalog.CheckId(input.Final, "final");
        ModuleCatalog.CheckId(input.Destination, "destination");
        ModuleCatalog.CheckId(input.Authority, "authority");
        if (input.Source != null) ModuleCatalog.CheckId(input.Source, "source");
        if (input.RequiredCapability != null) ModuleCatalog.CheckId(input.RequiredCapability, "capability");
        if (input.RequiredKnowledge != null) ModuleCatalog.CheckId(input.RequiredKnowledge, "knowledge");
        if (input.CommerceReference != null) ModuleCatalog.CheckId(input.CommerceReference, "commerceReference");
        Require(input.Quantity is > 0 and <= 10000 && input.Importance is >= 1 and <= 100 &&
            input.Deadline is > 0 and <= MaxTick && input.Condition != input.Final &&
            (input.ClaimTimeout == null || input.ClaimTimeout is > 0 and <= MaxTick),
            "Invalid shortage order limits.");
        Require(sites.ContainsKey(input.Destination) && procedures.ContainsKey((input.ProcedureId, input.Version)),
            "Unknown shortage destination or procedure.");
        if (input.Endpoints != null) NormalizeDeliveryEndpoints(input.Endpoints, allowRetired: allowDetached);
        Require((input.ShortageTargetId == null) == (input.ShortageThreshold == null),
            "Supply both shortageTargetId and shortageThreshold or omit both.");
        if (input.ShortageTargetId is string targetId)
        {
            ModuleCatalog.CheckId(targetId, "shortageTargetId");
            if (!targets.TryGetValue(targetId, out var store) || (!allowDetached && detached.Contains(targetId)))
                throw new ArgumentException("Unknown or detached shortage target.");
            int maxCap = resources[store.Last.ResourceId].Capacity;
            Require(input.ShortageThreshold!.Value >= 1 && input.ShortageThreshold.Value <= maxCap,
                "Invalid shortage threshold.");
        }
    }

    internal bool PostShortageOrder(ShortageOrder input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.TicketId, "ticketId");
        if (shortages.TryGetValue(input.TicketId, out var prior))
        {
            Require(prior.Order == input, "Conflicting shortage ticket.");
            return false;
        }
        ValidateShortageOrder(input);
        var stored = input.Endpoints == null
            ? input
            : input with { Endpoints = NormalizeDeliveryEndpoints(input.Endpoints, allowRetired: false) };
        Require(stored.Deadline > tick && (stored.Endpoints != null || !retiredSites.Contains(stored.Destination)),
            "Expired shortage order or retired destination.");
        Require(!batches.ContainsKey(stored.OrderId) && !shortageOrderIds.Contains(stored.OrderId) &&
            !subjects.Contains(stored.SubjectId),
            "Duplicate shortage order or subject.");
        Require(!keptCompletionOrders.Contains(stored.OrderId),"Order ID belongs to finished work that granted skill.");
        if (RuntimeRetainSettledOrders is int retainOrders && retainOrders < MaxOrders)
        {
            int trigger = Math.Min(MaxOrders, Math.Max(retainOrders * 2, retainOrders + 64));
            if (shortages.Count >= MaxOrders) PruneSettledWorkSlots(retainOrders, requireShortageSlot: true);
            if (ReservedBatchSlots >= trigger) PruneSettledWorkSlots(retainOrders, requireShortageSlot: false);
        }
        // Every ticket has its own slot, so this covers the tickets as well.
        OrderLimit.Require(ReservedBatchSlots, null, RuntimeRetainSettledOrders);
        subjects.Add(stored.SubjectId);

        string initialStatus = "open";
        if (stored.ShortageTargetId is string tid &&
            EffectiveTargetUnits(tid, targets[tid], tick) - targets[tid].Reserved >= stored.ShortageThreshold!.Value)
        {
            initialStatus = "waiting";
        }
        var created = new ShortageTicketState(stored, initialStatus);
        shortages.Add(stored.TicketId, created);
        shortagesByOrderId.Add(stored.OrderId, stored.TicketId);
        shortageOrderIds.Add(stored.OrderId);
        if (initialStatus == "open") WakeEligibleShortageWorkers(created);
        return true;
    }

    private bool EligibleForShortage(Mind m, ActorIdentity? identity, ShortageTicketState st, string condition)
    {
        string actorId = m.Profile.ActorId;
        if (identity == null || m.RetiredAt != null || !HostExecutes(m)) return false;
        if (WorkdayOwned?.Invoke(actorId) == true || ActorDeparted?.Invoke(actorId) == true ||
            ActorCanWork?.Invoke(actorId) == false || NetworkTransit?.Invoke(actorId) == true)
            return false;
        var o = st.Order;
        if (batches.TryGetValue(o.OrderId, out var pb) &&
            (pb.ConditionTerminal == true || (pb.ConditionExpiresAt is long pe && tick >= pe)))
            return false;
        if (batches.TryGetValue(o.OrderId, out var cb) && cb.Deposit == null &&
            cb.PickupSiteId is string custodySite &&
            (retiredSites.Contains(custodySite) || m.Place != custodySite))
            return false;
        if (o.RequirePaidWork && !identity.Capabilities.Contains("paidWork")) return false;
        if (o.RequiredCapability != null && !identity.Tags.Contains(o.RequiredCapability)) return false;
        if (o.RequiredKnowledge != null && !identity.Tags.Contains(o.RequiredKnowledge)) return false;
        if (condition == o.Final) return true;
        var ops = procedures[(o.ProcedureId, o.Version)].Operations;
        if (pb?.OperationProgress is { View.State: "paused" or "ready" } prog)
        {
            var resOp = ops.First(op => op.Id == prog.View.OperationId);
            return (resOp.Capability == null || identity.Tags.Contains(resOp.Capability)) &&
                   (resOp.Knowledge == null || identity.Tags.Contains(resOp.Knowledge));
        }
        return ops.Any(op => op.Input == condition &&
            (op.Capability == null || identity.Tags.Contains(op.Capability)) &&
            (op.Knowledge == null || identity.Tags.Contains(op.Knowledge)));
    }

    private bool IsUntouchedShortageBatch(BatchState b, ShortageOrder o, Mind claimantMind) =>
        b.Completed == 0 && b.Deposit == null && b.Transfer == null &&
        b.OperationProgress == null && b.CheckpointHistory == null &&
        b.Condition == o.Condition && (b.Last == null || b.Last.Kind is "refused" or "cancelled") &&
        claimantMind.Step == null && !claimantMind.Waiting;

    internal bool ClaimShortageOrder(ShortageClaim claim, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ModuleCatalog.CheckId(claim.TicketId, "ticketId");
        ModuleCatalog.CheckId(claim.ActorId, "actorId");
        ModuleCatalog.CheckId(claim.Authority, "authority");
        var st = shortages[claim.TicketId];
        if (st.LastClaim == claim) return false;
        if (claim.Tick != tick) throw new ArgumentException("Shortage claim tick must match the behavior clock.");
        if (shortages.Values.Any(x => x.Order.TicketId != claim.TicketId && x.LastClaim == claim))
            throw new InvalidOperationException("Conflicting claim token.");
        Require(st.Status == "open" && claim.Authority == st.Order.Authority &&
            claim.ClaimRevision > 0 && claim.ClaimRevision - 1 == st.ClaimRevision &&
            tick < EffectiveShortageDeadline(st) && !AllEndpointsRetired(ActiveShortageEndpoints(st)),
            "Shortage ticket is not claimable at this revision or tick.");
        var m = FreeHolder(claim.ActorId);
        var identity = ids.Resolve(new(ActorId: claim.ActorId));
        string condition = CurrentShortageCondition(st);
        Require(EligibleForShortage(m, identity, st, condition),
            "Actor lacks eligibility or qualification for this shortage ticket.");
        ApplyShortageClaim(st, claim.ActorId, claim.ClaimRevision, claim);
        WakeHolder(claim.ActorId);
        return true;
    }

    private (string? Actor, long? Tick) KeepActiveTimeout(ShortageTicketState st, string? clearActor = null) =>
        st.LastTimeoutActor is { } prevActor && st.LastTimeoutTick is long lt &&
        prevActor != clearActor && tick < lt + Math.Max(1L, st.Order.ClaimTimeout ?? 1L)
            ? (prevActor, lt)
            : (null, null);

    /// <summary>The order as it is once this actor has taken the ticket.</summary>
    private BatchState Claimed(ShortageTicketState st, string actorId)
    {
        var o = st.Order;
        if (batches.TryGetValue(o.OrderId, out var existing))
            return existing with { Holder = actorId, Unclaimed = null, Pickup = null, PickupSiteId = null };
        var wo = new WorkOrder(o.OrderId, actorId, o.SubjectId, o.Quantity, o.Condition, o.ProcedureId,
            o.Version, o.Final, o.Destination, o.Authority, o.Deadline, o.Importance, o.Source)
        {
            Endpoints = CopyEndpoints(o.Endpoints)
        };
        return new(wo, actorId, o.Condition)
        {
            ShortageTicketId = o.TicketId,
            EndpointRevision = st.EndpointRevision,
            Endpoints = CopyEndpoints(st.Endpoints),
            EndpointDeadline = st.EndpointDeadline,
            LastEndpointUpdate = st.LastEndpointUpdate
        };
    }

    // How long the work takes at least, wherever they do it. If somebody has begun with it, that isn't known here.
    private long LeastWork(BatchState b)
    {
        if (b.OperationProgress != null || b.Condition == b.Order.Final) return 0;
        var key = (b.Order.ProcedureId, b.Order.Version, b.Order.Final);
        if (!leastWork.TryGetValue(key, out var from))
        {
            // From the finished thing backwards.
            from = new(StringComparer.Ordinal) { [b.Order.Final] = 0 };
            var rules = procedures[(b.Order.ProcedureId, b.Order.Version)].Operations;
            for (bool changed = true; changed;)
            {
                changed = false;
                foreach (var r in rules)
                    if (from.TryGetValue(r.Output, out long rest) && rest + r.Duration < from.GetValueOrDefault(r.Input, long.MaxValue)) { from[r.Input] = rest + r.Duration; changed = true; }
            }
            leastWork.Add(key, from);
        }
        return from.GetValueOrDefault(b.Condition);
    }
    private readonly Dictionary<(string, int, string), Dictionary<string, long>> leastWork = [];

    // Once they have the ticket, they'll hear that it's ready to be picked up.
    private BatchState OnceTheirs(ShortageTicketState st, string who)
    {
        var b = Claimed(st, who);
        return b.Deposit is { } d && reports.TryGetValue((who, d.SiteId), out var there)
            ? b with { Pickup = new(d.OrderId, who, d.SubjectId, d.Quantity, b.Condition, d.SiteId, d.Source, b.Assignment, d.Revision, 1, tick, there.Revision, "ready") } : b;
    }

    // In danger they only take a ticket that they would go through with. If they don't know yet how to do it, the danger counts on the way to
    // where it has to be picked up and from there to where it's delivered.
    private bool DaresShortage(Mind mind, ActorIdentity identity, ShortageTicketState st, Dictionary<string, Sighting> known, List<Route> routes, long hereHazardScore, LevelState[]? initialLevels = null)
    {
        long worth = ShortageOrderScore(mind, identity, st);
        string who = identity.ActorId;
        var b = OnceTheirs(st, who);
        if (FindWork(mind, b, identity, known, routes, out string blocker, dares: way => HazardAllows(way, worth, hereHazardScore), initialLevels: initialLevels) != null) return true;
        if (blocker == "danger") return false;
        var onward = routes;
        if (b.Deposit?.SiteId is string pickup)
        {
            if (!HazardAllows(pickup, worth, known, hereHazardScore, routes, who)) return false;
            onward = Routes(pickup, known, who);
        }
        return ActiveShortageEndpoints(st).Any(ep => !retiredSites.Contains(ep.SiteId) && HazardAllows(ep.SiteId, worth, known, hereHazardScore, onward, who));
    }

    private void ApplyShortageClaim(ShortageTicketState st, string actorId, long nextClaimRev, ShortageClaim? claim)
    {
        var o = st.Order;
        if (batches.TryGetValue(o.OrderId, out var existing))
        {
            Require(existing.Unclaimed == true && existing.Assignment == st.BatchAssignment,
                "Inconsistent unclaimed shortage batch.");
            batches[o.OrderId] = Claimed(st, actorId);
            TransferDepositedCapacityClaim(o.OrderId, actorId, existing.Assignment);
        }
        else
        {
            if (RuntimeRetainSettledOrders is int retainOrders && retainOrders < MaxOrders && batches.Count >= MaxOrders)
                PruneSettledWorkSlots(retainOrders, requireShortageSlot: false);
            OrderLimit.Require(batches.Count, null, RuntimeRetainSettledOrders);
            batches.Add(o.OrderId, Claimed(st, actorId));
        }
        carrying.Add(actorId, o.OrderId);
        long effDeadline = EffectiveShortageDeadline(st);
        long? expires = o.ClaimTimeout is long timeout && (existing == null || (existing.OperationProgress == null && existing.CheckpointHistory == null))
            ? Math.Min(effDeadline, tick + timeout) : null;
        var (toActor, toTick) = KeepActiveTimeout(st, claim != null ? actorId : null);
        shortages[o.TicketId] = st with
        {
            Status = "claimed",
            ClaimRevision = nextClaimRev,
            Claimant = actorId,
            ClaimedAt = tick,
            ClaimExpiresAt = expires,
            LastClaim = claim,
            LastRelease = null,
            LastReleaseReason = null,
            LastTimeoutActor = toActor,
            LastTimeoutTick = toTick
        };
    }

    internal bool ReleaseShortageOrder(ShortageRelease rel)
    {
        ArgumentNullException.ThrowIfNull(rel);
        ModuleCatalog.CheckId(rel.TicketId, "ticketId");
        ModuleCatalog.CheckId(rel.ActorId, "actorId");
        ModuleCatalog.CheckId(rel.Authority, "authority");
        if (string.IsNullOrWhiteSpace(rel.Reason) || rel.Reason.Length > 256)
            throw new ArgumentException("Supply a release reason up to 256 characters.");
        if (rel.SiteId != null) ModuleCatalog.CheckId(rel.SiteId, "siteId");
        if (rel.ReclaimedBy != null) ModuleCatalog.CheckId(rel.ReclaimedBy, "reclaimedBy");

        var st = shortages[rel.TicketId];
        if (st.LastRelease == rel) return false;
        if (rel.Tick != tick) throw new ArgumentException("Shortage release tick must match the behavior clock.");
        var b = batches[st.Order.OrderId];
        var m = minds[rel.ActorId];
        Require(st.Status == "claimed" && st.Claimant == rel.ActorId && b.Holder == rel.ActorId &&
            carrying.GetValueOrDefault(rel.ActorId) == st.Order.OrderId &&
            rel.Authority == st.Order.Authority &&
            rel.ClaimRevision > 0 && rel.ClaimRevision - 1 == st.ClaimRevision &&
            (b.Deposit != null ? m.Step?.Work == null : m.Step == null) && !m.Waiting && m.BusyAt != tick,
            "Invalid, stale, or busy shortage release.");

        bool hasHeldOrDeposit = ActiveClaimForOrder(b.Order.OrderId) != null;
        if (b.Deposit == null && hasHeldOrDeposit)
            throw new ArgumentException("Deposit or release held capacity before releasing shortage order.");

        bool clearDeposit = false;
        bool hasPartial = b.Completed > 0 || b.Condition != st.Order.Condition || b.Transfer != null ||
            b.OperationProgress != null || b.CheckpointHistory != null;
        if (b.Deposit is { } dep)
        {
            Require(rel.SiteId == dep.SiteId && rel.DepositRevision == b.DepositRevision &&
                (rel.ReclaimedBy == null || rel.ReclaimedBy == dep.Source),
                "Unconfirmed stationary shortage release.");
            clearDeposit = rel.ReclaimedBy != null;
        }
        else
        {
            Require(rel.DepositRevision == null && rel.ReclaimedBy == null &&
                (hasPartial ? rel.SiteId == m.Place : rel.SiteId == null || rel.SiteId == m.Place),
                "Confirm the current site when releasing partial custody.");
        }

        carrying.Remove(rel.ActorId);
        long nextAssign = checked(b.Assignment + 1);
        bool expired = tick >= EffectiveShortageDeadline(st) || AllEndpointsRetired(ActiveShortageEndpoints(st));
        bool keepDeposit = b.Deposit != null && !clearDeposit;
        string? pickupSite = !keepDeposit && hasPartial ? rel.SiteId : null;
        var nextProg = b.OperationProgress is { } opProg
            ? opProg with { View = opProg.View with { Assignment = nextAssign } }
            : null;
        batches[b.Order.OrderId] = b with
        {
            Unclaimed = true,
            Assignment = nextAssign,
            Transfer = null,
            Deposit = clearDeposit ? null : b.Deposit,
            Pickup = null,
            PickupSiteId = pickupSite,
            OperationProgress = nextProg
        };
        if (b.Deposit != null)
        {
            if (clearDeposit) ReleaseOrderCapacityClaim(b.Order.OrderId);
            else TransferDepositedCapacityClaim(b.Order.OrderId, null, nextAssign);
        }
        if (m.HelpConcerns != null) minds[rel.ActorId] = CheckRelief(m);
        var (toActor, toTick) = expired ? (null, null) : KeepActiveTimeout(st);
        var nextState = st with
        {
            Status = expired ? "expired" : "open",
            ClaimRevision = rel.ClaimRevision,
            Claimant = null,
            ClaimedAt = null,
            ClaimExpiresAt = null,
            BatchAssignment = nextAssign,
            LastClaim = null,
            LastRelease = rel,
            LastReleaseReason = rel.Reason,
            LastTimeoutActor = toActor,
            LastTimeoutTick = toTick
        };
        shortages[st.Order.TicketId] = nextState;
        if (!expired) WakeEligibleShortageWorkers(nextState);
        WakeDueAssetHoldersForOrder(b.Order.OrderId, rel.ActorId);
        return true;
    }

    internal bool CancelShortageOrder(ShortageCancel cancel)
    {
        ArgumentNullException.ThrowIfNull(cancel);
        ModuleCatalog.CheckId(cancel.TicketId, "ticketId");
        ModuleCatalog.CheckId(cancel.Authority, "authority");
        if (cancel.SiteId != null) ModuleCatalog.CheckId(cancel.SiteId, "site");
        if (cancel.ReclaimedBy != null) ModuleCatalog.CheckId(cancel.ReclaimedBy, "reclaimedBy");
        if (string.IsNullOrWhiteSpace(cancel.Reason) || cancel.Reason.Length > 256)
            throw new ArgumentException("Supply a cancellation reason up to 256 characters.");

        var st = shortages[cancel.TicketId];
        if (st.LastCancel == cancel) return false;
        if (cancel.Tick != tick) throw new ArgumentException("Shortage cancellation tick must match the behavior clock.");
        Require(cancel.Authority == st.Order.Authority &&
            st.Status is "waiting" or "open" or "expired",
            "Claimed, delivered, or already cancelled shortage tickets cannot be cancelled directly.");
        if (batches.TryGetValue(st.Order.OrderId, out var releasedBatch))
        {
            if (releasedBatch.Deposit is { } dep)
            {
                Require(cancel.SiteId == dep.SiteId &&
                    cancel.DepositRevision == releasedBatch.DepositRevision &&
                    cancel.ReclaimedBy == dep.Source,
                    "Reclaim stationary custody before cancelling shortage ticket.");
                batches[st.Order.OrderId] = releasedBatch with { Deposit = null, Pickup = null, PickupSiteId = null };
                ReleaseOrderCapacityClaim(st.Order.OrderId);
            }
            else
            {
                Require(cancel.SiteId == null && cancel.DepositRevision == null && cancel.ReclaimedBy == null,
                    "Unmatched stationary custody reclaim on shortage cancellation.");
                if (releasedBatch.PickupSiteId != null)
                    batches[st.Order.OrderId] = releasedBatch with { PickupSiteId = null };
            }
        }
        else
        {
            Require(cancel.SiteId == null && cancel.DepositRevision == null && cancel.ReclaimedBy == null,
                "Unmatched stationary custody reclaim on shortage cancellation.");
        }
        shortages[st.Order.TicketId] = st with
        {
            Status = "cancelled",
            Claimant = null,
            ClaimedAt = null,
            ClaimExpiresAt = null,
            LastClaim = null,
            LastRelease = null,
            LastCancel = cancel,
            LastReleaseReason = cancel.Reason,
            LastTimeoutActor = null,
            LastTimeoutTick = null
        };
        return true;
    }

    internal bool EvaluateThresholdShortages()
    {
        if (shortages.Count == 0) return false;
        bool changed = false;
        foreach (var tid in shortages.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var st = shortages[tid];
            if (st.Status != "waiting" || st.Order.ShortageTargetId is not string targetId) continue;
            if (tick >= EffectiveShortageDeadline(st) || AllEndpointsRetired(ActiveShortageEndpoints(st)))
            {
                shortages[tid] = st with { Status = "expired" };
                changed = true;
                continue;
            }
            if (targets.TryGetValue(targetId, out var store))
            {
                int available = detached.Contains(targetId) ? 0 : EffectiveTargetUnits(targetId, store, tick) - store.Reserved;
                if (available < st.Order.ShortageThreshold!.Value)
                {
                    var opened = st with { Status = "open" };
                    shortages[tid] = opened;
                    ShortageDelta?.Invoke(tick, "shortageOpened", null, PreferredEndpointSite(ActiveShortageEndpoints(opened), opened.Order.Destination), tid);
                    WakeEligibleShortageWorkers(opened);
                    changed = true;
                }
            }
        }
        return changed;
    }

    internal bool RefreshShortagePool(ActorIdentities directory)
    {
        if (shortages.Count == 0) return false;
        bool changed = EvaluateThresholdShortages();
        foreach (var tid in shortages.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var st = shortages[tid];
            if (st.Status == "open" && (tick >= EffectiveShortageDeadline(st) || AllEndpointsRetired(ActiveShortageEndpoints(st))))
            {
                shortages[tid] = st with { Status = "expired" };
                ShortageDelta?.Invoke(tick, "shortageExpired", null, PreferredEndpointSite(ActiveShortageEndpoints(st), st.Order.Destination), tid);
                changed = true;
                continue;
            }
            if (st.Status != "claimed" || st.Claimant is not string claimant) continue;
            var b = batches[st.Order.OrderId];
            var cm = minds[claimant];
            if (!IsUntouchedShortageBatch(b, st.Order, cm)) continue;

            bool expiredDeadline = tick >= EffectiveShortageDeadline(st) || AllEndpointsRetired(ActiveShortageEndpoints(st));
            bool timedOut = st.ClaimExpiresAt is long exp && tick >= exp;
            var identity = directory.Resolve(new(ActorId: claimant));
            bool ineligible = !EligibleForShortage(cm, identity, st, b.Condition);
            if (!expiredDeadline && !timedOut && !ineligible) continue;

            string reason = expiredDeadline ? "expired" : timedOut ? "timeout" : "revoked";
            carrying.Remove(claimant);
            long nextAssign = checked(b.Assignment + 1);
            batches[b.Order.OrderId] = b with { Unclaimed = true, Assignment = nextAssign, Transfer = null, Pickup = null };
            if (cm.HelpConcerns != null) { cm = CheckRelief(cm, directory); minds[claimant] = cm; }
            var (toActor, toTick) = expiredDeadline ? (null, null)
                : timedOut ? (claimant, (long?)tick)
                : KeepActiveTimeout(st);
            var nextState = st with
            {
                Status = expiredDeadline ? "expired" : "open",
                ClaimRevision = checked(st.ClaimRevision + 1),
                Claimant = null,
                ClaimedAt = null,
                ClaimExpiresAt = null,
                BatchAssignment = nextAssign,
                LastClaim = null,
                LastRelease = null,
                LastReleaseReason = reason,
                LastTimeoutActor = toActor,
                LastTimeoutTick = toTick
            };
            shortages[tid] = nextState;
            ShortageDelta?.Invoke(tick, expiredDeadline ? "shortageExpired" : "shortageRequeued",
                claimant, PreferredEndpointSite(ActiveShortageEndpoints(nextState), st.Order.Destination), tid);
            WakeDueAssetHoldersForOrder(st.Order.OrderId, claimant);
            changed = true;
            if (!expiredDeadline) WakeEligibleShortageWorkers(nextState);
        }
        return changed;
    }

    private long ShortageOrderScore(Mind mind, ActorIdentity identity, ShortageTicketState st, long? baseOverride = null)
    {
        long ticketScore = baseOverride ?? st.Order.Importance * 100L;
        string actorId = mind.Profile.ActorId;
        if (ticketScore <= 0 || !HasAnyFamilyPreference(actorId)) return ticketScore;
        string cond = CurrentShortageCondition(st);
        if (cond == st.Order.Final) return ticketScore;
        var ops = procedures[(st.Order.ProcedureId, st.Order.Version)].Operations;
        int? bestFamBps = null;
        if (batches.TryGetValue(st.Order.OrderId, out var pb) &&
            pb.OperationProgress is { View.State: "paused" or "ready" } prog)
        {
            var resOp = ops.First(op => op.Id == prog.View.OperationId);
            if ((resOp.Capability == null || identity.Tags.Contains(resOp.Capability)) &&
                (resOp.Knowledge == null || identity.Tags.Contains(resOp.Knowledge)))
                bestFamBps = resOp.Family != null ? FamilyPreferenceBps(actorId, resOp.Family, tick) : 10_000;
        }
        else
        {
            foreach (var op in ops)
            {
                if (op.Input != cond) continue;
                if (op.Capability != null && !identity.Tags.Contains(op.Capability)) continue;
                if (op.Knowledge != null && !identity.Tags.Contains(op.Knowledge)) continue;
                int bps = op.Family != null ? FamilyPreferenceBps(actorId, op.Family, tick) : 10_000;
                if (bestFamBps == null || bps > bestFamBps.Value) bestFamBps = bps;
            }
        }
        return bestFamBps is int famBps && famBps != 10_000
            ? Math.Max(1L, ticketScore * famBps / 10_000L)
            : ticketScore;
    }

    private ShortageTicketState? PeekAutonomousShortage(Mind mind, ActorIdentity identity, long minScore,
        Dictionary<string, Sighting>? known = null, bool hazardActive = false, long hereHazardScore = 0,
        List<Route>? routes = null, Appointment? lunch = null, LevelState[]? initialLevels = null)
    {
        if (shortages.Count == 0 || !HostExecutes(mind)) return null;
        string actorId = mind.Profile.ActorId;
        if (carrying.ContainsKey(actorId) || mind.RetiredAt != null || mind.Step != null || mind.BusyAt == tick)
            return null;
        if (WorkdayOwned?.Invoke(actorId) == true || ActorDeparted?.Invoke(actorId) == true ||
            NetworkTransit?.Invoke(actorId) == true || HasSustainedOccupancy(actorId))
            return null;

        bool KeepsLunch(ShortageTicketState st, long worth)
        {
            var times = new OrderTimes();
            var b = OnceTheirs(st, actorId);
            // Most tickets can be ruled out without a plan: the work alone takes too long, or together with the way to where it goes.
            long least = LeastWork(b) + (CanHurry(actorId) ? 0 : ActiveShortageEndpoints(st).Select(ep => routes!.FirstOrDefault(r => r.Place == ep.SiteId)?.Distance ?? 0).DefaultIfEmpty(0).Min());
            if (lunch!.All.Any(l => worth <= l.Value && tick + least >= l.Latest)) return true;
            return KeepsFrom(lunch, worth, mind, b, identity, FindWork(mind, b, identity, known!, routes!, out _, times: times, initialLevels: initialLevels), times, known!, routes!, initialLevels);
        }

        bool hasPref = HasAnyFamilyPreference(actorId);
        ShortageTicketState? chosen = null;
        long bestScore = -1;
        foreach (var st in shortages.Values
            .OrderByDescending(x => x.Order.Importance)
            .ThenBy(x => EffectiveShortageDeadline(x))
            .ThenBy(x => x.Order.TicketId, StringComparer.Ordinal))
        {
            if (st.Status != "open") continue;
            var activeEndpoints = ActiveShortageEndpoints(st);
            if (tick >= EffectiveShortageDeadline(st) || AllEndpointsRetired(activeEndpoints)) continue;
            long ticketScore = st.Order.Importance * 100L;
            if (!hasPref && ticketScore <= minScore) continue;
            if (st.LastTimeoutActor == actorId && st.LastTimeoutTick is long lt &&
                tick < lt + Math.Max(1L, st.Order.ClaimTimeout ?? 1L))
                continue;
            string cond = CurrentShortageCondition(st);
            if (!EligibleForShortage(mind, identity, st, cond)) continue;
            if (hazardActive && known != null && routes != null && !DaresShortage(mind, identity, st, known, routes, hereHazardScore, initialLevels)) continue;
            long effectiveScore = ShortageOrderScore(mind, identity, st, ticketScore);
            if (effectiveScore <= minScore) continue;
            // They only take it before lunch if they'd be done and back in time. Otherwise it waits like an order would.
            if (lunch != null && known != null && routes != null && effectiveScore <= lunch.Value && KeepsLunch(st, effectiveScore)) continue;
            if (!hasPref)
                return st;
            if (effectiveScore > bestScore)
            {
                bestScore = effectiveScore;
                chosen = st;
            }
        }
        return chosen;
    }

    private void TryClaimAutonomousShortage(Mind mind, ActorIdentity identity, long minScore,
        Dictionary<string, Sighting>? known = null, bool hazardActive = false, long hereHazardScore = 0,
        List<Route>? routes = null, Appointment? lunch = null, LevelState[]? initialLevels = null)
    {
        var chosen = PeekAutonomousShortage(mind, identity, minScore, known, hazardActive, hereHazardScore, routes, lunch, initialLevels);
        if (chosen == null) return;
        string actorId = mind.Profile.ActorId;
        ApplyShortageClaim(chosen, actorId, checked(chosen.ClaimRevision + 1), null);
        ShortageDelta?.Invoke(tick, "claimShortageOrder", actorId, PreferredEndpointSite(ActiveShortageEndpoints(chosen), chosen.Order.Destination), chosen.Order.TicketId);
    }

    private void WakeEligibleShortageWorkers(ShortageTicketState st)
    {
        if (st.Status != "open") return;
        string? custodySite = batches.TryGetValue(st.Order.OrderId, out var cb) && cb.Deposit == null ? cb.PickupSiteId : null;
        if (custodySite != null && retiredSites.Contains(custodySite)) return;
        foreach (var actorId in minds.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var m = minds[actorId];
            if (m.RetiredAt != null || m.Waiting) continue;
            if (!HostExecutes(m) || carrying.ContainsKey(actorId) ||
                WorkdayOwned?.Invoke(actorId) == true || ActorDeparted?.Invoke(actorId) == true ||
                ActorCanWork?.Invoke(actorId) == false || NetworkTransit?.Invoke(actorId) == true)
                continue;
            if (custodySite != null && m.Place != custodySite) continue;
            if (m.Step != null) continue;
            if (m.Due <= tick || !queue.Contains(Key(m))) continue;
            queue.Remove(Key(m));
            var updated = m with { Due = tick, Priority = Urgency(m.Profile, tick) };
            minds[actorId] = updated;
            queue.Add(Key(updated));
        }
    }

    // With stepEnds, whatever step they have open ends first.
    internal bool CanAutoRequeueShortageOnRetire(string actorId, bool stepEnds = false)
    {
        if (!carrying.TryGetValue(actorId, out var orderId)) return true;
        if (!batches.TryGetValue(orderId, out var b) || b.ShortageTicketId is not string tid) return false;
        var st = shortages[tid];
        var m = minds[actorId];
        return IsUntouchedShortageBatch(b, st.Order, stepEnds ? m with { Step = null, Waiting = false } : m);
    }

    internal void RequeueShortageOnRetire(string actorId)
    {
        if (!carrying.TryGetValue(actorId, out var orderId)) return;
        if (!batches.TryGetValue(orderId, out var b) || b.ShortageTicketId is not string tid) return;
        var st = shortages[tid];
        var m = minds[actorId];
        Require(IsUntouchedShortageBatch(b, st.Order, m),
            "Resolve partial order custody before retiring.");
        carrying.Remove(actorId);
        long nextAssign = checked(b.Assignment + 1);
        bool expired = tick >= EffectiveShortageDeadline(st) || AllEndpointsRetired(ActiveShortageEndpoints(st));
        batches[orderId] = b with { Unclaimed = true, Assignment = nextAssign, Transfer = null, Pickup = null };
        if (m.HelpConcerns != null) minds[actorId] = CheckRelief(m);
        var (toActor, toTick) = expired ? (null, null) : KeepActiveTimeout(st, actorId);
        var nextState = st with
        {
            Status = expired ? "expired" : "open",
            ClaimRevision = checked(st.ClaimRevision + 1),
            Claimant = null,
            ClaimedAt = null,
            ClaimExpiresAt = null,
            BatchAssignment = nextAssign,
            LastClaim = null,
            LastRelease = null,
            LastReleaseReason = "retired",
            LastTimeoutActor = toActor,
            LastTimeoutTick = toTick
        };
        shortages[tid] = nextState;
        ShortageDelta?.Invoke(tick, expired ? "shortageExpired" : "shortageRequeued", actorId, PreferredEndpointSite(ActiveShortageEndpoints(nextState), st.Order.Destination), tid);
        if (!expired) WakeEligibleShortageWorkers(nextState);
    }

    internal ShortageStatusView ShortageStatus(ShortageQuery query, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(query);
        IEnumerable<ShortageTicketState> rows;
        if (query.TicketId != null)
        {
            ModuleCatalog.CheckId(query.TicketId, "ticketId");
            rows = [shortages[query.TicketId]];
        }
        else
        {
            if (query.Status != null &&
                query.Status is not ("waiting" or "open" or "claimed" or "delivered" or "expired" or "cancelled" or "returned"))
                throw new ArgumentException("Unknown shortage status filter.");
            rows = shortages.Values
                .Where(x => query.Status == null || x.Status == query.Status)
                .OrderBy(x => x.Order.TicketId, StringComparer.Ordinal);
        }

        var list = new List<ShortageTicketView>();
        foreach (var st in rows)
        {
            batches.TryGetValue(st.Order.OrderId, out var b);
            string? blocker = null;
            if (st.Status == "claimed")
                blocker = OrderStatus(new(st.Order.OrderId), ids).Blocker;
            bool hasFlex = st.Order.Endpoints != null || st.EndpointRevision != null;
            list.Add(new(
                CopyShortageOrder(st.Order),
                st.Status,
                st.ClaimRevision,
                st.Claimant,
                st.ClaimedAt,
                st.ClaimExpiresAt,
                st.LastReleaseReason,
                b?.Condition ?? st.Order.Condition,
                b?.Completed ?? 0,
                blocker)
            {
                Endpoints = hasFlex ? CopyEndpoints(ActiveShortageEndpoints(st)) : null,
                EndpointRevision = EffectiveShortageEndpointRevision(st),
                EffectiveDeadline = hasFlex ? EffectiveShortageDeadline(st) : null,
                DeliveredSiteId = b?.Last?.Kind == "delivered" ? b.Last.SiteId : null
            });
        }
        return new(list.ToArray());
    }

    private void RestoreShortages(ShortageTicketState[]? saved)
    {
        if (saved == null) return;
        Require(saved.Length <= 4096, "Too many saved shortage tickets.");
        foreach (var st in saved)
        {
            ArgumentNullException.ThrowIfNull(st);
            ArgumentNullException.ThrowIfNull(st.Order);
            ValidateShortageOrder(st.Order, allowDetached: true);
            ValidateShortageEndpoints(st);
            Require(st.Status is "waiting" or "open" or "claimed" or "delivered" or "expired" or "cancelled" or "returned" &&
                st.ClaimRevision >= 0 && st.BatchAssignment >= 0 &&
                (st.ClaimExpiresAt == null || st.ClaimExpiresAt >= st.ClaimedAt && st.ClaimExpiresAt <= EffectiveShortageDeadline(st)) &&
                (st.LastTimeoutActor == null) == (st.LastTimeoutTick == null) &&
                (st.LastTimeoutActor == null || (st.Order.ClaimTimeout != null && minds.ContainsKey(st.LastTimeoutActor) && st.LastTimeoutTick is >= 0 && st.LastTimeoutTick <= tick)) &&
                shortages.TryAdd(st.Order.TicketId, st) &&
                shortagesByOrderId.TryAdd(st.Order.OrderId, st.Order.TicketId) &&
                shortageOrderIds.Add(st.Order.OrderId),
                "Invalid or duplicate saved shortage ticket.");
            if (st.Claimant is string c) Require(minds.ContainsKey(c), "Unknown saved shortage claimant.");
            if (st.LastClaim is { } lc)
                Require(lc.TicketId == st.Order.TicketId && lc.Authority == st.Order.Authority &&
                    lc.ClaimRevision == st.ClaimRevision && lc.Tick >= 0 && lc.Tick <= tick &&
                    minds.ContainsKey(lc.ActorId),
                    "Invalid saved shortage claim receipt.");
            if (st.LastRelease is { } lr)
                Require(lr.TicketId == st.Order.TicketId && lr.Authority == st.Order.Authority &&
                    lr.ClaimRevision == st.ClaimRevision && lr.Tick >= 0 && lr.Tick <= tick &&
                    !string.IsNullOrWhiteSpace(lr.Reason) && lr.Reason.Length <= 256 &&
                    minds.ContainsKey(lr.ActorId),
                    "Invalid saved shortage release receipt.");
            if (st.LastCancel is { } lx)
            {
                if (lx.SiteId != null) ModuleCatalog.CheckId(lx.SiteId, "site");
                if (lx.ReclaimedBy != null) ModuleCatalog.CheckId(lx.ReclaimedBy, "reclaimedBy");
                Require(lx.TicketId == st.Order.TicketId && lx.Authority == st.Order.Authority &&
                    st.Status == "cancelled" && lx.Tick >= 0 && lx.Tick <= tick &&
                    !string.IsNullOrWhiteSpace(lx.Reason) && lx.Reason.Length <= 256,
                    "Invalid saved shortage cancellation receipt.");
            }
        }
    }

    private void ValidateShortagesAfterBatches()
    {
        foreach (var st in shortages.Values)
        {
            bool hasBatch = batches.TryGetValue(st.Order.OrderId, out var b);
            if (hasBatch)
            {
                Require(st.ClaimRevision > 0 && b!.ShortageTicketId == st.Order.TicketId &&
                    MatchesShortageOrder(b.Order, st.Order), "Mismatched shortage batch reference.");
            }
            else
            {
                Require(subjects.Add(st.Order.SubjectId) && st.BatchAssignment == 0 &&
                    st.Status is "waiting" or "open" or "expired" or "cancelled" && st.Claimant == null,
                    "Invalid uninitialized shortage ticket.");
            }

            switch (st.Status)
            {
                case "claimed":
                    Require(hasBatch && st.ClaimRevision > 0 && b!.Unclaimed != true && b.Last?.Kind != "delivered" &&
                        b.Returned == null && st.Claimant == b.Holder &&
                        st.ClaimedAt is >= 0 && st.ClaimedAt <= tick,
                        "Invalid claimed shortage state.");
                    break;
                case "delivered":
                    Require(hasBatch && st.ClaimRevision > 0 && b!.Unclaimed != true && b.Last?.Kind == "delivered" &&
                        st.Claimant == b.Holder && st.ClaimExpiresAt == null,
                        "Invalid delivered shortage state.");
                    break;
                case "returned":
                    Require(hasBatch && st.ClaimRevision > 0 && b!.Unclaimed != true && b.Returned != null &&
                        st.Claimant == null && st.ClaimedAt == null && st.ClaimExpiresAt == null,
                        "Invalid returned shortage state.");
                    break;
                default:
                    Require(st.Claimant == null && st.ClaimedAt == null && st.ClaimExpiresAt == null &&
                        (!hasBatch || (b!.Unclaimed == true && (st.Status != "cancelled" || b.Deposit == null))),
                        "Invalid unclaimed shortage state.");
                    break;
            }
        }
    }
}
