using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace SocietySim.Hosting;

public sealed record UpbringingStageSpec(
    string StageId,
    long StartAfterTicks,
    bool NeedsCare,
    bool CanWork,
    string[]? AllowedIntentKinds = null)
{
    public bool Equals(UpbringingStageSpec? other) =>
        other is not null &&
        StageId == other.StageId &&
        StartAfterTicks == other.StartAfterTicks &&
        NeedsCare == other.NeedsCare &&
        CanWork == other.CanWork &&
        UpbringingHelpers.SeqEqual(AllowedIntentKinds, other.AllowedIntentKinds);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(StageId, StringComparer.Ordinal);
        h.Add(StartAfterTicks);
        h.Add(NeedsCare);
        h.Add(CanWork);
        UpbringingHelpers.AddSeqHash(ref h, AllowedIntentKinds);
        return h.ToHashCode();
    }
}

public sealed record UpbringingPolicyRequest(
    string EventId,
    long Tick,
    long GestationTicks,
    long RefusalCooldownTicks,
    long LossMemoryTicks,
    string AdultStage,
    UpbringingStageSpec[] Stages,
    int MinRoomReserve = 1,
    int MinFoodReserve = 1,
    int LaterThreshold = 350,
    int NowThreshold = 650,
    int AgreementThreshold = 600,
    int MaxUnmetNeedForParenthood = 700,
    int MinPartnerTrust = 40,
    int MinPartnerAffinity = -10,
    int PracticeCarryBps = 2500,
    int MaxCarriedSkillLevel = 400,
    int LearnedWeightBps = 4000,
    int LikingWeightBps = 3500,
    int SettlementLackWeightBps = 2500,
    int DefaultDeclineThreshold = 250,
    string? SeedSalt = null)
{
    public bool Equals(UpbringingPolicyRequest? other) =>
        other is not null &&
        EventId == other.EventId &&
        Tick == other.Tick &&
        GestationTicks == other.GestationTicks &&
        RefusalCooldownTicks == other.RefusalCooldownTicks &&
        LossMemoryTicks == other.LossMemoryTicks &&
        AdultStage == other.AdultStage &&
        MinRoomReserve == other.MinRoomReserve &&
        MinFoodReserve == other.MinFoodReserve &&
        LaterThreshold == other.LaterThreshold &&
        NowThreshold == other.NowThreshold &&
        AgreementThreshold == other.AgreementThreshold &&
        MaxUnmetNeedForParenthood == other.MaxUnmetNeedForParenthood &&
        MinPartnerTrust == other.MinPartnerTrust &&
        MinPartnerAffinity == other.MinPartnerAffinity &&
        PracticeCarryBps == other.PracticeCarryBps &&
        MaxCarriedSkillLevel == other.MaxCarriedSkillLevel &&
        LearnedWeightBps == other.LearnedWeightBps &&
        LikingWeightBps == other.LikingWeightBps &&
        SettlementLackWeightBps == other.SettlementLackWeightBps &&
        DefaultDeclineThreshold == other.DefaultDeclineThreshold &&
        SeedSalt == other.SeedSalt &&
        UpbringingHelpers.SeqEqual(Stages, other.Stages);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(EventId, StringComparer.Ordinal);
        h.Add(Tick);
        h.Add(GestationTicks);
        h.Add(RefusalCooldownTicks);
        h.Add(LossMemoryTicks);
        h.Add(AdultStage, StringComparer.Ordinal);
        h.Add(MinRoomReserve);
        h.Add(MinFoodReserve);
        h.Add(LaterThreshold);
        h.Add(NowThreshold);
        h.Add(AgreementThreshold);
        h.Add(MaxUnmetNeedForParenthood);
        h.Add(MinPartnerTrust);
        h.Add(MinPartnerAffinity);
        h.Add(PracticeCarryBps);
        h.Add(MaxCarriedSkillLevel);
        h.Add(LearnedWeightBps);
        h.Add(LikingWeightBps);
        h.Add(SettlementLackWeightBps);
        h.Add(DefaultDeclineThreshold);
        h.Add(SeedSalt, StringComparer.Ordinal);
        UpbringingHelpers.AddSeqHash(ref h, Stages);
        return h.ToHashCode();
    }
}

public sealed record KinshipLinkRequest(string EventId, long Tick, string ActorA, string ActorB, string Kind);

public sealed record WishEventModifier(string Code, int Delta, string? Detail = null, long? ExpiresAtTick = null);

public sealed record ChildWishContextRequest(
    string EventId,
    long Tick,
    string? HouseholdId = null,
    string? ActorId = null,
    int? RoomReserve = null,
    int? FoodReserve = null,
    int? WarmthScore = null,
    int? UnmetNeedPressure = null,
    int? BaseWishOverride = null,
    WishEventModifier[]? Modifiers = null)
{
    public bool Equals(ChildWishContextRequest? other) =>
        other is not null &&
        EventId == other.EventId &&
        Tick == other.Tick &&
        HouseholdId == other.HouseholdId &&
        ActorId == other.ActorId &&
        RoomReserve == other.RoomReserve &&
        FoodReserve == other.FoodReserve &&
        WarmthScore == other.WarmthScore &&
        UnmetNeedPressure == other.UnmetNeedPressure &&
        BaseWishOverride == other.BaseWishOverride &&
        UpbringingHelpers.SeqEqual(Modifiers, other.Modifiers);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(EventId, StringComparer.Ordinal);
        h.Add(Tick);
        h.Add(HouseholdId, StringComparer.Ordinal);
        h.Add(ActorId, StringComparer.Ordinal);
        h.Add(RoomReserve);
        h.Add(FoodReserve);
        h.Add(WarmthScore);
        h.Add(UnmetNeedPressure);
        h.Add(BaseWishOverride);
        UpbringingHelpers.AddSeqHash(ref h, Modifiers);
        return h.ToHashCode();
    }
}

public sealed record ChildWishQuery(
    string ActorId,
    long AsOfTick,
    string? PartnerId = null,
    int? RoomReserve = null,
    int? FoodReserve = null,
    int? WarmthScore = null,
    int? UnmetNeedPressure = null);

public sealed record UpbringingReason(string Code, int Delta, string Source, string? Detail = null);

public sealed record ChildWishView(
    string ActorId,
    long AsOfTick,
    string Wish,
    int Score,
    int BaseWish,
    int UnmetNeedPressure,
    UpbringingReason[] Reasons,
    int? RoomReserve = null,
    int? FoodReserve = null,
    int? WarmthScore = null);

public sealed record ParenthoodProposalRequest(
    string EventId,
    long Tick,
    string ProposerId,
    string PartnerId,
    int? RoomReserve = null,
    int? FoodReserve = null,
    int? WarmthScore = null,
    int? ProposerUnmetNeed = null,
    int? PartnerUnmetNeed = null,
    string? CarrierParentId = null,
    string? ExpectancyId = null);

public sealed record PartnerParenthoodAnswer(
    string ActorId,
    string Decision,
    string Wish,
    int Score,
    UpbringingReason[] Reasons,
    string? WaitCode = null)
{
    public bool Equals(PartnerParenthoodAnswer? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        Decision == other.Decision &&
        Wish == other.Wish &&
        Score == other.Score &&
        WaitCode == other.WaitCode &&
        UpbringingHelpers.SeqEqual(Reasons, other.Reasons);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(ActorId, StringComparer.Ordinal);
        h.Add(Decision, StringComparer.Ordinal);
        h.Add(Wish, StringComparer.Ordinal);
        h.Add(Score);
        h.Add(WaitCode, StringComparer.Ordinal);
        UpbringingHelpers.AddSeqHash(ref h, Reasons);
        return h.ToHashCode();
    }
}

public sealed record ParenthoodProposalResult(
    bool Applied,
    string Outcome,
    string EventId,
    long Tick,
    string ProposerId,
    string PartnerId,
    string? HouseholdId = null,
    string? ExpectancyId = null,
    long? DueTick = null,
    long? RetryAfterTick = null,
    string? PriorRefusalEventId = null,
    string? IneligibleReason = null,
    PartnerParenthoodAnswer? Proposer = null,
    PartnerParenthoodAnswer? Partner = null);

public sealed record ConfirmBirthRequest(
    string EventId,
    long Tick,
    string ExpectancyId,
    string ChildActorId,
    string GuardianId,
    string? Stage = null,
    string? HomeSite = null,
    string? LifecycleEventId = null);

public sealed record ConfirmBirthResult(
    bool Applied,
    string EventId,
    string ExpectancyId,
    string ChildActorId,
    string GuardianId,
    string Stage,
    long BirthAnchorTick,
    long ConfirmedTick,
    string LifecycleEventId,
    string? HomeSite = null);

public sealed record ChildhoodIntentOption(
    string ActivityId,
    string Kind,
    string? SkillDomain = null,
    string? MentorId = null,
    int BaseAppeal = 500,
    int Wage = 0);

public sealed record ChildhoodIntentQuery(string ActorId, long Tick, ChildhoodIntentOption[] Options)
{
    public bool Equals(ChildhoodIntentQuery? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        Tick == other.Tick &&
        UpbringingHelpers.SeqEqual(Options, other.Options);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(ActorId, StringComparer.Ordinal);
        h.Add(Tick);
        UpbringingHelpers.AddSeqHash(ref h, Options);
        return h.ToHashCode();
    }
}

public sealed record ChildhoodIntentOffer(
    string ActivityId,
    string Kind,
    int Score,
    UpbringingReason[] Reasons,
    string? SkillDomain = null,
    string? MentorId = null);

public sealed record ChildhoodIntentView(
    string ActorId,
    long Tick,
    string Stage,
    bool CanWork,
    bool Eligible,
    ChildhoodIntentOffer[] Offers,
    string? IneligibleReason = null);

public sealed record ChildhoodPracticeRequest(
    string EventId,
    long Tick,
    string ActorId,
    string Kind,
    string ActivityId,
    int Points,
    string? SkillDomain = null,
    string? MentorId = null,
    int Wage = 0);

public sealed record ConfirmAdulthoodRequest(
    string EventId,
    long Tick,
    string ActorId,
    bool ApplyToSkills = true,
    string? HomeSite = null,
    string? LifecycleEventId = null);

public sealed record CarriedSkillSummary(
    string SkillDomain,
    int PracticePoints,
    int CarriedLevel,
    bool AppliedToSkills);

public sealed record ConfirmAdulthoodResult(
    bool Applied,
    string EventId,
    string ActorId,
    string Stage,
    long BirthAnchorTick,
    long ConfirmedTick,
    string LifecycleEventId,
    CarriedSkillSummary[] CarriedSkills)
{
    public bool Equals(ConfirmAdulthoodResult? other) =>
        other is not null &&
        Applied == other.Applied &&
        EventId == other.EventId &&
        ActorId == other.ActorId &&
        Stage == other.Stage &&
        BirthAnchorTick == other.BirthAnchorTick &&
        ConfirmedTick == other.ConfirmedTick &&
        LifecycleEventId == other.LifecycleEventId &&
        UpbringingHelpers.SeqEqual(CarriedSkills, other.CarriedSkills);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Applied);
        h.Add(EventId, StringComparer.Ordinal);
        h.Add(ActorId, StringComparer.Ordinal);
        h.Add(Stage, StringComparer.Ordinal);
        h.Add(BirthAnchorTick);
        h.Add(ConfirmedTick);
        h.Add(LifecycleEventId, StringComparer.Ordinal);
        UpbringingHelpers.AddSeqHash(ref h, CarriedSkills);
        return h.ToHashCode();
    }
}

public sealed record WorkCandidate(
    string TradeId,
    string SkillDomain,
    int SettlementDeficit,
    int MinSkillLevel = 0);

public sealed record AdultWorkChoiceRequest(
    string ActorId,
    long Tick,
    WorkCandidate[] Candidates,
    string? EventId = null,
    bool RecordChoice = false,
    int? DeclineThreshold = null)
{
    public bool Equals(AdultWorkChoiceRequest? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        Tick == other.Tick &&
        EventId == other.EventId &&
        RecordChoice == other.RecordChoice &&
        DeclineThreshold == other.DeclineThreshold &&
        UpbringingHelpers.SeqEqual(Candidates, other.Candidates);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(ActorId, StringComparer.Ordinal);
        h.Add(Tick);
        h.Add(EventId, StringComparer.Ordinal);
        h.Add(RecordChoice);
        h.Add(DeclineThreshold);
        UpbringingHelpers.AddSeqHash(ref h, Candidates);
        return h.ToHashCode();
    }
}

public sealed record WorkCandidateScore(
    string TradeId,
    string SkillDomain,
    int Score,
    int LearnedScore,
    int LikingScore,
    int SettlementLackScore,
    int PracticePoints,
    int CurrentSkillLevel,
    bool Eligible,
    string? IneligibleReason = null);

public sealed record AdultWorkChoiceResult(
    string ActorId,
    long Tick,
    bool Declined,
    WorkCandidateScore[] Ranked,
    string? ChosenTradeId = null,
    string? DeclineReason = null)
{
    public bool Equals(AdultWorkChoiceResult? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        Tick == other.Tick &&
        Declined == other.Declined &&
        ChosenTradeId == other.ChosenTradeId &&
        DeclineReason == other.DeclineReason &&
        UpbringingHelpers.SeqEqual(Ranked, other.Ranked);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(ActorId, StringComparer.Ordinal);
        h.Add(Tick);
        h.Add(Declined);
        h.Add(ChosenTradeId, StringComparer.Ordinal);
        h.Add(DeclineReason, StringComparer.Ordinal);
        UpbringingHelpers.AddSeqHash(ref h, Ranked);
        return h.ToHashCode();
    }
}

public sealed record UpbringingAdvanceRequest(string EventId, long Tick);

public sealed record DueBirthNotice(
    string ExpectancyId,
    string HouseholdId,
    string ParentA,
    string ParentB,
    long AgreedTick,
    long DueTick,
    string? CarrierParentId = null);

public sealed record StageDueNotice(
    string ChildActorId,
    string CurrentStage,
    string TargetStage,
    long DueTick,
    bool NeedsCare,
    bool CanWork);

public sealed record CareGapNotice(
    string DependentId,
    string Status,
    string[] CandidateGuardianIds,
    string? RecommendedGuardianId = null,
    string? HomeSite = null)
{
    public bool Equals(CareGapNotice? other) =>
        other is not null &&
        DependentId == other.DependentId &&
        Status == other.Status &&
        RecommendedGuardianId == other.RecommendedGuardianId &&
        HomeSite == other.HomeSite &&
        UpbringingHelpers.SeqEqual(CandidateGuardianIds, other.CandidateGuardianIds);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(DependentId, StringComparer.Ordinal);
        h.Add(Status, StringComparer.Ordinal);
        h.Add(RecommendedGuardianId, StringComparer.Ordinal);
        h.Add(HomeSite, StringComparer.Ordinal);
        UpbringingHelpers.AddSeqHash(ref h, CandidateGuardianIds);
        return h.ToHashCode();
    }
}

public sealed record UpbringingAdvanceResult(
    bool Applied,
    long Tick,
    DueBirthNotice[] DueBirths,
    StageDueNotice[] StageTransitions,
    CareGapNotice[] CareGaps,
    string[] CancelledExpectancyIds)
{
    public bool Equals(UpbringingAdvanceResult? other) =>
        other is not null &&
        Applied == other.Applied &&
        Tick == other.Tick &&
        UpbringingHelpers.SeqEqual(DueBirths, other.DueBirths) &&
        UpbringingHelpers.SeqEqual(StageTransitions, other.StageTransitions) &&
        UpbringingHelpers.SeqEqual(CareGaps, other.CareGaps) &&
        UpbringingHelpers.SeqEqual(CancelledExpectancyIds, other.CancelledExpectancyIds);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Applied);
        h.Add(Tick);
        UpbringingHelpers.AddSeqHash(ref h, DueBirths);
        UpbringingHelpers.AddSeqHash(ref h, StageTransitions);
        UpbringingHelpers.AddSeqHash(ref h, CareGaps);
        UpbringingHelpers.AddSeqHash(ref h, CancelledExpectancyIds);
        return h.ToHashCode();
    }
}

public sealed record UpbringingQuery(string? ActorId = null, string? HouseholdId = null, long? AsOfTick = null);

public sealed record ExpectancyView(
    string ExpectancyId,
    string HouseholdId,
    string ParentA,
    string ParentB,
    long AgreedTick,
    long DueTick,
    string Status,
    string AgreementEventId,
    string? CarrierParentId = null,
    long? DueDetectedTick = null,
    long? ConfirmedTick = null,
    string? ChildActorId = null,
    string? BirthEventId = null,
    long? CancelledTick = null,
    string? CancelReason = null,
    string? PolicyEventId = null);

public sealed record PairRefusalView(
    string ActorA,
    string ActorB,
    string LastEventId,
    long Tick,
    long RetryAfterTick,
    string? WaitCodeA = null,
    string? WaitCodeB = null,
    string? PolicyEventId = null);

public sealed record ChildPracticeTotalsView(string SkillDomain, int Points, int Sessions);

public sealed record ChildUpbringingView(
    string ChildActorId,
    long BirthAnchorTick,
    int TotalPracticeSessions,
    ChildPracticeTotalsView[] PracticeByDomain,
    string? ExpectancyId = null,
    string? ParentA = null,
    string? ParentB = null,
    string? HouseholdId = null,
    long? ConfirmedTick = null,
    long? MaturedAtTick = null,
    CarriedSkillSummary[]? CarriedSkills = null);

public sealed record UpbringingStatusView(
    long Tick,
    ExpectancyView[] Expectancies,
    PairRefusalView[] Refusals,
    ChildUpbringingView[] Children,
    KinshipLinkRequest[] Kinship,
    AdultWorkChoiceResult[] WorkChoices,
    UpbringingPolicyRequest? Policy = null);

internal sealed record HouseholdWishSnapshot(
    string HouseholdId,
    long Tick,
    WishEventModifier[] Modifiers,
    int? RoomReserve = null,
    int? FoodReserve = null,
    int? WarmthScore = null)
{
    public bool Equals(HouseholdWishSnapshot? other) =>
        other is not null &&
        HouseholdId == other.HouseholdId &&
        Tick == other.Tick &&
        RoomReserve == other.RoomReserve &&
        FoodReserve == other.FoodReserve &&
        WarmthScore == other.WarmthScore &&
        UpbringingHelpers.SeqEqual(Modifiers, other.Modifiers);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(HouseholdId, StringComparer.Ordinal);
        h.Add(Tick);
        h.Add(RoomReserve);
        h.Add(FoodReserve);
        h.Add(WarmthScore);
        UpbringingHelpers.AddSeqHash(ref h, Modifiers);
        return h.ToHashCode();
    }
}

internal sealed record ActorWishSnapshot(
    string ActorId,
    long Tick,
    WishEventModifier[] Modifiers,
    int? RoomReserve = null,
    int? FoodReserve = null,
    int? WarmthScore = null,
    int? UnmetNeedPressure = null,
    int? BaseWishOverride = null)
{
    public bool Equals(ActorWishSnapshot? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        Tick == other.Tick &&
        RoomReserve == other.RoomReserve &&
        FoodReserve == other.FoodReserve &&
        WarmthScore == other.WarmthScore &&
        UnmetNeedPressure == other.UnmetNeedPressure &&
        BaseWishOverride == other.BaseWishOverride &&
        UpbringingHelpers.SeqEqual(Modifiers, other.Modifiers);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(ActorId, StringComparer.Ordinal);
        h.Add(Tick);
        h.Add(RoomReserve);
        h.Add(FoodReserve);
        h.Add(WarmthScore);
        h.Add(UnmetNeedPressure);
        h.Add(BaseWishOverride);
        UpbringingHelpers.AddSeqHash(ref h, Modifiers);
        return h.ToHashCode();
    }
}

internal sealed record ChildUpbringingRecord(
    string ChildActorId,
    string? ExpectancyId,
    string? ParentA,
    string? ParentB,
    string? HouseholdId,
    long BirthAnchorTick,
    long? ConfirmedTick,
    string? BirthEventId,
    long? MaturedAtTick,
    string? AdulthoodEventId,
    long LastPracticeTick,
    int TotalPracticeSessions,
    Dictionary<string, int> PracticeByDomain,
    Dictionary<string, int> SessionsByDomain,
    CarriedSkillSummary[]? CarriedSkills);

internal sealed record ChildhoodPracticeJournal(ChildhoodPracticeRequest Request, string PolicyEventId);
internal sealed record ParenthoodProposalJournal(ParenthoodProposalRequest Request, ParenthoodProposalResult Result, string? PolicyEventId = null);
internal sealed record ConfirmBirthJournal(ConfirmBirthRequest Request, ConfirmBirthResult Result, string? PolicyEventId = null);
internal sealed record ConfirmAdulthoodJournal(ConfirmAdulthoodRequest Request, ConfirmAdulthoodResult Result, string? PolicyEventId = null);
internal sealed record AdvanceUpbringingJournal(UpbringingAdvanceRequest Request, UpbringingAdvanceResult Result, string? PolicyEventId = null);
internal sealed record WorkChoiceJournal(AdultWorkChoiceRequest Request, AdultWorkChoiceResult Result, string? PolicyEventId = null);

internal sealed record UpbringingImage(
    int Version,
    long Tick,
    UpbringingPolicyRequest[] Policies,
    KinshipLinkRequest[] Kinship,
    ChildWishContextRequest[] WishContexts,
    HouseholdWishSnapshot[] HouseholdStates,
    ActorWishSnapshot[] ActorStates,
    ParenthoodProposalJournal[] Proposals,
    ExpectancyView[] Expectancies,
    PairRefusalView[] Refusals,
    ConfirmBirthJournal[] BirthConfirmations,
    ChildhoodPracticeJournal[] Practices,
    ChildUpbringingView[] Children,
    ConfirmAdulthoodJournal[] AdulthoodConfirmations,
    WorkChoiceJournal[] WorkChoices,
    AdvanceUpbringingJournal[] Advances);

