namespace SocietySim.Hosting;

// A procedure transforms one identifiable batch. Its vocabulary belongs to the adapter.
public sealed record OperationInput(string ResourceId,int Units);
public sealed record WorkInputReservation(string ResourceId,string TargetId,int Units);
public sealed record Operation(string Id,string Input,string Output,int Duration,string? Tool=null,
    string? Resource=null,int Units=0,string? Capability=null,string? Knowledge=null,long Start=0,long? End=null,
    NeedEffect[]? Effects=null)
{
    public OperationInput[]? Inputs { get; init; }
    public string[]? Tools { get; init; }
    public OperationCapacity? Capacity { get; init; }
    public string? Family { get; init; }
    public bool? Resumable { get; init; }
}
public sealed record Procedure(string Id,int Version,Operation[] Operations)
{
    public PassiveTransition[]? PassiveTransitions { get; init; }
}
public sealed record WorkOrder(string OrderId,string ActorId,string SubjectId,int Quantity,string Condition,
    string ProcedureId,int Version,string Final,string Destination,string Authority,long Deadline,int Importance=50,
    string? Source=null)
{
    public DeliveryEndpoint[]? Endpoints { get; init; }

    public bool Equals(WorkOrder? other) =>
        other is not null &&
        OrderId == other.OrderId &&
        ActorId == other.ActorId &&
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
        (Endpoints == null ? other.Endpoints == null : other.Endpoints != null && Endpoints.SequenceEqual(other.Endpoints));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(OrderId, StringComparer.Ordinal);
        hash.Add(ActorId, StringComparer.Ordinal);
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
        if (Endpoints != null) foreach (var ep in Endpoints) hash.Add(ep);
        return hash.ToHashCode();
    }
}
public sealed record WorkReturn(string OrderId,string ActorId,string Authority,long Assignment,string SiteId,
    string SubjectId,int Quantity,string Condition,long? DepositRevision=null,string? ReclaimedBy=null);
public sealed record FacilityReport(string ActorId,string SiteId,string Source,long Revision,long Tick,
    bool Access,bool Accepting,string[] Tools,string[]? Resources=null);
public sealed record WorkTransfer(string OrderId,string ActorId,string Recipient,string Authority,long Revision);
public sealed record OrderQuery(string OrderId);
public sealed record WorkIntent(string OrderId,string SubjectId,int Quantity,string Input,string Output,
    int Units,string Source,long Survey,long Assignment,long Identity,long Started,string ProcedureId,int Version,
    string? Operation=null,string? Tool=null,string? Target=null,string? EffectProof=null,PickupReport? Pickup=null)
{
    public string[]? Tools { get; init; }
    public WorkInputReservation[]? InputReservations { get; init; }
    public CapacityClaim? CapacityClaim { get; init; }
    public long? EndpointRevision { get; init; }
    public long? EndpointDeadline { get; init; }
    public string? CheckpointId { get; init; }

    public bool Equals(WorkIntent? other) =>
        other is not null &&
        OrderId == other.OrderId &&
        SubjectId == other.SubjectId &&
        Quantity == other.Quantity &&
        Input == other.Input &&
        Output == other.Output &&
        Units == other.Units &&
        Source == other.Source &&
        Survey == other.Survey &&
        Assignment == other.Assignment &&
        Identity == other.Identity &&
        Started == other.Started &&
        ProcedureId == other.ProcedureId &&
        Version == other.Version &&
        Operation == other.Operation &&
        Tool == other.Tool &&
        Target == other.Target &&
        EffectProof == other.EffectProof &&
        Pickup == other.Pickup &&
        CapacityClaim == other.CapacityClaim &&
        EndpointRevision == other.EndpointRevision &&
        EndpointDeadline == other.EndpointDeadline &&
        CheckpointId == other.CheckpointId &&
        (Tools == null ? other.Tools == null : other.Tools != null && Tools.SequenceEqual(other.Tools, StringComparer.Ordinal)) &&
        (InputReservations == null ? other.InputReservations == null : other.InputReservations != null && InputReservations.SequenceEqual(other.InputReservations));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(OrderId, StringComparer.Ordinal);
        hash.Add(SubjectId, StringComparer.Ordinal);
        hash.Add(Quantity);
        hash.Add(Input, StringComparer.Ordinal);
        hash.Add(Output, StringComparer.Ordinal);
        hash.Add(Units);
        hash.Add(Source, StringComparer.Ordinal);
        hash.Add(Survey);
        hash.Add(Assignment);
        hash.Add(Identity);
        hash.Add(Started);
        hash.Add(ProcedureId, StringComparer.Ordinal);
        hash.Add(Version);
        hash.Add(Operation, StringComparer.Ordinal);
        hash.Add(Tool, StringComparer.Ordinal);
        hash.Add(Target, StringComparer.Ordinal);
        hash.Add(EffectProof, StringComparer.Ordinal);
        hash.Add(Pickup);
        hash.Add(CapacityClaim);
        hash.Add(EndpointRevision);
        hash.Add(EndpointDeadline);
        hash.Add(CheckpointId, StringComparer.Ordinal);
        if (Tools != null) foreach (var t in Tools) hash.Add(t, StringComparer.Ordinal);
        if (InputReservations != null) foreach (var r in InputReservations) hash.Add(r);
        return hash.ToHashCode();
    }
}
public sealed record WorkProof(string OrderId,string SubjectId,int Quantity,string Condition,string SiteId,
    string Source,string? Failure=null,string? Witness=null);
