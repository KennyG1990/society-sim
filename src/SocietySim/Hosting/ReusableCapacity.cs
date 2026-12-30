namespace SocietySim.Hosting;

public sealed record OperationCapacity(string CapacityId, int Slots = 1, bool PerUnit = false);

public sealed record CapacityReport(
    string SiteId,
    string CapacityId,
    string Source,
    long Revision,
    long Tick,
    int Slots,
    bool Access,
    string Scope = "operation",
    string? Kind = null,
    string[]? AllowedActors = null);

public sealed record CapacityClaim(
    string ClaimId,
    string Token,
    string SiteId,
    string CapacityId,
    string OrderId,
    long Assignment,
    long CapacityRevision,
    int Slots,
    string Scope,
    string State,
    long GrantedAt,
    string? Kind = null,
    string? ActorId = null,
    string? OperationId = null,
    long? DepositRevision = null,
    bool? Revoked = null);

public sealed record CapacityRelease(
    string ClaimId,
    string Token,
    string SiteId,
    string CapacityId,
    string OrderId,
    string Authority,
    long Assignment,
    long Tick,
    string EvidenceId,
    string? ActorId = null,
    long? DepositRevision = null);

public sealed record CapacityQuery(string? SiteId = null, string? CapacityId = null, string? OrderId = null);
public sealed record CapacityPoolView(CapacityReport Report, int Occupied, int Available, CapacityClaim[] Claims);
public sealed record CapacityStatusView(CapacityPoolView[] Pools);
internal sealed record ReleasedCapacityRecord(string ClaimId, CapacityRelease Receipt, long ReleasedAt);

public sealed partial class EngineSession
{
    public bool ReportCapacity(CapacityReport input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (input.Tick < NetworkTick)
            throw new ArgumentException("Capacity report predates existing settlement network history.");
        return RecordApplied(Decisions.ReportCapacity(input), input.Tick, "behavior", "reportCapacity",
            siteId: input.SiteId, subjectId: input.CapacityId, referenceId: input.Source);
    }

    public bool ReleaseCapacity(CapacityRelease input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (input.ActorId != null && NetworkInTransit(input.ActorId))
            throw new ArgumentException("In-transit participant cannot release local capacity.");
        if (input.Tick < NetworkTick)
            throw new ArgumentException("Capacity release predates existing settlement network history.");
        return RecordApplied(Decisions.ReleaseCapacity(input), input.Tick, "behavior", "releaseCapacity",
            actorId: input.ActorId, siteId: input.SiteId, subjectId: input.CapacityId, referenceId: input.ClaimId);
    }

    public CapacityStatusView CapacityStatus(CapacityQuery? query = null) =>
        Decisions.CapacityStatus(query ?? new());
}

internal sealed partial class Behavior
{
    private readonly Dictionary<(string SiteId, string CapacityId), CapacityReport> capacityReports = [];
    private readonly Dictionary<string, CapacityClaim> capacityClaims = new(StringComparer.Ordinal);
    private const int MaxReleasedCapacities = 8192;
    private readonly Dictionary<string, ReleasedCapacityRecord> releasedCapacityClaims = new(StringComparer.Ordinal);

    private static CapacityReport CopyCapacityReport(CapacityReport r) =>
        r with { AllowedActors = r.AllowedActors?.ToArray() };

    private bool CapacityPermitted(CapacityReport r, string actorId) =>
        r.Access &&
        RegionFacilityBlocked?.Invoke(actorId, r.SiteId) != true &&
        (r.AllowedActors == null || r.AllowedActors.Contains(actorId, StringComparer.Ordinal));

    private static bool CapacityMatches(CapacityReport r, string requestedId) =>
        r.CapacityId == requestedId || r.Kind == requestedId;

    private static int RequiredCapacitySlots(OperationCapacity req, int quantity)
    {
        long total = (long)req.Slots * (req.PerUnit ? quantity : 1);
        return total is >= 1 and <= 10000 ? (int)total : int.MaxValue;
    }

    // Occupancy is always derived from live claims rather than a parallel counter.
    private int OccupiedSlots(string siteId, string capacityId)
    {
        int sum = 0;
        foreach (var c in capacityClaims.Values)
            if (c.SiteId == siteId && c.CapacityId == capacityId) sum += c.Slots;
        return sum;
    }

