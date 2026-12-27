namespace SocietySim.Hosting;

public sealed record InspectActorRequest(
    string ActorId,
    string View = "world",
    string? ObserverId = null,
    long? AsOfTick = null,
    int MemoryLimit = 32,
    int ChronicleLimit = 32)
{
    public string? MemoryOrderBy { get; init; }
}

public sealed record ActorPublicIdentity(
    string ActorId,
    string? HostKey,
    string? Kind,
    string[] Roles,
    string[] Affiliations,
    string[] Tags,
    string[] Capabilities,
    string? Status,
    string? Stage,
    string? HomeSite,
    string? HouseholdId,
    string[] CoalitionIds,
    string? PendingActionId,
    string? ActiveStepPurpose);

public sealed record ActorCustodyTruth(
    string? Site,
    string? InTransitCaravanId,
    Lot[] OwnedLots,
    Lot[] HeldLots,
    Cargo[] ActiveOrders);

public sealed record ActorTruthSection(
    AccountBalance? Balance,
    ActorLifecycle? Lifecycle,
    HouseholdRecordView? Household,
    ActorCustodyTruth Custody,
    ActorSkillView[] Skills,
    ApprenticeshipView[] Apprenticeships,
    CrewProjectView[] CrewProjects,
    Disposition? Personality,
    DeceptionRecord[] Deceptions,
    int MemoryCount)
{
    public NeedPressureView[]? Needs { get; init; }
    public ActorInclinationDiagnostics? Inclinations { get; init; }
    public string[]? Traits { get; init; }
    public string[]? ChoiceTraits { get; init; }
}

public sealed record ActorEpistemicSection(
    string Perspective,
    string? ObserverId,
    Belief[] Beliefs,
    SocialReport[] Reports,
    Relationship[] Relationships,
    Circle[] Groups,
    ActorAffectView? Affect,
    Recollection[] Memories,
    DeceptionRecord[] KnownDeceptions,
    ChronicleStatusView? Chronicle)
{
    public ActorInclinationDiagnostics? Inclinations { get; init; }
    public SensorContactView[]? SensorContacts { get; init; }
    public string[]? Traits { get; init; }
    public string[]? ChoiceTraits { get; init; }
    public RoutineMemorySummary[]? RoutineSummaries { get; init; }
}

public sealed record ActorInspectionView(
    string ActorId,
    string View,
    long AsOfTick,
    string[] EnabledModules,
    ActorPublicIdentity Identity,
    ActorTruthSection? Truth,
    ActorEpistemicSection Epistemic);

internal sealed partial class Behavior
{
    internal (bool Known, string? Site, string? PendingActionId, string? ActiveStepPurpose) InspectorSiteState(string actorId)
    {
        bool hasActor = actors.TryGetValue(actorId, out var participant);
        bool hasMind = minds.TryGetValue(actorId, out var mind);
        string? pendingAction = participant?.Last is { State: "pending", Intent: { } intent } ? intent.ActionId : null;
        string? site = mind?.Place;
        string? stepPurpose = mind?.Step?.Purpose;
        return (hasActor || hasMind, site, pendingAction, stepPurpose);
    }
}

public sealed partial class EngineSession
{
    private const long InspectorMaxTick = 1_000_000_000_000;
    private const int InspectorMaxMemoryLimit = 512;
    private const int InspectorMaxChronicleLimit = 256;

    public ActorInspectionView InspectActor(InspectActorRequest request)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        if (request.ObserverId != null) ModuleCatalog.CheckId(request.ObserverId, "observerId");
        if (request.View is not ("world" or "actor"))
            throw new ArgumentException("Select view 'world' or 'actor'.");
        if (request.View == "world" && request.ObserverId != null)
            throw new ArgumentException("Do not supply observerId with world view.");
        if (request.AsOfTick is < 0 or > InspectorMaxTick)
            throw new ArgumentException("Supply a nonnegative asOfTick within bounds.");
        if (request.MemoryLimit is < 0 or > InspectorMaxMemoryLimit)
            throw new ArgumentException($"Supply memoryLimit between 0 and {InspectorMaxMemoryLimit}.");
        if (request.ChronicleLimit is < 0 or > InspectorMaxChronicleLimit)
            throw new ArgumentException($"Supply chronicleLimit between 0 and {InspectorMaxChronicleLimit}.");
        if (request.MemoryOrderBy is not (null or "recent" or "weight"))
            throw new ArgumentException("Select memoryOrderBy 'recent' or 'weight'.");