public sealed record WorkFact(string Witness,string ActorId,string OrderId,string SubjectId,int Quantity,
    string SiteId,long Tick,string Condition,string Result,string Source);
public sealed record FactQuery(string OrderId,string Witness);
public sealed record OrderView(WorkOrder Order,string? Holder,string SiteId,string Condition,int Completed,
    long Assignment,string Status,string? Blocker,string? Recovery,WorkIntent? Pending,LifeEvent? Last,
    string? Assignee=null,string? PhysicalHolder=null,DepositReceipt? Deposit=null,PickupReport? Pickup=null,
    long? DepositRevision=null)
{
    public CapacityClaim? CapacityClaim { get; init; }
    public long? ConditionExpiresAt { get; init; }
    public PassiveChangeReport? LastPassiveChange { get; init; }
    public DeliveryEndpoint[]? Endpoints { get; init; }
    public long? EndpointRevision { get; init; }
    public long? EffectiveDeadline { get; init; }
    public string? DeliveredSiteId { get; init; }
    public OperationProgressView? OperationProgress { get; init; }
}

internal sealed record BatchState(WorkOrder Order,string Holder,string Condition,int Completed=0,long Assignment=0,
    WorkTransfer? Transfer=null,LifeEvent? Last=null,WorkProof? Proof=null,WorkFact? Fact=null,WorkReturn? Returned=null,
    DepositReceipt? Deposit=null,PickupReport? Pickup=null,long? DepositRevision=null,
    CancellationRecord? Cancellation=null)
{
    public string? ShortageTicketId { get; init; }
    public bool? Unclaimed { get; init; }
    public string? PickupSiteId { get; init; }
    public long? ConditionExpiresAt { get; init; }
    public bool? ConditionTerminal { get; init; }
    public PassiveChangeReport? LastPassiveChange { get; init; }
    public long? EndpointRevision { get; init; }
    public DeliveryEndpoint[]? Endpoints { get; init; }
    public long? EndpointDeadline { get; init; }
    public OrderEndpointsUpdate? LastEndpointUpdate { get; init; }
    public OperationProgressState? OperationProgress { get; init; }
    public string[]? CheckpointHistory { get; init; }
    public long? ReturnedAt { get; init; }
}
internal sealed record WorkCompletionRecord(string OrderId, string Token, string ActorId, int Quantity, long Tick, string? OperationId = null);
internal sealed record WorkImage(Procedure[] Procedures,FacilityReport[] Reports,BatchState[] Batches,string Digest)
{
    public WorkCompletionRecord[]? Completions { get; init; }
    public ShortageTicketState[]? ShortagePool { get; init; }
    public CapacityReport[]? Capacities { get; init; }
    public CapacityClaim[]? CapacityClaims { get; init; }
    public ReleasedCapacityRecord[]? ReleasedCapacities { get; init; }
    public PassiveChangeReport[]? PassiveChanges { get; init; }
}