    private int AvailableSlots(string siteId, string capacityId) =>
        capacityReports.TryGetValue((siteId, capacityId), out var r)
            ? Math.Max(0, r.Slots - OccupiedSlots(siteId, capacityId))
            : 0;

    private CapacityClaim? ActiveClaimForOrder(string orderId)
    {
        foreach (var c in capacityClaims.Values)
            if (c.OrderId == orderId) return c;
        return null;
    }

    internal bool HasActiveCapacityAt(string siteId) =>
        capacityClaims.Values.Any(c => c.SiteId == siteId);

    internal bool HasActorCapacityClaim(string actorId) =>
        capacityClaims.Values.Any(c => c.ActorId == actorId);

    private static bool? ComputeRevoked(CapacityReport cap, string? actorId, int occupied, bool? priorRevoked)
    {
        bool violated = !cap.Access ||
            (actorId != null && cap.AllowedActors != null && !cap.AllowedActors.Contains(actorId, StringComparer.Ordinal)) ||
            occupied > cap.Slots;
        return violated || priorRevoked == true ? true : null;
    }

    private string NewCapacityClaimId(string siteId, string capacityId, string orderId, string? operationId,
        long assignment, long capacityRevision, int slots, string scope, string? actorId, long turns,
        long grantedAt, long? depositRevision) =>
        Hash(new
        {
            world,
            kind = "capacityClaim",
            siteId,
            capacityId,
            orderId,
            operationId,
            assignment,
            capacityRevision,
            slots,
            scope,
            actorId,
            turns,
            grantedAt,
            depositRevision
        })[..32];

    private string ComputeCapacityClaimToken(string claimId, string siteId, string capacityId, string orderId,
        string? operationId, long assignment, long capacityRevision, int slots, string scope, string? actorId,
        long grantedAt, long? depositRevision) =>
        Hash(new
        {
            world,
            kind = "capacityClaimToken",
            claimId,
            siteId,
            capacityId,
            orderId,
            operationId,
            assignment,
            capacityRevision,
            slots,
            scope,
            actorId,
            grantedAt,
            depositRevision
        });

    private CapacityClaim CreateCapacityClaim(string siteId, CapacityReport cap, string orderId, string? operationId,
        long assignment, int slots, string? actorId, long turns, long? depositRevision, string initialState)
    {
        string claimId = NewCapacityClaimId(siteId, cap.CapacityId, orderId, operationId, assignment,
            cap.Revision, slots, cap.Scope, actorId, turns, tick, depositRevision);
        string token = ComputeCapacityClaimToken(claimId, siteId, cap.CapacityId, orderId, operationId, assignment,
            cap.Revision, slots, cap.Scope, actorId, tick, depositRevision);
        return new(claimId, token, siteId, cap.CapacityId, orderId, assignment,
            cap.Revision, slots, cap.Scope, initialState, tick, cap.Kind, actorId, operationId, depositRevision, null);
    }

    private void CheckCapacityReport(CapacityReport r, bool restoring = false)
    {
        _ = World;
        ModuleCatalog.CheckId(r.SiteId, "site");
        ModuleCatalog.CheckId(r.CapacityId, "capacity");
        ModuleCatalog.CheckId(r.Source, "source");
        if (r.Kind != null) ModuleCatalog.CheckId(r.Kind, "kind");
        Require(sites.ContainsKey(r.SiteId) && (restoring || !retiredSites.Contains(r.SiteId)) &&
            r.Revision > 0 && r.Tick >= 0 && r.Tick <= tick &&
            r.Slots is >= 0 and <= 10000 && r.Scope is "operation" or "custody",
            "Invalid capacity report.");
        if (r.AllowedActors is { } allowed)
        {
            Require(allowed.Length <= 256 && allowed.All(ModuleCatalog.ValidId) &&
                allowed.Distinct(StringComparer.Ordinal).Count() == allowed.Length,
                "Invalid capacity allowed actors.");
        }
    }