        // The latest tick is that of any event, also of a private one. The daily clock moves with those too.
        if (request.AsOfTick == null && request.ObserverId != null && affect?.HasDailyPolicy == true)
            throw new ArgumentException("Supply asOfTick for an observer when there's daily mood.");
        long asOf = request.AsOfTick ?? LastEventTick();
        var identity = identities?.Resolve(new(ActorId: request.ActorId));
        var lc = lifecycle?.View(new(ActorId: request.ActorId)).Actors.FirstOrDefault();
        var hhList = households?.View(new(ActorId: request.ActorId, AsOfTick: asOf)).Households ?? [];
        var hh = hhList.FirstOrDefault(h => !h.Dissolved) ?? hhList.FirstOrDefault();
        var behav = behavior?.InspectorSiteState(request.ActorId) ?? default;
        var skillRows = skills?.SkillStatus(new(ActorId: request.ActorId, AsOfTick: asOf)).Skills ?? [];
        var appRows = skills?.ApprenticeshipStatus(new(ActorId: request.ActorId)).Contracts ?? [];
        var projRows = skills?.CrewProjectStatus(new(ActorId: request.ActorId)).Projects ?? [];
        var coalitionsAll = coalitions?.View(new(ActorId: request.ActorId, AsOfTick: asOf), ActiveDepSeq).Coalitions ?? [];
        string[] coalitionIds = coalitionsAll
            .Where(c => !c.Dissolved)
            .Select(c => c.CoalitionId)
            .ToArray();
        string? inTransitCaravanId = settlementNetwork?.InTransitCaravanId(request.ActorId);

        var tradeView = commerce?.View();
        Lot[] ownedLots = tradeView?.Lots.Where(l => l.Owner == request.ActorId).ToArray() ?? [];
        Lot[] heldLots = tradeView?.Lots.Where(l => l.Holder == request.ActorId).ToArray() ?? [];
        Cargo[] activeOrders = tradeView?.Orders
            .Where(o => o.Buyer == request.ActorId || o.Seller == request.ActorId || o.Carrier == request.ActorId)
            .ToArray() ?? [];

        bool knownActor =
            identity != null ||
            memory?.Registered(request.ActorId) == true ||
            social?.KnowsActor(request.ActorId) == true ||
            economy?.Exists(request.ActorId) == true ||
            lc != null ||
            hh != null ||
            behav.Known ||
            skillRows.Length > 0 ||
            appRows.Length > 0 ||
            projRows.Length > 0 ||
            coalitionsAll.Length > 0 ||
            inTransitCaravanId != null ||
            ownedLots.Length > 0 ||
            heldLots.Length > 0 ||
            activeOrders.Length > 0 ||
            (chronicle != null && chronicle.Query(new(View: "world", InvolvingActor: request.ActorId, Limit: 1),
                long.MaxValue, null).TotalEntries > 0);
        if (!knownActor)
            throw new ArgumentException($"Unknown actor '{request.ActorId}'.");

        bool externalObserver = request.View == "actor" && request.ObserverId != null && request.ObserverId != request.ActorId;
        var publicIdentity = new ActorPublicIdentity(
            request.ActorId,
            identity?.HostKey,
            identity?.Kind,
            identity?.Roles ?? [],
            identity?.Affiliations ?? [],
            identity?.Tags ?? [],
            identity?.Capabilities ?? [],
            lc?.Status,
            lc?.Stage,
            lc?.HomeSite ?? behav.Site,
            hh is { Dissolved: false } ? hh.HouseholdId : null,
            coalitionIds,
            externalObserver ? null : behav.PendingActionId,
            externalObserver ? null : behav.ActiveStepPurpose);

        var allActorTraits = traits?.ActorTraitIds(request.ActorId) is { Length: > 0 } rawActorTraits ? rawActorTraits : null;
        var allChoiceTraits = behavior?.LatestChoiceTraits(request.ActorId, asOf);
        var socView = social?.View(new SocialQuery(request.ActorId), asOf);
        ActorTruthSection? truth = null;
        if (request.View == "world")
        {
            AccountBalance? balance = economy != null && economy.Exists(request.ActorId)
                ? economy.Balance(request.ActorId)
                : null;
            var custody = new ActorCustodyTruth(behav.Site, inTransitCaravanId, ownedLots, heldLots, activeOrders);
            var deceptions = social?.AllDeceptionsForActor(request.ActorId, asOf) ?? [];
            int memoryCount = memory?.ActorMemoryCount(request.ActorId, asOf) ?? 0;
            var truthNeeds = behavior != null && behavior.HasTrackedNeeds(request.ActorId)
                ? behavior.NeedPressureAt(request.ActorId, asOf)
                : null;
            var worldInclinations = behavior?.InspectActorInclinations(request.ActorId, asOf, null, skills, affect, CanListenerSeeAffectEvidence);
            truth = new(
                balance,
                lc,
                hh,
                custody,
                skillRows,
                appRows,
                projRows,
                socView?.Personality,
                deceptions,
                memoryCount)
            {
                Needs = truthNeeds,
                Inclinations = worldInclinations,
                Traits = allActorTraits,
                ChoiceTraits = allChoiceTraits
            };
        }