public sealed partial class EngineSession
{
    public bool DefineProcedure(Procedure input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation();
        return RecordApplied(Decisions.DefineProcedure(input), CurrentMaxTick(), "behavior", "defineProcedure",
            subjectId: input.Id);
    }
    public bool ReportFacility(FacilityReport input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (NetworkInTransit(input.ActorId))
            throw new ArgumentException("In-transit participant cannot report local facility state.");
        if (input.Tick < NetworkTick)
            throw new ArgumentException("Facility report predates existing settlement network history.");
        return RecordApplied(Decisions.ReportFacility(input), input.Tick, "behavior", "reportFacility",
            actorId: input.ActorId, siteId: input.SiteId, referenceId: input.Source);
    }
    public bool ReturnOrder(WorkReturn receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        CheckForkMutation();
        if (NetworkInTransit(receipt.ActorId) || (receipt.ReclaimedBy != null && NetworkInTransit(receipt.ReclaimedBy)))
            throw new ArgumentException("In-transit participant cannot return local work orders.");
        if (behavior != null && behavior.Now < NetworkTick)
            throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        return RecordApplied(Decisions.ReturnOrder(receipt), CurrentMaxTick(), "behavior", "returnOrder",
            actorId: receipt.ActorId, otherActorId: receipt.ReclaimedBy, referenceId: receipt.OrderId);
    }
    public bool OpenOrder(WorkOrder input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation();
        if (ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(input.ActorId))
            throw new ArgumentException("The workday owns this actor.");
        if (NetworkInTransit(input.ActorId))
            throw new ArgumentException("In-transit participant cannot open local work orders.");
        if (behavior != null && behavior.Now < NetworkTick)
            throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        return RecordApplied(Decisions.OpenOrder(input), CurrentMaxTick(), "behavior", "openOrder",
            actorId: input.ActorId, siteId: input.Destination, subjectId: input.SubjectId, referenceId: input.OrderId);
    }
    public bool TransferOrder(WorkTransfer input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation();
        if (ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(input.Recipient))
            throw new ArgumentException("The workday owns this actor.");
        if (NetworkInTransit(input.ActorId) || NetworkInTransit(input.Recipient))
            throw new ArgumentException("In-transit participant cannot transfer or receive local work orders.");
        if (behavior != null && behavior.Now < NetworkTick)
            throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        return RecordApplied(Decisions.TransferOrder(input), CurrentMaxTick(), "behavior", "transferOrder",
            actorId: input.ActorId, otherActorId: input.Recipient, referenceId: input.OrderId);
    }
    public OrderView OrderStatus(OrderQuery query) => Decisions.OrderStatus(query,identities!);
    public WorkFact? OrderFact(FactQuery query) => Decisions.OrderFact(query);
}

internal sealed partial class Behavior
{
    private readonly Dictionary<(string,int),Procedure> procedures=[];
    private readonly Dictionary<(string,string),FacilityReport> reports=[];
    private const int MaxOrders=4096;
    private readonly Dictionary<string,BatchState> batches=new(StringComparer.Ordinal);
    private readonly ActorTable<string> carrying=new();
    private readonly HashSet<string> subjects=new(StringComparer.Ordinal);
    internal bool TrackWorkCompletions { get; set; }
    private readonly Dictionary<(string OrderId, string Token), WorkCompletionRecord> workCompletions = [];
    private readonly List<WorkCompletionRecord> workCompletionOrder = [];
    // Dropped orders whose completion a recorded skill gain still relies on. Their IDs cannot be used again.
    private readonly HashSet<string> keptCompletionOrders = new(StringComparer.Ordinal);
    internal Func<string, bool>? SkillGranted { get; set; }
    internal static IEnumerable<WorkCompletionRecord> CompletionsWithoutOrder(WorkImage? work)
    {
        if (work?.Completions == null) return [];
        var orders = (work.Batches ?? []).Select(b => b?.Order?.OrderId).ToHashSet(StringComparer.Ordinal);
        return work.Completions.Where(c => c != null && !orders.Contains(c.OrderId));
    }
    internal bool HasVerifiedCompletion(string orderId, string token, string actorId, long atTick) =>
        workCompletions.TryGetValue((orderId, token), out var rec) &&
        rec.ActorId == actorId &&
        rec.Tick <= atTick;

