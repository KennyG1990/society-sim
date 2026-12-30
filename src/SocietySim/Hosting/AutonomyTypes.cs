namespace SocietySim.Hosting;

// Actor vocabulary and world geometry are data. Mixed execution allows per-actor handoff.
public sealed record Site(string SiteId, string[] Neighbors, string[] Targets)
{
    public bool? Sheltered { get; init; }
    public string[]? Tags { get; init; }
    /// <summary>What the place is like, in whole numbers. The host decides what they mean.</summary>
    public Dictionary<string, int>? Attributes { get; init; }
    public SiteRelation[]? Relations { get; init; }
}
public sealed record TrialLaw(string ResourceId, int Resistance, int Leverage);
public sealed record Habitat(Site[] Sites, TrialLaw[]? Trials = null, string Execution = "sim", int Retention = 100)
{
    public bool? AttributeCauses { get; init; }
}
public sealed record Enrollment(string ActorId, string Home, int Threshold = 75, int Importance = 0, bool Share = true)
{
    public DiscretionaryPolicy? Discretionary { get; init; }
    /// <summary>True if they only know what they can do, and find out by themselves what it does for them.</summary>
    public bool? Learns { get; init; }
    /// <summary>What draws them or puts them off before they've tried anything.</summary>
    public Instinct[]? Instincts { get; init; }
    public bool Equals(Enrollment? other) => other != null && (ActorId, Home, Threshold, Importance, Share, Learns) == (other.ActorId, other.Home, other.Threshold, other.Importance, other.Share, other.Learns) &&
        Discretionary == other.Discretionary && (Instincts ?? []).SequenceEqual(other.Instincts ?? []);
    public override int GetHashCode() => HashCode.Combine(ActorId, Home);
}
public sealed record Passage(string From, string To, bool Open, long Revision);
public sealed record AdvanceRequest(long Until, int Budget, long Batch, string? ContextId = null)
{
    public string? SessionId { get; init; }
}
public sealed record HostResult(string ActorId, string Token, bool Success)
{
    public int? Elapsed { get; init; }
    public WorkProof? Work { get; init; }
    public AssetProof? Asset { get; init; }
    public string? Disposition { get; init; }
    public int? RetryAfterTicks { get; init; }
    public string? ReasonCode { get; init; }
    public bool? ClampNeedUnderflow { get; init; }
    public bool? OutcomePending { get; init; }
}
public sealed record MindQuery(string? ActorId = null);
public sealed record Sighting(string SiteId, long Tick, string[] Exits, SeenTarget[] Targets)
{
    public RouteCost[]? Costs { get; init; }
    public string[]? Closed { get; init; }
    public string[]? Removed { get; init; }
    /// <summary>
    /// Ways that a border hid at that moment. The person doesn't know that there's anything, so this is only for judging what the look can say.
    /// It's null if nothing was written down, and empty if nothing was hidden.
    /// </summary>
    [System.Text.Json.Serialization.JsonInclude] internal string[]? Hidden { get; init; }
    public bool? Sheltered { get; init; }
    public string[]? Tags { get; init; }
    public Dictionary<string, int>? Attributes { get; init; }
    public SiteRelation[]? Relations { get; init; }
}
public sealed record SeenTarget(string TargetId, string ResourceId, int Available);
public sealed record Experience(string ActionId, int Version, string TargetId, int Wins, int Losses)
{
    /// <summary>When they learned of the last result that counted, if that was a failure and the record shows no success. An old success can drop out of it. A test that narrows down how something is done isn't a failure.</summary>
    public long? FailedAt { get; init; }
}
/// <summary>What they've learned about a storm that has driven them back under a roof.</summary>
/// <param name="Severity">How strong it is now.</param>
/// <param name="Since">Since when it's as strong as that.</param>
/// <param name="Wind">How it was before that, the latest last.</param>
/// <param name="Wins">How often they've done what they went out for although the calm was hardly long enough.</param>
/// <param name="Losses">How often it has driven them back from such a trip.</param>
public sealed record FeltStorm(int Severity, long Since, Gust[] Wind, int Wins, int Losses)
{
    /// <summary>They're out on such a trip, and this is where they want to do something.</summary>
    public string? Risky { get; init; }
    /// <summary>When they'd be there.</summary>
    public long? Arrives { get; init; }
    /// <summary>When the last such trip failed. After a while they try it once more.</summary>
    public long? FailedAt { get; init; }
}
public sealed record Gust(int Severity, int Ticks);
/// <summary>How often they got in for a long activity and how often not. Whoever has never been turned away there has no record.</summary>
public sealed record StayExperience(string ActivityId, int Version, int Wins, int Losses)
{
    /// <summary>When they were turned away last, if they've never got in since.</summary>
    public long? FailedAt { get; init; }
}
public sealed record Technique(string ResourceId, int Low, int High, int Tests, int? Setting = null,
    string? Source = null, string? Teacher = null, long? LearnedAt = null, long? VerifiedAt = null);
public sealed record StepCause(
    string Kind,
    string ReferenceId,
    string? SubjectId = null,
    string? SiteId = null,
    long? Tick = null,
    int? Weight = null);

public sealed record StepAttribution(
    string PrimaryKind,
    StepCause[] Causes,
    string? PrimaryId = null)
{
    public bool Equals(StepAttribution? other) =>
        other is not null &&
        PrimaryKind == other.PrimaryKind &&
        PrimaryId == other.PrimaryId &&
        (Causes == null ? other.Causes == null : other.Causes != null && Causes.SequenceEqual(other.Causes));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(PrimaryKind, StringComparer.Ordinal);
        hash.Add(PrimaryId, StringComparer.Ordinal);
        if (Causes != null) foreach (var c in Causes) hash.Add(c);
        return hash.ToHashCode();
    }
}