        string perspective = request.View == "world"
            ? "world"
            : externalObserver ? "observer" : "self";
        string? chroniclePovActor = request.View == "world"
            ? null
            : request.ObserverId ?? request.ActorId;
        ChronicleStatusView? chronicleView = request.ChronicleLimit == 0 || chronicle == null
            ? null
            : chronicle.Query(new(
                View: request.View == "world" ? "world" : "actor",
                ActorId: chroniclePovActor,
                AsOfTick: asOf,
                InvolvingActor: request.ActorId,
                Limit: request.ChronicleLimit), asOf, ChronicleEvidence(chroniclePovActor));

        ActorAffectView? affectView = affect?.View(
            new(request.ActorId, asOf, ListenerId: externalObserver ? request.ObserverId : null),
            CanListenerSeeAffectEvidence).Actors.FirstOrDefault();

        Belief[] beliefs;
        SocialReport[] reports;
        Relationship[] relationships;
        Circle[] groups;
        Recollection[] memories;
        DeceptionRecord[] knownDeceptions;

        if (externalObserver)
        {
            string viewer = request.ObserverId!;
            var viewerSoc = social?.View(new SocialQuery(viewer), asOf);
            beliefs = [];
            reports = [];
            relationships = viewerSoc?.Relationships.Where(r => r.Other == request.ActorId).ToArray() ?? [];
            groups = socView?.Groups.Where(g => g.Members.Contains(viewer, StringComparer.Ordinal)).ToArray() ?? [];
            memories = [];
            knownDeceptions = social?.ExposedDeceptionsForViewer(request.ActorId, viewer, asOf) ?? [];
        }
        else
        {
            beliefs = socView?.Beliefs ?? [];
            reports = socView?.Reports.Where(r => r.Received <= asOf).ToArray() ?? [];
            relationships = socView?.Relationships ?? [];
            groups = socView?.Groups ?? [];
            memories = memory?.RecallAsOf(request.ActorId, asOf, request.MemoryLimit, request.MemoryOrderBy, request.AsOfTick ?? LastEventTick()) ?? [];
            knownDeceptions = social?.AllDeceptionsForActor(request.ActorId, asOf) ?? [];
        }

        RoutineMemorySummary[]? routineSummaries = !externalObserver && memory is { HasMemoryPolicy: true }
            ? (!memory.Registered(request.ActorId) || request.MemoryLimit <= 0
                ? []
                : memory.RecallSummaries(request.ActorId, Math.Min(256, request.MemoryLimit), asOfTick: asOf))
            : null;

        string? incListener = externalObserver
            ? request.ObserverId
            : request.View == "world" ? null : request.ActorId;
        var epistemicInclinations = behavior?.InspectActorInclinations(
            request.ActorId, asOf, incListener, skills, affect, CanListenerSeeAffectEvidence);
        var sensorContacts = sensors?.VisibleContactsForInspector(
            request.ActorId, externalObserver ? request.ObserverId : null, asOf, identities!);

        var visibleActorTraits = externalObserver
            ? traits?.VisibleTraitsFor(allActorTraits, request.ObserverId, request.ActorId)
            : allActorTraits;
        var visibleChoiceTraits = externalObserver
            ? traits?.VisibleTraitsFor(allChoiceTraits, request.ObserverId, request.ActorId)
            : allChoiceTraits;

        var epistemic = new ActorEpistemicSection(
            perspective,
            request.ObserverId,
            beliefs,
            reports,
            relationships,
            groups,
            affectView,
            memories,
            knownDeceptions,
            chronicleView)
        {
            Inclinations = epistemicInclinations,
            SensorContacts = sensorContacts,
            Traits = visibleActorTraits,
            ChoiceTraits = visibleChoiceTraits,
            RoutineSummaries = routineSummaries
        };

        return new(
            request.ActorId,
            request.View,
            asOf,
            active.Order(StringComparer.Ordinal).ToArray(),
            publicIdentity,
            truth,
            epistemic);
    }
}