    internal bool DefineProcedure(Procedure input)
    {
        ArgumentNullException.ThrowIfNull(input);
        _=World;
        ModuleCatalog.CheckId(input.Id,"procedure");
        Require(input.Version>0 && input.Operations is { Length: >0 and <=32 },"Invalid procedure size or version.");
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach (var op in input.Operations)
        {
            ArgumentNullException.ThrowIfNull(op);
            foreach (var id in new[]{op.Id,op.Input,op.Output}) ModuleCatalog.CheckId(id,"operation");
            foreach (var id in new[]{op.Tool,op.Capability,op.Knowledge}) if (id!=null) ModuleCatalog.CheckId(id,"requirement");
            if (op.Effects is {} effects)
                Require(effects.Length is >0 and <=32 && effects.All(e=>e!=null && e.Delta!=0 &&
                    needs.TryGetValue(e.NeedId,out var rule) && Math.Abs((long)e.Delta)<=rule.Capacity) &&
                    effects.DistinctBy(e=>e.NeedId).Count()==effects.Length,"Invalid operation effects.");
            if (op.Tools is { } reqTools)
            {
                Require(op.Tool==null && reqTools.Length is >0 and <=16,"Invalid operation tools.");
                foreach (var tool in reqTools) ModuleCatalog.CheckId(tool,"requirement");
                Require(reqTools.Distinct(StringComparer.Ordinal).Count()==reqTools.Length,"Duplicate operation tool.");
            }
            if (op.Inputs is { } bomInputs)
            {
                Require(op.Resource==null && op.Units==0 && bomInputs.Length is >0 and <=16,
                    "Invalid operation bill of materials.");
                var seenRes=new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in bomInputs)
                {
                    ArgumentNullException.ThrowIfNull(entry);
                    ModuleCatalog.CheckId(entry.ResourceId,"resource");
                    Require(resources.ContainsKey(entry.ResourceId) && entry.Units is >0 and <=10000 &&
                        seenRes.Add(entry.ResourceId),"Invalid operation bill of materials.");
                }
            }
            if (op.Capacity is { } capReq)
            {
                ModuleCatalog.CheckId(capReq.CapacityId,"capacity");
                Require(capReq.Slots is >=1 and <=10000,"Invalid operation capacity.");
            }
            if (op.Family!=null) ModuleCatalog.CheckId(op.Family,"family");
            if (op.Resumable==true) Require(op.Duration>=2,"Resumable operation duration must be at least 2.");
            Require(seen.Add(op.Id) && op.Input!=op.Output && op.Duration is >0 and <=10000 &&
                op.Start>=0 && op.Start<=MaxTick-op.Duration && (op.End??MaxTick)<=MaxTick &&
                op.Start+op.Duration<=(op.End??MaxTick) &&
                (op.Resource==null ? op.Units==0 : resources.ContainsKey(op.Resource) && op.Units is >0 and <=10000),
                "Invalid transition, input or time window.");
        }
        if (input.PassiveTransitions is { } passive)
        {
            Require(passive.Length is >0 and <=32,"Invalid passive transition count.");
            var seenPassiveIds=new HashSet<string>(StringComparer.Ordinal);
            var seenEdges=new HashSet<(string,string)>();
            foreach (var pt in passive)
            {
                ArgumentNullException.ThrowIfNull(pt);
                ModuleCatalog.CheckId(pt.Id,"passiveTransitionId");
                ModuleCatalog.CheckId(pt.Input,"passiveInput");
                ModuleCatalog.CheckId(pt.Output,"passiveOutput");
                Require(seenPassiveIds.Add(pt.Id) && pt.Input!=pt.Output &&
                    seenEdges.Add((pt.Input,pt.Output)) &&
                    (pt.MinElapsed==null || pt.MinElapsed is >=0 and <=MaxTick),
                    "Invalid passive condition transition.");
            }
        }
        var key=(input.Id,input.Version);
        if (procedures.TryGetValue(key,out var prior))
        {
            Require(Hash(prior)==Hash(input),"Conflicting procedure version.");
            return false;
        }
        ProcedureLimit.Require(procedures.Count);
        procedures.Add(key,input with { Operations=input.Operations.Select(op=>op with {
            Effects=op.Effects?.ToArray(),
            Inputs=op.Inputs?.ToArray(),
            Tools=op.Tools?.ToArray()
        }).ToArray(), PassiveTransitions=input.PassiveTransitions?.ToArray() });
        return true;
    }

    private void CheckReport(FacilityReport r)
    {
        ModuleCatalog.CheckId(r.Source,"source");
        Require(minds.ContainsKey(r.ActorId) && sites.ContainsKey(r.SiteId) && r.Tick>=0 && r.Tick<=tick &&
            r.Revision>0 && r.Tools is { Length:<=32 } && r.Tools.All(ModuleCatalog.ValidId) &&
            r.Tools.Distinct(StringComparer.Ordinal).Count()==r.Tools.Length &&
            (r.Resources==null || r.Resources.Length<=32 && r.Resources.All(resources.ContainsKey) &&
                r.Resources.Distinct(StringComparer.Ordinal).Count()==r.Resources.Length),"Invalid facility report.");
    }

    internal bool ReportFacility(FacilityReport input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckReport(input);
        var key=(input.ActorId,input.SiteId);
        var last=reports.GetValueOrDefault(key);
        if (last!=null && Hash(last)==Hash(input)) return false;
        Require(input.Tick==tick && input.Revision-1==(last?.Revision??0) && !minds[input.ActorId].RetiredAt.HasValue,
            "Expected current observation and next revision.");
        if (last==null) FacilityReportLimit.Require(reports.Count);
        if (carrying.TryGetValue(input.ActorId,out var id))
        {
            var o=batches[id].Order;
            Require(input.Source==(o.Source??o.Authority),"Unexpected observation source.");
        }
        reports[key]=input with { Tools=[..input.Tools],Resources=input.Resources?.ToArray() };
        var m=minds[input.ActorId];
        if (!m.RetiredAt.HasValue &&
            (m.Directions?.Any(d=>d.Report.SiteId==input.SiteId && d.Report.Active && tick<d.Report.Until)==true ||
             HasActiveAgreementAtSite(input.ActorId,input.SiteId)))
            WakeDecision(m,m);
        else WakeHolder(input.ActorId);
        WakeDueAssetHoldersAtSite(input.ActorId, input.SiteId);
        WakeSustainedActor(input.ActorId);
        return true;
    }

    private void WakeHolder(string actor)
    {
        if (!carrying.ContainsKey(actor)) return;
        var m=minds[actor];
        if (m.Step!=null || DecidesAt(m)<=tick) return;
        Require(queue.Remove(Key(m)),"Missing scheduler entry.");
        minds[actor]=m with { Due=tick,Priority=Urgency(m.Profile,tick) };
        queue.Add(Key(minds[actor]));
    }

    private void CheckOrder(WorkOrder o)
    {
        if (o.Source!=null) ModuleCatalog.CheckId(o.Source,"source");
        foreach (var id in new[]{o.OrderId,o.SubjectId,o.Condition,o.Final,o.Authority})
            ModuleCatalog.CheckId(id,"order");
        Require(o.Quantity is >0 and <=10000 && o.Importance is >=1 and <=100 && o.Deadline is >0 and <=MaxTick &&
            sites.ContainsKey(o.Destination) && minds.ContainsKey(o.ActorId) &&
            procedures.ContainsKey((o.ProcedureId,o.Version)),"Unknown order participants or invalid limits.");
        if (o.Endpoints!=null) NormalizeDeliveryEndpoints(o.Endpoints,allowRetired:true);
    }

    private Mind FreeHolder(string actor)
    {
        var m=minds[actor];
        Require(m.RetiredAt==null && m.Step==null && HostExecutes(m) && m.BusyAt!=tick &&
            !carrying.ContainsKey(actor) && NetworkTransit?.Invoke(actor) != true,"Needs an idle host actor with no existing custody.");
        Require(ActorCanWork?.Invoke(actor) != false, "Actor lacks work eligibility in current lifecycle stage.");
        return m;
    }

    internal bool OpenOrder(WorkOrder o)
    {
        ArgumentNullException.ThrowIfNull(o);
        CheckOrder(o);
        Require(!shortageOrderIds.Contains(o.OrderId),"Conflicting shortage order.");
        if (batches.TryGetValue(o.OrderId,out var prior))
        {
            Require(o==prior.Order,"Conflicting order.");
            return false;
        }
        Require(!keptCompletionOrders.Contains(o.OrderId),"Order ID belongs to finished work that granted skill.");
        var stored=o.Endpoints==null ? o : o with { Endpoints=NormalizeDeliveryEndpoints(o.Endpoints,allowRetired:false) };
        FreeHolder(stored.ActorId);
        Require(stored.Deadline>tick &&
            (stored.Endpoints!=null || !retiredSites.Contains(stored.Destination)) &&
            !subjects.Contains(stored.SubjectId),
            "Duplicate subject, expired order or retired destination.");
        if (RuntimeRetainSettledOrders is int retainOrders && retainOrders < MaxOrders)
        {
            int trigger = Math.Min(MaxOrders, Math.Max(retainOrders * 2, retainOrders + 64));
            if (ReservedBatchSlots >= trigger) PruneSettledWorkSlots(retainOrders, requireShortageSlot: false);
        }
        OrderLimit.Require(ReservedBatchSlots,null,RuntimeRetainSettledOrders);
        subjects.Add(stored.SubjectId);
        batches.Add(stored.OrderId,new(stored,stored.ActorId,stored.Condition));
        carrying.Add(stored.ActorId,stored.OrderId);
        WakeHolder(stored.ActorId);
        WakeSustainedActor(stored.ActorId);
        return true;
    }

    internal bool TransferOrder(WorkTransfer t)
    {
        ArgumentNullException.ThrowIfNull(t);
        var state=batches[t.OrderId];
        if (state.Transfer==t) return false;
        var from=minds[t.ActorId];
        var to=FreeHolder(t.Recipient);
        Require(state.Unclaimed!=true && state.Holder==t.ActorId && carrying.GetValueOrDefault(t.ActorId)==t.OrderId &&
            (state.Deposit!=null ? from.Step?.Work==null : from.Step==null && from.BusyAt!=tick && from.Place==to.Place) &&
            state.Order.Authority==t.Authority &&
            t.Revision>0 && t.Revision-1==state.Assignment,"Stale, busy or unauthorized handover.");
        Require(ActiveClaimForOrder(t.OrderId) is not { } heldClaim || heldClaim.State=="deposited",
            "Deposit or release held capacity before transferring.");
        carrying.Remove(t.ActorId);
        carrying.Add(t.Recipient,t.OrderId);
        var nextProg=state.OperationProgress is { } opProg
            ? opProg with { View=opProg.View with { Assignment=t.Revision } }
            : state.OperationProgress;
        batches[t.OrderId]=state with { Holder=t.Recipient,Assignment=t.Revision,Transfer=t,Pickup=null,OperationProgress=nextProg };
        TransferDepositedCapacityClaim(t.OrderId,t.Recipient,t.Revision);
        if (from.HelpConcerns!=null) minds[t.ActorId]=CheckRelief(from);
        if (state.ShortageTicketId is string tid)
        {
            var st=shortages[tid];
            shortages[tid]=st with { Claimant=t.Recipient,BatchAssignment=t.Revision,ClaimRevision=st.ClaimRevision+1,
                ClaimExpiresAt=null,LastClaim=null };
        }
        WakeHolder(t.Recipient);
        WakeDueAssetHoldersForOrder(t.OrderId, t.ActorId);
        return true;
    }

    internal WorkFact? OrderFact(FactQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var fact=batches[query.OrderId].Fact;
        return fact?.Witness==query.Witness ? fact : null;
    }

    internal bool ReturnOrder(WorkReturn receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var b=batches[receipt.OrderId];
        if (b.Returned==receipt) return false;
        var m=minds[b.Holder];
        bool placeConfirmed=b.Deposit is {} d ?
            m.Step?.Work==null && receipt.SiteId==d.SiteId && receipt.ReclaimedBy==d.Source :
            m.Step==null && receipt.SiteId==m.Place && receipt.ReclaimedBy==null;
        Require(b.Unclaimed!=true && placeConfirmed && carrying.GetValueOrDefault(b.Holder)==receipt.OrderId &&
            receipt.ActorId==b.Holder && receipt.DepositRevision==b.DepositRevision && receipt.Assignment==b.Assignment &&
            receipt.Authority==b.Order.Authority && receipt.SubjectId==b.Order.SubjectId &&
            receipt.Quantity==b.Order.Quantity && receipt.Condition==b.Condition,"Unconfirmed return.");
        carrying.Remove(b.Holder);
        batches[receipt.OrderId]=b with { Returned=receipt,ReturnedAt=RuntimeRetainSettledOrders is < 4096 ? tick : null,Deposit=null,Pickup=null,OperationProgress=null };
        ReleaseOrderCapacityClaim(receipt.OrderId);
        if (m.HelpConcerns!=null) minds[b.Holder]=CheckRelief(m);
        if (b.ShortageTicketId is string tid)
        {
            var st=shortages[tid];
            shortages[tid]=st with { Status="returned",Claimant=null,ClaimedAt=null,ClaimExpiresAt=null,
                LastClaim=null,LastRelease=null,LastReleaseReason="returned",LastTimeoutActor=null,LastTimeoutTick=null };
        }
        WakeDueAssetHoldersForOrder(receipt.OrderId, b.Holder);
        return true;
    }
}