internal static class UpbringingHelpers
{
    internal static bool SeqEqual<T>(T[]? a, T[]? b) =>
        a == null ? b == null : b != null && a.Length == b.Length && a.AsSpan().SequenceEqual(b);

    internal static void AddSeqHash<T>(ref HashCode h, T[]? items)
    {
        if (items == null) return;
        foreach (var item in items) h.Add(item);
    }

    internal static (string A, string B) OrderedPair(string one, string two) =>
        string.CompareOrdinal(one, two) <= 0 ? (one, two) : (two, one);

    internal static int DeterministicRange(string world, string? salt, string actorId, string tag, int modulo)
    {
        string raw = string.Create(null, $"upbringing/v1\0{world}\0{salt ?? ""}\0{actorId}\0{tag}");
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(raw), digest);
        uint val = BinaryPrimitives.ReadUInt32LittleEndian(digest);
        return (int)(val % (uint)modulo);
    }

    internal static string MakeTaggedEventId(string prefix, string eventId, string? suffix = null)
    {
        string candidate = suffix == null ? $"{prefix}/{eventId}" : $"{prefix}/{eventId}/{suffix}";
        if (candidate.Length <= 256) return candidate;
        string raw = suffix == null ? eventId : $"{eventId}\0{suffix}";
        return $"{prefix}/{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))}";
    }

    internal static string BirthLifecycleReason(string expectancyId)
    {
        string candidate = "upbringing:" + expectancyId;
        if (candidate.Length <= 256) return candidate;
        return "upbringing:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(expectancyId)));
    }
}

internal sealed class UpbringingContext
{
    internal required Func<string, bool> IsKnownActor { get; init; }
    internal required Func<string, bool> IsDeparted { get; init; }
    internal required Func<string, bool> IsInTransit { get; init; }
    internal required Func<string, ActorLifecycle?> LifecycleState { get; init; }
    internal required Func<string, long?> BirthTickOf { get; init; }
    internal required Func<string, long?> FirstEntryTickOf { get; init; }
    internal required Func<long, long, (string DeceasedActor, long DiedAt, string? HomeSite, HashSet<string> Linked)[]> RecentDeaths { get; init; }
    internal required Func<ActorLifecycle[]> UncoveredDependents { get; init; }
    internal Func<ActorLifecycle[]>? NonWorkingActiveActors { get; init; }
    internal required Func<string, string?> ActiveHouseholdIdOf { get; init; }
    internal required Func<string, string?> HouseholdSiteOf { get; init; }
    internal required Func<string, string[]> ActiveHouseholdMembersOf { get; init; }
    internal required Func<HouseholdEvent[]> HouseholdEventsSnapshot { get; init; }
    internal Func<string, long, int?>? WorstNeedPressurePct { get; init; }
    internal Func<string, long, (int Stress, int Grief, int Resentment, int Morale, string Mood)?>? AffectState { get; init; }
    internal Func<string, string, long, (int Trust, int Affinity, int CaughtLies, bool Rivalry, bool Ostracized)?>? PairSocial { get; init; }
    internal Func<string, string, long, int>? SkillLevel { get; init; }
    internal Func<string, string, long, int>? FamilyPreferenceBps { get; init; }
}

internal sealed class UpbringingBook(string world)
{
    internal const long MaxTick = 1_000_000_000_000L;
    private const int MaxPolicyEvents = 256;
    private const int MaxKinshipLinks = 8_192;
    private const int MaxWishContextEvents = 4_096;
    private const int MaxPracticeEvents = 16_384;
    private const int MaxParentsPerChild = 4;
    private const int MaxStages = 16;
    private const int MaxModifiersPerContext = 16;
    private const int MaxCandidates = 64;
    private const long HouseholdExitGraceTicks = 24L;

    private readonly string world = world;
    private readonly Dictionary<string, string> eventOwners = new(StringComparer.Ordinal);

    private readonly List<UpbringingPolicyRequest> policies = [];
    private readonly Dictionary<string, UpbringingPolicyRequest> policiesById = new(StringComparer.Ordinal);

    private readonly List<KinshipLinkRequest> kinship = [];
    private readonly Dictionary<string, KinshipLinkRequest> kinshipById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> parentsByChild = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> childrenByParent = new(StringComparer.Ordinal);
    private readonly HashSet<(string A, string B)> directSiblings = [];
    private readonly HashSet<(string Grandparent, string Grandchild)> directGrandparents = [];
    private readonly HashSet<(string Older, string Younger)> directAuntUncles = [];
    private readonly HashSet<(string A, string B)> directCloseKin = [];

    private readonly List<ChildWishContextRequest> wishContexts = [];
    private readonly Dictionary<string, ChildWishContextRequest> wishContextsById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<HouseholdWishSnapshot>> hhWishHistory = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<ActorWishSnapshot>> actorWishHistory = new(StringComparer.Ordinal);

    private readonly List<ParenthoodProposalJournal> proposals = [];
    private readonly Dictionary<string, ParenthoodProposalJournal> proposalsById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ExpectancyView> expectancies = new(StringComparer.Ordinal);
    private readonly List<string> expectancyOrder = [];
    private readonly Dictionary<(string A, string B), PairRefusalView> refusals = [];

    private readonly List<ConfirmBirthJournal> birthConfirmations = [];
    private readonly Dictionary<string, ConfirmBirthJournal> birthConfirmationsById = new(StringComparer.Ordinal);

    private readonly List<ChildhoodPracticeJournal> practices = [];
    private readonly Dictionary<string, ChildhoodPracticeJournal> practicesById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ChildUpbringingRecord> children = new(StringComparer.Ordinal);

    private readonly List<ConfirmAdulthoodJournal> adulthoodConfirmations = [];
    private readonly Dictionary<string, ConfirmAdulthoodJournal> adulthoodConfirmationsById = new(StringComparer.Ordinal);

    private readonly List<WorkChoiceJournal> workChoices = [];
    private readonly Dictionary<string, WorkChoiceJournal> workChoicesById = new(StringComparer.Ordinal);

    private readonly List<AdvanceUpbringingJournal> advances = [];
    private readonly Dictionary<string, AdvanceUpbringingJournal> advancesById = new(StringComparer.Ordinal);

    internal long Tick { get; private set; }

    internal bool HasEvent(string eventId) => eventOwners.ContainsKey(eventId);

    private static void CheckTick(long tick)
    {
        if (tick is < 0 or > MaxTick)
            throw new ArgumentException($"Supply a nonnegative tick up to {MaxTick}.", nameof(tick));
    }

    private void RegisterEventId(string eventId, string kind)
    {
        if (!eventOwners.TryAdd(eventId, kind))
            throw new ArgumentException($"Upbringing event ID '{eventId}' collides with an existing record.", nameof(eventId));
    }

    private UpbringingPolicyRequest RequirePolicy() =>
        policies.Count > 0 ? policies[^1] : throw new InvalidOperationException("Configure upbringing policy first.");

    private UpbringingPolicyRequest? PolicyAt(long tick)
    {
        for (int i = policies.Count - 1; i >= 0; i--)
            if (policies[i].Tick <= tick)
                return policies[i];
        return null;
    }

    private bool IsValidPolicyAt(string? policyEventId, long eventTick, ref int minPolicyIdx, out UpbringingPolicyRequest pol)
    {
        pol = null!;
        if (string.IsNullOrEmpty(policyEventId) || !policiesById.TryGetValue(policyEventId, out var found))
            return false;
        if (found.Tick > eventTick)
            return false;
        int idx = policies.IndexOf(found);
        int lastStrictlyBefore = -1;
        for (int i = policies.Count - 1; i >= 0; i--)
        {
            if (policies[i].Tick < eventTick)
            {
                lastStrictlyBefore = i;
                break;
            }
        }
        if (lastStrictlyBefore >= 0 && idx < lastStrictlyBefore)
            return false;
        if (idx < minPolicyIdx)
            return false;
        minPolicyIdx = idx;
        pol = found;
        return true;
    }

    private bool IsValidPolicyAt(string? policyEventId, long eventTick, out UpbringingPolicyRequest pol)
    {
        int unused = 0;
        return IsValidPolicyAt(policyEventId, eventTick, ref unused, out pol);
    }

    private static UpbringingStageSpec CloneStage(UpbringingStageSpec s) =>
        s with { AllowedIntentKinds = s.AllowedIntentKinds == null ? null : [.. s.AllowedIntentKinds] };

    private static UpbringingPolicyRequest ClonePolicy(UpbringingPolicyRequest p) =>
        p with { Stages = p.Stages.Select(CloneStage).ToArray() };

    private static ChildWishContextRequest CloneWishContext(ChildWishContextRequest r) =>
        r with { Modifiers = r.Modifiers == null ? null : [.. r.Modifiers] };