    internal bool ReportCapacity(CapacityReport input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckCapacityReport(input);
        var key = (input.SiteId, input.CapacityId);
        var last = capacityReports.GetValueOrDefault(key);
        if (last != null && Hash(last) == Hash(input)) return false;
        Require(input.Tick == tick && input.Revision - 1 == (last?.Revision ?? 0),
            "Expected current observation and next capacity revision.");
        if (last == null) CapacityReportLimit.Require(capacityReports.Count);
        var activeIds = capacityClaims.Values
            .Where(c => c.SiteId == input.SiteId && c.CapacityId == input.CapacityId)
            .Select(c => c.ClaimId)
            .ToArray();
        if (activeIds.Length > 0)
        {
            Require(last != null && input.Source == last.Source && input.Kind == last.Kind && input.Scope == last.Scope,
                "Cannot change capacity source, kind or scope while claims are active.");
        }
        var stored = CopyCapacityReport(input);
        capacityReports[key] = stored;
        int occupied = OccupiedSlots(input.SiteId, input.CapacityId);
        foreach (var id in activeIds)
        {
            var c = capacityClaims[id];
            bool? nextRevoked = ComputeRevoked(stored, c.ActorId, occupied, c.Revoked);
            if (nextRevoked != c.Revoked) capacityClaims[id] = c with { Revoked = nextRevoked };
        }
        WakeCapacityWaiters(input.SiteId);
        return true;
    }