public sealed record ActionSuppression(
    string ActionId,
    int Version,
    string TargetId,
    string Disposition,
    long RecordedAt,
    int MapRevision,
    long TargetSupplyRevision,
    long? Until = null,
    long? TargetReconciliationRevision = null,
    string? ReasonCode = null);

public sealed record PendingStep(string Token, string Purpose, string Destination, long DueTick,
    string? TargetId = null, string? ActionId = null, int? Setting = null, string? NextAction = null, string? ContextId = null)
{
    public int? MapRevision { get; init; }
    public int? TravelTicks { get; init; }
    public string? JourneyProof { get; init; }
    public string? Cargo { get; init; }
    public WorkIntent? Work { get; init; }
    public AssetIntent? Asset { get; init; }
    public string? RightProposalId { get; init; }
    public string? RightId { get; init; }
    public StepAttribution? Attribution { get; init; }
    /// <summary>What it was worth to them to set off, if they did it for a goal of their own.</summary>
    public long? Worth { get; init; }
}
public sealed record LifeEvent(string ActorId, long Tick, string Kind, string SiteId, PendingStep? Step = null);
public sealed record AdvanceResult(long Batch, long Tick, bool CaughtUp, int Waiting, LifeEvent[] Events);
public sealed record Mind(Enrollment Profile, string Place, long Due, long Turns, int Priority,
    Sighting[] Sightings, Experience[] Experience, Technique[] Techniques,
    PendingStep? Step = null, bool Waiting = false, HostResult? LastReceipt = null, LifeEvent? LastResult = null)
{
    public ExecutionOwner? Owner { get; init; }
    public SearchResultView? Search { get; init; }
    public GoalState[]? Goals { get; init; }
    public DirectionState[]? Directions { get; init; }
    public HelpState? Help { get; init; }
    public HelpConcernState[]? HelpConcerns { get; init; }
    public long? BusyAt { get; init; }
    public ActivityProgress? Progress { get; init; }
    public ChoiceReason? Choice { get; init; }
    public string? ContactCursor { get; init; }
    public long? RetiredAt { get; init; }
    public JourneyStop? LastStop { get; init; }
    public TerminalRecord? Terminal { get; init; }
    public ShelterState? Shelter { get; init; }
    /// <summary>What they've learned about a storm that drove them back.</summary>
    public FeltStorm? Storm { get; init; }
    /// <summary>What they've learned about places where they were turned away.</summary>
    public StayExperience[]? Stays { get; init; }
    /// <summary>What they're looking for because they know of nothing that helps, and where they've been since.</summary>
    public Lookout? Lookout { get; init; }
    /// <summary>What they've found out about what things do for them.</summary>
    public FoundOut[]? Findings { get; init; }
    /// <summary>Where they waited to go on with their order, while they're away from there.</summary>
    public WaitingPlace? WaitsAt { get; init; }
    /// <summary>Where they had looked for shelter before they did something else. The storm still goes on.</summary>
    public ShelterState? Looked { get; init; }
    public DiscretionaryState? Discretionary { get; init; }
    public ActionSuppression[]? Suppressions { get; init; }
    public DelayedOutcomes? Delayed { get; init; }
}
public sealed record WaitingPlace(string SiteId, string OrderId)
{
    /// <summary>The roads at places they've passed since and would have forgotten by now, so that they find the way back.</summary>
    public ShelterRoads[]? Roads { get; init; }
}
public sealed record AutonomyView(long Tick, long Batch, int Population, int Waiting, long? NextTick, Mind? Actor = null);

internal sealed record FoldedEdge(string From, string To);
internal sealed record FoldedTravelCost(string From, string To, int Ticks);
internal sealed record FoldedRevisionEntry(string Key, int Revision);
internal sealed record FoldedEdgeRevision(string From, string To, int Revision);
internal sealed record FoldedTrip(string ActorId, int Ticks);
internal sealed record FoldedHabitat(
    int FoldedThroughRevision,
    Site[] Sites,
    string[] RetiredSites,
    FoldedEdge[] Disconnected,
    FoldedTravelCost[] TravelCosts,
    FoldedEdgeRevision[] BrokenAt,
    string[] Detached,
    FoldedRevisionEntry[] DetachedAt,
    Dictionary<int, string>? FoldedHashes = null)
{
    // The trips under way that are older than this map, with how long their road was when they began.
    public FoldedTrip[]? Trips { get; init; }
}

internal sealed record AutonomyImage(Habitat Setup, Mind[] Minds, Passage[] Passages,
    AdvanceRequest? LastRequest = null, AdvanceResult? LastBatch = null, HabitatChange[]? Changes=null,
    RouteBook[]? Journeys=null,WorkImage? Work=null,AgreementImage? Agreements=null,
    StopRecord[]? Stops=null,ExternalFence[]? Fences=null)
{
    public FoldedHabitat? FoldedMap { get; init; }
    public HazardRecord[]? Hazards { get; init; }
    public AssetImage? Assets { get; init; }
    public SustainedActivityImage? Sustained { get; init; }
    public StepCancellationRecord[]? StepCancellations { get; init; }
    public string[]? StepCancellationEvidenceIds { get; init; }
    public ExecutionPreemptionRecord[]? ExecutionPreemptions { get; init; }
}

internal readonly record struct Wake(long Due, int Stage, int Priority, string Actor) : IComparable<Wake>
{
    public int CompareTo(Wake other)
    {
        int byTime = Due.CompareTo(other.Due);
        if (byTime != 0) return byTime;
        int byStage = Stage.CompareTo(other.Stage);
        if (byStage != 0) return byStage;
        int byPriority = other.Priority.CompareTo(Priority);
        return byPriority != 0 ? byPriority : string.CompareOrdinal(Actor, other.Actor);
    }
}