    private static void ValidatePolicy(UpbringingPolicyRequest p)
    {
        ArgumentNullException.ThrowIfNull(p);
        ModuleCatalog.CheckId(p.EventId, "eventId");
        CheckTick(p.Tick);
        ModuleCatalog.CheckId(p.AdultStage, "adultStage");
        if (p.GestationTicks is < 1 or > 1_000_000_000L)
            throw new ArgumentException("Supply gestationTicks in 1..1000000000.");
        if (p.RefusalCooldownTicks is < 0 or > 1_000_000_000L)
            throw new ArgumentException("Supply refusalCooldownTicks in 0..1000000000.");
        if (p.LossMemoryTicks is < 0 or > 1_000_000_000L)
            throw new ArgumentException("Supply lossMemoryTicks in 0..1000000000.");
        if (p.MinRoomReserve is < 1 or > 1000 || p.MinFoodReserve is < 1 or > 1000)
            throw new ArgumentException("Supply positive minRoomReserve and minFoodReserve in 1..1000.");
        if (p.LaterThreshold is < 0 or > 1000 || p.NowThreshold is < 0 or > 1000 || p.LaterThreshold > p.NowThreshold)
            throw new ArgumentException("Supply wish thresholds 0 <= laterThreshold <= nowThreshold <= 1000.");
        if (p.AgreementThreshold is < 0 or > 1000)
            throw new ArgumentException("Supply agreementThreshold in 0..1000.");
        if (p.MaxUnmetNeedForParenthood is < 1 or > 1000)
            throw new ArgumentException("Supply maxUnmetNeedForParenthood in 1..1000.");
        if (p.MinPartnerTrust is < 0 or > 100)
            throw new ArgumentException("Supply minPartnerTrust in 0..100.");
        if (p.MinPartnerAffinity is < -100 or > 100)
            throw new ArgumentException("Supply minPartnerAffinity in -100..100.");
        if (p.PracticeCarryBps is < 0 or > 10_000)
            throw new ArgumentException("Supply practiceCarryBps in 0..10000.");
        if (p.MaxCarriedSkillLevel is < 0 or > 1000)
            throw new ArgumentException("Supply maxCarriedSkillLevel in 0..1000.");
        if (p.LearnedWeightBps < 0 || p.LikingWeightBps < 0 || p.SettlementLackWeightBps < 0 ||
            p.LearnedWeightBps + p.LikingWeightBps + p.SettlementLackWeightBps != 10_000)
            throw new ArgumentException("Trade choice weights (learned + liking + settlementLack) must be nonnegative and sum to 10000.");
        if (p.DefaultDeclineThreshold is < 0 or > 1000)
            throw new ArgumentException("Supply defaultDeclineThreshold in 0..1000.");
        if (p.SeedSalt != null)
            ModuleCatalog.CheckSingleLineText(p.SeedSalt, "seedSalt", 128);
        if (p.Stages == null || p.Stages.Length is < 2 or > MaxStages)
            throw new ArgumentException($"Supply between 2 and {MaxStages} lifecycle stages.");

        var seenStages = new HashSet<string>(StringComparer.Ordinal);
        long prevStart = -1;
        for (int i = 0; i < p.Stages.Length; i++)
        {
            var st = p.Stages[i] ?? throw new ArgumentException("Null upbringing stage entry.");
            ModuleCatalog.CheckId(st.StageId, "stageId");
            if (!seenStages.Add(st.StageId))
                throw new ArgumentException($"Duplicate upbringing stage '{st.StageId}'.");
            if (i == 0 && st.StartAfterTicks != 0)
                throw new ArgumentException("First upbringing stage must start at 0 elapsed ticks.");
            if (st.StartAfterTicks <= prevStart || st.StartAfterTicks > MaxTick)
                throw new ArgumentException("Upbringing stages must have strictly ascending startAfterTicks within bounds.");
            if (st.NeedsCare && st.CanWork)
                throw new ArgumentException("A dependent stage needing care cannot allow work.");
            if (st.AllowedIntentKinds != null)
            {
                if (st.AllowedIntentKinds.Length > 3)
                    throw new ArgumentException("Too many allowed childhood intent kinds on a stage.");
                var seenKinds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var k in st.AllowedIntentKinds)
                {
                    if (k is not ("play" or "watch" or "learn") || !seenKinds.Add(k))
                        throw new ArgumentException("Stage allowedIntentKinds must be distinct values from 'play', 'watch', 'learn'.");
                }
            }
            bool isLast = i == p.Stages.Length - 1;
            if (isLast)
            {
                if (st.StageId != p.AdultStage || !st.CanWork || st.NeedsCare)
                    throw new ArgumentException("Final upbringing stage must match adultStage with canWork=true and needsCare=false.");
                if (st.AllowedIntentKinds is { Length: > 0 })
                    throw new ArgumentException("Adult stage cannot grant childhood intent kinds.");
            }
            else if (st.StageId == p.AdultStage || st.CanWork)
            {
                throw new ArgumentException("Pre-adult stages cannot use adultStage or allow work.");
            }
            prevStart = st.StartAfterTicks;
        }
    }

    internal bool Configure(UpbringingPolicyRequest input, bool restore = false)
    {
        ValidatePolicy(input);
        if (policiesById.TryGetValue(input.EventId, out var prior))
        {
            if (prior != input)
                throw new ArgumentException($"Conflicting upbringing policy event ID '{input.EventId}'.");
            return false;
        }
        if (eventOwners.ContainsKey(input.EventId))
            throw new ArgumentException($"Upbringing event ID '{input.EventId}' collides with an existing record.", nameof(input.EventId));
        if (!restore && input.Tick < Tick)
            throw new ArgumentException("Upbringing tick cannot move backward.");
        if (!restore && policies.Count >= MaxPolicyEvents)
            throw new InvalidOperationException($"Upbringing policy cap ({MaxPolicyEvents}) reached.");

        RegisterEventId(input.EventId, "policy");
        var copy = ClonePolicy(input);
        policiesById.Add(input.EventId, copy);
        policies.Add(copy);
        if (input.Tick > Tick) Tick = input.Tick;
        return true;
    }

    internal bool SetKinship(KinshipLinkRequest input, UpbringingContext ctx, bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ActorA, "actorA");
        ModuleCatalog.CheckId(input.ActorB, "actorB");
        CheckTick(input.Tick);
        if (input.Kind is not ("parent_child" or "sibling" or "grandparent_grandchild" or "aunt_uncle" or "close_kin"))
            throw new ArgumentException("Select kinship kind 'parent_child', 'sibling', 'grandparent_grandchild', 'aunt_uncle', or 'close_kin'.");
        if (input.ActorA == input.ActorB)
            throw new ArgumentException("Kinship link requires two distinct actors.");

        if (kinshipById.TryGetValue(input.EventId, out var prior))
        {
            if (prior != input)
                throw new ArgumentException($"Conflicting kinship event ID '{input.EventId}'.");
            return false;
        }
        if (eventOwners.ContainsKey(input.EventId))
            throw new ArgumentException($"Upbringing event ID '{input.EventId}' collides with an existing record.", nameof(input.EventId));
        if (!ctx.IsKnownActor(input.ActorA) || !ctx.IsKnownActor(input.ActorB))
            throw new ArgumentException("Bind both kinship actors in identity first.");
        if (!restore && input.Tick < Tick)
            throw new ArgumentException("Upbringing tick cannot move backward.");
        if (!restore && kinship.Count >= MaxKinshipLinks)
            throw new InvalidOperationException($"Upbringing kinship link cap ({MaxKinshipLinks}) reached.");

        AddKinshipIndexes(input);
        RegisterEventId(input.EventId, "kinship");
        kinshipById.Add(input.EventId, input);
        kinship.Add(input);
        if (input.Tick > Tick) Tick = input.Tick;
        return true;
    }

    private void AddKinshipIndexes(KinshipLinkRequest link)
    {
        switch (link.Kind)
        {
            case "parent_child":
            {
                string parent = link.ActorA;
                string child = link.ActorB;
                if (IsAncestor(child, parent))
                    throw new ArgumentException("Parent-child kinship link would create an ancestor cycle.");
                if (!parentsByChild.TryGetValue(child, out var parents))
                    parentsByChild[child] = parents = new(StringComparer.Ordinal);
                if (!parents.Contains(parent) && parents.Count >= MaxParentsPerChild)
                    throw new ArgumentException($"Actor '{child}' already has {MaxParentsPerChild} recorded parents.");
                parents.Add(parent);
                if (!childrenByParent.TryGetValue(parent, out var kids))
                    childrenByParent[parent] = kids = new(StringComparer.Ordinal);
                kids.Add(child);
                break;
            }
            case "sibling":
                directSiblings.Add(UpbringingHelpers.OrderedPair(link.ActorA, link.ActorB));
                break;
            case "grandparent_grandchild":
                directGrandparents.Add((link.ActorA, link.ActorB));
                break;
            case "aunt_uncle":
                directAuntUncles.Add((link.ActorA, link.ActorB));
                break;
            case "close_kin":
                directCloseKin.Add(UpbringingHelpers.OrderedPair(link.ActorA, link.ActorB));
                break;
        }
    }

    private bool IsAncestor(string candidateAncestor, string node)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        stack.Push(node);
        while (stack.Count > 0)
        {
            string cur = stack.Pop();
            if (cur == candidateAncestor) return true;
            if (!visited.Add(cur)) continue;
            if (parentsByChild.TryGetValue(cur, out var ps))
                foreach (var p in ps) stack.Push(p);
        }
        return false;
    }

    private bool AreSiblings(string a, string b)
    {
        if (directSiblings.Contains(UpbringingHelpers.OrderedPair(a, b))) return true;
        if (parentsByChild.TryGetValue(a, out var pa) && parentsByChild.TryGetValue(b, out var pb))
            foreach (var p in pa)
                if (pb.Contains(p)) return true;
        return false;
    }

    internal bool AreCloseRelatives(string a, string b, out string? reason)
    {
        if (a == b) { reason = "self"; return true; }
        var pair = UpbringingHelpers.OrderedPair(a, b);
        if (directCloseKin.Contains(pair)) { reason = "close_kin"; return true; }
        if ((parentsByChild.TryGetValue(b, out var pb) && pb.Contains(a)) ||
            (parentsByChild.TryGetValue(a, out var pa) && pa.Contains(b)))
        {
            reason = "parent_child";
            return true;
        }
        if (AreSiblings(a, b)) { reason = "sibling"; return true; }
        if (directGrandparents.Contains((a, b)) || directGrandparents.Contains((b, a)) ||
            IsGrandparent(a, b) || IsGrandparent(b, a))
        {
            reason = "grandparent_grandchild";
            return true;
        }
        if (directAuntUncles.Contains((a, b)) || directAuntUncles.Contains((b, a)) ||
            IsAuntUncle(a, b) || IsAuntUncle(b, a))
        {
            reason = "aunt_uncle";
            return true;
        }
        reason = null;
        return false;
    }

    private bool IsGrandparent(string gp, string gc)
    {
        if (!parentsByChild.TryGetValue(gc, out var parents)) return false;
        foreach (var p in parents)
            if (parentsByChild.TryGetValue(p, out var gps) && gps.Contains(gp))
                return true;
        return false;
    }

    private bool IsAuntUncle(string au, string nn)
    {
        if (!parentsByChild.TryGetValue(nn, out var parents)) return false;
        foreach (var p in parents)
            if (AreSiblings(p, au))
                return true;
        return false;
    }

    private bool IsParentOf(string parent, string child) =>
        parentsByChild.TryGetValue(child, out var ps) && ps.Contains(parent);

    private static int KinshipKindPriority(string? kind) => kind switch
    {
        "close_kin" => 1,
        "parent_child" => 2,
        "sibling" => 3,
        "grandparent_grandchild" => 4,
        "aunt_uncle" => 5,
        _ => int.MaxValue
    };

    private bool HasCloseRelativeKind(string a, string b, string kind) => kind switch
    {
        "close_kin" => directCloseKin.Contains(UpbringingHelpers.OrderedPair(a, b)),
        "parent_child" => (parentsByChild.TryGetValue(b, out var pb) && pb.Contains(a)) ||
                          (parentsByChild.TryGetValue(a, out var pa) && pa.Contains(b)),
        "sibling" => AreSiblings(a, b),
        "grandparent_grandchild" => directGrandparents.Contains((a, b)) || directGrandparents.Contains((b, a)) ||
                                    IsGrandparent(a, b) || IsGrandparent(b, a),
        "aunt_uncle" => directAuntUncles.Contains((a, b)) || directAuntUncles.Contains((b, a)) ||
                        IsAuntUncle(a, b) || IsAuntUncle(b, a),
        _ => false
    };

    private static void ValidateWishContext(ChildWishContextRequest r, UpbringingContext ctx)
    {
        ArgumentNullException.ThrowIfNull(r);
        ModuleCatalog.CheckId(r.EventId, "eventId");
        CheckTick(r.Tick);
        if (r.HouseholdId == null && r.ActorId == null)
            throw new ArgumentException("Supply householdId, actorId, or both for child wish context.");
        if (r.HouseholdId != null) ModuleCatalog.CheckId(r.HouseholdId, "householdId");
        if (r.ActorId != null)
        {
            ModuleCatalog.CheckId(r.ActorId, "actorId");
            if (!ctx.IsKnownActor(r.ActorId))
                throw new ArgumentException($"Unknown actor '{r.ActorId}'.");
        }
        if (r.RoomReserve is < 0 or > 1000)
            throw new ArgumentException("Supply roomReserve in 0..1000.");
        if (r.FoodReserve is < 0 or > 1000)
            throw new ArgumentException("Supply foodReserve in 0..1000.");
        if (r.WarmthScore is < 0 or > 1000)
            throw new ArgumentException("Supply warmthScore in 0..1000.");
        if (r.UnmetNeedPressure is < 0 or > 1000)
            throw new ArgumentException("Supply unmetNeedPressure in 0..1000.");
        if (r.BaseWishOverride is < 0 or > 1000)
            throw new ArgumentException("Supply baseWishOverride in 0..1000.");
        if (r.ActorId == null && (r.UnmetNeedPressure != null || r.BaseWishOverride != null))
            throw new ArgumentException("ActorId is required when reporting actor-specific unmetNeedPressure or baseWishOverride.");
        if (r.Modifiers != null)
        {
            if (r.Modifiers.Length > MaxModifiersPerContext)
                throw new ArgumentException($"Supply at most {MaxModifiersPerContext} wish modifiers per event.");
            foreach (var m in r.Modifiers)
            {
                ArgumentNullException.ThrowIfNull(m);
                ModuleCatalog.CheckId(m.Code, "code");
                if (m.Delta is < -500 or > 500)
                    throw new ArgumentException("Supply modifier delta in -500..500.");
                if (m.Detail != null) ModuleCatalog.CheckSingleLineText(m.Detail, "detail", 128);
                if (m.ExpiresAtTick != null && (m.ExpiresAtTick.Value < r.Tick || m.ExpiresAtTick.Value > MaxTick))
                    throw new ArgumentException("Supply modifier expiresAtTick >= event tick within bounds.");
            }
        }
    }

    internal bool ReportWishContext(ChildWishContextRequest input, UpbringingContext ctx, bool restore = false)
    {
        ValidateWishContext(input, ctx);
        if (wishContextsById.TryGetValue(input.EventId, out var prior))
        {
            if (prior != input)
                throw new ArgumentException($"Conflicting child wish context event ID '{input.EventId}'.");
            return false;
        }
        if (eventOwners.ContainsKey(input.EventId))
            throw new ArgumentException($"Upbringing event ID '{input.EventId}' collides with an existing record.", nameof(input.EventId));
        if (!restore && input.Tick < Tick)
            throw new ArgumentException("Upbringing tick cannot move backward.");
        if (!restore && wishContexts.Count >= MaxWishContextEvents)
            throw new InvalidOperationException($"Child wish context cap ({MaxWishContextEvents}) reached.");

        var prepared = PrepareWishContextState(input);
        RegisterEventId(input.EventId, "wishContext");
        CommitWishContextState(input, prepared);
        var copy = CloneWishContext(input);
        wishContextsById.Add(input.EventId, copy);
        wishContexts.Add(copy);
        if (input.Tick > Tick) Tick = input.Tick;
        return true;
    }

    private (HouseholdWishSnapshot? Household, ActorWishSnapshot? Actor) PrepareWishContextState(ChildWishContextRequest input)
    {
        HouseholdWishSnapshot? nextHh = null;
        if (input.HouseholdId != null && input.ActorId == null)
        {
            var prev = hhWishHistory.TryGetValue(input.HouseholdId, out var list) && list.Count > 0 ? list[^1] : null;
            var mergedMods = MergeModifiers(prev?.Modifiers, input.Modifiers, input.Tick);
            nextHh = new HouseholdWishSnapshot(
                input.HouseholdId,
                input.Tick,
                mergedMods,
                input.RoomReserve ?? prev?.RoomReserve,
                input.FoodReserve ?? prev?.FoodReserve,
                input.WarmthScore ?? prev?.WarmthScore);
        }
        else if (input.HouseholdId != null)
        {
            if (input.RoomReserve != null || input.FoodReserve != null || input.WarmthScore != null)
            {
                var prevH = hhWishHistory.TryGetValue(input.HouseholdId, out var hList) && hList.Count > 0 ? hList[^1] : null;
                nextHh = new HouseholdWishSnapshot(
                    input.HouseholdId,
                    input.Tick,
                    prevH?.Modifiers ?? [],
                    input.RoomReserve ?? prevH?.RoomReserve,
                    input.FoodReserve ?? prevH?.FoodReserve,
                    input.WarmthScore ?? prevH?.WarmthScore);
            }
        }

        ActorWishSnapshot? nextAct = null;
        if (input.ActorId != null)
        {
            var prev = actorWishHistory.TryGetValue(input.ActorId, out var aList) && aList.Count > 0 ? aList[^1] : null;
            var mergedMods = MergeModifiers(prev?.Modifiers, input.Modifiers, input.Tick);
            nextAct = new ActorWishSnapshot(
                input.ActorId,
                input.Tick,
                mergedMods,
                input.HouseholdId == null ? (input.RoomReserve ?? prev?.RoomReserve) : prev?.RoomReserve,
                input.HouseholdId == null ? (input.FoodReserve ?? prev?.FoodReserve) : prev?.FoodReserve,
                input.HouseholdId == null ? (input.WarmthScore ?? prev?.WarmthScore) : prev?.WarmthScore,
                input.UnmetNeedPressure ?? prev?.UnmetNeedPressure,
                input.BaseWishOverride ?? prev?.BaseWishOverride);
        }

        return (nextHh, nextAct);
    }

    private void CommitWishContextState(ChildWishContextRequest input, (HouseholdWishSnapshot? Household, ActorWishSnapshot? Actor) prepared)
    {
        if (prepared.Household != null && input.HouseholdId != null)
        {
            if (!hhWishHistory.TryGetValue(input.HouseholdId, out var list))
                hhWishHistory[input.HouseholdId] = list = [];
            list.Add(prepared.Household);
        }
        if (prepared.Actor != null && input.ActorId != null)
        {
            if (!actorWishHistory.TryGetValue(input.ActorId, out var list))
                actorWishHistory[input.ActorId] = list = [];
            list.Add(prepared.Actor);
        }
    }

    private static WishEventModifier[] MergeModifiers(WishEventModifier[]? prior, WishEventModifier[]? added, long atTick)
    {
        var map = new Dictionary<string, WishEventModifier>(StringComparer.Ordinal);
        foreach (var m in prior ?? [])
            if (m.ExpiresAtTick == null || atTick < m.ExpiresAtTick.Value)
                map[m.Code] = m;
        foreach (var m in added ?? [])
            map[m.Code] = m;
        if (map.Count > MaxModifiersPerContext)
            throw new InvalidOperationException($"Active wish modifier cap ({MaxModifiersPerContext}) reached.");
        return map.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value).ToArray();
    }

    private HouseholdWishSnapshot? HouseholdWishAt(string? hhId, long asOf)
    {
        if (hhId == null || !hhWishHistory.TryGetValue(hhId, out var list)) return null;
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i].Tick <= asOf)
                return list[i];
        return null;
    }

    private ActorWishSnapshot? ActorWishAt(string actorId, long asOf)
    {
        if (!actorWishHistory.TryGetValue(actorId, out var list)) return null;
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i].Tick <= asOf)
                return list[i];
        return null;
    }

    private static (Dictionary<string, HashSet<string>> ActiveByHh, Dictionary<string, (string HhId, long JoinedTick, long? LeftTick)> LastStintByActor) ReplayHouseholdsAt(
        HouseholdEvent[] events, long asOf)
    {
        var active = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var lastStint = new Dictionary<string, (string HhId, long JoinedTick, long? LeftTick)>(StringComparer.Ordinal);
        foreach (var e in events)
        {
            if (e.Tick > asOf) break;
            switch (e.Kind)
            {
                case "form":
                case "join":
                    if (e.ActorId != null)
                    {
                        if (!active.TryGetValue(e.HouseholdId, out var members))
                            active[e.HouseholdId] = members = new(StringComparer.Ordinal);
                        members.Add(e.ActorId);
                        lastStint[e.ActorId] = (e.HouseholdId, e.Tick, null);
                    }
                    break;
                case "leave":
                    if (e.ActorId != null)
                    {
                        if (active.TryGetValue(e.HouseholdId, out var members))
                            members.Remove(e.ActorId);
                        if (lastStint.TryGetValue(e.ActorId, out var prev) && prev.HhId == e.HouseholdId)
                            lastStint[e.ActorId] = (e.HouseholdId, prev.JoinedTick, e.Tick);
                    }
                    break;
                case "dissolve":
                    if (active.TryGetValue(e.HouseholdId, out var remaining))
                    {
                        foreach (string m in remaining)
                        {
                            if (lastStint.TryGetValue(m, out var prev) && prev.HhId == e.HouseholdId)
                                lastStint[m] = (e.HouseholdId, prev.JoinedTick, e.Tick);
                        }
                        remaining.Clear();
                    }
                    break;
            }
        }
        return (active, lastStint);
    }

    private static bool WereHousematesAtDeath(
        string observerId,
        string deceasedId,
        long diedAt,
        HouseholdEvent[] events)
    {
        // Replay household state strictly up to deceased's death tick to preserve true final co-habitation despite pre-death leave/dissolve.
        var (activeAtDeath, lastAtDeath) = ReplayHouseholdsAt(events, diedAt);
        if (!lastAtDeath.TryGetValue(deceasedId, out var dStint))
            return false;
        if (dStint.LeftTick is { } leftTick && diedAt - leftTick > HouseholdExitGraceTicks)
            return false;

        long refTick = dStint.LeftTick ?? diedAt;
        if (!lastAtDeath.TryGetValue(observerId, out var oStint))
            return false;
        if (oStint.HhId != dStint.HhId)
            return false;
        if (oStint.JoinedTick > refTick)
            return false;
        if (oStint.LeftTick is { } oLeft && oLeft < refTick)
            return false;
        return activeAtDeath.GetValueOrDefault(dStint.HhId)?.Contains(observerId) == true ||
               oStint.LeftTick == null ||
               oStint.LeftTick >= refTick;
    }

    internal ChildWishView EvaluateWish(ChildWishQuery q, UpbringingContext ctx)
    {
        ArgumentNullException.ThrowIfNull(q);
        ModuleCatalog.CheckId(q.ActorId, "actorId");
        CheckTick(q.AsOfTick);
        if (!ctx.IsKnownActor(q.ActorId))
            throw new ArgumentException($"Unknown actor '{q.ActorId}'.");
        if (ctx.IsDeparted(q.ActorId))
            throw new ArgumentException($"Actor '{q.ActorId}' has departed or died.");
        if (q.PartnerId != null)
        {
            ModuleCatalog.CheckId(q.PartnerId, "partnerId");
            if (!ctx.IsKnownActor(q.PartnerId))
                throw new ArgumentException($"Unknown actor '{q.PartnerId}'.");
            if (ctx.IsDeparted(q.PartnerId))
                throw new ArgumentException($"Partner '{q.PartnerId}' has departed or died.");
        }
        if (q.RoomReserve is < 0 or > 1000 || q.FoodReserve is < 0 or > 1000 ||
            q.WarmthScore is < 0 or > 1000 || q.UnmetNeedPressure is < 0 or > 1000)
            throw new ArgumentException("Supply wish query room/food/warmth/unmetNeed integers in 0..1000.");

        var policy = RequirePolicy();
        var hhId = ctx.ActiveHouseholdIdOf(q.ActorId);
        var hhCtx = HouseholdWishAt(hhId, q.AsOfTick);
        var actCtx = ActorWishAt(q.ActorId, q.AsOfTick);

        int? room = q.RoomReserve ?? hhCtx?.RoomReserve ?? actCtx?.RoomReserve;
        int? food = q.FoodReserve ?? hhCtx?.FoodReserve ?? actCtx?.FoodReserve;
        int? warmth = q.WarmthScore ?? hhCtx?.WarmthScore ?? actCtx?.WarmthScore;
        int behaviorUnmet = ctx.WorstNeedPressurePct?.Invoke(q.ActorId, q.AsOfTick) ?? 0;
        int unmetNeed = Math.Max(behaviorUnmet, q.UnmetNeedPressure ?? actCtx?.UnmetNeedPressure ?? 0);

        int baseWish = actCtx?.BaseWishOverride ??
            UpbringingHelpers.DeterministicRange(world, policy.SeedSalt, q.ActorId, "wish", 1001);

        var reasons = new List<UpbringingReason>();
        int score = baseWish;
        reasons.Add(new("base_disposition", baseWish, actCtx?.BaseWishOverride != null ? "host" : "seed",
            $"Base wish score {baseWish}."));

        void AddDelta(string code, int delta, string source, string detail)
        {
            if (delta == 0) return;
            score += delta;
            reasons.Add(new(code, delta, source, detail));
        }

        if (room is int r)
        {
            if (r <= 0)
                AddDelta("no_room", -400, "household", "Room reserve is zero.");
            else if (r < policy.MinRoomReserve)
                AddDelta("tight_room", -250, "household", $"Room reserve {r} is below minimum {policy.MinRoomReserve}.");
            else
                AddDelta("room_available", Math.Min(120, 40 + r * 80 / 1000), "household", $"Room reserve {r} supports raising a child.");
        }

        if (food is int f)
        {
            if (f <= 0)
                AddDelta("no_food_reserve", -400, "household", "Food reserve is zero.");
            else if (f < policy.MinFoodReserve)
                AddDelta("low_food_reserve", -250, "household", $"Food reserve {f} is below minimum {policy.MinFoodReserve}.");
            else
                AddDelta("food_reserve", Math.Min(200, 40 + f * 160 / 1000), "household", $"Food reserve {f} covers extra needs.");
        }

        if (warmth is int w)
        {
            if (w < 300)
                AddDelta("cold_home", -Math.Max(1, (300 - w) * 200 / 300), "household", $"Home warmth {w} is cold.");
            else if (w >= 600)
                AddDelta("warm_home", Math.Max(1, (w - 600) * 150 / 400), "household", $"Warm home ({w}) supports raising a child.");
        }

        if (unmetNeed >= 300)
        {
            int pen = Math.Clamp((unmetNeed - 200) * 350 / 800, 1, 350);
            AddDelta("unmet_need", -pen, behaviorUnmet >= unmetNeed && behaviorUnmet >= 300 ? "behavior" : "actor",
                $"Unmet need pressure is high ({unmetNeed}).");
        }

        long lossSince = Math.Max(0L, q.AsOfTick - policy.LossMemoryTicks);
        var deaths = ctx.RecentDeaths(lossSince, q.AsOfTick);
        if (deaths.Length > 0)
        {
            var hhEvents = ctx.HouseholdEventsSnapshot();
            int childLossTotal = 0;
            int housemateLossTotal = 0;
            foreach (var d in deaths)
            {
                if (d.DeceasedActor == q.ActorId) continue;
                if (IsParentOf(q.ActorId, d.DeceasedActor))
                {
                    if (childLossTotal > -450)
                    {
                        int pen = Math.Min(300, 450 + childLossTotal);
                        childLossTotal -= pen;
                        AddDelta("child_loss", -pen, "lifecycle", $"Lost child '{d.DeceasedActor}'.");
                    }
                }
                else if (WereHousematesAtDeath(q.ActorId, d.DeceasedActor, d.DiedAt, hhEvents))
                {
                    if (housemateLossTotal > -300)
                    {
                        int pen = Math.Min(200, 300 + housemateLossTotal);
                        housemateLossTotal -= pen;
                        AddDelta("housemate_loss", -pen, "household", $"Lost housemate '{d.DeceasedActor}'.");
                    }
                }
            }
        }

        if (ctx.AffectState?.Invoke(q.ActorId, q.AsOfTick) is { } aff)
        {
            if (aff.Grief > 0)
                AddDelta("grief", -Math.Min(200, aff.Grief * 4), "affect", $"Active grief ({aff.Grief}).");
            if (aff.Stress >= 40)
                AddDelta("stress", -Math.Min(150, (aff.Stress - 30) * 2), "affect", $"Active stress ({aff.Stress}).");
        }

        string? socialPartner = q.PartnerId ?? (hhId != null
            ? ctx.ActiveHouseholdMembersOf(hhId).FirstOrDefault(m =>
                m != q.ActorId &&
                (ctx.LifecycleState(m) is not { } mlc ||
                 (mlc.Status == "active" && mlc.CanWork && !mlc.NeedsCare && mlc.Stage == policy.AdultStage)))
            : null);
        if (socialPartner != null && ctx.PairSocial?.Invoke(q.ActorId, socialPartner, q.AsOfTick) is { } rel)
        {
            if (rel.Rivalry)
                AddDelta("partner_rivalry", -250, "social", $"Rivalry with '{socialPartner}'.");
            if (rel.Ostracized)
                AddDelta("partner_ostracized", -200, "social", $"Ostracized norm state with '{socialPartner}'.");
            if (rel.CaughtLies > 0)
                AddDelta("quarrel", -Math.Min(250, rel.CaughtLies * 80), "social",
                    $"Recent caught deception with '{socialPartner}'.");
            if (rel.Trust < policy.MinPartnerTrust)
                AddDelta("low_partner_trust", (rel.Trust - policy.MinPartnerTrust) * 3, "social",
                    $"Low trust ({rel.Trust}) with '{socialPartner}'.");
            else if (rel.Trust > policy.MinPartnerTrust + 15)
                AddDelta("high_partner_trust", Math.Min(120, (rel.Trust - (policy.MinPartnerTrust + 15)) * 2), "social",
                    $"High trust ({rel.Trust}) with '{socialPartner}'.");
            if (rel.Affinity < 0)
                AddDelta("quarrel_affinity", Math.Max(-200, rel.Affinity * 2), "social", $"Low affinity ({rel.Affinity}) with '{socialPartner}'.");
            else if (rel.Affinity >= 20)
                AddDelta("partner_affinity", Math.Min(150, rel.Affinity), "social", $"Warm affinity ({rel.Affinity}) with '{socialPartner}'.");
        }

        foreach (var mod in hhCtx?.Modifiers ?? [])
            if (mod.ExpiresAtTick == null || q.AsOfTick < mod.ExpiresAtTick.Value)
                AddDelta(mod.Code, mod.Delta, "household_event", mod.Detail ?? $"Household event '{mod.Code}'.");

        foreach (var mod in actCtx?.Modifiers ?? [])
            if (mod.ExpiresAtTick == null || q.AsOfTick < mod.ExpiresAtTick.Value)
                AddDelta(mod.Code, mod.Delta, "actor_event", mod.Detail ?? $"Personal event '{mod.Code}'.");

        int clamped = Math.Clamp(score, 0, 1000);
        string wishLabel = clamped < policy.LaterThreshold ? "none"
            : clamped < policy.NowThreshold ? "later" : "now";

        var sortedReasons = reasons
            .OrderByDescending(x => Math.Abs(x.Delta))
            .ThenBy(x => x.Code, StringComparer.Ordinal)
            .ThenBy(x => x.Detail ?? "", StringComparer.Ordinal)
            .ToArray();

        return new ChildWishView(
            q.ActorId,
            q.AsOfTick,
            wishLabel,
            clamped,
            baseWish,
            unmetNeed,
            sortedReasons,
            room,
            food,
            warmth);
    }

    internal ParenthoodProposalResult ProposeParenthood(ParenthoodProposalRequest input, UpbringingContext ctx)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ProposerId, "proposerId");
        ModuleCatalog.CheckId(input.PartnerId, "partnerId");
        CheckTick(input.Tick);
        if (input.ProposerId == input.PartnerId)
            throw new ArgumentException("Parenthood proposal requires two distinct actors.");
        if (input.RoomReserve is < 0 or > 1000 || input.FoodReserve is < 0 or > 1000 ||
            input.WarmthScore is < 0 or > 1000 || input.ProposerUnmetNeed is < 0 or > 1000 ||
            input.PartnerUnmetNeed is < 0 or > 1000)
            throw new ArgumentException("Supply parenthood reserves/warmth/needs in 0..1000.");
        if (input.CarrierParentId != null && input.CarrierParentId != input.ProposerId && input.CarrierParentId != input.PartnerId)
            throw new ArgumentException("CarrierParentId must match either proposerId or partnerId.");
        if (input.ExpectancyId != null)
            ModuleCatalog.CheckId(input.ExpectancyId, "expectancyId");

        if (proposalsById.TryGetValue(input.EventId, out var existingProposal))
        {
            if (existingProposal.Request != input)
                throw new ArgumentException($"Conflicting parenthood proposal event ID '{input.EventId}'.");
            return existingProposal.Result with { Applied = false };
        }
        if (eventOwners.ContainsKey(input.EventId))
            throw new ArgumentException($"Upbringing event ID '{input.EventId}' collides with an existing record.", nameof(input.EventId));
        if (input.Tick < Tick)
            throw new ArgumentException("Upbringing tick cannot move backward.");

        var policy = RequirePolicy();
        if (!ctx.IsKnownActor(input.ProposerId) || !ctx.IsKnownActor(input.PartnerId))
            throw new ArgumentException("Both parenthood participants must be bound in identity.");
        if (ctx.IsDeparted(input.ProposerId) || ctx.IsDeparted(input.PartnerId))
            throw new ArgumentException("Departed or deceased actors cannot propose parenthood.");
        if (ctx.IsInTransit(input.ProposerId) || ctx.IsInTransit(input.PartnerId))
            throw new ArgumentException("In-transit actors cannot make local parenthood decisions.");

        string expId = input.ExpectancyId ?? UpbringingHelpers.MakeTaggedEventId("exp", input.EventId);
        if (expectancies.ContainsKey(expId))
            throw new ArgumentException($"Expectancy ID '{expId}' already exists.");

        string? proposerHh = ctx.ActiveHouseholdIdOf(input.ProposerId);
        string? partnerHh = ctx.ActiveHouseholdIdOf(input.PartnerId);

        ParenthoodProposalResult CommitResult(ParenthoodProposalResult res)
        {
            RegisterEventId(input.EventId, "proposal");
            var stored = new ParenthoodProposalJournal(input, res, policy.EventId);
            proposalsById.Add(input.EventId, stored);
            proposals.Add(stored);
            if (input.Tick > Tick) Tick = input.Tick;
            return res;
        }

        if (proposerHh == null || partnerHh == null || proposerHh != partnerHh)
            return CommitResult(new(true, "ineligible", input.EventId, input.Tick, input.ProposerId, input.PartnerId,
                IneligibleReason: "not_same_household"));

        var lcA = ctx.LifecycleState(input.ProposerId);
        var lcB = ctx.LifecycleState(input.PartnerId);
        if (lcA is not { Status: "active", CanWork: true, NeedsCare: false } || lcA.Stage != policy.AdultStage ||
            lcB is not { Status: "active", CanWork: true, NeedsCare: false } || lcB.Stage != policy.AdultStage)
            return CommitResult(new(true, "ineligible", input.EventId, input.Tick, input.ProposerId, input.PartnerId,
                HouseholdId: proposerHh, IneligibleReason: "not_adult_stage"));

        if (AreCloseRelatives(input.ProposerId, input.PartnerId, out string? relKind))
            return CommitResult(new(true, "ineligible", input.EventId, input.Tick, input.ProposerId, input.PartnerId,
                HouseholdId: proposerHh, IneligibleReason: $"close_relatives:{relKind}"));

        bool alreadyExpecting = expectancyOrder.Select(id => expectancies[id])
            .Any(e => e.Status is "pending" or "due" &&
                      (e.ParentA == input.ProposerId || e.ParentB == input.ProposerId ||
                       e.ParentA == input.PartnerId || e.ParentB == input.PartnerId));
        if (alreadyExpecting)
            return CommitResult(new(true, "ineligible", input.EventId, input.Tick, input.ProposerId, input.PartnerId,
                HouseholdId: proposerHh, IneligibleReason: "already_expecting"));

        var pairKey = UpbringingHelpers.OrderedPair(input.ProposerId, input.PartnerId);
        if (refusals.TryGetValue(pairKey, out var priorRefusal) && input.Tick < priorRefusal.RetryAfterTick)
        {
            return CommitResult(new(true, "cooldown", input.EventId, input.Tick, input.ProposerId, input.PartnerId,
                HouseholdId: proposerHh, RetryAfterTick: priorRefusal.RetryAfterTick,
                PriorRefusalEventId: priorRefusal.LastEventId, IneligibleReason: "refusal_cooldown"));
        }

        PartnerParenthoodAnswer EvaluatePartner(string actorId, string otherId, int? unmetOverride)
        {
            var wish = EvaluateWish(
                new(actorId, input.Tick, otherId, input.RoomReserve, input.FoodReserve, input.WarmthScore, unmetOverride),
                ctx);
            string? waitCode = null;
            if (wish.RoomReserve == null || wish.RoomReserve < policy.MinRoomReserve)
                waitCode = "no_room";
            else if (wish.FoodReserve == null || wish.FoodReserve < policy.MinFoodReserve)
                waitCode = "no_food_reserve";
            else if (wish.UnmetNeedPressure >= policy.MaxUnmetNeedForParenthood)
                waitCode = "unmet_need";
            else if (ctx.PairSocial?.Invoke(actorId, otherId, input.Tick) is { } rel &&
                     (rel.Rivalry || rel.Ostracized || rel.Trust < policy.MinPartnerTrust || rel.Affinity < policy.MinPartnerAffinity))
                waitCode = rel.Rivalry ? "partner_rivalry" : rel.Ostracized ? "partner_ostracized" : "low_relationship";
            else if (wish.Score < policy.AgreementThreshold)
                waitCode = "low_wish";

            return new(actorId, waitCode == null ? "yes" : "wait", wish.Wish, wish.Score, wish.Reasons, waitCode);
        }

        var ansA = EvaluatePartner(input.ProposerId, input.PartnerId, input.ProposerUnmetNeed);
        var ansB = EvaluatePartner(input.PartnerId, input.ProposerId, input.PartnerUnmetNeed);

        if (ansA.Decision == "yes" && ansB.Decision == "yes")
        {
            long dueTick = checked(input.Tick + policy.GestationTicks);
            var (pa, pb) = pairKey;
            var res = new ParenthoodProposalResult(true, "agreed", input.EventId, input.Tick, input.ProposerId, input.PartnerId,
                HouseholdId: proposerHh, ExpectancyId: expId, DueTick: dueTick, Proposer: ansA, Partner: ansB);
            CommitResult(res);
            refusals.Remove(pairKey);
            expectancies[expId] = new ExpectancyView(
                expId, proposerHh, pa, pb, input.Tick, dueTick, "pending", input.EventId, input.CarrierParentId,
                PolicyEventId: policy.EventId);
            expectancyOrder.Add(expId);
            return res;
        }

        long retryAt = checked(input.Tick + policy.RefusalCooldownTicks);
        var (wA, wB) = pairKey.A == input.ProposerId ? (ansA.WaitCode, ansB.WaitCode) : (ansB.WaitCode, ansA.WaitCode);
        var waitRes = new ParenthoodProposalResult(true, "wait", input.EventId, input.Tick, input.ProposerId, input.PartnerId,
            HouseholdId: proposerHh, RetryAfterTick: retryAt, Proposer: ansA, Partner: ansB);
        CommitResult(waitRes);
        refusals[pairKey] = new PairRefusalView(
            pairKey.A, pairKey.B, input.EventId, input.Tick, retryAt, wA, wB, policy.EventId);
        return waitRes;
    }

    internal UpbringingAdvanceResult Advance(UpbringingAdvanceRequest input, UpbringingContext ctx)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        CheckTick(input.Tick);
        if (advancesById.TryGetValue(input.EventId, out var existing))
        {
            if (existing.Request != input)
                throw new ArgumentException($"Conflicting upbringing advance event ID '{input.EventId}'.");
            return existing.Result with { Applied = false };
        }
        if (eventOwners.ContainsKey(input.EventId))
            throw new ArgumentException($"Upbringing event ID '{input.EventId}' collides with an existing record.", nameof(input.EventId));
        if (input.Tick < Tick)
            throw new ArgumentException("Upbringing tick cannot move backward.");

        var policy = RequirePolicy();
        var pendingExpUpdates = new List<(string ExpId, ExpectancyView Next)>();
        var dueBirths = new List<DueBirthNotice>();
        var cancelled = new List<string>();

        bool ParentLost(string id)
        {
            if (ctx.IsDeparted(id)) return true;
            var lc = ctx.LifecycleState(id);
            return lc != null && lc.Status != "active";
        }

        foreach (string expId in expectancyOrder)
        {
            var exp = expectancies[expId];
            if (exp.Status is "pending" or "due")
            {
                string? cancelReason = null;
                if (exp.CarrierParentId != null && ParentLost(exp.CarrierParentId))
                    cancelReason = "carrier_lost";
                else if (ParentLost(exp.ParentA) && ParentLost(exp.ParentB))
                    cancelReason = "parents_lost";

                if (cancelReason != null)
                {
                    pendingExpUpdates.Add((expId, exp with { Status = "cancelled", CancelledTick = input.Tick, CancelReason = cancelReason }));
                    cancelled.Add(expId);
                    continue;
                }
            }

            if (exp.Status == "pending" && input.Tick >= exp.DueTick)
                exp = exp with { Status = "due", DueDetectedTick = input.Tick };
            if (exp != expectancies[expId])
                pendingExpUpdates.Add((expId, exp));
            if (exp.Status == "due")
            {
                dueBirths.Add(new(exp.ExpectancyId, exp.HouseholdId, exp.ParentA, exp.ParentB,
                    exp.AgreedTick, exp.DueTick, exp.CarrierParentId));
            }
        }

        // Compute host-timed stage transitions for any tracked dependent non-working actors (upbringing-tracked or raw lifecycle birth).
        var stageCandidateIds = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string id in children.Keys) stageCandidateIds.Add(id);
        foreach (var nw in ctx.NonWorkingActiveActors?.Invoke() ?? []) stageCandidateIds.Add(nw.ActorId);
        // Include uncovered dependents or any registered child known to lifecycle with a birth tick.
        var stageNotices = new List<StageDueNotice>();
        foreach (string childId in stageCandidateIds)
        {
            var lc = ctx.LifecycleState(childId);
            if (lc is not { Status: "active", CanWork: false }) continue;
            long? anchor = children.TryGetValue(childId, out var cRec)
                ? cRec.BirthAnchorTick
                : ctx.BirthTickOf(childId);
            if (anchor == null) continue;
            long elapsed = input.Tick - anchor.Value;
            if (elapsed < 0) continue;

            UpbringingStageSpec? targetStage = null;
            foreach (var s in policy.Stages)
                if (s.StartAfterTicks <= elapsed) targetStage = s;
            if (targetStage != null && targetStage.StageId != lc.Stage)
            {
                stageNotices.Add(new(
                    childId,
                    lc.Stage,
                    targetStage.StageId,
                    anchor.Value + targetStage.StartAfterTicks,
                    targetStage.NeedsCare,
                    targetStage.CanWork));
            }
        }

        var gaps = new List<CareGapNotice>();
        var hhEvents = ctx.HouseholdEventsSnapshot();
        var (activeAtNow, lastStints) = ReplayHouseholdsAt(hhEvents, input.Tick);
        foreach (var dep in ctx.UncoveredDependents())
        {
            var candidates = FindCareCandidates(dep.ActorId, policy, ctx, activeAtNow, lastStints, input.Tick);
            gaps.Add(new(
                dep.ActorId,
                candidates.Length > 0 ? "reassign_recommended" : "uncovered",
                candidates,
                candidates.Length > 0 ? candidates[0] : null,
                dep.HomeSite));
        }

        RegisterEventId(input.EventId, "advance");
        foreach (var (expId, nextExp) in pendingExpUpdates)
            expectancies[expId] = nextExp;

        var result = new UpbringingAdvanceResult(
            true,
            input.Tick,
            dueBirths.ToArray(),
            stageNotices.ToArray(),
            gaps.ToArray(),
            cancelled.ToArray());
        var journal = new AdvanceUpbringingJournal(input, result, policy.EventId);
        advancesById.Add(input.EventId, journal);
        advances.Add(journal);
        Tick = input.Tick;
        return result;
    }

    private string[] FindCareCandidates(
        string depId,
        UpbringingPolicyRequest policy,
        UpbringingContext ctx,
        Dictionary<string, HashSet<string>> activeAtNow,
        Dictionary<string, (string HhId, long JoinedTick, long? LeftTick)> lastStints,
        long atTick)
    {
        bool IsEligibleGuardian(string id)
        {
            if (id == depId || !ctx.IsKnownActor(id) || ctx.IsDeparted(id) || ctx.IsInTransit(id)) return false;
            var lc = ctx.LifecycleState(id);
            return lc is { Status: "active", CanWork: true, NeedsCare: false } && lc.Stage == policy.AdultStage;
        }

        string? depHh = ctx.ActiveHouseholdIdOf(depId) ?? (lastStints.TryGetValue(depId, out var ds) ? ds.HhId : null);
        var scored = new Dictionary<string, (int Tier, int Affinity)>(StringComparer.Ordinal);

        void Consider(string candidateId, int baseTier)
        {
            if (!IsEligibleGuardian(candidateId)) return;
            int aff = ctx.PairSocial?.Invoke(candidateId, depId, atTick)?.Affinity ?? 0;
            bool sameHh = depHh != null && activeAtNow.GetValueOrDefault(depHh)?.Contains(candidateId) == true;
            int tier = baseTier + (sameHh ? 0 : 1);
            if (!scored.TryGetValue(candidateId, out var existing) || tier < existing.Tier)
                scored[candidateId] = (tier, aff);
        }

        if (children.TryGetValue(depId, out var rec))
        {
            if (rec.ParentA != null) Consider(rec.ParentA, 0);
            if (rec.ParentB != null) Consider(rec.ParentB, 0);
        }
        if (parentsByChild.TryGetValue(depId, out var parents))
        {
            foreach (string p in parents) Consider(p, 0);
        }
        if (depHh != null && activeAtNow.TryGetValue(depHh, out var coMembers))
        {
            foreach (string m in coMembers) Consider(m, 2);
        }

        return scored
            .OrderBy(kv => kv.Value.Tier)
            .ThenByDescending(kv => kv.Value.Affinity)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Key)
            .ToArray();
    }

    internal void ValidateBirthPreconditions(
        ConfirmBirthRequest input,
        UpbringingContext ctx,
        out ExpectancyView expectancy,
        out UpbringingStageSpec initialStage,
        out string lcEventId,
        out string? homeSite)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ExpectancyId, "expectancyId");
        ModuleCatalog.CheckId(input.ChildActorId, "childActorId");
        ModuleCatalog.CheckId(input.GuardianId, "guardianId");
        if (input.Stage != null) ModuleCatalog.CheckId(input.Stage, "stage");
        if (input.HomeSite != null) ModuleCatalog.CheckId(input.HomeSite, "homeSite");
        if (input.LifecycleEventId != null) ModuleCatalog.CheckId(input.LifecycleEventId, "lifecycleEventId");
        CheckTick(input.Tick);

        if (eventOwners.ContainsKey(input.EventId))
            throw new ArgumentException($"Upbringing event ID '{input.EventId}' collides with an existing record.");
        if (input.Tick < Tick)
            throw new ArgumentException("Upbringing tick cannot move backward.");

        var policy = RequirePolicy();
        if (!expectancies.TryGetValue(input.ExpectancyId, out expectancy!))
            throw new ArgumentException($"Unknown expectancy '{input.ExpectancyId}'.");
        if (expectancy.Status == "confirmed")
            throw new InvalidOperationException($"Expectancy '{input.ExpectancyId}' already produced child '{expectancy.ChildActorId}'.");
        if (expectancy.Status == "cancelled")
            throw new InvalidOperationException($"Expectancy '{input.ExpectancyId}' was cancelled.");
        bool IsParentLost(string id)
        {
            if (ctx.IsDeparted(id)) return true;
            var plc = ctx.LifecycleState(id);
            return plc != null && plc.Status != "active";
        }
        if ((expectancy.CarrierParentId != null && IsParentLost(expectancy.CarrierParentId)) ||
            (IsParentLost(expectancy.ParentA) && IsParentLost(expectancy.ParentB)))
            throw new InvalidOperationException($"Expectancy '{input.ExpectancyId}' cannot proceed because carrier or both parents are inactive.");
        if (input.Tick < expectancy.DueTick)
            throw new InvalidOperationException($"Expectancy '{input.ExpectancyId}' is not due until tick {expectancy.DueTick}.");

        string linkA = UpbringingHelpers.MakeTaggedEventId("upbringing/kin", input.EventId, expectancy.ParentA);
        string linkB = UpbringingHelpers.MakeTaggedEventId("upbringing/kin", input.EventId, expectancy.ParentB);
        if (linkA == linkB || linkA == input.EventId || linkB == input.EventId ||
            eventOwners.ContainsKey(linkA) || eventOwners.ContainsKey(linkB))
            throw new ArgumentException($"Auto-generated kinship ID for birth '{input.EventId}' collides with an existing event.");
        if (IsAncestor(input.ChildActorId, expectancy.ParentA) || IsAncestor(input.ChildActorId, expectancy.ParentB))
            throw new ArgumentException("Child cannot already be an ancestor of its expectant parent.");
        var existingChildParents = parentsByChild.GetValueOrDefault(input.ChildActorId);
        int extraParents = (existingChildParents?.Contains(expectancy.ParentA) == true ? 0 : 1) +
                           (existingChildParents?.Contains(expectancy.ParentB) == true ? 0 : 1);
        if ((existingChildParents?.Count ?? 0) + extraParents > MaxParentsPerChild)
            throw new ArgumentException($"Actor '{input.ChildActorId}' would exceed {MaxParentsPerChild} recorded parents.");

        if (input.ChildActorId == input.GuardianId ||
            input.ChildActorId == expectancy.ParentA || input.ChildActorId == expectancy.ParentB)
            throw new ArgumentException("Child actor ID must be distinct from guardian and parents.");
        if (!ctx.IsKnownActor(input.ChildActorId) || ctx.IsDeparted(input.ChildActorId))
            throw new ArgumentException($"Child actor '{input.ChildActorId}' must be an active bound identity.");
        if (ctx.LifecycleState(input.ChildActorId) != null || children.ContainsKey(input.ChildActorId))
            throw new ArgumentException($"Actor '{input.ChildActorId}' already has lifecycle or upbringing history.");

        if (!ctx.IsKnownActor(input.GuardianId) || ctx.IsDeparted(input.GuardianId) || ctx.IsInTransit(input.GuardianId))
            throw new ArgumentException($"Guardian '{input.GuardianId}' must be active and available locally.");
        var gLc = ctx.LifecycleState(input.GuardianId);
        if (gLc != null && (gLc.Status != "active" || gLc.NeedsCare || !gLc.CanWork))
            throw new ArgumentException($"Guardian '{input.GuardianId}' cannot look after a dependent.");

        string stageName = input.Stage ?? policy.Stages[0].StageId;
        initialStage = policy.Stages.FirstOrDefault(s => s.StageId == stageName)
            ?? throw new ArgumentException($"Unknown upbringing stage '{stageName}'.");
        if (initialStage.CanWork || initialStage.StageId == policy.AdultStage)
            throw new ArgumentException("Birth stage cannot be an adult or work-eligible stage.");

        lcEventId = input.LifecycleEventId ?? UpbringingHelpers.MakeTaggedEventId("upbringing/birth", input.EventId);
        homeSite = input.HomeSite ?? ctx.HouseholdSiteOf(expectancy.HouseholdId) ?? gLc?.HomeSite;
    }

    internal bool TryGetBirthReplay(ConfirmBirthRequest input, out ConfirmBirthResult result)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        if (birthConfirmationsById.TryGetValue(input.EventId, out var prior))
        {
            if (prior.Request != input)
                throw new ArgumentException($"Conflicting birth confirmation event ID '{input.EventId}'.");
            result = prior.Result with { Applied = false };
            return true;
        }
        result = null!;
        return false;
    }

    internal ConfirmBirthResult CommitBirth(
        ConfirmBirthRequest input,
        ExpectancyView expectancy,
        UpbringingStageSpec stage,
        string lcEventId,
        string? homeSite,
        bool restore = false)
    {
        RegisterEventId(input.EventId, "confirmBirth");
        long anchorTick = expectancy.DueTick;
        expectancies[expectancy.ExpectancyId] = expectancy with
        {
            Status = "confirmed",
            DueDetectedTick = expectancy.DueDetectedTick ?? input.Tick,
            ConfirmedTick = input.Tick,
            ChildActorId = input.ChildActorId,
            BirthEventId = lcEventId
        };

        children[input.ChildActorId] = new ChildUpbringingRecord(
            input.ChildActorId,
            expectancy.ExpectancyId,
            expectancy.ParentA,
            expectancy.ParentB,
            expectancy.HouseholdId,
            anchorTick,
            input.Tick,
            lcEventId,
            MaturedAtTick: null,
            AdulthoodEventId: null,
            LastPracticeTick: input.Tick,
            TotalPracticeSessions: 0,
            PracticeByDomain: new(StringComparer.Ordinal),
            SessionsByDomain: new(StringComparer.Ordinal),
            CarriedSkills: null);

        // Automatically register parent-child kinship links so close-relative and child-loss tracking stay consistent.
        void EnsureParent(string parent)
        {
            string linkId = UpbringingHelpers.MakeTaggedEventId("upbringing/kin", input.EventId, parent);
            if (!kinshipById.ContainsKey(linkId) && !eventOwners.ContainsKey(linkId))
            {
                var link = new KinshipLinkRequest(linkId, input.Tick, parent, input.ChildActorId, "parent_child");
                RegisterEventId(linkId, "kinship");
                AddKinshipIndexes(link);
                kinshipById.Add(linkId, link);
                kinship.Add(link);
            }
        }
        if (!restore)
        {
            EnsureParent(expectancy.ParentA);
            EnsureParent(expectancy.ParentB);
        }

        var result = new ConfirmBirthResult(
            true,
            input.EventId,
            expectancy.ExpectancyId,
            input.ChildActorId,
            input.GuardianId,
            stage.StageId,
            anchorTick,
            input.Tick,
            lcEventId,
            homeSite);
        var journal = new ConfirmBirthJournal(input, result, RequirePolicy().EventId);
        birthConfirmationsById.Add(input.EventId, journal);
        birthConfirmations.Add(journal);
        if (input.Tick > Tick) Tick = input.Tick;
        return result;
    }

    internal ChildhoodIntentView OfferChildhoodIntents(ChildhoodIntentQuery query, UpbringingContext ctx)
    {
        ArgumentNullException.ThrowIfNull(query);
        ModuleCatalog.CheckId(query.ActorId, "actorId");
        CheckTick(query.Tick);
        if (query.Options == null || query.Options.Length > MaxCandidates)
            throw new ArgumentException($"Supply up to {MaxCandidates} childhood intent options.");

        var seenOpts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var opt in query.Options)
        {
            ArgumentNullException.ThrowIfNull(opt);
            ModuleCatalog.CheckId(opt.ActivityId, "activityId");
            if (!seenOpts.Add(opt.ActivityId))
                throw new ArgumentException($"Duplicate activityId '{opt.ActivityId}'.");
            if (opt.Wage != 0 || opt.Kind is not ("play" or "watch" or "learn"))
                throw new ArgumentException("Childhood intents only allow unpaid play, watch, or learn activities (no work or wages).");
            if (opt.SkillDomain != null) ModuleCatalog.CheckId(opt.SkillDomain, "skillDomain");
            if (opt.MentorId != null)
            {
                ModuleCatalog.CheckId(opt.MentorId, "mentorId");
                if (opt.MentorId == query.ActorId || !ctx.IsKnownActor(opt.MentorId))
                    throw new ArgumentException($"Unknown or self mentor '{opt.MentorId}'.");
            }
            if (opt.BaseAppeal is < 0 or > 1000)
                throw new ArgumentException("Supply option baseAppeal in 0..1000.");
        }

        var policy = RequirePolicy();
        if (!ctx.IsKnownActor(query.ActorId))
            throw new ArgumentException($"Unknown actor '{query.ActorId}'.");
        if (ctx.IsDeparted(query.ActorId))
            return new(query.ActorId, query.Tick, "inactive", false, false, [], "inactive_actor");

        var lc = ctx.LifecycleState(query.ActorId);
        if (lc == null)
            return new(query.ActorId, query.Tick, "unknown", true, false, [], "missing_lifecycle_state");
        if (lc.CanWork)
            return new(query.ActorId, query.Tick, lc.Stage, true, false, [], "can_work_actor");

        var stageSpec = policy.Stages.FirstOrDefault(s => s.StageId == lc.Stage);
        if (stageSpec == null)
            return new(query.ActorId, query.Tick, lc.Stage, false, false, [], "unconfigured_stage");

        var allowed = stageSpec.AllowedIntentKinds ?? [];
        if (allowed.Length == 0)
            return new(query.ActorId, query.Tick, lc.Stage, false, false, [], "no_intents_in_stage");

        var cRec = children.GetValueOrDefault(query.ActorId);
        var offers = new List<ChildhoodIntentOffer>();
        foreach (var opt in query.Options)
        {
            if (!allowed.Contains(opt.Kind, StringComparer.Ordinal)) continue;
            var reasons = new List<UpbringingReason>();
            int score = opt.BaseAppeal;
            reasons.Add(new("base_appeal", opt.BaseAppeal, "host", $"Base appeal {opt.BaseAppeal}."));

            string tasteKey = opt.SkillDomain ?? opt.ActivityId;
            int taste = UpbringingHelpers.DeterministicRange(world, policy.SeedSalt, query.ActorId, "taste:" + tasteKey, 201) - 100;
            if (taste != 0)
            {
                score += taste;
                reasons.Add(new("child_taste", taste, "seed", $"Natural inclination toward '{tasteKey}'."));
            }

            if (opt.MentorId != null)
            {
                if (ctx.PairSocial?.Invoke(query.ActorId, opt.MentorId, query.Tick) is { } rel)
                {
                    int relDelta = Math.Clamp((rel.Trust - 50) + rel.Affinity / 2 - (rel.Rivalry ? 200 : 0), -250, 200);
                    if (relDelta != 0)
                    {
                        score += relDelta;
                        reasons.Add(new("mentor_relation", relDelta, "social", $"Relationship with mentor '{opt.MentorId}'."));
                    }
                }
                if (opt.SkillDomain != null && ctx.SkillLevel?.Invoke(opt.MentorId, opt.SkillDomain, query.Tick) is int mLevel && mLevel > 0)
                {
                    int bonus = Math.Min(150, mLevel / 5);
                    score += bonus;
                    reasons.Add(new("mentor_skill", bonus, "skills", $"Mentor '{opt.MentorId}' mastery {mLevel}."));
                }
            }

            if (opt.SkillDomain != null && cRec != null && cRec.PracticeByDomain.TryGetValue(opt.SkillDomain, out int practiced) && practiced > 0)
            {
                int fam = Math.Min(120, practiced / 4);
                score += fam;
                reasons.Add(new("practice_familiarity", fam, "upbringing", $"Prior childhood practice ({practiced})."));
            }

            int finalScore = Math.Clamp(score, 0, 1000);
            offers.Add(new(
                opt.ActivityId,
                opt.Kind,
                finalScore,
                reasons.OrderByDescending(r => Math.Abs(r.Delta)).ThenBy(r => r.Code, StringComparer.Ordinal).ToArray(),
                opt.SkillDomain,
                opt.MentorId));
        }

        offers.Sort((x, y) =>
        {
            int c = y.Score.CompareTo(x.Score);
            return c != 0 ? c : StringComparer.Ordinal.Compare(x.ActivityId, y.ActivityId);
        });

        return new(query.ActorId, query.Tick, lc.Stage, false, true, offers.ToArray());
    }

    internal bool RecordChildhoodPractice(ChildhoodPracticeRequest input, UpbringingContext ctx, bool restore = false, string? policyEventId = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.ActivityId, "activityId");
        if (input.SkillDomain != null) ModuleCatalog.CheckId(input.SkillDomain, "skillDomain");
        if (input.MentorId != null) ModuleCatalog.CheckId(input.MentorId, "mentorId");
        CheckTick(input.Tick);

        if (input.Wage != 0 || input.Kind is not ("play" or "watch" or "learn"))
            throw new ArgumentException("Childhood practice only allows unpaid play, watch, or learn activities (no work or wages).");
        if (input.Points is < 1 or > 50)
            throw new ArgumentException("Supply childhood practice points in 1..50.");
        if (input.MentorId == input.ActorId)
            throw new ArgumentException("Child cannot mentor themselves.");

        if (practicesById.TryGetValue(input.EventId, out var prior))
        {
            if (prior.Request != input)
                throw new ArgumentException($"Conflicting childhood practice event ID '{input.EventId}'.");
            return false;
        }
        if (eventOwners.ContainsKey(input.EventId))
            throw new ArgumentException($"Upbringing event ID '{input.EventId}' collides with an existing record.", nameof(input.EventId));
        if (!restore && input.Tick < Tick)
            throw new ArgumentException("Upbringing tick cannot move backward.");
        if (!restore && practices.Count >= MaxPracticeEvents)
            throw new InvalidOperationException($"Childhood practice cap ({MaxPracticeEvents}) reached.");

        var policy = policyEventId != null && policiesById.TryGetValue(policyEventId, out var explicitPol)
            ? explicitPol
            : RequirePolicy();
        if (!ctx.IsKnownActor(input.ActorId))
            throw new ArgumentException($"Unknown actor '{input.ActorId}'.");
        if (!restore && ctx.IsDeparted(input.ActorId))
            throw new ArgumentException($"Actor '{input.ActorId}' has departed or died.");
        if (input.MentorId != null && (!ctx.IsKnownActor(input.MentorId) || (!restore && ctx.IsDeparted(input.MentorId))))
            throw new ArgumentException($"Mentor '{input.MentorId}' must be an active bound identity.");

        if (!restore)
        {
            var lc = ctx.LifecycleState(input.ActorId)
                ?? throw new ArgumentException($"Actor '{input.ActorId}' lacks lifecycle state.");
            if (lc.CanWork)
                throw new ArgumentException("Childhood practice is only permitted when canWork is false.");
            var stageSpec = policy.Stages.FirstOrDefault(s => s.StageId == lc.Stage)
                ?? throw new ArgumentException($"Actor stage '{lc.Stage}' is not in the configured upbringing policy.");
            if (stageSpec.AllowedIntentKinds == null || !stageSpec.AllowedIntentKinds.Contains(input.Kind, StringComparer.Ordinal))
                throw new ArgumentException($"Activity kind '{input.Kind}' is not enabled in stage '{lc.Stage}'.");
        }

        if (children.TryGetValue(input.ActorId, out var existingRec) && existingRec.MaturedAtTick != null && !restore)
            throw new ArgumentException($"Actor '{input.ActorId}' has already transitioned to adulthood.");

        RegisterEventId(input.EventId, "practice");

        if (!children.TryGetValue(input.ActorId, out var rec))
        {
            long fallbackAnchor = ctx.BirthTickOf(input.ActorId) ?? ctx.FirstEntryTickOf(input.ActorId) ?? input.Tick;
            rec = new ChildUpbringingRecord(
                input.ActorId,
                ExpectancyId: null,
                ParentA: null,
                ParentB: null,
                HouseholdId: ctx.ActiveHouseholdIdOf(input.ActorId),
                BirthAnchorTick: fallbackAnchor,
                ConfirmedTick: null,
                BirthEventId: null,
                MaturedAtTick: null,
                AdulthoodEventId: null,
                LastPracticeTick: input.Tick,
                TotalPracticeSessions: 0,
                PracticeByDomain: new(StringComparer.Ordinal),
                SessionsByDomain: new(StringComparer.Ordinal),
                CarriedSkills: null);
            children[input.ActorId] = rec;
        }

        string? domain = input.SkillDomain;
        int nextTotal = rec.TotalPracticeSessions + 1;
        if (domain != null)
        {
            rec.PracticeByDomain[domain] = Math.Min(1000, rec.PracticeByDomain.GetValueOrDefault(domain) + input.Points);
            rec.SessionsByDomain[domain] = rec.SessionsByDomain.GetValueOrDefault(domain) + 1;
        }
        children[input.ActorId] = rec with
        {
            LastPracticeTick = Math.Max(rec.LastPracticeTick, input.Tick),
            TotalPracticeSessions = nextTotal
        };

        var pJournal = new ChildhoodPracticeJournal(input, policyEventId ?? policy.EventId);
        practicesById.Add(input.EventId, pJournal);
        practices.Add(pJournal);
        if (input.Tick > Tick) Tick = input.Tick;
        return true;
    }

    internal bool TryGetAdulthoodReplay(ConfirmAdulthoodRequest input, out ConfirmAdulthoodResult result)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        if (adulthoodConfirmationsById.TryGetValue(input.EventId, out var prior))
        {
            if (prior.Request != input)
                throw new ArgumentException($"Conflicting adulthood confirmation event ID '{input.EventId}'.");
            result = prior.Result with { Applied = false };
            return true;
        }
        result = null!;
        return false;
    }

    internal void ValidateAdulthoodPreconditions(
        ConfirmAdulthoodRequest input,
        UpbringingContext ctx,
        out UpbringingPolicyRequest policy,
        out long anchorTick,
        out string lcEventId,
        out List<(string Domain, int PracticePoints, int CarriedLevel)> carriedPlan)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        if (input.HomeSite != null) ModuleCatalog.CheckId(input.HomeSite, "homeSite");
        if (input.LifecycleEventId != null) ModuleCatalog.CheckId(input.LifecycleEventId, "lifecycleEventId");
        CheckTick(input.Tick);

        if (eventOwners.ContainsKey(input.EventId))
            throw new ArgumentException($"Upbringing event ID '{input.EventId}' collides with an existing record.");
        if (input.Tick < Tick)
            throw new ArgumentException("Upbringing tick cannot move backward.");

        policy = RequirePolicy();
        if (!ctx.IsKnownActor(input.ActorId) || ctx.IsDeparted(input.ActorId) || ctx.IsInTransit(input.ActorId))
            throw new ArgumentException($"Actor '{input.ActorId}' must be active and available locally.");

        var lc = ctx.LifecycleState(input.ActorId)
            ?? throw new ArgumentException($"Actor '{input.ActorId}' lacks lifecycle state.");
        if (lc.CanWork && lc.Stage == policy.AdultStage)
            throw new InvalidOperationException($"Actor '{input.ActorId}' is already in adult stage '{policy.AdultStage}'.");

        if (children.TryGetValue(input.ActorId, out var rec) && rec.MaturedAtTick != null)
            throw new InvalidOperationException($"Actor '{input.ActorId}' already completed adulthood transition.");

        long? resolvedAnchor = rec?.BirthAnchorTick ?? ctx.BirthTickOf(input.ActorId) ?? ctx.FirstEntryTickOf(input.ActorId);
        if (resolvedAnchor == null)
            throw new InvalidOperationException($"Cannot determine birth anchor tick for '{input.ActorId}'.");
        anchorTick = resolvedAnchor.Value;

        var adultSpec = policy.Stages[^1];
        if (input.Tick - anchorTick < adultSpec.StartAfterTicks)
            throw new InvalidOperationException(
                $"Actor '{input.ActorId}' reaches adulthood at tick {anchorTick + adultSpec.StartAfterTicks}, not {input.Tick}.");

        lcEventId = input.LifecycleEventId ?? UpbringingHelpers.MakeTaggedEventId("upbringing/adult", input.EventId);
        carriedPlan = [];
        if (rec != null && policy.PracticeCarryBps > 0 && policy.MaxCarriedSkillLevel > 0)
        {
            foreach (var (dom, pts) in rec.PracticeByDomain.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                int carried = Math.Min(policy.MaxCarriedSkillLevel, (int)((long)pts * policy.PracticeCarryBps / 10_000L));
                if (carried > 0) carriedPlan.Add((dom, pts, carried));
            }
        }
    }

    internal ConfirmAdulthoodResult CommitAdulthood(
        ConfirmAdulthoodRequest input,
        UpbringingPolicyRequest policy,
        long anchorTick,
        string lcEventId,
        CarriedSkillSummary[] carriedSummaries,
        UpbringingContext ctx)
    {
        RegisterEventId(input.EventId, "confirmAdulthood");
        if (!children.TryGetValue(input.ActorId, out var rec))
        {
            rec = new ChildUpbringingRecord(
                input.ActorId,
                ExpectancyId: null,
                ParentA: null,
                ParentB: null,
                HouseholdId: ctx.ActiveHouseholdIdOf(input.ActorId),
                BirthAnchorTick: anchorTick,
                ConfirmedTick: null,
                BirthEventId: null,
                MaturedAtTick: input.Tick,
                AdulthoodEventId: lcEventId,
                LastPracticeTick: input.Tick,
                TotalPracticeSessions: 0,
                PracticeByDomain: new(StringComparer.Ordinal),
                SessionsByDomain: new(StringComparer.Ordinal),
                CarriedSkills: carriedSummaries);
        }
        else
        {
            rec = rec with
            {
                MaturedAtTick = input.Tick,
                AdulthoodEventId = lcEventId,
                CarriedSkills = carriedSummaries
            };
        }
        children[input.ActorId] = rec;

        var result = new ConfirmAdulthoodResult(
            true,
            input.EventId,
            input.ActorId,
            policy.AdultStage,
            anchorTick,
            input.Tick,
            lcEventId,
            carriedSummaries);
        var journal = new ConfirmAdulthoodJournal(input, result, policy.EventId);
        adulthoodConfirmationsById.Add(input.EventId, journal);
        adulthoodConfirmations.Add(journal);
        if (input.Tick > Tick) Tick = input.Tick;
        return result;
    }

    internal AdultWorkChoiceResult ChooseAdultWork(AdultWorkChoiceRequest input, UpbringingContext ctx, out bool recorded)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        CheckTick(input.Tick);
        if (input.RecordChoice && string.IsNullOrWhiteSpace(input.EventId))
            throw new ArgumentException("Supply eventId when recordChoice is true.");
        if (input.EventId != null) ModuleCatalog.CheckId(input.EventId, "eventId");
        if (input.DeclineThreshold is < 0 or > 1000)
            throw new ArgumentException("Supply declineThreshold in 0..1000.");
        if (input.Candidates == null || input.Candidates.Length is < 1 or > MaxCandidates)
            throw new ArgumentException($"Supply between 1 and {MaxCandidates} work candidates.");

        var seenTrades = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in input.Candidates)
        {
            ArgumentNullException.ThrowIfNull(c);
            ModuleCatalog.CheckId(c.TradeId, "tradeId");
            ModuleCatalog.CheckId(c.SkillDomain, "skillDomain");
            if (!seenTrades.Add(c.TradeId))
                throw new ArgumentException($"Duplicate work candidate tradeId '{c.TradeId}'.");
            if (c.SettlementDeficit is < 0 or > 1000)
                throw new ArgumentException("Supply candidate settlementDeficit in 0..1000.");
            if (c.MinSkillLevel is < 0 or > 1000)
                throw new ArgumentException("Supply candidate minSkillLevel in 0..1000.");
        }

        if (input.RecordChoice && input.EventId != null && workChoicesById.TryGetValue(input.EventId, out var existing))
        {
            if (existing.Request != input)
                throw new ArgumentException($"Conflicting adult work choice event ID '{input.EventId}'.");
            recorded = false;
            return existing.Result;
        }
        if (input.RecordChoice && eventOwners.ContainsKey(input.EventId!))
            throw new ArgumentException($"Upbringing event ID '{input.EventId}' collides with an existing record.");
        if (input.RecordChoice && input.Tick < Tick)
            throw new ArgumentException("Upbringing tick cannot move backward.");

        var policy = RequirePolicy();
        if (!ctx.IsKnownActor(input.ActorId) || ctx.IsDeparted(input.ActorId))
            throw new ArgumentException($"Actor '{input.ActorId}' must be active and bound in identity.");

        var lc = ctx.LifecycleState(input.ActorId)
            ?? throw new ArgumentException($"Actor '{input.ActorId}' lacks lifecycle state.");
        if (!lc.CanWork)
            throw new ArgumentException("Actor lacks work eligibility in current lifecycle stage.");
        if (lc.Stage != policy.AdultStage)
            throw new ArgumentException("Actor has not reached the configured adult stage.");

        var cRec = children.GetValueOrDefault(input.ActorId);
        int threshold = input.DeclineThreshold ?? policy.DefaultDeclineThreshold;
        var ranked = new List<WorkCandidateScore>(input.Candidates.Length);

        foreach (var cand in input.Candidates)
        {
            int practicePts = cRec?.PracticeByDomain.GetValueOrDefault(cand.SkillDomain) ?? 0;
            int practiceSessions = cRec?.SessionsByDomain.GetValueOrDefault(cand.SkillDomain) ?? 0;
            int carriedSkill = cRec?.CarriedSkills?.FirstOrDefault(s => s.SkillDomain == cand.SkillDomain)?.CarriedLevel ?? 0;
            int skillsModuleLevel = ctx.SkillLevel?.Invoke(input.ActorId, cand.SkillDomain, input.Tick) ?? -1;
            int effectiveSkill = skillsModuleLevel >= 0 ? skillsModuleLevel : carriedSkill;

            int learnedScore = Math.Clamp(Math.Max(practicePts, Math.Max(effectiveSkill, carriedSkill)), 0, 1000);
            int seedTaste = 250 + UpbringingHelpers.DeterministicRange(world, policy.SeedSalt, input.ActorId, "trade:" + cand.TradeId, 401);
            int incBps = ctx.FamilyPreferenceBps?.Invoke(input.ActorId, cand.SkillDomain, input.Tick) ?? 10_000;
            int incDelta = (incBps - 10_000) / 30;
            int practiceAffinity = Math.Min(150, practiceSessions * 30);
            int likingScore = Math.Clamp(seedTaste + incDelta + practiceAffinity, 0, 1000);
            int lackScore = cand.SettlementDeficit;

            int totalScore = (int)((
                (long)learnedScore * policy.LearnedWeightBps +
                (long)likingScore * policy.LikingWeightBps +
                (long)lackScore * policy.SettlementLackWeightBps) / 10_000L);

            bool eligible = effectiveSkill >= cand.MinSkillLevel;
            ranked.Add(new WorkCandidateScore(
                cand.TradeId,
                cand.SkillDomain,
                totalScore,
                learnedScore,
                likingScore,
                lackScore,
                practicePts,
                effectiveSkill,
                eligible,
                eligible ? null : "min_skill_unmet"));
        }

        ranked.Sort((a, b) =>
        {
            int c = b.Eligible.CompareTo(a.Eligible);
            if (c != 0) return c;
            c = b.Score.CompareTo(a.Score);
            if (c != 0) return c;
            c = b.LearnedScore.CompareTo(a.LearnedScore);
            if (c != 0) return c;
            return StringComparer.Ordinal.Compare(a.TradeId, b.TradeId);
        });

        var top = ranked[0];
        bool declined = !top.Eligible || top.Score < threshold;
        string? declineReason = !top.Eligible ? "min_skill_unmet" : top.Score < threshold ? "below_threshold" : null;
        var res = new AdultWorkChoiceResult(
            input.ActorId,
            input.Tick,
            declined,
            ranked.ToArray(),
            declined ? null : top.TradeId,
            declineReason);

        if (input.RecordChoice)
        {
            var pol = RequirePolicy();
            RegisterEventId(input.EventId!, "workChoice");
            var journal = new WorkChoiceJournal(input, res, pol.EventId);
            workChoicesById.Add(input.EventId!, journal);
            workChoices.Add(journal);
            Tick = input.Tick;
            recorded = true;
        }
        else
        {
            recorded = false;
        }
        return res;
    }

    internal UpbringingStatusView View(UpbringingQuery? query)
    {
        var q = query ?? new();
        if (q.ActorId != null) ModuleCatalog.CheckId(q.ActorId, "actorId");
        if (q.HouseholdId != null) ModuleCatalog.CheckId(q.HouseholdId, "householdId");
        if (q.AsOfTick is < 0 or > MaxTick)
            throw new ArgumentException($"Supply a nonnegative asOfTick up to {MaxTick}.");

        long asOf = q.AsOfTick ?? Tick;
        var effectivePolicy = PolicyAt(asOf);

        bool MatchExp(ExpectancyView e) =>
            e.AgreedTick <= asOf &&
            (q.HouseholdId == null || e.HouseholdId == q.HouseholdId) &&
            (q.ActorId == null || e.ParentA == q.ActorId || e.ParentB == q.ActorId ||
             (e.ChildActorId == q.ActorId && e.ConfirmedTick is long ect && ect <= asOf));

        ExpectancyView ProjectExp(ExpectancyView e)
        {
            if (e.ConfirmedTick is long ct && ct <= asOf) return e;
            if (e.CancelledTick is long xt && xt <= asOf) return e;
            if (e.DueDetectedTick is long dt && dt <= asOf)
                return e with { Status = "due", ConfirmedTick = null, ChildActorId = null, BirthEventId = null, CancelledTick = null, CancelReason = null };
            return e with { Status = "pending", DueDetectedTick = null, ConfirmedTick = null, ChildActorId = null, BirthEventId = null, CancelledTick = null, CancelReason = null };
        }

        var expList = expectancyOrder
            .Select(id => expectancies[id])
            .Where(MatchExp)
            .Select(ProjectExp)
            .OrderBy(e => e.AgreedTick)
            .ThenBy(e => e.ExpectancyId, StringComparer.Ordinal)
            .ToArray();

        IEnumerable<PairRefusalView> rawRefusals;
        if (q.AsOfTick != null)
        {
            var histRefusals = new Dictionary<(string A, string B), PairRefusalView>();
            foreach (var pj in proposals)
            {
                if (pj.Request.Tick > asOf) break;
                var pairKey = UpbringingHelpers.OrderedPair(pj.Request.ProposerId, pj.Request.PartnerId);
                if (pj.Result.Outcome == "wait")
                {
                    var (wA, wB) = pairKey.A == pj.Request.ProposerId
                        ? (pj.Result.Proposer?.WaitCode, pj.Result.Partner?.WaitCode)
                        : (pj.Result.Partner?.WaitCode, pj.Result.Proposer?.WaitCode);
                    histRefusals[pairKey] = new PairRefusalView(
                        pairKey.A, pairKey.B, pj.Request.EventId, pj.Request.Tick,
                        pj.Result.RetryAfterTick!.Value, wA, wB, pj.PolicyEventId);
                }
                else if (pj.Result.Outcome == "agreed")
                {
                    histRefusals.Remove(pairKey);
                }
            }
            rawRefusals = histRefusals.Values;
        }
        else
        {
            rawRefusals = refusals.Values;
        }

        var refusalList = rawRefusals
            .Where(r => r.Tick <= asOf && (q.ActorId == null || r.ActorA == q.ActorId || r.ActorB == q.ActorId))
            .OrderBy(r => r.ActorA, StringComparer.Ordinal)
            .ThenBy(r => r.ActorB, StringComparer.Ordinal)
            .ToArray();

        var practiceReplay = new Dictionary<string, (int Count, Dictionary<string, int> Pts, Dictionary<string, int> Sessions)>(StringComparer.Ordinal);
        if (q.AsOfTick != null)
        {
            foreach (var pj in practices)
            {
                var p = pj.Request;
                if (p.Tick > asOf) break;
                if (!practiceReplay.TryGetValue(p.ActorId, out var agg))
                    practiceReplay[p.ActorId] = agg = (0, new(StringComparer.Ordinal), new(StringComparer.Ordinal));
                agg.Count++;
                if (p.SkillDomain != null)
                {
                    agg.Pts[p.SkillDomain] = Math.Min(1000, agg.Pts.GetValueOrDefault(p.SkillDomain) + p.Points);
                    agg.Sessions[p.SkillDomain] = agg.Sessions.GetValueOrDefault(p.SkillDomain) + 1;
                }
                practiceReplay[p.ActorId] = agg;
            }
        }

        var childViews = children.Values
            .Where(c => (c.ConfirmedTick ?? c.BirthAnchorTick) <= asOf &&
                        (q.HouseholdId == null || c.HouseholdId == q.HouseholdId) &&
                        (q.ActorId == null || c.ChildActorId == q.ActorId || c.ParentA == q.ActorId || c.ParentB == q.ActorId))
            .OrderBy(c => c.ChildActorId, StringComparer.Ordinal)
            .Select(c =>
            {
                bool useReplay = q.AsOfTick != null;
                var agg = useReplay ? practiceReplay.GetValueOrDefault(c.ChildActorId) : default;
                var domDict = useReplay ? (agg.Pts ?? []) : c.PracticeByDomain;
                var sesDict = useReplay ? (agg.Sessions ?? []) : c.SessionsByDomain;
                int totalSessions = useReplay ? agg.Count : c.TotalPracticeSessions;
                long? matured = c.MaturedAtTick is long mt && mt <= asOf ? mt : null;
                CarriedSkillSummary[]? carried = matured != null && c.CarriedSkills != null ? [.. c.CarriedSkills] : null;
                return new ChildUpbringingView(
                    c.ChildActorId,
                    c.BirthAnchorTick,
                    totalSessions,
                    domDict.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                        .Select(kv => new ChildPracticeTotalsView(kv.Key, kv.Value, sesDict.GetValueOrDefault(kv.Key)))
                        .ToArray(),
                    c.ExpectancyId,
                    c.ParentA,
                    c.ParentB,
                    c.HouseholdId,
                    c.ConfirmedTick,
                    matured,
                    carried);
            })
            .ToArray();

        var kinList = kinship
            .Where(k => k.Tick <= asOf && (q.ActorId == null || k.ActorA == q.ActorId || k.ActorB == q.ActorId))
            .OrderBy(k => k.Tick)
            .ThenBy(k => k.EventId, StringComparer.Ordinal)
            .ToArray();

        var choiceList = workChoices
            .Where(w => w.Request.Tick <= asOf && (q.ActorId == null || w.Request.ActorId == q.ActorId))
            .Select(w => w.Result)
            .ToArray();

        return new UpbringingStatusView(asOf, expList, refusalList, childViews, kinList, choiceList, effectivePolicy);
    }

    internal UpbringingImage? Capture()
    {
        if (policies.Count == 0 && kinship.Count == 0 && wishContexts.Count == 0 &&
            proposals.Count == 0 && expectancies.Count == 0 && refusals.Count == 0 &&
            birthConfirmations.Count == 0 && practices.Count == 0 && children.Count == 0 &&
            adulthoodConfirmations.Count == 0 && workChoices.Count == 0 && advances.Count == 0)
            return null;

        var hhStates = hhWishHistory.Values
            .Where(l => l.Count > 0)
            .Select(l => l[^1])
            .OrderBy(s => s.HouseholdId, StringComparer.Ordinal)
            .ToArray();
        var actStates = actorWishHistory.Values
            .Where(l => l.Count > 0)
            .Select(l => l[^1])
            .OrderBy(s => s.ActorId, StringComparer.Ordinal)
            .ToArray();
        var expList = expectancyOrder.Select(id => expectancies[id]).ToArray();
        var refList = refusals.Values.OrderBy(r => r.ActorA, StringComparer.Ordinal).ThenBy(r => r.ActorB, StringComparer.Ordinal).ToArray();
        var childViews = children.Values
            .OrderBy(c => c.ChildActorId, StringComparer.Ordinal)
            .Select(c => new ChildUpbringingView(
                c.ChildActorId,
                c.BirthAnchorTick,
                c.TotalPracticeSessions,
                c.PracticeByDomain.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => new ChildPracticeTotalsView(kv.Key, kv.Value, c.SessionsByDomain.GetValueOrDefault(kv.Key)))
                    .ToArray(),
                c.ExpectancyId,
                c.ParentA,
                c.ParentB,
                c.HouseholdId,
                c.ConfirmedTick,
                c.MaturedAtTick,
                c.CarriedSkills == null ? null : [.. c.CarriedSkills]))
            .ToArray();

        return new UpbringingImage(
            1,
            Tick,
            policies.Select(ClonePolicy).ToArray(),
            kinship.ToArray(),
            wishContexts.Select(CloneWishContext).ToArray(),
            hhStates,
            actStates,
            proposals.ToArray(),
            expList,
            refList,
            birthConfirmations.ToArray(),
            practices.ToArray(),
            childViews,
            adulthoodConfirmations.ToArray(),
            workChoices.ToArray(),
            advances.ToArray());
    }

    internal static UpbringingBook Restore(
        UpbringingImage img,
        string world,
        ActorIdentities ids,
        LifecycleBook? lifecycle,
        HouseholdBook? households,
        SkillsImage? skillsImage = null)
    {
        ArgumentNullException.ThrowIfNull(img);
        if (img.Version != 1 || img.Tick is < 0 or > MaxTick)
            throw new InvalidDataException("Invalid upbringing checkpoint version or tick.");
        if (img.Policies == null || img.Kinship == null || img.WishContexts == null ||
            img.HouseholdStates == null || img.ActorStates == null || img.Proposals == null ||
            img.Expectancies == null || img.Refusals == null || img.BirthConfirmations == null ||
            img.Practices == null || img.Children == null || img.AdulthoodConfirmations == null ||
            img.WorkChoices == null || img.Advances == null)
            throw new InvalidDataException("Incomplete upbringing state in checkpoint.");

        if ((img.BirthConfirmations.Length > 0 || img.AdulthoodConfirmations.Length > 0 ||
             img.Practices.Length > 0 || img.Children.Length > 0 || img.WorkChoices.Length > 0) && lifecycle == null)
            throw new InvalidDataException("Missing lifecycle state for stored upbringing history.");

        var book = new UpbringingBook(world);
        var ctx = new UpbringingContext
        {
            IsKnownActor = ids.Known,
            IsDeparted = _ => false,
            IsInTransit = _ => false,
            LifecycleState = id => lifecycle?.StateOf(id),
            BirthTickOf = id => lifecycle?.BirthTickOf(id),
            FirstEntryTickOf = id => lifecycle?.FirstEntryTickOf(id),
            RecentDeaths = (_, _) => [],
            UncoveredDependents = () => [],
            ActiveHouseholdIdOf = id => households?.ActiveHouseholdIdOf(id),
            HouseholdSiteOf = id => households?.HouseholdSiteOf(id),
            ActiveHouseholdMembersOf = id => households?.ActiveMembersOf(id) ?? [],
            HouseholdEventsSnapshot = () => households?.EventsSnapshot() ?? []
        };

        try
        {
            long prevPolTick = -1;
            foreach (var p in img.Policies)
            {
                if (p == null || p.Tick < prevPolTick || p.Tick > img.Tick)
                    throw new InvalidDataException("Out-of-order upbringing policy in checkpoint.");
                if (!book.Configure(p, restore: true))
                    throw new InvalidDataException("Duplicate upbringing policy in checkpoint.");
                prevPolTick = p.Tick;
            }

            long prevKinTick = -1;
            foreach (var k in img.Kinship)
            {
                if (k == null || k.Tick < prevKinTick || k.Tick > img.Tick)
                    throw new InvalidDataException("Out-of-order upbringing kinship in checkpoint.");
                if (!book.SetKinship(k, ctx, restore: true))
                    throw new InvalidDataException("Duplicate upbringing kinship link in checkpoint.");
                prevKinTick = k.Tick;
            }

            long prevCtxTick = -1;
            foreach (var w in img.WishContexts)
            {
                if (w == null || w.Tick < prevCtxTick || w.Tick > img.Tick)
                    throw new InvalidDataException("Out-of-order child wish context in checkpoint.");
                if (!book.ReportWishContext(w, ctx, restore: true))
                    throw new InvalidDataException("Duplicate child wish context in checkpoint.");
                prevCtxTick = w.Tick;
            }

            if (img.HouseholdStates.Length != book.hhWishHistory.Count)
                throw new InvalidDataException("Tampered household wish state count in checkpoint.");
            var seenHh = new HashSet<string>(StringComparer.Ordinal);
            foreach (var hs in img.HouseholdStates)
            {
                if (hs == null || !seenHh.Add(hs.HouseholdId) ||
                    !book.hhWishHistory.TryGetValue(hs.HouseholdId, out var hList) || hList[^1] != hs)
                    throw new InvalidDataException("Household wish snapshot disagrees with replayed history.");
            }
            if (img.ActorStates.Length != book.actorWishHistory.Count)
                throw new InvalidDataException("Tampered actor wish state count in checkpoint.");
            var seenAct = new HashSet<string>(StringComparer.Ordinal);
            foreach (var ast in img.ActorStates)
            {
                if (ast == null || !seenAct.Add(ast.ActorId) ||
                    !book.actorWishHistory.TryGetValue(ast.ActorId, out var aList) || aList[^1] != ast)
                    throw new InvalidDataException("Actor wish snapshot disagrees with replayed history.");
            }

            if (img.Policies.Length == 0 && (img.Proposals.Length > 0 || img.Expectancies.Length > 0 ||
                img.Refusals.Length > 0 || img.BirthConfirmations.Length > 0 || img.Practices.Length > 0 ||
                img.Children.Length > 0 || img.AdulthoodConfirmations.Length > 0 || img.WorkChoices.Length > 0 ||
                img.Advances.Length > 0))
                throw new InvalidDataException("Upbringing checkpoint contains state without any configured policy.");

            bool ValidAnswer(PartnerParenthoodAnswer? ans, string expectedActor, string expectedDecision, UpbringingPolicyRequest pol)
            {
                if (ans == null || ans.ActorId != expectedActor || ans.Decision != expectedDecision ||
                    ans.Wish is not ("none" or "later" or "now") || ans.Score is < 0 or > 1000 ||
                    ans.Reasons == null || ans.Reasons.Contains(null!))
                    return false;
                string expWish = ans.Score < pol.LaterThreshold ? "none" : ans.Score < pol.NowThreshold ? "later" : "now";
                if (ans.Wish != expWish)
                    return false;
                if (expectedDecision == "yes")
                    return ans.WaitCode == null && ans.Score >= pol.AgreementThreshold;
                if (ans.WaitCode is not ("no_room" or "no_food_reserve" or "unmet_need" or "partner_rivalry" or "partner_ostracized" or "low_relationship" or "low_wish"))
                    return false;
                return ans.WaitCode != "low_wish" || ans.Score < pol.AgreementThreshold;
            }

            bool ValidIneligibleReason(string? reason)
            {
                if (string.IsNullOrEmpty(reason)) return false;
                if (reason is "not_same_household" or "not_adult_stage" or "already_expecting") return true;
                const string pfx = "close_relatives:";
                return reason.StartsWith(pfx, StringComparison.Ordinal) &&
                       reason[pfx.Length..] is "close_kin" or "parent_child" or "sibling" or "grandparent_grandchild" or "aunt_uncle";
            }

            long prevPropTick = -1;
            int minPropPolicyIdx = 0;
            int kinBeforeIdx = 0;
            int kinUpToIdx = 0;
            var priorKinBook = new UpbringingBook(world);
            var upToTickKinBook = new UpbringingBook(world);
            var expectedRefusals = new Dictionary<(string A, string B), PairRefusalView>();
            var expectedAgreedByExpId = new Dictionary<string, ParenthoodProposalJournal>(StringComparer.Ordinal);
            foreach (var pj in img.Proposals)
            {
                if (pj?.Request == null || pj.Result == null || pj.Request.Tick < prevPropTick || pj.Request.Tick > img.Tick ||
                    !pj.Result.Applied ||
                    pj.Request.EventId != pj.Result.EventId || pj.Request.Tick != pj.Result.Tick ||
                    pj.Request.ProposerId != pj.Result.ProposerId || pj.Request.PartnerId != pj.Result.PartnerId ||
                    pj.Request.ProposerId == pj.Request.PartnerId ||
                    !ids.Known(pj.Request.ProposerId) || !ids.Known(pj.Request.PartnerId) ||
                    pj.Request.RoomReserve is < 0 or > 1000 || pj.Request.FoodReserve is < 0 or > 1000 ||
                    pj.Request.WarmthScore is < 0 or > 1000 || pj.Request.ProposerUnmetNeed is < 0 or > 1000 ||
                    pj.Request.PartnerUnmetNeed is < 0 or > 1000 ||
                    (pj.Request.CarrierParentId != null && pj.Request.CarrierParentId != pj.Request.ProposerId && pj.Request.CarrierParentId != pj.Request.PartnerId) ||
                    !book.IsValidPolicyAt(pj.PolicyEventId, pj.Request.Tick, ref minPropPolicyIdx, out var propPol))
                    throw new InvalidDataException("Invalid parenthood proposal journal in checkpoint.");

                while (kinBeforeIdx < img.Kinship.Length && img.Kinship[kinBeforeIdx].Tick < pj.Request.Tick)
                    priorKinBook.AddKinshipIndexes(img.Kinship[kinBeforeIdx++]);
                while (kinUpToIdx < img.Kinship.Length && img.Kinship[kinUpToIdx].Tick <= pj.Request.Tick)
                    upToTickKinBook.AddKinshipIndexes(img.Kinship[kinUpToIdx++]);

                ModuleCatalog.CheckId(pj.Request.EventId, "eventId");
                if (pj.Request.ExpectancyId != null)
                    ModuleCatalog.CheckId(pj.Request.ExpectancyId, "expectancyId");

                var pairKey = UpbringingHelpers.OrderedPair(pj.Request.ProposerId, pj.Request.PartnerId);
                switch (pj.Result.Outcome)
                {
                    case "agreed":
                    {
                        if (priorKinBook.AreCloseRelatives(pj.Request.ProposerId, pj.Request.PartnerId, out _))
                            throw new InvalidDataException("Agreed parenthood proposal ignores prior close-relative kinship in checkpoint.");
                        if (expectedRefusals.TryGetValue(pairKey, out var activeRef) && pj.Request.Tick < activeRef.RetryAfterTick)
                            throw new InvalidDataException("Agreed proposal bypasses active refusal cooldown in checkpoint.");
                        string expectedExpId = pj.Request.ExpectancyId ?? UpbringingHelpers.MakeTaggedEventId("exp", pj.Request.EventId);
                        if (pj.Result.HouseholdId == null || pj.Result.ExpectancyId != expectedExpId ||
                            !ValidAnswer(pj.Result.Proposer, pj.Request.ProposerId, "yes", propPol) ||
                            !ValidAnswer(pj.Result.Partner, pj.Request.PartnerId, "yes", propPol) ||
                            pj.Result.DueTick != checked(pj.Request.Tick + propPol.GestationTicks) ||
                            pj.Result.RetryAfterTick != null || pj.Result.PriorRefusalEventId != null || pj.Result.IneligibleReason != null)
                            throw new InvalidDataException("Invalid agreed parenthood proposal in checkpoint.");
                        ModuleCatalog.CheckId(pj.Result.HouseholdId, "householdId");
                        ModuleCatalog.CheckId(pj.Result.ExpectancyId, "expectancyId");
                        if (!expectedAgreedByExpId.TryAdd(pj.Result.ExpectancyId, pj))
                            throw new InvalidDataException("Duplicate agreed expectancyId across proposal journal.");
                        expectedRefusals.Remove(pairKey);
                        break;
                    }
                    case "wait":
                    {
                        if (priorKinBook.AreCloseRelatives(pj.Request.ProposerId, pj.Request.PartnerId, out _))
                            throw new InvalidDataException("Wait parenthood proposal ignores prior close-relative kinship in checkpoint.");
                        if (expectedRefusals.TryGetValue(pairKey, out var activeRef) && pj.Request.Tick < activeRef.RetryAfterTick)
                            throw new InvalidDataException("Wait proposal bypasses active refusal cooldown in checkpoint.");
                        if (pj.Result.HouseholdId == null ||
                            pj.Result.Proposer == null || pj.Result.Partner == null ||
                            pj.Result.Proposer.Decision is not ("yes" or "wait") ||
                            pj.Result.Partner.Decision is not ("yes" or "wait") ||
                            !ValidAnswer(pj.Result.Proposer, pj.Request.ProposerId, pj.Result.Proposer.Decision, propPol) ||
                            !ValidAnswer(pj.Result.Partner, pj.Request.PartnerId, pj.Result.Partner.Decision, propPol) ||
                            (pj.Result.Proposer.Decision != "wait" && pj.Result.Partner.Decision != "wait") ||
                            pj.Result.ExpectancyId != null || pj.Result.DueTick != null ||
                            pj.Result.PriorRefusalEventId != null || pj.Result.IneligibleReason != null ||
                            pj.Result.RetryAfterTick != checked(pj.Request.Tick + propPol.RefusalCooldownTicks))
                            throw new InvalidDataException("Invalid wait parenthood proposal in checkpoint.");
                        ModuleCatalog.CheckId(pj.Result.HouseholdId, "householdId");
                        var (wA, wB) = pairKey.A == pj.Request.ProposerId
                            ? (pj.Result.Proposer.WaitCode, pj.Result.Partner.WaitCode)
                            : (pj.Result.Partner.WaitCode, pj.Result.Proposer.WaitCode);
                        expectedRefusals[pairKey] = new PairRefusalView(
                            pairKey.A, pairKey.B, pj.Request.EventId, pj.Request.Tick,
                            pj.Result.RetryAfterTick.Value, wA, wB, pj.PolicyEventId);
                        break;
                    }
                    case "cooldown":
                    {
                        if (priorKinBook.AreCloseRelatives(pj.Request.ProposerId, pj.Request.PartnerId, out _))
                            throw new InvalidDataException("Cooldown parenthood proposal ignores prior close-relative kinship in checkpoint.");
                        if (pj.Result.HouseholdId == null || pj.Result.Proposer != null || pj.Result.Partner != null ||
                            !expectedRefusals.TryGetValue(pairKey, out var activeRef) ||
                            pj.Request.Tick >= activeRef.RetryAfterTick ||
                            pj.Result.RetryAfterTick != activeRef.RetryAfterTick ||
                            pj.Result.PriorRefusalEventId != activeRef.LastEventId ||
                            pj.Result.IneligibleReason != "refusal_cooldown" ||
                            pj.Result.ExpectancyId != null || pj.Result.DueTick != null)
                            throw new InvalidDataException("Invalid cooldown parenthood proposal in checkpoint.");
                        ModuleCatalog.CheckId(pj.Result.HouseholdId, "householdId");
                        break;
                    }
                    case "ineligible":
                    {
                        if (pj.Result.Proposer != null || pj.Result.Partner != null ||
                            !ValidIneligibleReason(pj.Result.IneligibleReason) ||
                            (pj.Result.IneligibleReason == "not_same_household" ? pj.Result.HouseholdId != null : pj.Result.HouseholdId == null) ||
                            pj.Result.ExpectancyId != null || pj.Result.DueTick != null ||
                            pj.Result.RetryAfterTick != null || pj.Result.PriorRefusalEventId != null)
                            throw new InvalidDataException("Invalid ineligible parenthood proposal in checkpoint.");
                        if (pj.Result.IneligibleReason!.StartsWith("close_relatives:", StringComparison.Ordinal))
                        {
                            string claimedKind = pj.Result.IneligibleReason["close_relatives:".Length..];
                            if (!upToTickKinBook.HasCloseRelativeKind(pj.Request.ProposerId, pj.Request.PartnerId, claimedKind) ||
                                (priorKinBook.AreCloseRelatives(pj.Request.ProposerId, pj.Request.PartnerId, out string? priorKind) &&
                                 KinshipKindPriority(claimedKind) > KinshipKindPriority(priorKind)))
                                throw new InvalidDataException("Ineligible proposal close_relatives kind disagrees with kinship history in checkpoint.");
                        }
                        if (pj.Result.HouseholdId != null)
                            ModuleCatalog.CheckId(pj.Result.HouseholdId, "householdId");
                        break;
                    }
                    default:
                        throw new InvalidDataException("Unknown parenthood proposal outcome in checkpoint.");
                }

                book.RegisterEventId(pj.Request.EventId, "proposal");
                book.proposalsById.Add(pj.Request.EventId, pj);
                book.proposals.Add(pj);
                prevPropTick = pj.Request.Tick;
            }

            if (img.Expectancies.Length != expectedAgreedByExpId.Count)
                throw new InvalidDataException("Expectancy count disagrees with agreed parenthood proposals in checkpoint.");

            var activeExpectant = new HashSet<string>(StringComparer.Ordinal);
            var parentIntervals = new Dictionary<string, List<(long Start, long? End)>>(StringComparer.Ordinal);
            foreach (var exp in img.Expectancies)
            {
                if (exp == null || !ids.Known(exp.ParentA) || !ids.Known(exp.ParentB) || exp.ParentA == exp.ParentB ||
                    string.CompareOrdinal(exp.ParentA, exp.ParentB) >= 0 ||
                    exp.AgreedTick < 0 || exp.AgreedTick > img.Tick ||
                    exp.DueTick <= exp.AgreedTick ||
                    exp.Status is not ("pending" or "due" or "confirmed" or "cancelled"))
                    throw new InvalidDataException("Invalid upbringing expectancy in checkpoint.");
                ModuleCatalog.CheckId(exp.ExpectancyId, "expectancyId");
                ModuleCatalog.CheckId(exp.HouseholdId, "householdId");
                if (!book.IsValidPolicyAt(exp.PolicyEventId, exp.AgreedTick, out var polAt) ||
                    exp.DueTick != checked(exp.AgreedTick + polAt.GestationTicks))
                    throw new InvalidDataException("Expectancy dueTick disagrees with configured gestation timing.");
                if (!book.proposalsById.TryGetValue(exp.AgreementEventId, out var pj) ||
                    pj.Result.Outcome != "agreed" || pj.Result.ExpectancyId != exp.ExpectancyId ||
                    exp.PolicyEventId != pj.PolicyEventId ||
                    UpbringingHelpers.OrderedPair(pj.Request.ProposerId, pj.Request.PartnerId) != (exp.ParentA, exp.ParentB) ||
                    exp.AgreedTick != pj.Request.Tick || exp.HouseholdId != pj.Result.HouseholdId ||
                    exp.CarrierParentId != pj.Request.CarrierParentId)
                    throw new InvalidDataException("Expectancy disagrees with matching agreement proposal record.");
                if (exp.Status is "pending" or "due")
                {
                    if (exp.ChildActorId != null || exp.BirthEventId != null || exp.ConfirmedTick != null ||
                        exp.CancelledTick != null || exp.CancelReason != null)
                        throw new InvalidDataException("Pending or due expectancy carries birth or cancellation metadata.");
                    if (exp.Status == "pending" && exp.DueDetectedTick != null)
                        throw new InvalidDataException("Pending expectancy carries dueDetectedTick metadata.");
                    if (exp.Status == "due" && (exp.DueDetectedTick is not { } ddt || ddt < exp.DueTick || ddt > img.Tick))
                        throw new InvalidDataException("Due expectancy missing valid dueDetectedTick.");
                    if (!activeExpectant.Add(exp.ParentA) || !activeExpectant.Add(exp.ParentB))
                        throw new InvalidDataException("Actor holds overlapping active expectancies in checkpoint.");
                }
                else if (exp.Status == "confirmed")
                {
                    if (exp.ChildActorId == null || exp.BirthEventId == null || exp.ConfirmedTick is not { } ct ||
                        ct < exp.DueTick || ct > img.Tick || !ids.Known(exp.ChildActorId) ||
                        exp.CancelledTick != null || exp.CancelReason != null ||
                        (exp.DueDetectedTick is { } cd && (cd < exp.DueTick || cd > ct)) ||
                        !book.IsParentOf(exp.ParentA, exp.ChildActorId) || !book.IsParentOf(exp.ParentB, exp.ChildActorId))
                        throw new InvalidDataException("Confirmed expectancy missing valid child, kinship, or confirmation tick.");
                }
                else
                {
                    if (exp.ChildActorId != null || exp.BirthEventId != null || exp.ConfirmedTick != null ||
                        exp.CancelledTick is not { } xt || xt < exp.AgreedTick || xt > img.Tick ||
                        exp.CancelReason is not ("carrier_lost" or "parents_lost") ||
                        (exp.CancelReason == "carrier_lost" && exp.CarrierParentId == null) ||
                        (exp.DueDetectedTick is { } xdt && (xdt < exp.DueTick || xdt > xt)))
                        throw new InvalidDataException("Cancelled expectancy has invalid birth or cancellation metadata.");
                }
                long? closeTick = exp.ConfirmedTick ?? exp.CancelledTick;
                foreach (string parentId in new[] { exp.ParentA, exp.ParentB })
                {
                    if (!parentIntervals.TryGetValue(parentId, out var spans))
                        parentIntervals[parentId] = spans = [];
                    spans.Add((exp.AgreedTick, closeTick));
                }
                if (!book.expectancies.TryAdd(exp.ExpectancyId, exp))
                    throw new InvalidDataException("Duplicate expectancy ID in checkpoint.");
                book.expectancyOrder.Add(exp.ExpectancyId);
            }
            foreach (var spans in parentIntervals.Values)
            {
                spans.Sort((a, b) =>
                {
                    int cmp = a.Start.CompareTo(b.Start);
                    return cmp != 0 ? cmp : (a.End ?? long.MaxValue).CompareTo(b.End ?? long.MaxValue);
                });
                for (int i = 1; i < spans.Count; i++)
                {
                    long? prevEnd = spans[i - 1].End;
                    if (prevEnd == null || spans[i].Start < prevEnd.Value)
                        throw new InvalidDataException("Actor holds overlapping expectancies in checkpoint history.");
                }
            }

            if (img.Refusals.Length != expectedRefusals.Count)
                throw new InvalidDataException("Refusal list disagrees with replayed proposal history in checkpoint.");
            foreach (var r in img.Refusals)
            {
                if (r == null || !ids.Known(r.ActorA) || !ids.Known(r.ActorB) || string.CompareOrdinal(r.ActorA, r.ActorB) >= 0 ||
                    r.Tick < 0 || r.Tick > img.Tick ||
                    !book.IsValidPolicyAt(r.PolicyEventId, r.Tick, out var rPol) ||
                    r.RetryAfterTick != checked(r.Tick + rPol.RefusalCooldownTicks) ||
                    !book.proposalsById.TryGetValue(r.LastEventId, out var rProp) || rProp.Result.Outcome != "wait" ||
                    r.Tick != rProp.Request.Tick ||
                    UpbringingHelpers.OrderedPair(rProp.Request.ProposerId, rProp.Request.PartnerId) != (r.ActorA, r.ActorB) ||
                    !expectedRefusals.TryGetValue((r.ActorA, r.ActorB), out var expRef) || r != expRef)
                    throw new InvalidDataException("Invalid pair refusal record in checkpoint.");
                if (!book.refusals.TryAdd((r.ActorA, r.ActorB), r))
                    throw new InvalidDataException("Duplicate pair refusal in checkpoint.");
            }

            long prevBirthTick = -1;
            int minBirthPolicyIdx = 0;
            var confirmedExpIds = new HashSet<string>(StringComparer.Ordinal);
            var confirmedByChildId = new Dictionary<string, ConfirmBirthJournal>(StringComparer.Ordinal);
            foreach (var bj in img.BirthConfirmations)
            {
                if (bj?.Request == null || bj.Result == null || !bj.Result.Applied ||
                    bj.Request.Tick < prevBirthTick || bj.Request.Tick > img.Tick ||
                    bj.Request.EventId != bj.Result.EventId || bj.Request.ExpectancyId != bj.Result.ExpectancyId ||
                    bj.Request.ChildActorId != bj.Result.ChildActorId || bj.Request.GuardianId != bj.Result.GuardianId ||
                    bj.Result.ConfirmedTick != bj.Request.Tick ||
                    (bj.Request.HomeSite != null && bj.Request.HomeSite != bj.Result.HomeSite) ||
                    bj.Result.LifecycleEventId != (bj.Request.LifecycleEventId ?? UpbringingHelpers.MakeTaggedEventId("upbringing/birth", bj.Request.EventId)) ||
                    !book.expectancies.TryGetValue(bj.Request.ExpectancyId, out var exp) ||
                    exp.Status != "confirmed" || exp.ChildActorId != bj.Request.ChildActorId ||
                    exp.ConfirmedTick != bj.Request.Tick ||
                    exp.BirthEventId != bj.Result.LifecycleEventId || bj.Result.BirthAnchorTick != exp.DueTick ||
                    bj.Request.ChildActorId == bj.Request.GuardianId ||
                    bj.Request.ChildActorId == exp.ParentA || bj.Request.ChildActorId == exp.ParentB ||
                    !ids.Known(bj.Request.GuardianId) ||
                    !book.IsValidPolicyAt(bj.PolicyEventId, bj.Request.Tick, ref minBirthPolicyIdx, out var bPol) ||
                    bPol.Stages.FirstOrDefault(s => s.StageId == bj.Result.Stage) is not { CanWork: false } bStage ||
                    bStage.StageId == bPol.AdultStage ||
                    bj.Result.Stage != (bj.Request.Stage ?? bPol.Stages[0].StageId) ||
                    !confirmedExpIds.Add(bj.Request.ExpectancyId) ||
                    !confirmedByChildId.TryAdd(bj.Request.ChildActorId, bj))
                    throw new InvalidDataException("Inconsistent birth confirmation in checkpoint.");
                if (bj.Result.HomeSite != null) ModuleCatalog.CheckId(bj.Result.HomeSite, "homeSite");
                if (lifecycle == null || !lifecycle.TryGetEvent(bj.Result.LifecycleEventId, out var lcEv) ||
                    lcEv.Kind != "birth" || lcEv.ActorId != bj.Request.ChildActorId ||
                    lcEv.Tick != bj.Request.Tick || lcEv.Stage != bj.Result.Stage ||
                    lcEv.GuardianId != bj.Request.GuardianId || lcEv.HomeSite != bj.Result.HomeSite ||
                    lcEv.Reason != UpbringingHelpers.BirthLifecycleReason(bj.Request.ExpectancyId) ||
                    (lcEv.NeedsCare ?? true) != bStage.NeedsCare || lcEv.CanWork == true)
                    throw new InvalidDataException("Birth confirmation disagrees with lifecycle birth event.");
                if (!lifecycle.StatesDuringTick(bj.Request.GuardianId, bj.Request.Tick)
                    .Any(gs => gs.Status == "active" && !gs.NeedsCare && gs.CanWork))
                    throw new InvalidDataException("Birth guardian lacked active self-reliant status at birth tick.");
                foreach (string par in new[] { exp.ParentA, exp.ParentB })
                {
                    string autoKinId = UpbringingHelpers.MakeTaggedEventId("upbringing/kin", bj.Request.EventId, par);
                    if (!book.kinshipById.TryGetValue(autoKinId, out var autoKin) ||
                        autoKin.Kind != "parent_child" || autoKin.Tick != bj.Request.Tick ||
                        autoKin.ActorA != par || autoKin.ActorB != bj.Request.ChildActorId)
                        throw new InvalidDataException("Birth confirmation missing matching auto-registered parent-child kinship link.");
                }
                book.RegisterEventId(bj.Request.EventId, "confirmBirth");
                book.birthConfirmationsById.Add(bj.Request.EventId, bj);
                book.birthConfirmations.Add(bj);
                prevBirthTick = bj.Request.Tick;
            }
            if (img.Expectancies.Any(e => e.Status == "confirmed" && !confirmedExpIds.Contains(e.ExpectancyId)))
                throw new InvalidDataException("Confirmed expectancy missing birth confirmation record.");

            var savedChildrenMap = new Dictionary<string, ChildUpbringingView>(StringComparer.Ordinal);
            var rawChildIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cv in img.Children)
            {
                if (cv == null || !ids.Known(cv.ChildActorId) || cv.BirthAnchorTick < 0 || cv.BirthAnchorTick > img.Tick ||
                    !savedChildrenMap.TryAdd(cv.ChildActorId, cv))
                    throw new InvalidDataException("Invalid or duplicate child upbringing record in checkpoint.");
                if (cv.ExpectancyId != null)
                {
                    if (!confirmedByChildId.TryGetValue(cv.ChildActorId, out var cbj) ||
                        cbj.Request.ExpectancyId != cv.ExpectancyId ||
                        !book.expectancies.TryGetValue(cv.ExpectancyId, out var cExp) || cExp.Status != "confirmed" ||
                        cExp.ChildActorId != cv.ChildActorId || cv.BirthAnchorTick != cExp.DueTick ||
                        cv.ParentA != cExp.ParentA || cv.ParentB != cExp.ParentB ||
                        cv.HouseholdId != cExp.HouseholdId || cv.ConfirmedTick != cExp.ConfirmedTick)
                        throw new InvalidDataException("Child record disagrees with expectancy birth in checkpoint.");
                }
                else
                {
                    if (confirmedByChildId.ContainsKey(cv.ChildActorId) ||
                        cv.ParentA != null || cv.ParentB != null || cv.ConfirmedTick != null)
                        throw new InvalidDataException("Unlinked child record conflicts with birth confirmation state in checkpoint.");
                    if (cv.HouseholdId != null) ModuleCatalog.CheckId(cv.HouseholdId, "householdId");
                    long? lcAnchor = lifecycle!.BirthTickOf(cv.ChildActorId) ?? lifecycle.FirstEntryTickOf(cv.ChildActorId);
                    if (lcAnchor == null || cv.BirthAnchorTick != lcAnchor.Value)
                        throw new InvalidDataException("Child record birthAnchorTick disagrees with lifecycle history in checkpoint.");
                    rawChildIds.Add(cv.ChildActorId);
                }
                book.children[cv.ChildActorId] = new ChildUpbringingRecord(
                    cv.ChildActorId,
                    cv.ExpectancyId,
                    cv.ParentA,
                    cv.ParentB,
                    cv.HouseholdId,
                    cv.BirthAnchorTick,
                    cv.ConfirmedTick,
                    cv.ExpectancyId != null ? book.expectancies[cv.ExpectancyId].BirthEventId : null,
                    MaturedAtTick: null,
                    AdulthoodEventId: null,
                    LastPracticeTick: cv.ConfirmedTick ?? cv.BirthAnchorTick,
                    TotalPracticeSessions: 0,
                    PracticeByDomain: new(StringComparer.Ordinal),
                    SessionsByDomain: new(StringComparer.Ordinal),
                    CarriedSkills: null);
            }
            if (confirmedByChildId.Keys.Any(cid => !savedChildrenMap.ContainsKey(cid)))
                throw new InvalidDataException("Confirmed birth missing child upbringing record in checkpoint.");

            long prevPracTick = -1;
            int minPracPolicyIdx = 0;
            var maxPracticeTickByActor = new Dictionary<string, long>(StringComparer.Ordinal);
            var practiceTimeline = new Dictionary<(string ActorId, string Domain), List<(long Tick, int CumulativePoints)>>();
            var referencedRawChildren = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pj in img.Practices)
            {
                if (pj?.Request == null || pj.Request.Tick < prevPracTick || pj.Request.Tick > img.Tick ||
                    !book.IsValidPolicyAt(pj.PolicyEventId, pj.Request.Tick, ref minPracPolicyIdx, out var pracPol))
                    throw new InvalidDataException("Invalid or out-of-order childhood practice in checkpoint.");
                var statesAtTick = lifecycle!.StatesDuringTick(pj.Request.ActorId, pj.Request.Tick);
                bool validStage = statesAtTick.Any(st =>
                    st.Status == "active" && !st.CanWork &&
                    pracPol.Stages.FirstOrDefault(sp => sp.StageId == st.Stage) is { } spec &&
                    spec.AllowedIntentKinds != null &&
                    spec.AllowedIntentKinds.Contains(pj.Request.Kind, StringComparer.Ordinal));
                if (!validStage)
                    throw new InvalidDataException("Childhood practice violates actor lifecycle or stage rules in checkpoint.");
                if (!book.RecordChildhoodPractice(pj.Request, ctx, restore: true, policyEventId: pj.PolicyEventId))
                    throw new InvalidDataException("Duplicate childhood practice in checkpoint.");
                if (pj.Request.SkillDomain != null)
                {
                    var pKey = (pj.Request.ActorId, pj.Request.SkillDomain);
                    if (!practiceTimeline.TryGetValue(pKey, out var pHist))
                        practiceTimeline[pKey] = pHist = new();
                    pHist.Add((pj.Request.Tick, book.children[pj.Request.ActorId].PracticeByDomain[pj.Request.SkillDomain]));
                }
                maxPracticeTickByActor[pj.Request.ActorId] = pj.Request.Tick;
                referencedRawChildren.Add(pj.Request.ActorId);
                prevPracTick = pj.Request.Tick;
            }

            var startingByEventId = (skillsImage?.Events ?? [])
                .Where(e => e?.StartingSkill != null)
                .Select(e => e.StartingSkill!)
                .ToDictionary(s => s.EventId, StringComparer.Ordinal);

            long prevAdultTick = -1;
            int minAdultPolicyIdx = 0;
            foreach (var aj in img.AdulthoodConfirmations)
            {
                if (aj?.Request == null || aj.Result == null || !aj.Result.Applied ||
                    aj.Request.Tick < prevAdultTick || aj.Request.Tick > img.Tick ||
                    aj.Request.EventId != aj.Result.EventId || aj.Request.ActorId != aj.Result.ActorId ||
                    aj.Result.ConfirmedTick != aj.Request.Tick ||
                    aj.Result.LifecycleEventId != (aj.Request.LifecycleEventId ?? UpbringingHelpers.MakeTaggedEventId("upbringing/adult", aj.Request.EventId)) ||
                    !ids.Known(aj.Request.ActorId) ||
                    !book.IsValidPolicyAt(aj.PolicyEventId, aj.Request.Tick, ref minAdultPolicyIdx, out var polAt) ||
                    aj.Result.Stage != polAt.AdultStage ||
                    aj.Result.CarriedSkills == null)
                    throw new InvalidDataException("Invalid adulthood confirmation in checkpoint.");
                if (aj.Request.HomeSite != null) ModuleCatalog.CheckId(aj.Request.HomeSite, "homeSite");
                if (!book.children.TryGetValue(aj.Request.ActorId, out var cRec))
                    throw new InvalidDataException("Adulthood confirmation missing child record.");
                if (cRec.MaturedAtTick != null)
                    throw new InvalidDataException("Duplicate adulthood confirmation for actor in checkpoint.");
                if (aj.Result.BirthAnchorTick != cRec.BirthAnchorTick ||
                    aj.Request.Tick - cRec.BirthAnchorTick < polAt.Stages[^1].StartAfterTicks)
                    throw new InvalidDataException("Adulthood confirmation precedes configured maturity age in checkpoint.");
                if (maxPracticeTickByActor.TryGetValue(aj.Request.ActorId, out long lastPracTick) && lastPracTick > aj.Request.Tick)
                    throw new InvalidDataException("Childhood practice postdates adulthood confirmation in checkpoint.");

                var expectedPlan = new List<(string Domain, int PracticePoints, int CarriedLevel)>();
                if (polAt.PracticeCarryBps > 0 && polAt.MaxCarriedSkillLevel > 0)
                {
                    foreach (var (dom, pts) in cRec.PracticeByDomain.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    {
                        int carried = Math.Min(polAt.MaxCarriedSkillLevel, (int)((long)pts * polAt.PracticeCarryBps / 10_000L));
                        if (carried > 0) expectedPlan.Add((dom, pts, carried));
                    }
                }
                if (aj.Result.CarriedSkills.Length != expectedPlan.Count)
                    throw new InvalidDataException("Tampered carried skill count on adulthood confirmation in checkpoint.");
                for (int i = 0; i < expectedPlan.Count; i++)
                {
                    var cs = aj.Result.CarriedSkills[i];
                    var exp = expectedPlan[i];
                    if (cs == null || cs.SkillDomain != exp.Domain || cs.PracticePoints != exp.PracticePoints ||
                        cs.CarriedLevel != exp.CarriedLevel)
                        throw new InvalidDataException("Tampered carried skill values on adulthood confirmation in checkpoint.");
                    if (!aj.Request.ApplyToSkills && cs.AppliedToSkills)
                        throw new InvalidDataException("Carried skill claims application despite applyToSkills=false.");
                    string carryEvId = UpbringingHelpers.MakeTaggedEventId("upbringing/carry", aj.Request.EventId, cs.SkillDomain);
                    if (cs.AppliedToSkills)
                    {
                        if (skillsImage == null ||
                            !startingByEventId.TryGetValue(carryEvId, out var ss) ||
                            ss.Tick != aj.Request.Tick || ss.ActorId != aj.Request.ActorId ||
                            ss.SkillDomain != cs.SkillDomain || ss.Level != cs.CarriedLevel ||
                            ss.Source != "upbringing:childhood_practice")
                            throw new InvalidDataException("Applied carried skill disagrees with skills checkpoint.");
                    }
                    else if (aj.Request.ApplyToSkills && skillsImage != null &&
                             startingByEventId.TryGetValue(carryEvId, out var existingSs) &&
                             existingSs.ActorId == aj.Request.ActorId &&
                             existingSs.SkillDomain == cs.SkillDomain &&
                             existingSs.Source == "upbringing:childhood_practice")
                    {
                        throw new InvalidDataException("Adulthood confirmation hides applied starting skill present in skills checkpoint.");
                    }
                }

                if (lifecycle == null || !lifecycle.TryGetEvent(aj.Result.LifecycleEventId, out var lcEv) ||
                    lcEv.Kind != "stage" || lcEv.ActorId != aj.Request.ActorId ||
                    lcEv.Tick != aj.Request.Tick || lcEv.Stage != polAt.AdultStage ||
                    lcEv.HomeSite != aj.Request.HomeSite ||
                    lcEv.Reason != "upbringing:adulthood" || lcEv.NeedsCare != false || lcEv.CanWork != true)
                    throw new InvalidDataException("Adulthood confirmation disagrees with lifecycle event.");

                book.RegisterEventId(aj.Request.EventId, "confirmAdulthood");
                book.adulthoodConfirmationsById.Add(aj.Request.EventId, aj);
                book.adulthoodConfirmations.Add(aj);
                book.children[aj.Request.ActorId] = cRec with
                {
                    MaturedAtTick = aj.Request.Tick,
                    AdulthoodEventId = aj.Result.LifecycleEventId,
                    CarriedSkills = aj.Result.CarriedSkills
                };
                referencedRawChildren.Add(aj.Request.ActorId);
                prevAdultTick = aj.Request.Tick;
            }

            if (rawChildIds.Any(cid => !referencedRawChildren.Contains(cid)))
                throw new InvalidDataException("Unreferenced raw-lifecycle child record in checkpoint.");

            if (book.children.Count != savedChildrenMap.Count)
                throw new InvalidDataException("Tampered child upbringing count in checkpoint.");
            foreach (var (cid, saved) in savedChildrenMap)
            {
                var replayed = book.children[cid];
                if (replayed.TotalPracticeSessions != saved.TotalPracticeSessions ||
                    replayed.MaturedAtTick != saved.MaturedAtTick)
                    throw new InvalidDataException($"Tampered child upbringing totals or maturity for '{cid}'.");
                var replayedDomains = replayed.PracticeByDomain.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => new ChildPracticeTotalsView(kv.Key, kv.Value, replayed.SessionsByDomain.GetValueOrDefault(kv.Key)))
                    .ToArray();
                if (!replayedDomains.SequenceEqual(saved.PracticeByDomain ?? []))
                    throw new InvalidDataException($"Tampered childhood practice domain breakdown for '{cid}'.");
                if (!UpbringingHelpers.SeqEqual(replayed.CarriedSkills, saved.CarriedSkills))
                    throw new InvalidDataException($"Tampered carried skills summary for '{cid}'.");
            }

            long prevWorkTick = -1;
            int minWorkPolicyIdx = 0;
            var earliestMasteryTick = new Dictionary<(string ActorId, string Domain), long>();
            void RecordEarliestMastery(string actorId, string domain, long tick)
            {
                var key = (actorId, domain);
                if (!earliestMasteryTick.TryGetValue(key, out long prev) || tick < prev)
                    earliestMasteryTick[key] = tick;
            }
            if (skillsImage != null)
            {
                var contracts = new Dictionary<string, (string MasterId, string ApprenticeId, string Domain)>(StringComparer.Ordinal);
                var stageDomains = new Dictionary<(string ProjectId, string StageId), string>();
                foreach (var skEv in skillsImage.Events ?? [])
                {
                    if (skEv == null) continue;
                    if (skEv.StartApprentice is { } sa)
                        contracts[sa.ContractId] = (sa.MasterId, sa.ApprenticeId, sa.SkillDomain);
                    else if (skEv.ManageApprentice is { Kind: "reassign", NewMasterId: not null } ma &&
                             contracts.TryGetValue(ma.ContractId, out var cRe))
                        contracts[ma.ContractId] = cRe with { MasterId = ma.NewMasterId };
                    else if (skEv.ApprenticeShift is { } sh && contracts.TryGetValue(sh.ContractId, out var cSh))
                    {
                        RecordEarliestMastery(cSh.MasterId, cSh.Domain, sh.Tick);
                        RecordEarliestMastery(cSh.ApprenticeId, cSh.Domain, sh.Tick);
                    }
                    else if (skEv.CreateProject is { } cp)
                    {
                        foreach (var st in cp.Stages ?? [])
                            if (st != null) stageDomains[(cp.ProjectId, st.StageId)] = st.SkillDomain;
                    }
                    else if (skEv.CompleteStage is { } cs &&
                             stageDomains.TryGetValue((cs.ProjectId, cs.StageId), out string? stageDom))
                        RecordEarliestMastery(cs.ActorId, stageDom, cs.Tick);
                    else if (skEv.StartingSkill is { } ss)
                        RecordEarliestMastery(ss.ActorId, ss.SkillDomain, ss.Tick);
                    else if (skEv.Gain is { } g)
                        RecordEarliestMastery(g.ActorId, g.SkillDomain, g.Tick);
                }
                foreach (var sb in skillsImage.Skills ?? [])
                {
                    if (sb == null) continue;
                    if (sb.StartingLevel != null && sb.StartingTick is long stTick)
                        RecordEarliestMastery(sb.ActorId, sb.SkillDomain, stTick);
                    if (sb.Completions > 0 && !earliestMasteryTick.ContainsKey((sb.ActorId, sb.SkillDomain)))
                        RecordEarliestMastery(sb.ActorId, sb.SkillDomain, 0);
                }
            }
            var lastWorkPracticeSeen = new Dictionary<(string ActorId, string Domain), int>();
            bool CheckAndRecordWorkPracticePoints(string actorId, string domain, long atTick, int actualPoints)
            {
                if (actualPoints < lastWorkPracticeSeen.GetValueOrDefault((actorId, domain)))
                    return false;
                bool ok;
                if (!practiceTimeline.TryGetValue((actorId, domain), out var pHist))
                {
                    ok = actualPoints == 0;
                }
                else
                {
                    int before = 0;
                    bool matchedSameTick = false;
                    foreach (var (pTick, cumPts) in pHist)
                    {
                        if (pTick < atTick) before = cumPts;
                        else if (pTick == atTick && cumPts == actualPoints) matchedSameTick = true;
                        else if (pTick > atTick) break;
                    }
                    ok = actualPoints == before || matchedSameTick;
                }
                if (ok) lastWorkPracticeSeen[(actorId, domain)] = actualPoints;
                return ok;
            }

            foreach (var wj in img.WorkChoices)
            {
                if (wj?.Request == null || wj.Result == null || !wj.Request.RecordChoice || wj.Request.EventId == null ||
                    wj.Request.Tick < prevWorkTick || wj.Request.Tick > img.Tick ||
                    !ids.Known(wj.Request.ActorId) ||
                    wj.Request.DeclineThreshold is < 0 or > 1000 ||
                    wj.Request.Candidates == null || wj.Request.Candidates.Length is < 1 or > MaxCandidates ||
                    wj.Result.Ranked == null || wj.Result.Ranked.Length != wj.Request.Candidates.Length ||
                    wj.Request.ActorId != wj.Result.ActorId || wj.Request.Tick != wj.Result.Tick ||
                    !book.IsValidPolicyAt(wj.PolicyEventId, wj.Request.Tick, ref minWorkPolicyIdx, out var wPol))
                    throw new InvalidDataException("Invalid adult work choice journal in checkpoint.");
                if (!lifecycle!.StatesDuringTick(wj.Request.ActorId, wj.Request.Tick)
                    .Any(st => st.Status == "active" && st.CanWork && st.Stage == wPol.AdultStage))
                    throw new InvalidDataException("Adult work choice recorded for non-adult or non-working actor in checkpoint.");
                ModuleCatalog.CheckId(wj.Request.EventId, "eventId");
                var reqByTrade = new Dictionary<string, WorkCandidate>(StringComparer.Ordinal);
                foreach (var cand in wj.Request.Candidates)
                {
                    if (cand == null || cand.SettlementDeficit is < 0 or > 1000 || cand.MinSkillLevel is < 0 or > 1000)
                        throw new InvalidDataException("Invalid work candidate in checkpoint.");
                    ModuleCatalog.CheckId(cand.TradeId, "tradeId");
                    ModuleCatalog.CheckId(cand.SkillDomain, "skillDomain");
                    if (!reqByTrade.TryAdd(cand.TradeId, cand))
                        throw new InvalidDataException("Duplicate work candidate in checkpoint.");
                }
                var rankedTrades = new HashSet<string>(StringComparer.Ordinal);
                var domainValuesInChoice = new Dictionary<string, (int PracticePoints, int SkillLevel)>(StringComparer.Ordinal);
                foreach (var rs in wj.Result.Ranked)
                {
                    if (rs == null || !rankedTrades.Add(rs.TradeId) || !reqByTrade.TryGetValue(rs.TradeId, out var cand) ||
                        rs.SkillDomain != cand.SkillDomain ||
                        rs.SettlementLackScore != cand.SettlementDeficit ||
                        rs.Score is < 0 or > 1000 || rs.LearnedScore is < 0 or > 1000 ||
                        rs.LikingScore is < 0 or > 1000 || rs.PracticePoints is < 0 or > 1000 ||
                        rs.CurrentSkillLevel is < 0 or > 1000)
                        throw new InvalidDataException("Work choice ranking disagrees with candidates in checkpoint.");
                    if (!domainValuesInChoice.TryGetValue(rs.SkillDomain, out var firstDomVals))
                        domainValuesInChoice[rs.SkillDomain] = (rs.PracticePoints, rs.CurrentSkillLevel);
                    else if (firstDomVals.PracticePoints != rs.PracticePoints || firstDomVals.SkillLevel != rs.CurrentSkillLevel)
                        throw new InvalidDataException("Inconsistent work choice skill or practice values for shared domain in checkpoint.");
                    if (!CheckAndRecordWorkPracticePoints(wj.Request.ActorId, rs.SkillDomain, wj.Request.Tick, rs.PracticePoints))
                        throw new InvalidDataException("Work choice practicePoints disagrees with childhood practice history in checkpoint.");
                    bool hasMasteryAtTick = earliestMasteryTick.TryGetValue((wj.Request.ActorId, rs.SkillDomain), out long firstMasteryTick) &&
                                            firstMasteryTick <= wj.Request.Tick;
                    if (!hasMasteryAtTick)
                    {
                        var wcRec = book.children.GetValueOrDefault(wj.Request.ActorId);
                        int carried = wcRec?.CarriedSkills?.FirstOrDefault(cs => cs.SkillDomain == rs.SkillDomain)?.CarriedLevel ?? 0;
                        bool skillOk = wcRec?.MaturedAtTick is long matTick
                            ? (wj.Request.Tick < matTick ? rs.CurrentSkillLevel == 0
                               : wj.Request.Tick > matTick ? rs.CurrentSkillLevel == carried
                               : (rs.CurrentSkillLevel == 0 || rs.CurrentSkillLevel == carried))
                            : rs.CurrentSkillLevel == 0;
                        if (!skillOk)
                            throw new InvalidDataException("Work choice currentSkillLevel disagrees with carried skill state in checkpoint.");
                    }
                    int expectedLearned = Math.Clamp(Math.Max(rs.PracticePoints, rs.CurrentSkillLevel), 0, 1000);
                    int expectedScore = (int)((
                        (long)rs.LearnedScore * wPol.LearnedWeightBps +
                        (long)rs.LikingScore * wPol.LikingWeightBps +
                        (long)rs.SettlementLackScore * wPol.SettlementLackWeightBps) / 10_000L);
                    bool expElig = rs.CurrentSkillLevel >= cand.MinSkillLevel;
                    if (rs.LearnedScore != expectedLearned ||
                        rs.Score != expectedScore || rs.Eligible != expElig ||
                        rs.IneligibleReason != (expElig ? null : "min_skill_unmet"))
                        throw new InvalidDataException("Tampered work choice candidate score or eligibility in checkpoint.");
                }
                for (int i = 1; i < wj.Result.Ranked.Length; i++)
                {
                    var prevR = wj.Result.Ranked[i - 1];
                    var curR = wj.Result.Ranked[i];
                    int ord = curR.Eligible.CompareTo(prevR.Eligible);
                    if (ord == 0) ord = curR.Score.CompareTo(prevR.Score);
                    if (ord == 0) ord = curR.LearnedScore.CompareTo(prevR.LearnedScore);
                    if (ord == 0) ord = StringComparer.Ordinal.Compare(prevR.TradeId, curR.TradeId);
                    if (ord > 0)
                        throw new InvalidDataException("Work choice ranking sort order tampered in checkpoint.");
                }
                var topR = wj.Result.Ranked[0];
                int threshold = wj.Request.DeclineThreshold ?? wPol.DefaultDeclineThreshold;
                bool expDeclined = !topR.Eligible || topR.Score < threshold;
                string? expReason = !topR.Eligible ? "min_skill_unmet" : topR.Score < threshold ? "below_threshold" : null;
                string? expTrade = expDeclined ? null : topR.TradeId;
                if (wj.Result.Declined != expDeclined || wj.Result.DeclineReason != expReason || wj.Result.ChosenTradeId != expTrade)
                    throw new InvalidDataException("Inconsistent work choice outcome in checkpoint.");
                book.RegisterEventId(wj.Request.EventId, "workChoice");
                book.workChoicesById.Add(wj.Request.EventId, wj);
                book.workChoices.Add(wj);
                prevWorkTick = wj.Request.Tick;
            }

            long prevAdvTick = -1;
            int minAdvPolicyIdx = 0;
            var cancelledSeen = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var av in img.Advances)
            {
                if (av?.Request == null || av.Result == null || !av.Result.Applied ||
                    av.Request.Tick < prevAdvTick || av.Request.Tick > img.Tick ||
                    av.Request.Tick != av.Result.Tick ||
                    !book.IsValidPolicyAt(av.PolicyEventId, av.Request.Tick, ref minAdvPolicyIdx, out var advPol) ||
                    av.Result.DueBirths == null || av.Result.DueBirths.Contains(null!) ||
                    av.Result.StageTransitions == null || av.Result.StageTransitions.Contains(null!) ||
                    av.Result.CareGaps == null || av.Result.CareGaps.Contains(null!) ||
                    av.Result.CancelledExpectancyIds == null || av.Result.CancelledExpectancyIds.Contains(null!))
                    throw new InvalidDataException("Invalid upbringing advance journal in checkpoint.");
                ModuleCatalog.CheckId(av.Request.EventId, "eventId");

                var seenDue = new HashSet<string>(StringComparer.Ordinal);
                foreach (var db in av.Result.DueBirths)
                {
                    ModuleCatalog.CheckId(db.ExpectancyId, "expectancyId");
                    ModuleCatalog.CheckId(db.HouseholdId, "householdId");
                    if (!seenDue.Add(db.ExpectancyId) ||
                        !book.expectancies.TryGetValue(db.ExpectancyId, out var dbExp) ||
                        db.HouseholdId != dbExp.HouseholdId || db.ParentA != dbExp.ParentA || db.ParentB != dbExp.ParentB ||
                        db.AgreedTick != dbExp.AgreedTick || db.DueTick != dbExp.DueTick ||
                        db.CarrierParentId != dbExp.CarrierParentId || db.DueTick > av.Request.Tick ||
                        dbExp.DueDetectedTick is not { } ddt || ddt > av.Request.Tick ||
                        (dbExp.ConfirmedTick != null && dbExp.ConfirmedTick.Value < av.Request.Tick) ||
                        (dbExp.CancelledTick != null && (dbExp.CancelledTick.Value < av.Request.Tick ||
                            cancelledSeen.ContainsKey(db.ExpectancyId) ||
                            av.Result.CancelledExpectancyIds.Contains(db.ExpectancyId, StringComparer.Ordinal))))
                        throw new InvalidDataException("Invalid due birth notice in advance journal.");
                }

                var seenStages = new HashSet<(string ChildActorId, string TargetStage)>();
                foreach (var st in av.Result.StageTransitions)
                {
                    ModuleCatalog.CheckId(st.ChildActorId, "childActorId");
                    ModuleCatalog.CheckId(st.CurrentStage, "currentStage");
                    ModuleCatalog.CheckId(st.TargetStage, "targetStage");
                    if (!ids.Known(st.ChildActorId) || !seenStages.Add((st.ChildActorId, st.TargetStage)) ||
                        st.CurrentStage == st.TargetStage || (st.NeedsCare && st.CanWork) ||
                        st.DueTick < 0 || st.DueTick > av.Request.Tick ||
                        advPol.Stages.FirstOrDefault(sp => sp.StageId == st.TargetStage) is not { } spec ||
                        spec.NeedsCare != st.NeedsCare || spec.CanWork != st.CanWork)
                        throw new InvalidDataException("Invalid stage transition notice in advance journal.");
                }

                var seenCare = new HashSet<string>(StringComparer.Ordinal);
                foreach (var cg in av.Result.CareGaps)
                {
                    ModuleCatalog.CheckId(cg.DependentId, "dependentId");
                    if (cg.HomeSite != null) ModuleCatalog.CheckId(cg.HomeSite, "homeSite");
                    if (!ids.Known(cg.DependentId) || !seenCare.Add(cg.DependentId) ||
                        cg.Status is not ("reassign_recommended" or "uncovered") ||
                        cg.CandidateGuardianIds == null || cg.CandidateGuardianIds.Contains(null!))
                        throw new InvalidDataException("Invalid care gap notice in advance journal.");
                    var seenCands = new HashSet<string>(StringComparer.Ordinal);
                    foreach (string cid in cg.CandidateGuardianIds)
                    {
                        ModuleCatalog.CheckId(cid, "candidateGuardianId");
                        if (cid == cg.DependentId || !ids.Known(cid) || !seenCands.Add(cid))
                            throw new InvalidDataException("Invalid care gap guardian candidate in advance journal.");
                    }
                    if (cg.Status == "reassign_recommended"
                        ? (cg.CandidateGuardianIds.Length == 0 || cg.RecommendedGuardianId != cg.CandidateGuardianIds[0])
                        : (cg.CandidateGuardianIds.Length != 0 || cg.RecommendedGuardianId != null))
                        throw new InvalidDataException("Care gap recommendation disagrees with candidates in advance journal.");
                }

                var seenCancelInAv = new HashSet<string>(StringComparer.Ordinal);
                foreach (string cid in av.Result.CancelledExpectancyIds)
                {
                    ModuleCatalog.CheckId(cid, "cancelledExpectancyId");
                    if (!seenCancelInAv.Add(cid) ||
                        !book.expectancies.TryGetValue(cid, out var cExp) ||
                        cExp.Status != "cancelled" || cExp.CancelledTick != av.Request.Tick ||
                        !cancelledSeen.TryAdd(cid, av.Request.Tick))
                        throw new InvalidDataException("Invalid cancelled expectancy notice in advance journal.");
                }

                book.RegisterEventId(av.Request.EventId, "advance");
                book.advancesById.Add(av.Request.EventId, av);
                book.advances.Add(av);
                prevAdvTick = av.Request.Tick;
            }
            if (cancelledSeen.Count != book.expectancies.Values.Count(e => e.Status == "cancelled"))
                throw new InvalidDataException("Cancelled expectancies disagree with advance journal in checkpoint.");

            book.Tick = img.Tick;
            return book;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("Inconsistent upbringing history in checkpoint.", ex);
        }
    }
}