    internal bool ReleaseCapacity(CapacityRelease req)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.ClaimId, "claimId");
        Require(req.Token is { Length: 64 } && req.Token.All(Uri.IsHexDigit), "Invalid capacity claim token.");
        ModuleCatalog.CheckId(req.SiteId, "site");
        ModuleCatalog.CheckId(req.CapacityId, "capacity");
        ModuleCatalog.CheckId(req.OrderId, "order");
        ModuleCatalog.CheckId(req.Authority, "authority");
        ModuleCatalog.CheckId(req.EvidenceId, "evidence");
        if (req.ActorId != null) ModuleCatalog.CheckId(req.ActorId, "actor");

        if (releasedCapacityClaims.TryGetValue(req.ClaimId, out var prev))
        {
            if (prev.Receipt == req) return false;
            throw new ArgumentException("Conflicting or already released capacity claim.");
        }
        if (!capacityClaims.TryGetValue(req.ClaimId, out var claim))
            throw new ArgumentException("Unknown or already released capacity claim.");
        Require(req.Tick == tick, "Capacity release tick must match the behavior clock.");
        Require(claim.Token == req.Token && claim.SiteId == req.SiteId && claim.CapacityId == req.CapacityId &&
            claim.OrderId == req.OrderId && claim.Assignment == req.Assignment,
            "Stale or mismatched capacity claim token.");
        var b = batches[claim.OrderId];
        Require(req.Authority == b.Order.Authority, "Unauthorized capacity release.");
        Require(claim.State is "held" or "deposited",
            "Active operation capacity must be settled or cancelled with confirmed step evidence.");
        if (claim.ActorId != null)
        {
            Require(req.ActorId == claim.ActorId && b.Unclaimed != true && b.Holder == claim.ActorId,
                "Cannot release another owner's capacity claim.");
            var m = minds[claim.ActorId];
            Require(m.Step?.Work?.OrderId != claim.OrderId,
                "Resolve the pending operation or collection with confirmed evidence first.");
        }
        else
        {
            Require(req.ActorId == null && b.Unclaimed == true,
                "Cannot release another owner's capacity claim.");
        }
        if (claim.State == "deposited")
        {
            Require(req.DepositRevision == claim.DepositRevision && b.Deposit?.Revision == claim.DepositRevision,
                "Mismatched deposit revision.");
        }
        else
        {
            Require(req.DepositRevision == null, "Unexpected deposit revision.");
        }
        Require(!releasedCapacityClaims.Values.Any(x => x.Receipt.EvidenceId == req.EvidenceId),
            "Duplicate capacity release evidence.");
        if (releasedCapacityClaims.Count >= MaxReleasedCapacities) DropOldestRelease();

        capacityClaims.Remove(claim.ClaimId);
        releasedCapacityClaims.Add(claim.ClaimId, new(claim.ClaimId, req, tick));
        if (claim.ActorId is string owner) WakeHolder(owner);
        WakeCapacityWaiters(claim.SiteId);
        return true;
    }

    // Its order must stay for the rest of this tick, and only this record keeps it. A saved deposit must still find the release of
    // its claim. Each order has at most one, so later ticks always find another to drop.
    private bool ReleaseCanGo(ReleasedCapacityRecord r) => r.ReleasedAt < tick &&
        !(r.Receipt.DepositRevision is long deposit && batches[r.Receipt.OrderId].Deposit?.Revision == deposit);

    // Repeating a dropped release is refused: its claim is gone, and no later claim gets the same ID.
    private void DropOldestRelease()
    {
        ReleasedCapacityRecord? oldest = null;
        foreach (var r in releasedCapacityClaims.Values)
        {
            if (!ReleaseCanGo(r)) continue;
            if (oldest == null || r.ReleasedAt < oldest.ReleasedAt ||
                (r.ReleasedAt == oldest.ReleasedAt && string.CompareOrdinal(r.ClaimId, oldest.ClaimId) < 0))
                oldest = r;
        }
        Require(oldest != null, ReleasedCapacityLimit.Reached());
        releasedCapacityClaims.Remove(oldest!.ClaimId);
    }

    private void WakeCapacityWaiters(string siteId)
    {
        foreach (string actorId in carrying.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var m = minds[actorId];
            if (m.RetiredAt != null || m.Waiting || m.Step != null || DecidesAt(m) <= tick) continue;
            if (m.Place == siteId || reports.ContainsKey((actorId, siteId)))
                WakeHolder(actorId);
        }
    }

    internal CapacityStatusView CapacityStatus(CapacityQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        _ = World;
        if (query.SiteId != null) ModuleCatalog.CheckId(query.SiteId, "site");
        if (query.CapacityId != null) ModuleCatalog.CheckId(query.CapacityId, "capacity");
        if (query.OrderId != null) ModuleCatalog.CheckId(query.OrderId, "order");

        var pools = new List<CapacityPoolView>();
        foreach (var cap in capacityReports.Values
            .OrderBy(r => r.SiteId, StringComparer.Ordinal)
            .ThenBy(r => r.CapacityId, StringComparer.Ordinal))
        {
            if (query.SiteId != null && cap.SiteId != query.SiteId) continue;
            if (query.CapacityId != null && !CapacityMatches(cap, query.CapacityId)) continue;
            var allClaims = capacityClaims.Values
                .Where(c => c.SiteId == cap.SiteId && c.CapacityId == cap.CapacityId)
                .OrderBy(c => c.GrantedAt)
                .ThenBy(c => c.ClaimId, StringComparer.Ordinal)
                .ToArray();
            if (query.OrderId != null && !allClaims.Any(c => c.OrderId == query.OrderId)) continue;
            int occupied = allClaims.Sum(c => c.Slots);
            int available = Math.Max(0, cap.Slots - occupied);
            var filtered = query.OrderId == null
                ? allClaims
                : allClaims.Where(c => c.OrderId == query.OrderId).ToArray();
            pools.Add(new(CopyCapacityReport(cap), occupied, available, filtered));
        }
        return new(pools.ToArray());
    }

    private void CheckDepositCapacityBinding(BatchState b, DepositReceipt d)
    {
        if (d.CapacityClaimId != null)
        {
            Require(d.CapacityId == null && d.CapacitySlots == null,
                "Specify either capacityClaimId or capacityId on deposit, not both.");
            if (!capacityClaims.TryGetValue(d.CapacityClaimId, out var c))
                throw new ArgumentException("Unknown or mismatched held capacity claim.");
            Require(c.State == "held" &&
                c.Scope == "custody" && c.OrderId == d.OrderId && c.ActorId == d.ActorId &&
                c.SiteId == d.SiteId && c.Assignment == d.Assignment,
                "Unknown or mismatched held capacity claim.");
            Require(c.Revoked != true &&
                capacityReports.TryGetValue((c.SiteId, c.CapacityId), out var cap) &&
                CapacityPermitted(cap, d.ActorId) &&
                OccupiedSlots(c.SiteId, c.CapacityId) <= cap.Slots,
                "Capacity permission revoked or exceeded.");
        }
        else if (d.CapacityId != null)
        {
            Require(ActiveClaimForOrder(d.OrderId) == null, "Order already holds a capacity claim.");
            int slots = d.CapacitySlots ?? 1;
            Require(slots is >= 1 and <= 10000, "Invalid deposit capacity slots.");
            Require(capacityReports.TryGetValue((d.SiteId, d.CapacityId), out var cap) &&
                cap.Scope == "custody" && cap.Source == d.Source &&
                tick - cap.Tick < World.Retention && CapacityPermitted(cap, d.ActorId) &&
                AvailableSlots(d.SiteId, d.CapacityId) >= slots,
                "Unavailable or unauthorized custody capacity.");
        }
        else
        {
            Require(d.CapacitySlots == null, "CapacitySlots requires capacityId.");
            Require(ActiveClaimForOrder(d.OrderId) == null,
                "Bind or release the order's held capacity claim before depositing.");
        }
    }

    private void ApplyDepositCapacityBinding(BatchState b, DepositReceipt d, long actorTurns)
    {
        if (d.CapacityClaimId is string claimId)
        {
            var c = capacityClaims[claimId];
            string nextToken = ComputeCapacityClaimToken(c.ClaimId, c.SiteId, c.CapacityId, c.OrderId,
                c.OperationId, c.Assignment, c.CapacityRevision, c.Slots, c.Scope, c.ActorId,
                c.GrantedAt, d.Revision);
            capacityClaims[c.ClaimId] = c with { State = "deposited", DepositRevision = d.Revision, Token = nextToken };
        }
        else if (d.CapacityId is string capacityId)
        {
            var cap = capacityReports[(d.SiteId, capacityId)];
            int slots = d.CapacitySlots ?? 1;
            var claim = CreateCapacityClaim(d.SiteId, cap, d.OrderId, null, d.Assignment, slots,
                d.ActorId, actorTurns, d.Revision, "deposited");
            capacityClaims.Add(claim.ClaimId, claim);
        }
    }

    private void TransferDepositedCapacityClaim(string orderId, string? nextActor, long nextAssignment)
    {
        if (ActiveClaimForOrder(orderId) is not { } c) return;
        Require(c.State == "deposited", "Deposit or release held capacity before transferring.");
        var cap = capacityReports[(c.SiteId, c.CapacityId)];
        string nextToken = ComputeCapacityClaimToken(c.ClaimId, c.SiteId, c.CapacityId, c.OrderId,
            c.OperationId, nextAssignment, c.CapacityRevision, c.Slots, c.Scope, nextActor,
            c.GrantedAt, c.DepositRevision);
        bool? nextRevoked = ComputeRevoked(cap, nextActor, OccupiedSlots(c.SiteId, c.CapacityId), c.Revoked);
        capacityClaims[c.ClaimId] = c with
        {
            ActorId = nextActor,
            Assignment = nextAssignment,
            Token = nextToken,
            Revoked = nextRevoked
        };
    }

    private void ReleaseOrderCapacityClaim(string orderId)
    {
        if (ActiveClaimForOrder(orderId) is not { } c) return;
        capacityClaims.Remove(c.ClaimId);
        WakeCapacityWaiters(c.SiteId);
    }

    private void ValidateCapacityReservation(WorkIntent work, CapacityClaim claim)
    {
        Require(!capacityClaims.ContainsKey(claim.ClaimId) && ActiveClaimForOrder(work.OrderId) == null,
            "Duplicate capacity claim.");
        if (!capacityReports.TryGetValue((claim.SiteId, claim.CapacityId), out var cap))
            throw new ArgumentException("Unknown capacity pool.");
        Require(claim.OrderId == work.OrderId && claim.ActorId != null && claim.OperationId == work.Operation &&
            claim.Assignment == work.Assignment && claim.State == "active" && claim.DepositRevision == null &&
            claim.Revoked == null &&
            cap.Source == work.Source && cap.Revision == claim.CapacityRevision && cap.Kind == claim.Kind &&
            cap.Scope == claim.Scope && tick - cap.Tick < World.Retention &&
            CapacityPermitted(cap, claim.ActorId) && AvailableSlots(claim.SiteId, claim.CapacityId) >= claim.Slots &&
            claim.Token == ComputeCapacityClaimToken(claim.ClaimId, claim.SiteId, claim.CapacityId, claim.OrderId,
                claim.OperationId, claim.Assignment, claim.CapacityRevision, claim.Slots, claim.Scope, claim.ActorId,
                claim.GrantedAt, claim.DepositRevision),
            "Unavailable or invalid capacity claim.");
    }

    private void RestoreCapacities(CapacityReport[]? saved)
    {
        if (saved == null) return;
        Require(saved.Length <= 4096, "Too many saved capacity reports.");
        foreach (var raw in saved)
        {
            ArgumentNullException.ThrowIfNull(raw);
            CheckCapacityReport(raw, restoring: true);
            Require(capacityReports.TryAdd((raw.SiteId, raw.CapacityId), CopyCapacityReport(raw)),
                "Duplicate saved capacity report.");
        }
    }

    private void RestoreCapacityClaims(CapacityClaim[]? savedClaims, ReleasedCapacityRecord[]? savedReleased)
    {
        if (savedClaims != null)
        {
            Require(savedClaims.Length <= 4096, "Too many saved capacity claims.");
            var claimedOrders = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in savedClaims)
            {
                ArgumentNullException.ThrowIfNull(c);
                ModuleCatalog.CheckId(c.ClaimId, "claimId");
                ModuleCatalog.CheckId(c.SiteId, "site");
                ModuleCatalog.CheckId(c.CapacityId, "capacity");
                if (c.Kind != null) ModuleCatalog.CheckId(c.Kind, "kind");
                if (c.ActorId != null) ModuleCatalog.CheckId(c.ActorId, "actor");
                ModuleCatalog.CheckId(c.OrderId, "order");
                if (c.OperationId != null) ModuleCatalog.CheckId(c.OperationId, "operation");
                if (!capacityReports.TryGetValue((c.SiteId, c.CapacityId), out var cap) ||
                    !batches.TryGetValue(c.OrderId, out var b))
                    throw new InvalidDataException("Unknown saved capacity pool or order.");
                Require(!retiredSites.Contains(c.SiteId) && c.GrantedAt >= 0 && c.GrantedAt <= tick && c.Assignment >= 0 &&
                    c.Slots is >= 1 and <= 10000 && c.Revoked is null or true &&
                    c.State is "active" or "held" or "deposited" && c.Scope is "operation" or "custody" &&
                    claimedOrders.Add(c.OrderId) &&
                    c.Kind == cap.Kind && c.Scope == cap.Scope && c.CapacityRevision > 0 &&
                    c.CapacityRevision <= cap.Revision &&
                    c.Assignment == b.Assignment &&
                    b.Returned == null && b.Last?.Kind != "delivered",
                    "Invalid saved capacity claim.");
                string expectedToken = ComputeCapacityClaimToken(c.ClaimId, c.SiteId, c.CapacityId, c.OrderId,
                    c.OperationId, c.Assignment, c.CapacityRevision, c.Slots, c.Scope, c.ActorId,
                    c.GrantedAt, c.DepositRevision);
                Require(c.Token == expectedToken, "Invalid saved capacity claim token.");
                if (c.OperationId != null)
                {
                    var proc = procedures[(b.Order.ProcedureId, b.Order.Version)];
                    var op = proc.Operations.FirstOrDefault(r => r.Id == c.OperationId && r.Capacity != null);
                    Require(op != null && CapacityMatches(cap, op.Capacity!.CapacityId) &&
                        c.Slots == RequiredCapacitySlots(op.Capacity, b.Order.Quantity),
                        "Saved capacity claim disagrees with procedure operation.");
                }
                switch (c.State)
                {
                    case "active":
                        if (c.ActorId == null || c.DepositRevision != null ||
                            b.Unclaimed == true || b.Holder != c.ActorId || b.Deposit != null ||
                            minds[c.ActorId].Step?.Work is not { } pw || pw.OrderId != c.OrderId ||
                            pw.Pickup != null || pw.Operation != c.OperationId ||
                            pw.CapacityClaim != (c with { Revoked = null }))
                            throw new InvalidDataException("Invalid active capacity claim.");
                        if (c.OperationId == null)
                        {
                            var activePlace = minds[c.ActorId].Place;
                            bool staleRev = (pw.EndpointRevision ?? 0) < (EffectiveEndpointRevision(b) ?? 0);
                            Require(staleRev ||
                                (FindEndpoint(ActiveEndpoints(b), activePlace)?.Capacity is { } depCap &&
                                 CapacityMatches(cap, depCap.CapacityId) &&
                                 c.Slots == RequiredCapacitySlots(depCap, b.Order.Quantity)),
                                "Invalid active delivery capacity claim.");
                        }
                        break;
                    case "held":
                        Require(cap.Scope == "custody" && c.ActorId != null && c.OperationId != null &&
                            c.DepositRevision == null && b.Unclaimed != true && b.Holder == c.ActorId &&
                            b.Deposit == null && b.Completed > 0 && minds[c.ActorId].Step?.Work == null,
                            "Invalid held capacity claim.");
                        break;
                    case "deposited":
                        if (b.Deposit is not { } dep)
                            throw new InvalidDataException("Missing deposit for saved deposited capacity claim.");
                        Require(cap.Scope == "custody" &&
                            c.DepositRevision == dep.Revision && c.SiteId == dep.SiteId &&
                            (dep.CapacityClaimId != null || dep.CapacityId != null) &&
                            (b.Unclaimed == true ? c.ActorId == null : c.ActorId == b.Holder) &&
                            (c.OperationId == null || b.Completed > 0),
                            "Invalid deposited capacity claim.");
                        if (dep.CapacityClaimId != null)
                            Require(dep.CapacityClaimId == c.ClaimId, "Mismatched deposit capacityClaimId.");
                        if (dep.CapacityId != null)
                            Require(dep.CapacityId == c.CapacityId && (dep.CapacitySlots ?? 1) == c.Slots,
                                "Mismatched deposit capacityId.");
                        break;
                }
                Require(capacityClaims.TryAdd(c.ClaimId, c), "Duplicate saved capacity claim.");
            }
            foreach (var c in capacityClaims.Values)
            {
                var cap = capacityReports[(c.SiteId, c.CapacityId)];
                if (ComputeRevoked(cap, c.ActorId, OccupiedSlots(c.SiteId, c.CapacityId), c.Revoked) != c.Revoked)
                    throw new InvalidDataException("Inconsistent saved capacity revocation.");
            }
        }

        if (savedReleased != null)
        {
            Require(savedReleased.Length <= MaxReleasedCapacities, "Too many saved released capacity records.");
            var seenEvidence = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rec in savedReleased)
            {
                ArgumentNullException.ThrowIfNull(rec);
                var r = rec.Receipt;
                ArgumentNullException.ThrowIfNull(r);
                ModuleCatalog.CheckId(rec.ClaimId, "claimId");
                ModuleCatalog.CheckId(r.EvidenceId, "evidence");
                Require(rec.ClaimId == r.ClaimId && rec.ReleasedAt >= 0 && rec.ReleasedAt <= tick &&
                    r.Tick == rec.ReleasedAt && r.Token is { Length: 64 } && r.Token.All(Uri.IsHexDigit) &&
                    !capacityClaims.ContainsKey(rec.ClaimId) &&
                    capacityReports.ContainsKey((r.SiteId, r.CapacityId)) &&
                    batches.TryGetValue(r.OrderId, out var rb) && r.Authority == rb.Order.Authority &&
                    r.Assignment >= 0 && r.Assignment <= rb.Assignment &&
                    (r.ActorId == null || minds.ContainsKey(r.ActorId)) &&
                    seenEvidence.Add(r.EvidenceId) &&
                    releasedCapacityClaims.TryAdd(rec.ClaimId, rec),
                    "Invalid saved released capacity record.");
            }
        }

        // Prevent silent deletion of capacity-bound deposit claims from checkpoints.
        foreach (var b in batches.Values)
        {
            if (b.Deposit is not { } dep) continue;
            if (dep.CapacityClaimId is string dcid)
            {
                Require(capacityClaims.ContainsKey(dcid) || releasedCapacityClaims.ContainsKey(dcid),
                    "Missing saved deposit capacity claim.");
            }
            else if (dep.CapacityId is string did)
            {
                bool present = capacityClaims.Values.Any(c =>
                    c.OrderId == b.Order.OrderId && c.DepositRevision == dep.Revision && c.CapacityId == did);
                bool released = releasedCapacityClaims.Values.Any(x =>
                    x.Receipt.OrderId == b.Order.OrderId && x.Receipt.DepositRevision == dep.Revision && x.Receipt.CapacityId == did);
                Require(present || released, "Missing saved deposit capacity claim.");
            }
        }
    }
}
