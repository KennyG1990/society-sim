using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SocietySim.Hosting;

public sealed record SkillGainRequest(
    string EventId,
    long Tick,
    string ActorId,
    string SkillDomain,
    string SourceKind,
    string ReceiptId,
    int BaseGain = 25);

public sealed record SkillQuery(string? ActorId = null, string? SkillDomain = null, long? AsOfTick = null);

public sealed record SkillRustPolicyRequest(
    string EventId,
    long Tick,
    string? SkillDomain = null,
    int GraceTicks = 10,
    int TicksPerDecay = 4,
    string FloorMode = "none",
    int FloorLevel = 0,
    int[]? Milestones = null);

public sealed record SkillRustPolicyView(
    int GraceTicks,
    int TicksPerDecay,
    string FloorMode,
    int FloorLevel,
    long UpdatedTick)
{
    public string? SkillDomain { get; init; }
    public int[]? Milestones { get; init; }
}

public sealed record SkillTalentRequest(
    string EventId,
    long Tick,
    string ActorId,
    string SkillDomain,
    int TalentBps,
    string? Source = null);

public sealed record StartingSkillRequest(
    string EventId,
    long Tick,
    string ActorId,
    string SkillDomain,
    int Level,
    string Source);

public sealed record ActorSkillView(
    string ActorId,
    string SkillDomain,
    int Level,
    string Tier,
    int EfficiencyBps,
    long LastPracticeTick,
    int Completions)
{
    public int? TalentBps { get; init; }
    public string? TalentSource { get; init; }
    public int? StartingLevel { get; init; }
    public string? StartingSource { get; init; }
    public int? PeakLevel { get; init; }
    public int? FloorLevel { get; init; }
}

public sealed record SkillStatusView(long Tick, ActorSkillView[] Skills)
{
    public SkillRustPolicyView[]? RustPolicies { get; init; }
}

public sealed record ApprenticeshipStartRequest(
    string EventId,
    long Tick,
    string ContractId,
    string MasterId,
    string ApprenticeId,
    string SkillDomain,
    string Site,
    int TargetShifts,
    long TuitionPerShift = 0,
    long StipendPerShift = 0,
    int MinMasterLevel = 0,
    string? ToolLotId = null);

public sealed record ApprenticeshipShiftRequest(
    string EventId,
    long Tick,
    string ContractId,
    string Site,
    int BaseGain = 20);

public sealed record ApprenticeshipManageRequest(
    string EventId,
    long Tick,
    string ContractId,
    string Kind,
    string? NewMasterId = null,
    string? ToolRecipientId = null);

public sealed record ApprenticeshipQuery(string? ContractId = null, string? ActorId = null, string? Status = null);

public sealed record ApprenticeshipView(
    string ContractId,
    string MasterId,
    string ApprenticeId,
    string SkillDomain,
    string Site,
    int TargetShifts,
    int CompletedShifts,
    long TuitionPerShift,
    long StipendPerShift,
    int MinMasterLevel,
    string? ToolLotId,
    string Status,
    long CreatedTick,
    long? UpdatedTick);

public sealed record ApprenticeshipStatusView(long Tick, ApprenticeshipView[] Contracts);

public sealed record CrewMaterialRequirement(string Good, int RequiredUnits);

public sealed record CrewStageSpec(
    string StageId,
    string SkillDomain,
    int MinSkillLevel,
    string Site,
    CrewMaterialRequirement[]? Materials = null,
    string[]? DependsOn = null);

public sealed record CrewProjectRequest(
    string EventId,
    long Tick,
    string ProjectId,
    string CoordinatorId,
    string Title,
    CrewStageSpec[] Stages);

public sealed record CrewAssignRequest(
    string EventId,
    long Tick,
    string ProjectId,
    string StageId,
    string ActorId,
    string AssignedBy);

public sealed record CrewPoolCommitRequest(
    string EventId,
    long Tick,
    string ProjectId,
    string StageId,
    string ContributorId,
    string LotId,
    string Good,
    int Units,
    string Site);

public sealed record CrewStageCompleteRequest(
    string EventId,
    long Tick,
    string ProjectId,
    string StageId,
    string ActorId,
    int BaseGain = 25);

public sealed record CrewProjectManageRequest(
    string EventId,
    long Tick,
    string ProjectId,
    string Kind,
    string? StageId = null,
    string? ActorId = null,
    string? CommitId = null,
    string? RecipientId = null,
    string? Reason = null);

public sealed record CrewProjectQuery(string? ProjectId = null, string? ActorId = null);

public sealed record CrewCommitView(
    string CommitId,
    string StageId,
    string ContributorId,
    string Good,
    int Units,
    string Site,
    long Tick,
    bool Consumed,
    bool Refunded);

public sealed record CrewMaterialProgressView(string Good, int RequiredUnits, int CommittedUnits);

public sealed record CrewStageView(
    string StageId,
    string SkillDomain,
    int MinSkillLevel,
    string Site,
    string Status,
    string? AssignedActor,
    string? BlockedBy,
    string? PausedReason,
    CrewMaterialProgressView[] Materials,
    string[] DependsOn,
    long? CompletedTick);

public sealed record CrewProjectView(
    string ProjectId,
    string CoordinatorId,
    string Title,
    string Status,
    long CreatedTick,
    long? CompletedTick,
    CrewStageView[] Stages,
    CrewCommitView[] Commits);

public sealed record CrewProjectStatusView(long Tick, CrewProjectView[] Projects);

internal sealed record SkillBounds(
    string ActorId,
    string SkillDomain,
    int Level,
    long LastPracticeTick,
    int Completions)
{
    public int? TalentBps { get; init; }
    public string? TalentSource { get; init; }
    public int? StartingLevel { get; init; }
    public string? StartingSource { get; init; }
    public long? StartingTick { get; init; }
    public int? PeakLevel { get; init; }
}

internal sealed record SkillsJournalEntry(
    SkillGainRequest? Gain = null,
    ApprenticeshipStartRequest? StartApprentice = null,
    ApprenticeshipShiftRequest? ApprenticeShift = null,
    ApprenticeshipManageRequest? ManageApprentice = null,
    CrewProjectRequest? CreateProject = null,
    CrewAssignRequest? AssignCrew = null,
    CrewPoolCommitRequest? CommitPool = null,
    CrewStageCompleteRequest? CompleteStage = null,
    CrewProjectManageRequest? ManageProject = null,
    int? SocialCount = null,
    int? LifecycleCount = null,
    SkillRustPolicyRequest? RustPolicy = null,
    SkillTalentRequest? Talent = null,
    StartingSkillRequest? StartingSkill = null);

internal sealed record SkillsImage(
    SkillsJournalEntry[] Events,
    SkillBounds[] Skills,
    Dictionary<string, int>? RetiredCounts = null,
    SkillRustPolicyView[]? RustPolicies = null);

internal sealed class SkillsBook
{
    private const long MaxTick = 1_000_000_000_000;
    private const int MinTalentBps = 1_000;
    private const int DefaultTalentBps = 10_000;
    private const int MaxTalentBps = 30_000;
    private const int MaxRustPolicyEvents = 1024;
    private const int MaxTalentUpdatesPerSkill = 256;
    private static readonly Limit RustPolicyLimit = new("skillRustPolicies", MaxRustPolicyEvents);
    private static readonly Limit TalentLimit = new("skillTalentUpdates", MaxTalentUpdatesPerSkill, "actor");
    internal LimitUse[] Limits()
    {
        var most = skills.Values.OrderByDescending(s => s.TalentHistory.Count).ThenBy(s => s.ActorId, StringComparer.Ordinal)
            .ThenBy(s => s.SkillDomain, StringComparer.Ordinal).FirstOrDefault();
        return [RustPolicyLimit.Use(rustPolicyEventCount), TalentLimit.Use(most?.TalentHistory.Count ?? 0, most?.ActorId) with { OwnerPart = most?.SkillDomain }];
    }

    private sealed record RustPolicyEntry(
        long Tick,
        int GraceTicks,
        int TicksPerDecay,
        string FloorMode,
        int FloorLevel,
        int[]? Milestones);

    private static readonly RustPolicyEntry DefaultPolicy = new(0, 10, 4, "none", 0, null);

    private sealed record SkillGainDelta(long Tick, int BaseGain, bool TierScaled, int TalentBps);

    private sealed class SkillState(string actorId, string domain)
    {
        public string ActorId { get; } = actorId;
        public string SkillDomain { get; } = domain;
        public int Level { get; set; }
        public int PeakLevel { get; set; }
        public long LastPracticeTick { get; set; }
        public int Completions { get; set; }
        public int? StartingLevel { get; set; }
        public string? StartingSource { get; set; }
        public long? StartingTick { get; set; }
        public int CurrentTalentBps { get; set; } = DefaultTalentBps;
        public string? CurrentTalentSource { get; set; }
        public List<(long Tick, int TalentBps, string? Source)> TalentHistory { get; } = [];
        public List<SkillGainDelta> History { get; } = [];
    }

    private sealed class ContractState(ApprenticeshipStartRequest start)
    {
        public string ContractId { get; } = start.ContractId;
        public string MasterId { get; set; } = start.MasterId;
        public string ApprenticeId { get; } = start.ApprenticeId;
        public string SkillDomain { get; } = start.SkillDomain;
        public string Site { get; } = start.Site;
        public int TargetShifts { get; } = start.TargetShifts;
        public int CompletedShifts { get; set; }
        public long TuitionPerShift { get; } = start.TuitionPerShift;
        public long StipendPerShift { get; } = start.StipendPerShift;
        public int MinMasterLevel { get; } = start.MinMasterLevel;
        public string? ToolLotId { get; set; } = start.ToolLotId;
        public string Status { get; set; } = "active";
        public long CreatedTick { get; } = start.Tick;
        public long? UpdatedTick { get; set; }

        public ApprenticeshipView View() => new(
            ContractId, MasterId, ApprenticeId, SkillDomain, Site, TargetShifts, CompletedShifts,
            TuitionPerShift, StipendPerShift, MinMasterLevel, ToolLotId, Status, CreatedTick, UpdatedTick);
    }

    private sealed class CommitState(CrewPoolCommitRequest req)
    {
        public string CommitId { get; } = req.EventId;
        public string StageId { get; } = req.StageId;
        public string ContributorId { get; } = req.ContributorId;
        public string Good { get; } = req.Good;
        public int Units { get; } = req.Units;
        public string Site { get; } = req.Site;
        public long Tick { get; } = req.Tick;
        public bool Consumed { get; set; }
        public bool Refunded { get; set; }

        public CrewCommitView View() => new(CommitId, StageId, ContributorId, Good, Units, Site, Tick, Consumed, Refunded);
    }

    private sealed class StageState
    {
        public required string StageId { get; init; }
        public required string SkillDomain { get; init; }
        public required int MinSkillLevel { get; init; }
        public required string Site { get; init; }
        public required CrewMaterialRequirement[] Materials { get; init; }
        public required string[] DependsOn { get; init; }
        public string Status { get; set; } = "open";
        public string? AssignedActor { get; set; }
        public string? PausedReason { get; set; }
        public long? CompletedTick { get; set; }
        public List<CommitState> Commits { get; } = [];
        public Dictionary<string, int> CommittedByGood { get; } = new(StringComparer.Ordinal);
    }

    private sealed class ProjectState(CrewProjectRequest req)
    {
        public string ProjectId { get; } = req.ProjectId;
        public string CoordinatorId { get; } = req.CoordinatorId;
        public string Title { get; } = req.Title;
        public string Status { get; set; } = "active";
        public long CreatedTick { get; } = req.Tick;
        public long? CompletedTick { get; set; }
        public List<StageState> OrderedStages { get; } = [];
        public Dictionary<string, StageState> Stages { get; } = new(StringComparer.Ordinal);
        public List<CommitState> AllCommits { get; } = [];
    }

    private readonly List<SkillsJournalEntry> ordered = [];
    private readonly Dictionary<string, SkillsJournalEntry> byEventId = new(StringComparer.Ordinal);
    private readonly Dictionary<(string ActorId, string SkillDomain), SkillState> skills = [];
    private readonly List<RustPolicyEntry> defaultPolicies = [];
    private readonly Dictionary<string, List<RustPolicyEntry>> domainPolicies = new(StringComparer.Ordinal);
    private int rustPolicyEventCount;
    private readonly HashSet<(string SourceKind, string CanonicalReceipt)> usedReceipts = [];
    private readonly Dictionary<string, ContractState> contracts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ProjectState> projects = new(StringComparer.Ordinal);
    private readonly Dictionary<(string ActorId, long Tick), string> bookedShifts = [];
    private readonly Dictionary<string, int> retiredAfterCount = new(StringComparer.Ordinal);

    public long Tick { get; private set; }
    internal bool HasEvent(string eventId) => byEventId.ContainsKey(eventId);
    internal bool GrantedByProcedure(string receiptId) => usedReceipts.Contains(("procedure", receiptId));
    internal HashSet<string> ProcedureReceiptsCopy() =>
        usedReceipts.Where(r => r.SourceKind == "procedure").Select(r => r.CanonicalReceipt).ToHashSet(StringComparer.Ordinal);
    internal void MarkRetiredWithoutExit(string actorId) => retiredAfterCount[actorId] = ordered.Count;
    internal bool BusyAt(string actorId, long tick) => bookedShifts.ContainsKey((actorId, tick));
    internal HashSet<(string ActorId, long Tick)> BookedShiftsCopy() => bookedShifts.Keys.ToHashSet();
    internal HashSet<string> ActorsWithHistory() =>
        skills.Keys.Select(k => k.ActorId)
            .Concat(bookedShifts.Keys.Select(k => k.ActorId))
            .Concat(contracts.Values.SelectMany(c => new[] { c.MasterId, c.ApprenticeId }))
            .Concat(projects.Values.SelectMany(p => p.OrderedStages.Select(s => s.AssignedActor).Where(a => a != null).Select(a => a!)
                .Concat(p.AllCommits.Select(c => c.ContributorId))
                .Append(p.CoordinatorId)))
            .ToHashSet(StringComparer.Ordinal);
    internal HashSet<string> ActiveCrewCoordinatorsCopy() =>
        projects.Values.Where(p => p.Status == "active").Select(p => p.CoordinatorId).ToHashSet(StringComparer.Ordinal);
    internal bool IsActiveCrewCoordinator(string actorId) =>
        projects.Values.Any(p => p.Status == "active" && p.CoordinatorId == actorId);
    internal bool HasActorHistory(string actorId) =>
        skills.Keys.Any(k => k.ActorId == actorId) ||
        bookedShifts.Keys.Any(k => k.ActorId == actorId) ||
        contracts.Values.Any(c => c.MasterId == actorId || c.ApprenticeId == actorId) ||
        projects.Values.Any(p => p.CoordinatorId == actorId || p.OrderedStages.Any(s => s.AssignedActor == actorId) ||
            p.AllCommits.Any(c => c.ContributorId == actorId));

    internal bool TryGetApprenticeshipParties(string contractId, out string masterId, out string apprenticeId)
    {
        if (contracts.TryGetValue(contractId, out var c))
        {
            masterId = c.MasterId;
            apprenticeId = c.ApprenticeId;
            return true;
        }
        masterId = "";
        apprenticeId = "";
        return false;
    }

    internal bool TryGetCrewProjectCoordinator(string projectId, out string coordinatorId)
    {
        if (projects.TryGetValue(projectId, out var p))
        {
            coordinatorId = p.CoordinatorId;
            return true;
        }
        coordinatorId = "";
        return false;
    }

    internal string[] GetCrewRefundParticipants(string projectId, string? commitId)
    {
        if (!projects.TryGetValue(projectId, out var p)) return [];
        if (commitId != null)
        {
            var commit = p.AllCommits.FirstOrDefault(c => c.CommitId == commitId);
            return commit == null ? [] : [commit.ContributorId];
        }
        return p.AllCommits
            .Where(c => !c.Consumed && !c.Refunded)
            .Select(c => c.ContributorId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static void CheckTick(long tick)
    {
        if (tick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative skills tick within bounds.");
    }

    private static string SubId(string eventId, string suffix)
    {
        string raw = eventId + "/" + suffix;
        if (raw.Length <= 256) return raw;
        return "sk/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }

    private static string TierLabel(int level) => level switch
    {
        >= 800 => "master",
        >= 500 => "artisan",
        >= 200 => "journeyman",
        _ => "novice"
    };

    private static int EfficiencyOf(int level) => 10_000 + Math.Clamp(level, 0, 1000) * 2;

    private static bool ValidSingleLineSource(string? value, int maxLength = 128)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength) return false;
        foreach (char c in value)
            if (char.IsControl(c)) return false;
        return true;
    }

    private static string? ValidateRustPolicy(
        int graceTicks,
        int ticksPerDecay,
        string? floorMode,
        int floorLevel,
        int[]? milestones)
    {
        if (graceTicks is < 0 or > 1_000_000)
            return "Supply graceTicks in 0..1000000.";
        if (ticksPerDecay is < 0 or > 1_000_000)
            return "Supply ticksPerDecay in 0..1000000.";
        if (floorMode is not ("none" or "fixed" or "tier" or "milestones"))
            return "Select floorMode 'none', 'fixed', 'tier', or 'milestones'.";
        if (floorMode == "fixed")
        {
            if (floorLevel is < 1 or > 1000 || milestones != null)
                return "Fixed floorMode requires floorLevel in 1..1000 and no milestones.";
            return null;
        }
        if (floorMode == "milestones")
        {
            if (floorLevel != 0 || milestones == null || milestones.Length is < 1 or > 16)
                return "Milestones floorMode requires 1..16 milestones and floorLevel 0.";
            int prev = 0;
            foreach (int m in milestones)
            {
                if (m is < 1 or > 1000 || m <= prev)
                    return "Supply strictly ascending milestones in 1..1000.";
                prev = m;
            }
            return null;
        }
        if (floorLevel != 0 || milestones != null)
            return $"FloorMode '{floorMode}' requires floorLevel 0 and no milestones.";
        return null;
    }

    private static int LatestIndexAt(List<RustPolicyEntry>? list, long tick)
    {
        if (list == null || list.Count == 0) return -1;
        int lo = 0, hi = list.Count - 1, ans = -1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (list[mid].Tick <= tick) { ans = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return ans;
    }

    private static RustPolicyEntry? LatestAt(List<RustPolicyEntry>? list, long tick) =>
        LatestIndexAt(list, tick) is int idx && idx >= 0 ? list![idx] : null;

    private RustPolicyEntry EffectivePolicyAt(string domain, long tick)
    {
        if (domainPolicies.TryGetValue(domain, out var domList) && LatestAt(domList, tick) is { } domPolicy)
            return domPolicy;
        if (LatestAt(defaultPolicies, tick) is { } globalPolicy)
            return globalPolicy;
        return DefaultPolicy;
    }

    private bool HasCustomPolicyAt(string domain, long tick) =>
        (domainPolicies.TryGetValue(domain, out var domList) && LatestAt(domList, tick) != null) ||
        LatestAt(defaultPolicies, tick) != null;

    private static int PolicyFloor(RustPolicyEntry policy, int peakLevel) => policy.FloorMode switch
    {
        "fixed" => policy.FloorLevel,
        "tier" => peakLevel switch
        {
            >= 800 => 800,
            >= 500 => 500,
            >= 200 => 200,
            _ => 0
        },
        "milestones" => MaxMilestoneReached(policy.Milestones!, peakLevel),
        _ => 0
    };

    private static int MaxMilestoneReached(int[] milestones, int peakLevel)
    {
        int best = 0;
        foreach (int m in milestones)
            if (m <= peakLevel) best = m;
        return best;
    }

    private int EvaluateDecay(int level, int peakLevel, long fromTick, long toTick, string domain)
    {
        if (level <= 0 || toTick <= fromTick) return Math.Clamp(level, 0, 1000);
        if (rustPolicyEventCount == 0)
            return RustDecay(level, fromTick, toTick);

        domainPolicies.TryGetValue(domain, out var domList);
        int gIdx = LatestIndexAt(defaultPolicies, fromTick);
        int dIdx = LatestIndexAt(domList, fromTick);
        int gNext = gIdx + 1;
        int dNext = dIdx + 1;
        int gCount = defaultPolicies.Count;
        int dCount = domList?.Count ?? 0;

        int cur = level;
        long segStart = fromTick;
        while (true)
        {
            // Once any domain policy is active (dIdx >= 0), it overrides global policies forever; skip global transitions.
            long gTick = (dIdx < 0 && gNext < gCount) ? defaultPolicies[gNext].Tick : long.MaxValue;
            long dTick = dNext < dCount ? domList![dNext].Tick : long.MaxValue;
            long nextTick = Math.Min(gTick, dTick);
            if (nextTick >= toTick)
                break;

            var active = dIdx >= 0 ? domList![dIdx] : (gIdx >= 0 ? defaultPolicies[gIdx] : DefaultPolicy);
            cur = DecaySegment(cur, peakLevel, fromTick, segStart, nextTick, active);
            if (cur <= 0) return 0;

            if (dIdx < 0)
            {
                while (gNext < gCount && defaultPolicies[gNext].Tick == nextTick) { gIdx = gNext; gNext++; }
            }
            while (dNext < dCount && domList![dNext].Tick == nextTick) { dIdx = dNext; dNext++; }
            segStart = nextTick;
        }

        var finalPolicy = dIdx >= 0 ? domList![dIdx] : (gIdx >= 0 ? defaultPolicies[gIdx] : DefaultPolicy);
        return DecaySegment(cur, peakLevel, fromTick, segStart, toTick, finalPolicy);
    }

    private static int DecaySegment(
        int cur,
        int peakLevel,
        long fromTick,
        long segStart,
        long segEnd,
        RustPolicyEntry policy)
    {
        if (cur <= 0 || segEnd <= segStart || policy.TicksPerDecay <= 0)
            return cur;
        long idleStart = segStart - fromTick;
        long idleEnd = segEnd - fromTick;
        long rustStart = Math.Max(idleStart, policy.GraceTicks);
        long rustEnd = Math.Max(idleEnd, policy.GraceTicks);
        if (rustEnd <= rustStart)
            return cur;
        long segLost = (rustEnd - policy.GraceTicks) / policy.TicksPerDecay
                     - (rustStart - policy.GraceTicks) / policy.TicksPerDecay;
        if (segLost <= 0)
            return cur;
        int rawFloor = PolicyFloor(policy, peakLevel);
        int effectiveFloor = Math.Min(cur, rawFloor);
        return Math.Max(effectiveFloor, cur - (int)Math.Min(segLost, 1000L));
    }

    private static int RustDecay(int level, long fromTick, long toTick)
    {
        if (level <= 0 || toTick <= fromTick) return Math.Clamp(level, 0, 1000);
        long rawElapsed = toTick - fromTick;
        long elapsed = Math.Min(rawElapsed, 100_000L);
        if (elapsed <= 10) return level;
        long lost = (elapsed - 10) / 4L;
        return (int)Math.Max(0L, level - lost);
    }

    private static int ApplyMasteryGain(int currentLevel, int baseGain, bool tierScaled, int talentBps = DefaultTalentBps)
    {
        int pct = !tierScaled ? 100 : currentLevel switch
        {
            < 200 => 100,
            < 500 => 75,
            < 800 => 50,
            _ => 25
        };
        long scaled = (long)baseGain * pct * talentBps / 1_000_000L;
        int delta = Math.Max(1, (int)Math.Min(1000L, scaled));
        return Math.Clamp(currentLevel + delta, 0, 1000);
    }

    private ActorSkillView EvaluateSkillView(SkillState st, long atTick)
    {
        int lvl;
        int peak;
        long last;
        int count;
        if (atTick >= st.LastPracticeTick && (st.Completions > 0 || st.StartingLevel != null))
        {
            lvl = EvaluateDecay(st.Level, st.PeakLevel, st.LastPracticeTick, atTick, st.SkillDomain);
            peak = st.PeakLevel;
            last = st.LastPracticeTick;
            count = st.Completions;
        }
        else if (st.Completions == 0 && st.StartingLevel == null)
        {
            lvl = 0;
            peak = 0;
            last = 0;
            count = 0;
        }
        else
        {
            bool active = st.StartingLevel != null && st.StartingTick is long sTick && sTick <= atTick;
            lvl = active ? st.StartingLevel!.Value : 0;
            peak = lvl;
            last = active ? st.StartingTick!.Value : 0;
            count = 0;
            foreach (var h in st.History)
            {
                if (h.Tick > atTick) break;
                if (active) lvl = EvaluateDecay(lvl, peak, last, h.Tick, st.SkillDomain);
                lvl = ApplyMasteryGain(lvl, h.BaseGain, h.TierScaled, h.TalentBps);
                if (lvl > peak) peak = lvl;
                last = h.Tick;
                count++;
                active = true;
            }
            if (active)
                lvl = EvaluateDecay(lvl, peak, last, atTick, st.SkillDomain);
        }

        int? talentBps = null;
        string? talentSource = null;
        for (int i = st.TalentHistory.Count - 1; i >= 0; i--)
        {
            var th = st.TalentHistory[i];
            if (th.Tick <= atTick)
            {
                talentBps = th.TalentBps;
                talentSource = th.Source;
                break;
            }
        }

        bool hasStartingAt = st.StartingLevel != null && st.StartingTick is long startTick && startTick <= atTick;
        int? startingLevel = hasStartingAt ? st.StartingLevel : null;
        string? startingSource = hasStartingAt ? st.StartingSource : null;
        bool hasProfile = talentBps != null || startingLevel != null || HasCustomPolicyAt(st.SkillDomain, atTick);
        int? peakOut = hasProfile ? peak : null;
        int? floorOut = hasProfile ? Math.Min(lvl, PolicyFloor(EffectivePolicyAt(st.SkillDomain, atTick), peak)) : null;

        return new ActorSkillView(st.ActorId, st.SkillDomain, lvl, TierLabel(lvl), EfficiencyOf(lvl), last, count)
        {
            TalentBps = talentBps,
            TalentSource = talentSource,
            StartingLevel = startingLevel,
            StartingSource = startingSource,
            PeakLevel = peakOut,
            FloorLevel = floorOut
        };
    }

    internal int LevelAt(string actorId, string domain, long tick) => DecayedLevel(actorId, domain, tick);
    internal int TalentOf(string actorId, string domain) => skills.TryGetValue((actorId, domain), out var st) ? st.CurrentTalentBps : DefaultTalentBps;

    private int DecayedLevel(string actorId, string domain, long tick)
    {
        if (!skills.TryGetValue((actorId, domain), out var st) || (st.Completions == 0 && st.StartingLevel == null))
            return 0;
        return EvaluateDecay(st.Level, st.PeakLevel, st.LastPracticeTick, tick, domain);
    }

    private void GrantMastery(string actorId, string domain, long tick, int baseGain, bool tierScaled)
    {
        var key = (actorId, domain);
        if (!skills.TryGetValue(key, out var st))
            skills[key] = st = new(actorId, domain);
        bool hasPrior = st.Completions > 0 || st.StartingLevel != null;
        int decayed = hasPrior ? EvaluateDecay(st.Level, st.PeakLevel, st.LastPracticeTick, tick, domain) : 0;
        st.Level = ApplyMasteryGain(decayed, baseGain, tierScaled, st.CurrentTalentBps);
        if (st.Level > st.PeakLevel) st.PeakLevel = st.Level;
        st.LastPracticeTick = tick;
        st.Completions++;
        st.History.Add(new(tick, baseGain, tierScaled, st.CurrentTalentBps));
    }

    internal static long? TryEntryTick(SkillsJournalEntry? row) => row switch
    {
        { Gain: { } x } => x.Tick,
        { StartApprentice: { } x } => x.Tick,
        { ApprenticeShift: { } x } => x.Tick,
        { ManageApprentice: { } x } => x.Tick,
        { CreateProject: { } x } => x.Tick,
        { AssignCrew: { } x } => x.Tick,
        { CommitPool: { } x } => x.Tick,
        { CompleteStage: { } x } => x.Tick,
        { ManageProject: { } x } => x.Tick,
        { RustPolicy: { } x } => x.Tick,
        { Talent: { } x } => x.Tick,
        { StartingSkill: { } x } => x.Tick,
        _ => null
    };

    private bool CheckIdempotent(string eventId, SkillsJournalEntry desired)
    {
        if (!byEventId.TryGetValue(eventId, out var prior)) return true;
        if (prior != desired && !EntryEquivalent(prior, desired))
            throw new InvalidOperationException($"Skills event ID '{eventId}' already identifies a different record.");
        return false;
    }

    private static bool SameArr<T>(T[]? a, T[]? b) =>
        a == null ? b == null : b != null && a.SequenceEqual(b);

    private static bool SameRustPolicyView(SkillRustPolicyView a, SkillRustPolicyView b) =>
        a.SkillDomain == b.SkillDomain &&
        a.GraceTicks == b.GraceTicks &&
        a.TicksPerDecay == b.TicksPerDecay &&
        a.FloorMode == b.FloorMode &&
        a.FloorLevel == b.FloorLevel &&
        a.UpdatedTick == b.UpdatedTick &&
        SameArr(a.Milestones, b.Milestones);

    private static bool SameRustPolicies(SkillRustPolicyView[]? a, SkillRustPolicyView[]? b)
    {
        if (a == null) return b == null;
        if (b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (!SameRustPolicyView(a[i], b[i])) return false;
        return true;
    }

    private static bool EntryEquivalent(SkillsJournalEntry a, SkillsJournalEntry b)
    {
        if (a.CreateProject is { } pa && b.CreateProject is { } pb)
        {
            if (pa.EventId != pb.EventId || pa.Tick != pb.Tick || pa.ProjectId != pb.ProjectId ||
                pa.CoordinatorId != pb.CoordinatorId || pa.Title != pb.Title || pa.Stages.Length != pb.Stages.Length)
                return false;
            for (int i = 0; i < pa.Stages.Length; i++)
            {
                var sa = pa.Stages[i];
                var sb = pb.Stages[i];
                if (sa.StageId != sb.StageId || sa.SkillDomain != sb.SkillDomain ||
                    sa.MinSkillLevel != sb.MinSkillLevel || sa.Site != sb.Site ||
                    !SameArr(sa.Materials, sb.Materials) || !SameArr(sa.DependsOn, sb.DependsOn))
                    return false;
            }
            return true;
        }
        if (a.RustPolicy is { } rpa && b.RustPolicy is { } rpb)
        {
            return rpa.EventId == rpb.EventId && rpa.Tick == rpb.Tick &&
                   rpa.SkillDomain == rpb.SkillDomain && rpa.GraceTicks == rpb.GraceTicks &&
                   rpa.TicksPerDecay == rpb.TicksPerDecay && rpa.FloorMode == rpb.FloorMode &&
                   rpa.FloorLevel == rpb.FloorLevel && SameArr(rpa.Milestones, rpb.Milestones);
        }
        return (a with { SocialCount = null, LifecycleCount = null }) == (b with { SocialCount = null, LifecycleCount = null });
    }

    private static void RequireKnownActive(
        string actorId,
        string label,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq)
    {
        ModuleCatalog.CheckId(actorId, label);
        if (!isKnownActor(actorId))
            throw new ArgumentException($"Unknown actor '{actorId}'.");
        if (activeDepSeq(actorId) == null)
            throw new ArgumentException($"Actor '{actorId}' has exited, migrated, or died.");
    }

    private void CommitEntry(string eventId, SkillsJournalEntry entry, long tick)
    {
        byEventId.Add(eventId, entry);
        ordered.Add(entry);
        Tick = tick;
    }

    public bool RecordSkillGain(
        SkillGainRequest input,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        Func<string, string, string, long, string?> verifyReceipt,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.SkillDomain, "skillDomain");
        ModuleCatalog.CheckId(input.SourceKind, "sourceKind");
        if (string.IsNullOrWhiteSpace(input.ReceiptId) || input.ReceiptId.Length > 512)
            throw new ArgumentException("Supply a nonblank completion receipt ID up to 512 characters.", "receiptId");
        if (input.SourceKind is not ("workday" or "procedure"))
            throw new ArgumentException("Select skill gain sourceKind 'workday' or 'procedure'.");
        if (input.BaseGain is < 1 or > 50)
            throw new ArgumentException("Supply skill baseGain in 1..50.");
        CheckTick(input.Tick);

        var entry = new SkillsJournalEntry(Gain: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");

        RequireKnownActive(input.ActorId, "actorId", isKnownActor, activeDepSeq);
        string? canonicalReceipt = verifyReceipt(input.SourceKind, input.ReceiptId, input.ActorId, input.Tick);
        if (string.IsNullOrEmpty(canonicalReceipt))
            throw new ArgumentException("No verified completion receipt confirms this work for the actor.");
        if (!usedReceipts.Add((input.SourceKind, canonicalReceipt)))
            throw new InvalidOperationException("Completion receipt has already granted skill mastery.");

        GrantMastery(input.ActorId, input.SkillDomain, input.Tick, input.BaseGain, tierScaled: true);
        CommitEntry(input.EventId, entry, input.Tick);
        return true;
    }

    public bool StartApprenticeship(
        ApprenticeshipStartRequest input,
        AccountLedger? economy,
        Commerce? commerce,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        Func<string, bool> isWorkdayScheduled,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false,
        Action<Trade>? recordExpectedTrade = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ContractId, "contractId");
        ModuleCatalog.CheckId(input.MasterId, "masterId");
        ModuleCatalog.CheckId(input.ApprenticeId, "apprenticeId");
        ModuleCatalog.CheckId(input.SkillDomain, "skillDomain");
        ModuleCatalog.CheckId(input.Site, "site");
        if (input.ToolLotId != null) ModuleCatalog.CheckId(input.ToolLotId, "toolLotId");
        if (input.MasterId == input.ApprenticeId)
            throw new ArgumentException("Master and apprentice must be distinct actors.");
        if (input.TargetShifts is < 1 or > 64)
            throw new ArgumentException("Supply targetShifts in 1..64.");
        if (input.MinMasterLevel is < 0 or > 1000)
            throw new ArgumentException("Supply minMasterLevel in 0..1000.");
        if (input.TuitionPerShift is < 0 or > 1_000_000_000 || input.StipendPerShift is < 0 or > 1_000_000_000 ||
            (input.TuitionPerShift > 0 && input.StipendPerShift > 0))
            throw new ArgumentException("Specify nonnegative tuitionPerShift or stipendPerShift (at most one positive).");
        CheckTick(input.Tick);

        var entry = new SkillsJournalEntry(StartApprentice: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");

        RequireKnownActive(input.MasterId, "masterId", isKnownActor, activeDepSeq);
        RequireKnownActive(input.ApprenticeId, "apprenticeId", isKnownActor, activeDepSeq);
        if (isWorkdayScheduled(input.MasterId) || isWorkdayScheduled(input.ApprenticeId))
            throw new ArgumentException("Workday owns a participant's schedule.");
        if (contracts.ContainsKey(input.ContractId))
            throw new InvalidOperationException($"Apprenticeship contract '{input.ContractId}' already exists.");
        if (DecayedLevel(input.MasterId, input.SkillDomain, input.Tick) < input.MinMasterLevel)
            throw new InvalidOperationException("Master lacks required skill level for this apprenticeship.");

        if (input.TuitionPerShift > 0 || input.StipendPerShift > 0)
        {
            if (economy == null)
                throw new InvalidOperationException("Enable economy for paid apprenticeships.");
            var mBal = economy.Balance(input.MasterId);
            var aBal = economy.Balance(input.ApprenticeId);
            if (economy.Protected(input.MasterId) || economy.Protected(input.ApprenticeId) || mBal.Currency != aBal.Currency)
                throw new ArgumentException("Paid apprenticeships require non-protected same-currency accounts.");
        }

        Trade? loanTrade = null;
        if (input.ToolLotId != null)
        {
            if (commerce == null)
                throw new InvalidOperationException("Enable commerce for apprenticeship tool custody.");
            if (!restore)
            {
                if (input.Tick < commerce.Tick)
                    throw new ArgumentException("Apprenticeship tool loan precedes commerce clock.");
                if (commerce.HasEvent(input.EventId) || !commerce.HasFreeToolLot(input.ToolLotId, input.MasterId, input.Site))
                    throw new ArgumentException("Tool lot is unavailable, held elsewhere, or encumbered.");
            }
            loanTrade = new(input.EventId, "apprenticeLoan", input.MasterId, input.Tick,
                Reference: input.ToolLotId, Other: input.ApprenticeId, Site: input.Site, Tool: input.ContractId);
            if (!restore && !commerce.Execute(loanTrade, economy, null))
                throw new InvalidOperationException("Failed to record apprenticeship tool loan.");
        }

        if (loanTrade != null) recordExpectedTrade?.Invoke(loanTrade);
        contracts.Add(input.ContractId, new(input));
        CommitEntry(input.EventId, entry, input.Tick);
        return true;
    }

    public bool CompleteShift(
        ApprenticeshipShiftRequest input,
        AccountLedger? economy,
        Commerce? commerce,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        Action<string, long> checkParticipantFree,
        Action<string> bookActor,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false,
        Action<Trade>? recordExpectedTrade = null,
        Action? recordExpectedPayment = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ContractId, "contractId");
        ModuleCatalog.CheckId(input.Site, "site");
        if (input.BaseGain is < 1 or > 50)
            throw new ArgumentException("Supply shift baseGain in 1..50.");
        CheckTick(input.Tick);

        var entry = new SkillsJournalEntry(ApprenticeShift: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");

        if (!contracts.TryGetValue(input.ContractId, out var contract))
            throw new ArgumentException($"Unknown apprenticeship contract '{input.ContractId}'.");
        if (contract.Status != "active")
            throw new InvalidOperationException("Apprenticeship contract is no longer active.");
        if (contract.Site != input.Site)
            throw new ArgumentException("Apprenticeship shift site does not match contract site.");

        RequireKnownActive(contract.MasterId, "masterId", isKnownActor, activeDepSeq);
        RequireKnownActive(contract.ApprenticeId, "apprenticeId", isKnownActor, activeDepSeq);

        if (BusyAt(contract.MasterId, input.Tick) || BusyAt(contract.ApprenticeId, input.Tick))
            throw new InvalidOperationException("A participant already occupies this tick on a skills shift.");
        checkParticipantFree(contract.MasterId, input.Tick);
        checkParticipantFree(contract.ApprenticeId, input.Tick);

        bool willGraduate = contract.CompletedShifts + 1 >= contract.TargetShifts;
        Trade? returnTrade = null;
        string? retId = null;
        if (willGraduate && contract.ToolLotId != null)
        {
            if (commerce == null)
                throw new InvalidOperationException("Enable commerce to return loaned apprenticeship tool.");
            retId = SubId(input.EventId, "ret");
            if (!restore)
            {
                if (input.Tick < commerce.Tick)
                    throw new ArgumentException("Tool return precedes commerce clock.");
                if (commerce.HasEvent(retId))
                    throw new InvalidOperationException("Tool return event ID collides with existing trade.");
            }
            returnTrade = new(retId, "apprenticeReturn", contract.MasterId, input.Tick,
                Reference: contract.ToolLotId, Other: contract.ApprenticeId, Site: contract.Site, Tool: contract.ContractId);
        }

        long fee = contract.TuitionPerShift > 0 ? contract.TuitionPerShift : contract.StipendPerShift;
        if (fee > 0)
        {
            if (economy == null)
                throw new InvalidOperationException("Enable economy for apprenticeship settlement.");
            string from = contract.TuitionPerShift > 0 ? contract.ApprenticeId : contract.MasterId;
            string to = contract.TuitionPerShift > 0 ? contract.MasterId : contract.ApprenticeId;
            economy.Settle("apprenticeship", input.EventId, from, to, fee, replay: restore);
            recordExpectedPayment?.Invoke();
        }

        if (returnTrade != null)
        {
            if (!restore && !commerce!.Execute(returnTrade, economy, null))
                throw new InvalidOperationException("Failed to return loaned apprenticeship tool.");
            recordExpectedTrade?.Invoke(returnTrade);
            contract.ToolLotId = null;
        }

        int masterEff = EfficiencyOf(DecayedLevel(contract.MasterId, contract.SkillDomain, input.Tick));
        int apprenticeGain = Math.Clamp(input.BaseGain + (masterEff - 10_000) / 40, 1, 60);
        GrantMastery(contract.ApprenticeId, contract.SkillDomain, input.Tick, apprenticeGain, tierScaled: false);
        GrantMastery(contract.MasterId, contract.SkillDomain, input.Tick, 5, tierScaled: true);

        bookedShifts[(contract.MasterId, input.Tick)] = input.EventId;
        bookedShifts[(contract.ApprenticeId, input.Tick)] = input.EventId;
        if (!restore)
        {
            bookActor(contract.MasterId);
            bookActor(contract.ApprenticeId);
        }

        contract.CompletedShifts++;
        contract.UpdatedTick = input.Tick;
        if (willGraduate) contract.Status = "graduated";
        CommitEntry(input.EventId, entry, input.Tick);
        return true;
    }

    public bool ManageApprenticeship(
        ApprenticeshipManageRequest input,
        AccountLedger? economy,
        Commerce? commerce,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        Func<string, bool> isWorkdayScheduled,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false,
        Action<Trade>? recordExpectedTrade = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ContractId, "contractId");
        ModuleCatalog.CheckId(input.Kind, "kind");
        if (input.Kind is not ("terminate" or "reassign"))
            throw new ArgumentException("Select manageApprenticeship kind 'terminate' or 'reassign'.");
        if (input.NewMasterId != null) ModuleCatalog.CheckId(input.NewMasterId, "newMasterId");
        if (input.ToolRecipientId != null) ModuleCatalog.CheckId(input.ToolRecipientId, "toolRecipientId");
        CheckTick(input.Tick);

        var entry = new SkillsJournalEntry(ManageApprentice: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");

        if (!contracts.TryGetValue(input.ContractId, out var contract))
            throw new ArgumentException($"Unknown apprenticeship contract '{input.ContractId}'.");
        if (contract.Status != "active")
            throw new InvalidOperationException("Only active apprenticeships can be modified or terminated.");

        if (input.Kind == "reassign")
        {
            if (string.IsNullOrEmpty(input.NewMasterId))
                throw new ArgumentException("Supply newMasterId for apprenticeship reassignment.");
            if (input.NewMasterId == contract.MasterId || input.NewMasterId == contract.ApprenticeId)
                throw new ArgumentException("New master must differ from both the current master and apprentice.");
            RequireKnownActive(input.NewMasterId, "newMasterId", isKnownActor, activeDepSeq);
            if (isWorkdayScheduled(input.NewMasterId))
                throw new ArgumentException("Workday owns the new master's schedule.");
            if (DecayedLevel(input.NewMasterId, contract.SkillDomain, input.Tick) < contract.MinMasterLevel)
                throw new InvalidOperationException("Replacement master lacks required skill level.");
            if (contract.TuitionPerShift > 0 || contract.StipendPerShift > 0)
            {
                if (economy == null)
                    throw new InvalidOperationException("Enable economy for paid apprenticeships.");
                if (economy.Protected(input.NewMasterId) ||
                    economy.Balance(input.NewMasterId).Currency != economy.Balance(contract.ApprenticeId).Currency)
                    throw new ArgumentException("Replacement master requires a compatible non-protected account.");
            }
        }

        Trade? returnTrade = null;
        if (contract.ToolLotId != null)
        {
            if (commerce == null)
                throw new InvalidOperationException("Enable commerce to settle loaned apprenticeship tool.");
            string recipient = activeDepSeq(contract.MasterId) != null
                ? contract.MasterId
                : (input.ToolRecipientId ?? throw new ArgumentException("Supply active toolRecipientId when original master departed."));
            RequireKnownActive(recipient, "toolRecipientId", isKnownActor, activeDepSeq);
            if (!restore)
            {
                if (input.Tick < commerce.Tick)
                    throw new ArgumentException("Tool return precedes commerce clock.");
                if (commerce.HasEvent(input.EventId))
                    throw new InvalidOperationException("Event ID already exists in commerce ledger.");
            }
            returnTrade = new(input.EventId, "apprenticeReturn", recipient, input.Tick,
                Reference: contract.ToolLotId, Other: contract.ApprenticeId, Site: contract.Site, Tool: contract.ContractId);
            if (!restore && !commerce.Execute(returnTrade, economy, null))
                throw new InvalidOperationException("Failed to return loaned apprenticeship tool.");
            recordExpectedTrade?.Invoke(returnTrade);
            contract.ToolLotId = null;
        }

        if (input.Kind == "terminate")
            contract.Status = "terminated";
        else
            contract.MasterId = input.NewMasterId!;
        contract.UpdatedTick = input.Tick;
        CommitEntry(input.EventId, entry, input.Tick);
        return true;
    }

    public bool CreateCrewProject(
        CrewProjectRequest input,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ProjectId, "projectId");
        ModuleCatalog.CheckId(input.CoordinatorId, "coordinatorId");
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Length > 256)
            throw new ArgumentException("Supply a short crew project title.", "title");
        if (input.Stages is not { Length: >= 1 and <= 16 })
            throw new ArgumentException("Supply 1..16 stages for a crew project.");
        CheckTick(input.Tick);

        var normalizedStages = new CrewStageSpec[input.Stages.Length];
        var stageIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < input.Stages.Length; i++)
        {
            var s = input.Stages[i] ?? throw new ArgumentException("Null stage specification.");
            ModuleCatalog.CheckId(s.StageId, "stageId");
            ModuleCatalog.CheckId(s.SkillDomain, "skillDomain");
            ModuleCatalog.CheckId(s.Site, "site");
            if (s.MinSkillLevel is < 0 or > 1000)
                throw new ArgumentException("Supply stage minSkillLevel in 0..1000.");
            if (!stageIds.Add(s.StageId))
                throw new ArgumentException($"Duplicate stageId '{s.StageId}'.");
            var mats = (s.Materials ?? []).Select(m =>
            {
                ArgumentNullException.ThrowIfNull(m);
                ModuleCatalog.CheckId(m.Good, "good");
                if (m.RequiredUnits is < 1 or > 100_000)
                    throw new ArgumentException("Supply material requiredUnits in 1..100000.");
                return m;
            }).ToArray();
            if (mats.Length > 16 || mats.DistinctBy(m => m.Good, StringComparer.Ordinal).Count() != mats.Length)
                throw new ArgumentException("Supply up to 16 distinct materials per stage.");
            var deps = (s.DependsOn ?? []).ToArray();
            foreach (string dep in deps) ModuleCatalog.CheckId(dep, "dependsOn");
            if (deps.Length > 16 || deps.Distinct(StringComparer.Ordinal).Count() != deps.Length)
                throw new ArgumentException("Duplicate stage dependency.");
            normalizedStages[i] = s with { Materials = mats, DependsOn = deps };
        }
        foreach (var s in normalizedStages)
        {
            foreach (string dep in s.DependsOn!)
                if (!stageIds.Contains(dep) || dep == s.StageId)
                    throw new ArgumentException($"Stage '{s.StageId}' has invalid dependency '{dep}'.");
        }
        // Reject dependency cycles cleanly via Kahn/DFS check:
        var byStage = normalizedStages.ToDictionary(s => s.StageId, StringComparer.Ordinal);
        var visitState = new Dictionary<string, int>(StringComparer.Ordinal);
        bool HasCycle(string sid)
        {
            int st = visitState.GetValueOrDefault(sid);
            if (st == 1) return true;
            if (st == 2) return false;
            visitState[sid] = 1;
            foreach (string dep in byStage[sid].DependsOn!)
                if (HasCycle(dep)) return true;
            visitState[sid] = 2;
            return false;
        }
        foreach (var s in normalizedStages)
            if (HasCycle(s.StageId))
                throw new ArgumentException("Crew project stages must form an acyclic dependency graph.");

        var normalized = input with { Stages = normalizedStages };
        var entry = new SkillsJournalEntry(CreateProject: normalized, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");

        RequireKnownActive(input.CoordinatorId, "coordinatorId", isKnownActor, activeDepSeq);
        if (projects.ContainsKey(input.ProjectId))
            throw new InvalidOperationException($"Crew project '{input.ProjectId}' already exists.");

        var proj = new ProjectState(normalized);
        foreach (var s in normalizedStages)
        {
            var state = new StageState
            {
                StageId = s.StageId,
                SkillDomain = s.SkillDomain,
                MinSkillLevel = s.MinSkillLevel,
                Site = s.Site,
                Materials = s.Materials!,
                DependsOn = s.DependsOn!
            };
            proj.OrderedStages.Add(state);
            proj.Stages.Add(s.StageId, state);
        }
        projects.Add(input.ProjectId, proj);
        CommitEntry(input.EventId, entry, input.Tick);
        return true;
    }

    public bool AssignCrewMember(
        CrewAssignRequest input,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        Func<string, bool> isWorkdayScheduled,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ProjectId, "projectId");
        ModuleCatalog.CheckId(input.StageId, "stageId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.AssignedBy, "assignedBy");
        CheckTick(input.Tick);

        var entry = new SkillsJournalEntry(AssignCrew: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");

        if (!projects.TryGetValue(input.ProjectId, out var proj) || !proj.Stages.TryGetValue(input.StageId, out var stage))
            throw new ArgumentException("Unknown crew project or stage.");
        if (proj.Status != "active")
            throw new InvalidOperationException("Cannot assign crew member to an inactive project.");
        if (stage.Status == "completed")
            throw new InvalidOperationException("Completed stages cannot be reassigned.");
        if (input.AssignedBy != proj.CoordinatorId)
            throw new ArgumentException("Only the project coordinator may assign stage specialists.");

        RequireKnownActive(input.AssignedBy, "assignedBy", isKnownActor, activeDepSeq);
        RequireKnownActive(input.ActorId, "actorId", isKnownActor, activeDepSeq);
        if (isWorkdayScheduled(input.ActorId))
            throw new ArgumentException("Workday owns this actor's schedule.");
        if (DecayedLevel(input.ActorId, stage.SkillDomain, input.Tick) < stage.MinSkillLevel)
            throw new InvalidOperationException($"Actor '{input.ActorId}' lacks required {stage.SkillDomain} skill level {stage.MinSkillLevel}.");

        stage.AssignedActor = input.ActorId;
        stage.Status = "open";
        stage.PausedReason = null;
        CommitEntry(input.EventId, entry, input.Tick);
        return true;
    }

    public bool CommitCrewPool(
        CrewPoolCommitRequest input,
        Commerce? commerce,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false,
        Action<Trade>? recordExpectedTrade = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ProjectId, "projectId");
        ModuleCatalog.CheckId(input.StageId, "stageId");
        ModuleCatalog.CheckId(input.ContributorId, "contributorId");
        ModuleCatalog.CheckId(input.LotId, "lotId");
        ModuleCatalog.CheckId(input.Good, "good");
        ModuleCatalog.CheckId(input.Site, "site");
        if (input.Units <= 0)
            throw new ArgumentException("Supply positive pooled material units.");
        CheckTick(input.Tick);

        var entry = new SkillsJournalEntry(CommitPool: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");

        if (commerce == null)
            throw new InvalidOperationException("Enable commerce for pooled project material commitments.");
        if (!projects.TryGetValue(input.ProjectId, out var proj) || !proj.Stages.TryGetValue(input.StageId, out var stage))
            throw new ArgumentException("Unknown crew project or stage.");
        if (proj.Status != "active" || stage.Status == "completed")
            throw new InvalidOperationException("Project or stage is no longer accepting pooled materials.");
        if (stage.Site != input.Site)
            throw new ArgumentException("Committed material site must match stage site.");
        var reqMat = stage.Materials.FirstOrDefault(m => m.Good == input.Good)
            ?? throw new ArgumentException($"Stage '{stage.StageId}' does not require '{input.Good}'.");
        int already = stage.CommittedByGood.GetValueOrDefault(input.Good);
        if (checked((long)already + input.Units) > reqMat.RequiredUnits)
            throw new InvalidOperationException("Material commitment exceeds stage requirement.");

        RequireKnownActive(input.ContributorId, "contributorId", isKnownActor, activeDepSeq);
        if (!restore)
        {
            if (input.Tick < commerce.Tick)
                throw new ArgumentException("Material pool commit precedes commerce clock.");
            if (commerce.HasEvent(input.EventId) ||
                !commerce.CanTransferFreeLot(input.LotId, input.ContributorId, input.Site, input.Good, input.Units))
                throw new ArgumentException("Source lot is unavailable, insufficient, wrong site/good, or encumbered.");
        }

        var commitTrade = new Trade(input.EventId, "crewCommit", input.ContributorId, input.Tick,
            Reference: input.LotId, Other: input.StageId, Site: input.Site, Good: input.Good, Units: input.Units,
            Tool: input.ProjectId);
        if (!restore && !commerce.Execute(commitTrade, null, null))
            throw new InvalidOperationException("Failed to escrow pooled crew lot.");
        recordExpectedTrade?.Invoke(commitTrade);

        var c = new CommitState(input);
        stage.Commits.Add(c);
        proj.AllCommits.Add(c);
        stage.CommittedByGood[input.Good] = already + input.Units;
        CommitEntry(input.EventId, entry, input.Tick);
        return true;
    }

    public bool CompleteCrewStage(
        CrewStageCompleteRequest input,
        Commerce? commerce,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        Action<string, long> checkParticipantFree,
        Action<string> bookActor,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false,
        Action<Trade>? recordExpectedTrade = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ProjectId, "projectId");
        ModuleCatalog.CheckId(input.StageId, "stageId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        if (input.BaseGain is < 1 or > 50)
            throw new ArgumentException("Supply stage completion baseGain in 1..50.");
        CheckTick(input.Tick);

        var entry = new SkillsJournalEntry(CompleteStage: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");

        if (!projects.TryGetValue(input.ProjectId, out var proj) || !proj.Stages.TryGetValue(input.StageId, out var stage))
            throw new ArgumentException("Unknown crew project or stage.");
        if (proj.Status != "active")
            throw new InvalidOperationException("Crew project is not active.");
        if (stage.Status != "open")
            throw new InvalidOperationException($"Stage '{stage.StageId}' cannot complete while {stage.Status}.");
        if (stage.AssignedActor != input.ActorId)
            throw new ArgumentException("Stage completion must be attested by its assigned active specialist.");
        foreach (string depId in stage.DependsOn)
            if (proj.Stages[depId].Status != "completed")
                throw new InvalidOperationException($"Prerequisite stage '{depId}' is not yet completed.");

        RequireKnownActive(input.ActorId, "actorId", isKnownActor, activeDepSeq);
        if (DecayedLevel(input.ActorId, stage.SkillDomain, input.Tick) < stage.MinSkillLevel)
            throw new InvalidOperationException("Assigned specialist no longer meets required stage skill level.");
        if (BusyAt(input.ActorId, input.Tick))
            throw new InvalidOperationException("Specialist already occupies this tick on a skills shift.");
        checkParticipantFree(input.ActorId, input.Tick);

        foreach (var req in stage.Materials)
            if (stage.CommittedByGood.GetValueOrDefault(req.Good) != req.RequiredUnits)
                throw new InvalidOperationException($"Stage '{stage.StageId}' lacks full pooled commitment for '{req.Good}'.");

        var toConsume = stage.Commits.Where(c => !c.Consumed && !c.Refunded).ToArray();
        if (toConsume.Length > 0)
        {
            if (commerce == null)
                throw new InvalidOperationException("Enable commerce to consume pooled project materials.");
            if (!restore && input.Tick < commerce.Tick)
                throw new ArgumentException("Stage completion precedes commerce clock.");
        }

        var consumeTrades = new Trade[toConsume.Length];
        for (int i = 0; i < toConsume.Length; i++)
        {
            var c = toConsume[i];
            string subId = SubId(input.EventId, FormattableString.Invariant($"con/{i}"));
            if (!restore)
            {
                if (commerce!.HasEvent(subId) || !commerce.TryGetCrewPoolLot(c.CommitId, out var pooled) ||
                    pooled.ProjectId != proj.ProjectId || pooled.StageId != stage.StageId ||
                    pooled.Units != c.Units || pooled.Good != c.Good || pooled.Site != c.Site)
                    throw new InvalidOperationException("Pooled commit missing or mismatched in commerce escrow.");
            }
            consumeTrades[i] = new(subId, "crewConsume", input.ActorId, input.Tick,
                Reference: c.CommitId, Other: stage.StageId, Site: c.Site, Good: c.Good, Units: c.Units, Tool: proj.ProjectId);
        }

        for (int i = 0; i < toConsume.Length; i++)
        {
            if (!restore && !commerce!.Execute(consumeTrades[i], null, null))
                throw new InvalidOperationException("Failed to consume pooled crew material.");
            recordExpectedTrade?.Invoke(consumeTrades[i]);
            toConsume[i].Consumed = true;
        }

        GrantMastery(input.ActorId, stage.SkillDomain, input.Tick, input.BaseGain, tierScaled: true);
        bookedShifts[(input.ActorId, input.Tick)] = input.EventId;
        if (!restore) bookActor(input.ActorId);

        stage.Status = "completed";
        stage.CompletedTick = input.Tick;
        if (proj.OrderedStages.All(s => s.Status == "completed"))
        {
            proj.Status = "completed";
            proj.CompletedTick = input.Tick;
        }
        CommitEntry(input.EventId, entry, input.Tick);
        return true;
    }

    public bool ManageCrewProject(
        CrewProjectManageRequest input,
        Commerce? commerce,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false,
        Action<Trade>? recordExpectedTrade = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ProjectId, "projectId");
        ModuleCatalog.CheckId(input.Kind, "kind");
        if (input.Kind is not ("absence" or "refund" or "cancel"))
            throw new ArgumentException("Select manageCrewProject kind 'absence', 'refund', or 'cancel'.");
        if (input.StageId != null) ModuleCatalog.CheckId(input.StageId, "stageId");
        if (input.ActorId != null) ModuleCatalog.CheckId(input.ActorId, "actorId");
        if (input.CommitId != null) ModuleCatalog.CheckId(input.CommitId, "commitId");
        if (input.RecipientId != null) ModuleCatalog.CheckId(input.RecipientId, "recipientId");
        if (input.Reason != null && (string.IsNullOrWhiteSpace(input.Reason) || input.Reason.Length > 256))
            throw new ArgumentException("Reason must be nonblank and up to 256 characters.", "reason");
        CheckTick(input.Tick);

        var entry = new SkillsJournalEntry(ManageProject: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");

        if (!projects.TryGetValue(input.ProjectId, out var proj))
            throw new ArgumentException($"Unknown crew project '{input.ProjectId}'.");
        if (proj.Status != "active")
            throw new InvalidOperationException("Crew project is no longer active.");

        if (input.Kind == "absence")
        {
            if (string.IsNullOrEmpty(input.StageId) || !proj.Stages.TryGetValue(input.StageId, out var stage))
                throw new ArgumentException("Specify an existing stageId for member absence.");
            if (stage.Status != "open")
                throw new InvalidOperationException("Only an open stage can be paused for specialist absence.");
            if (string.IsNullOrEmpty(input.ActorId) || stage.AssignedActor != input.ActorId)
                throw new ArgumentException("Absence must name the stage's currently assigned actor.");
            RequireKnownActive(proj.CoordinatorId, "coordinatorId", isKnownActor, activeDepSeq);
            stage.Status = "paused";
            stage.AssignedActor = null;
            stage.PausedReason = input.Reason ?? $"absent:{input.ActorId}";
        }
        else if (input.Kind == "refund")
        {
            if (commerce == null)
                throw new InvalidOperationException("Enable commerce to refund pooled project material.");
            if (string.IsNullOrEmpty(input.CommitId))
                throw new ArgumentException("Specify commitId to refund.");
            var commit = proj.AllCommits.FirstOrDefault(c => c.CommitId == input.CommitId)
                ?? throw new ArgumentException($"Unknown commitId '{input.CommitId}' on project.");
            var stage = proj.Stages[commit.StageId];
            if (stage.Status == "completed")
                throw new InvalidOperationException("Materials on a completed stage have already been consumed.");
            if (commit.Consumed || commit.Refunded)
                throw new InvalidOperationException("This material commit has already been settled.");

            string recipient;
            if (activeDepSeq(commit.ContributorId) != null)
            {
                if (input.ActorId != null && input.ActorId != proj.CoordinatorId && input.ActorId != commit.ContributorId)
                    throw new ArgumentException("Only the project coordinator or contributor may refund pooled material.");
                if (input.RecipientId != null && input.RecipientId != commit.ContributorId)
                    throw new ArgumentException("Refunds for an active contributor must return to that contributor.");
                recipient = commit.ContributorId;
            }
            else
            {
                RequireKnownActive(proj.CoordinatorId, "coordinatorId", isKnownActor, activeDepSeq);
                if (input.ActorId != null && input.ActorId != proj.CoordinatorId)
                    throw new ArgumentException("Only the active project coordinator may redirect a departed contributor's refund.");
                recipient = input.RecipientId ?? proj.CoordinatorId;
            }
            RequireKnownActive(recipient, "recipientId", isKnownActor, activeDepSeq);
            if (!restore)
            {
                if (input.Tick < commerce.Tick)
                    throw new ArgumentException("Refund precedes commerce clock.");
                if (commerce.HasEvent(input.EventId) || commerce.HasLot(input.EventId) ||
                    !commerce.TryGetCrewPoolLot(commit.CommitId, out _))
                    throw new InvalidOperationException("Pooled commit missing or event ID collides in commerce.");
            }
            var refundTrade = new Trade(input.EventId, "crewRefund", recipient, input.Tick,
                Reference: commit.CommitId, Other: commit.StageId, Site: commit.Site, Good: commit.Good,
                Units: commit.Units, Tool: proj.ProjectId);
            if (!restore && !commerce.Execute(refundTrade, null, null))
                throw new InvalidOperationException("Failed to refund pooled crew lot.");
            recordExpectedTrade?.Invoke(refundTrade);

            commit.Refunded = true;
            stage.CommittedByGood[commit.Good] = Math.Max(0, stage.CommittedByGood.GetValueOrDefault(commit.Good) - commit.Units);
        }
        else
        {
            RequireKnownActive(input.ActorId ?? proj.CoordinatorId, "actorId", isKnownActor, activeDepSeq);
            if ((input.ActorId ?? proj.CoordinatorId) != proj.CoordinatorId)
                throw new ArgumentException("Only the project coordinator may cancel a crew project.");
            var openCommits = proj.AllCommits.Where(c => !c.Consumed && !c.Refunded).ToArray();
            if (openCommits.Length > 0)
            {
                if (commerce == null)
                    throw new InvalidOperationException("Enable commerce to refund open pooled commitments.");
                if (!restore && input.Tick < commerce.Tick)
                    throw new ArgumentException("Project cancellation precedes commerce clock.");
            }

            var refundTrades = new (CommitState Commit, Trade Trade)[openCommits.Length];
            for (int i = 0; i < openCommits.Length; i++)
            {
                var c = openCommits[i];
                string recipient = activeDepSeq(c.ContributorId) != null
                    ? c.ContributorId
                    : (input.RecipientId ?? proj.CoordinatorId);
                RequireKnownActive(recipient, "recipientId", isKnownActor, activeDepSeq);
                string subId = SubId(input.EventId, FormattableString.Invariant($"ref/{i}"));
                if (!restore)
                {
                    if (commerce!.HasEvent(subId) || commerce.HasLot(subId) ||
                        !commerce.TryGetCrewPoolLot(c.CommitId, out _))
                        throw new InvalidOperationException("Pooled commit missing or refund ID collides in commerce.");
                }
                refundTrades[i] = (c, new(subId, "crewRefund", recipient, input.Tick,
                    Reference: c.CommitId, Other: c.StageId, Site: c.Site, Good: c.Good, Units: c.Units, Tool: proj.ProjectId));
            }

            foreach (var (c, trade) in refundTrades)
            {
                if (!restore && !commerce!.Execute(trade, null, null))
                    throw new InvalidOperationException("Failed to refund pooled material on project cancellation.");
                recordExpectedTrade?.Invoke(trade);
                c.Refunded = true;
                var st = proj.Stages[c.StageId];
                st.CommittedByGood[c.Good] = Math.Max(0, st.CommittedByGood.GetValueOrDefault(c.Good) - c.Units);
            }
            foreach (var st in proj.OrderedStages)
                if (st.Status != "completed") st.Status = "cancelled";
            proj.Status = "cancelled";
            proj.CompletedTick = input.Tick;
        }

        CommitEntry(input.EventId, entry, input.Tick);
        return true;
    }

    public bool SetSkillRustPolicy(
        SkillRustPolicyRequest input,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        if (input.SkillDomain != null) ModuleCatalog.CheckId(input.SkillDomain, "skillDomain");
        CheckTick(input.Tick);
        if (ValidateRustPolicy(input.GraceTicks, input.TicksPerDecay, input.FloorMode, input.FloorLevel, input.Milestones) is { } err)
            throw new ArgumentException(err);

        var normalized = input with { Milestones = input.Milestones?.ToArray() };
        var entry = new SkillsJournalEntry(RustPolicy: normalized, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(normalized.EventId, entry)) return false;
        if (normalized.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (normalized.Tick < socialTick || normalized.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");
        if (rustPolicyEventCount >= MaxRustPolicyEvents)
            throw new InvalidOperationException(RustPolicyLimit.Reached());

        var policy = new RustPolicyEntry(normalized.Tick, normalized.GraceTicks, normalized.TicksPerDecay,
            normalized.FloorMode, normalized.FloorLevel, normalized.Milestones);
        if (normalized.SkillDomain == null)
        {
            defaultPolicies.Add(policy);
        }
        else
        {
            if (!domainPolicies.TryGetValue(normalized.SkillDomain, out var list))
                domainPolicies[normalized.SkillDomain] = list = [];
            list.Add(policy);
        }
        rustPolicyEventCount++;
        CommitEntry(normalized.EventId, entry, normalized.Tick);
        return true;
    }

    public bool SetSkillTalent(
        SkillTalentRequest input,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.SkillDomain, "skillDomain");
        if (input.TalentBps is < MinTalentBps or > MaxTalentBps)
            throw new ArgumentException($"Supply talentBps in {MinTalentBps}..{MaxTalentBps}.");
        if (input.Source != null && !ValidSingleLineSource(input.Source))
            throw new ArgumentException("Supply a nonblank single-line source up to 128 characters.");
        CheckTick(input.Tick);

        var entry = new SkillsJournalEntry(Talent: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");

        RequireKnownActive(input.ActorId, "actorId", isKnownActor, activeDepSeq);
        var key = (input.ActorId, input.SkillDomain);
        if (!skills.TryGetValue(key, out var st))
            skills[key] = st = new(input.ActorId, input.SkillDomain);
        if (st.TalentHistory.Count >= MaxTalentUpdatesPerSkill)
            throw new InvalidOperationException(TalentLimit.Reached(input.ActorId, part: input.SkillDomain));

        st.CurrentTalentBps = input.TalentBps;
        st.CurrentTalentSource = input.Source;
        st.TalentHistory.Add((input.Tick, input.TalentBps, input.Source));
        CommitEntry(input.EventId, entry, input.Tick);
        return true;
    }

    public bool SetStartingSkill(
        StartingSkillRequest input,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.SkillDomain, "skillDomain");
        if (input.Level is < 1 or > 1000)
            throw new ArgumentException("Supply starting skill level in 1..1000.");
        if (!ValidSingleLineSource(input.Source))
            throw new ArgumentException("Supply a nonblank single-line starting skill source up to 128 characters.");
        CheckTick(input.Tick);

        var entry = new SkillsJournalEntry(StartingSkill: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick) throw new ArgumentException("Skills tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Skills event precedes social or lifecycle clock.");

        RequireKnownActive(input.ActorId, "actorId", isKnownActor, activeDepSeq);
        var key = (input.ActorId, input.SkillDomain);
        if (skills.TryGetValue(key, out var existing))
        {
            if (existing.StartingLevel != null)
                throw new InvalidOperationException($"Starting skill for actor '{input.ActorId}' in domain '{input.SkillDomain}' has already been stated.");
            if (existing.Completions > 0)
                throw new InvalidOperationException($"Cannot state a starting skill after mastery has already been practiced for actor '{input.ActorId}' in domain '{input.SkillDomain}'.");
        }
        else
        {
            skills[key] = existing = new(input.ActorId, input.SkillDomain);
        }

        existing.StartingLevel = input.Level;
        existing.StartingSource = input.Source;
        existing.StartingTick = input.Tick;
        existing.Level = input.Level;
        existing.PeakLevel = input.Level;
        existing.LastPracticeTick = input.Tick;
        CommitEntry(input.EventId, entry, input.Tick);
        return true;
    }

    private SkillRustPolicyView[]? BuildActivePoliciesView(long asOf, string? domainFilter = null)
    {
        if (rustPolicyEventCount == 0) return null;
        List<SkillRustPolicyView>? list = null;
        if (LatestAt(defaultPolicies, asOf) is { } globalPolicy)
        {
            (list ??= []).Add(new SkillRustPolicyView(
                globalPolicy.GraceTicks, globalPolicy.TicksPerDecay, globalPolicy.FloorMode,
                globalPolicy.FloorLevel, globalPolicy.Tick)
            {
                Milestones = globalPolicy.Milestones?.ToArray()
            });
        }
        foreach (var dom in domainPolicies.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (domainFilter != null && dom != domainFilter) continue;
            if (LatestAt(domainPolicies[dom], asOf) is { } domPolicy)
            {
                (list ??= []).Add(new SkillRustPolicyView(
                    domPolicy.GraceTicks, domPolicy.TicksPerDecay, domPolicy.FloorMode,
                    domPolicy.FloorLevel, domPolicy.Tick)
                {
                    SkillDomain = dom,
                    Milestones = domPolicy.Milestones?.ToArray()
                });
            }
        }
        return list?.ToArray();
    }

    public SkillStatusView SkillStatus(SkillQuery? query)
    {
        var q = query ?? new();
        if (q.ActorId != null) ModuleCatalog.CheckId(q.ActorId, "actorId");
        if (q.SkillDomain != null) ModuleCatalog.CheckId(q.SkillDomain, "skillDomain");
        if (q.AsOfTick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative asOfTick within bounds.");
        long asOf = q.AsOfTick ?? Tick;

        var rows = skills.Values
            .Where(s => (q.ActorId == null || s.ActorId == q.ActorId) &&
                        (q.SkillDomain == null || s.SkillDomain == q.SkillDomain))
            .OrderBy(s => s.ActorId, StringComparer.Ordinal)
            .ThenBy(s => s.SkillDomain, StringComparer.Ordinal)
            .Select(s => EvaluateSkillView(s, asOf))
            .ToArray();
        var policies = BuildActivePoliciesView(asOf, q.SkillDomain);
        return new(Tick, rows) { RustPolicies = policies };
    }

    public ApprenticeshipStatusView ApprenticeshipStatus(ApprenticeshipQuery? query)
    {
        var q = query ?? new();
        if (q.ContractId != null) ModuleCatalog.CheckId(q.ContractId, "contractId");
        if (q.ActorId != null) ModuleCatalog.CheckId(q.ActorId, "actorId");
        if (q.Status != null) ModuleCatalog.CheckId(q.Status, "status");

        var rows = contracts.Values
            .Where(c => (q.ContractId == null || c.ContractId == q.ContractId) &&
                        (q.ActorId == null || c.MasterId == q.ActorId || c.ApprenticeId == q.ActorId) &&
                        (q.Status == null || c.Status == q.Status))
            .OrderBy(c => c.ContractId, StringComparer.Ordinal)
            .Select(c => c.View())
            .ToArray();
        return new(Tick, rows);
    }

    public CrewProjectStatusView CrewProjectStatus(CrewProjectQuery? query)
    {
        var q = query ?? new();
        if (q.ProjectId != null) ModuleCatalog.CheckId(q.ProjectId, "projectId");
        if (q.ActorId != null) ModuleCatalog.CheckId(q.ActorId, "actorId");

        var rows = projects.Values
            .Where(p => (q.ProjectId == null || p.ProjectId == q.ProjectId) &&
                        (q.ActorId == null || p.CoordinatorId == q.ActorId ||
                         p.OrderedStages.Any(s => s.AssignedActor == q.ActorId) ||
                         p.AllCommits.Any(c => c.ContributorId == q.ActorId)))
            .OrderBy(p => p.ProjectId, StringComparer.Ordinal)
            .Select(p =>
            {
                var blockedBy = new Dictionary<string, string?>(StringComparer.Ordinal);
                string? FindBlocker(StageState st)
                {
                    if (blockedBy.TryGetValue(st.StageId, out string? cached)) return cached;
                    string? found = null;
                    foreach (string depId in st.DependsOn)
                    {
                        var dep = p.Stages[depId];
                        if (dep.Status == "completed") continue;
                        found = dep.Status == "paused" ? depId : (FindBlocker(dep) ?? depId);
                        if (found != null) break;
                    }
                    blockedBy[st.StageId] = found;
                    return found;
                }
                var stageViews = p.OrderedStages.Select(st =>
                {
                    string? blk = st.Status == "completed" ? null : FindBlocker(st);
                    var mats = st.Materials.Select(m =>
                        new CrewMaterialProgressView(m.Good, m.RequiredUnits, st.CommittedByGood.GetValueOrDefault(m.Good)))
                        .ToArray();
                    return new CrewStageView(
                        st.StageId, st.SkillDomain, st.MinSkillLevel, st.Site, st.Status, st.AssignedActor,
                        blk, st.PausedReason, mats, st.DependsOn.ToArray(), st.CompletedTick);
                }).ToArray();
                var commitViews = p.AllCommits.Select(c => c.View()).ToArray();
                return new CrewProjectView(p.ProjectId, p.CoordinatorId, p.Title, p.Status,
                    p.CreatedTick, p.CompletedTick, stageViews, commitViews);
            })
            .ToArray();
        return new(Tick, rows);
    }

    public SkillsImage Capture() => new(
        ordered.ToArray(),
        skills.Values
            .OrderBy(s => s.ActorId, StringComparer.Ordinal)
            .ThenBy(s => s.SkillDomain, StringComparer.Ordinal)
            .Select(s =>
            {
                bool emitProfile = s.TalentHistory.Count > 0 || s.StartingLevel != null || rustPolicyEventCount > 0;
                return emitProfile
                    ? new SkillBounds(s.ActorId, s.SkillDomain, s.Level, s.LastPracticeTick, s.Completions)
                    {
                        TalentBps = s.TalentHistory.Count > 0 ? s.CurrentTalentBps : null,
                        TalentSource = s.CurrentTalentSource,
                        StartingLevel = s.StartingLevel,
                        StartingSource = s.StartingSource,
                        StartingTick = s.StartingTick,
                        PeakLevel = s.PeakLevel
                    }
                    : new SkillBounds(s.ActorId, s.SkillDomain, s.Level, s.LastPracticeTick, s.Completions);
            })
            .ToArray(),
        retiredAfterCount.Count == 0 ? null : new Dictionary<string, int>(retiredAfterCount, StringComparer.Ordinal),
        BuildActivePoliciesView(Tick));

    public static SkillsBook Restore(
        SkillsImage image,
        ActorIdentities ids,
        Social? social,
        LifecycleBook? lifecycle,
        AccountLedger? economy,
        Commerce? commerce,
        Workday? workday,
        Behavior? behavior,
        Institution? institution,
        IReadOnlyDictionary<string, long> retiredWithoutExit)
    {
        if (image?.Events == null || image.Skills == null)
            throw new InvalidDataException("Missing skills checkpoint state.");
        foreach (var bs in image.Skills)
        {
            if (bs == null || !ModuleCatalog.ValidId(bs.ActorId) || !ModuleCatalog.ValidId(bs.SkillDomain) ||
                !ids.Known(bs.ActorId) || bs.Level is < 0 or > 1000 || bs.Completions < 0 ||
                (bs.Completions == 0 && bs.StartingLevel == null && bs.TalentBps == null) ||
                bs.LastPracticeTick is < 0 or > MaxTick ||
                bs.TalentBps is not (null or (>= MinTalentBps and <= MaxTalentBps)) ||
                (bs.TalentSource != null && (!ValidSingleLineSource(bs.TalentSource) || bs.TalentBps == null)) ||
                bs.StartingLevel is not (null or (>= 1 and <= 1000)) ||
                (bs.StartingLevel != null
                    ? (!ValidSingleLineSource(bs.StartingSource) || bs.StartingTick is not (>= 0 and <= MaxTick))
                    : (bs.StartingSource != null || bs.StartingTick != null)) ||
                bs.PeakLevel is not (null or (>= 0 and <= 1000)))
                throw new InvalidDataException("Invalid or out-of-range skill bounds in checkpoint.");
        }
        if (image.RustPolicies != null)
        {
            if (image.RustPolicies.Length == 0)
                throw new InvalidDataException("Invalid empty skills rustPolicies array in checkpoint.");
            bool sawGlobal = false;
            string? prevDom = null;
            foreach (var rp in image.RustPolicies)
            {
                if (rp == null || rp.UpdatedTick is < 0 or > MaxTick ||
                    ValidateRustPolicy(rp.GraceTicks, rp.TicksPerDecay, rp.FloorMode, rp.FloorLevel, rp.Milestones) != null)
                    throw new InvalidDataException("Invalid skills rust policy entry in checkpoint.");
                if (rp.SkillDomain == null)
                {
                    if (sawGlobal || prevDom != null)
                        throw new InvalidDataException("Invalid skills rust policy ordering in checkpoint.");
                    sawGlobal = true;
                }
                else
                {
                    if (!ModuleCatalog.ValidId(rp.SkillDomain) ||
                        (prevDom != null && StringComparer.Ordinal.Compare(prevDom, rp.SkillDomain) >= 0))
                        throw new InvalidDataException("Invalid skills rust policy domain ordering in checkpoint.");
                    prevDom = rp.SkillDomain;
                }
            }
        }

        var book = new SkillsBook();
        if (image.RetiredCounts != null)
        {
            foreach (var (actorId, cut) in image.RetiredCounts)
            {
                if (!ids.Known(actorId) || !retiredWithoutExit.ContainsKey(actorId) ||
                    cut < 0 || cut > image.Events.Length)
                    throw new InvalidDataException("Invalid retired skills cutoff in checkpoint.");
                book.retiredAfterCount[actorId] = cut;
            }
        }

        var socEvents = social?.EventsSnapshot() ?? [];
        var lcEvents = lifecycle?.EventsSnapshot() ?? [];
        int socCursor = 0;
        int lcCursor = 0;
        var replaySoc = social == null ? null : new Social();
        var socExited = new HashSet<string>(StringComparer.Ordinal);
        var lcActive = new Dictionary<string, bool>(StringComparer.Ordinal);
        var lcNeedsCare = new Dictionary<string, bool>(StringComparer.Ordinal);
        var lcGuardian = new Dictionary<string, string?>(StringComparer.Ordinal);
        var depCount = new Dictionary<string, int>(StringComparer.Ordinal);
        var expectedTrades = new List<Trade>();
        int expectedPayments = 0;

        string? VerifyReceipt(string sourceKind, string receiptId, string actorId, long atTick)
        {
            int slash = receiptId.LastIndexOf('/');
            if (slash <= 0 || slash >= receiptId.Length - 1) return null;
            string prefix = receiptId[..slash];
            string suffix = receiptId[(slash + 1)..];
            if (sourceKind == "workday")
            {
                if (prefix != actorId || workday == null || !workday.IsScheduledWorker(actorId) ||
                    !long.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out long trip) ||
                    economy == null || !economy.HasCompletedWorkdayTrip(actorId, trip))
                    return null;
                return actorId + "/" + trip.ToString(CultureInfo.InvariantCulture);
            }
            if (behavior == null || !behavior.HasVerifiedCompletion(prefix, suffix, actorId, atTick))
                return null;
            return prefix + "/" + suffix;
        }

        bool IsWorkdayScheduled(string actorId) => workday?.IsScheduledWorker(actorId) == true;

        void CheckParticipantFree(string actorId, long atTick)
        {
            if (IsWorkdayScheduled(actorId))
                throw new InvalidDataException("Workday worker overlap on skills shift.");
            if (replaySoc?.Attending(actorId, atTick) == true)
                throw new InvalidDataException("Social instruction overlap on skills shift.");
            if (commerce?.HasSkillsOrShiftWorkAt(actorId, atTick) == true)
                throw new InvalidDataException("Commerce shift overlap on skills shift.");
            if (institution?.Worked(actorId, atTick) == true)
                throw new InvalidDataException("Institution service/instruction overlap on skills shift.");
            if (behavior?.HasSkillsRestoreConflict(actorId, atTick) == true)
                throw new InvalidDataException("Behavior timeline overlap on skills shift.");
        }

        try
        {
            for (int rowIndex = 0; rowIndex < image.Events.Length; rowIndex++)
            {
                var row = image.Events[rowIndex];
                if (row == null) throw new InvalidDataException("Null skills journal entry.");
                int populated =
                    (row.Gain != null ? 1 : 0) +
                    (row.StartApprentice != null ? 1 : 0) +
                    (row.ApprenticeShift != null ? 1 : 0) +
                    (row.ManageApprentice != null ? 1 : 0) +
                    (row.CreateProject != null ? 1 : 0) +
                    (row.AssignCrew != null ? 1 : 0) +
                    (row.CommitPool != null ? 1 : 0) +
                    (row.CompleteStage != null ? 1 : 0) +
                    (row.ManageProject != null ? 1 : 0) +
                    (row.RustPolicy != null ? 1 : 0) +
                    (row.Talent != null ? 1 : 0) +
                    (row.StartingSkill != null ? 1 : 0);
                if (populated != 1)
                    throw new InvalidDataException("Skills journal entry must carry exactly one operation.");
                if (row.SocialCount is not int sc || row.LifecycleCount is not int lc)
                    throw new InvalidDataException("Missing cross-module event counters on skills journal entry.");
                if (sc < socCursor || sc > socEvents.Length || lc < lcCursor || lc > lcEvents.Length)
                    throw new InvalidDataException("Skills checkpoint module counters are out of order.");

                long entryTick = TryEntryTick(row)!.Value;

                while (socCursor < sc)
                {
                    var ev = socEvents[socCursor++];
                    if (ev.Tick > entryTick)
                        throw new InvalidDataException("Skills social counter ahead of entry tick.");
                    if (!replaySoc!.Apply(ev, ids, null, restoring: true))
                        throw new InvalidDataException("Inconsistent social history during skills restore.");
                    if (ev.Kind == "exit")
                    {
                        socExited.Add(ev.ActorId);
                        depCount[ev.ActorId] = depCount.GetValueOrDefault(ev.ActorId) + 1;
                    }
                }
                if (socCursor < socEvents.Length && socEvents[socCursor].Tick < entryTick)
                    throw new InvalidDataException("Skills social counter trails prior social history.");

                while (lcCursor < lc)
                {
                    var ev = lcEvents[lcCursor++];
                    if (ev.Tick > entryTick)
                        throw new InvalidDataException("Skills lifecycle counter ahead of entry tick.");
                    switch (ev.Kind)
                    {
                        case "seed" or "birth":
                            lcNeedsCare[ev.ActorId] = ev.NeedsCare ?? (ev.Kind == "birth");
                            lcActive[ev.ActorId] = true;
                            lcGuardian[ev.ActorId] = ev.GuardianId;
                            break;
                        case "arrive":
                        {
                            if (lcActive.ContainsKey(ev.ActorId))
                            {
                                bool nextCare = ev.NeedsCare ?? lcNeedsCare.GetValueOrDefault(ev.ActorId);
                                lcNeedsCare[ev.ActorId] = nextCare;
                                lcActive[ev.ActorId] = true;
                                if (!nextCare) lcGuardian[ev.ActorId] = null;
                                else if (ev.GuardianId != null) lcGuardian[ev.ActorId] = ev.GuardianId;
                            }
                            else
                            {
                                lcNeedsCare[ev.ActorId] = ev.NeedsCare ?? false;
                                lcActive[ev.ActorId] = true;
                                lcGuardian[ev.ActorId] = ev.GuardianId;
                            }
                            break;
                        }
                        case "stage":
                        {
                            bool nextCare = ev.NeedsCare ?? lcNeedsCare.GetValueOrDefault(ev.ActorId);
                            lcNeedsCare[ev.ActorId] = nextCare;
                            if (!nextCare) lcGuardian[ev.ActorId] = null;
                            else if (ev.GuardianId != null) lcGuardian[ev.ActorId] = ev.GuardianId;
                            break;
                        }
                        case "assignGuardian":
                            lcNeedsCare[ev.ActorId] = true;
                            if (ev.GuardianId != null) lcGuardian[ev.ActorId] = ev.GuardianId;
                            break;
                        case "handoffCare":
                            if (ev.GuardianId != null) lcGuardian[ev.ActorId] = ev.GuardianId;
                            break;
                        case "migrate":
                            lcActive[ev.ActorId] = false;
                            lcGuardian[ev.ActorId] = null;
                            depCount[ev.ActorId] = depCount.GetValueOrDefault(ev.ActorId) + 1;
                            break;
                        case "death":
                            lcActive[ev.ActorId] = false;
                            lcNeedsCare[ev.ActorId] = false;
                            lcGuardian[ev.ActorId] = null;
                            foreach (var depId in lcGuardian.Keys.Where(k => lcGuardian[k] == ev.ActorId).ToArray())
                                lcGuardian[depId] = null;
                            depCount[ev.ActorId] = depCount.GetValueOrDefault(ev.ActorId) + 1;
                            break;
                    }
                }
                if (lcCursor < lcEvents.Length && lcEvents[lcCursor].Tick < entryTick)
                    throw new InvalidDataException("Skills lifecycle counter trails prior lifecycle history.");

                int? DepSeq(string a)
                {
                    if (socExited.Contains(a) || lcActive.TryGetValue(a, out bool act) && !act)
                        return null;
                    if (retiredWithoutExit.TryGetValue(a, out long rt))
                    {
                        bool hasCut = book.retiredAfterCount.TryGetValue(a, out int cut);
                        if (hasCut ? (rowIndex >= cut || entryTick > rt) : entryTick >= rt)
                            return null;
                    }
                    return depCount.GetValueOrDefault(a);
                }

                bool applied = row switch
                {
                    { Gain: { } g } => book.RecordSkillGain(
                        g, ids.Known, DepSeq, VerifyReceipt, 0, 0, sc, lc, restore: true),
                    { StartApprentice: { } s } => book.StartApprenticeship(
                        s, economy, commerce, ids.Known, DepSeq, IsWorkdayScheduled, 0, 0, sc, lc, restore: true,
                        t => { if (t != null) expectedTrades.Add(t); }),
                    { ApprenticeShift: { } sh } => book.CompleteShift(
                        sh, economy, commerce, ids.Known, DepSeq, CheckParticipantFree, _ => { }, 0, 0, sc, lc, restore: true,
                        t => expectedTrades.Add(t), () => expectedPayments++),
                    { ManageApprentice: { } ma } => book.ManageApprenticeship(
                        ma, economy, commerce, ids.Known, DepSeq, IsWorkdayScheduled, 0, 0, sc, lc, restore: true,
                        t => expectedTrades.Add(t)),
                    { CreateProject: { } cp } => book.CreateCrewProject(
                        cp, ids.Known, DepSeq, 0, 0, sc, lc, restore: true),
                    { AssignCrew: { } ac } => book.AssignCrewMember(
                        ac, ids.Known, DepSeq, IsWorkdayScheduled, 0, 0, sc, lc, restore: true),
                    { CommitPool: { } cm } => book.CommitCrewPool(
                        cm, commerce, ids.Known, DepSeq, 0, 0, sc, lc, restore: true,
                        t => expectedTrades.Add(t)),
                    { CompleteStage: { } cs } => book.CompleteCrewStage(
                        cs, commerce, ids.Known, DepSeq, CheckParticipantFree, _ => { }, 0, 0, sc, lc, restore: true,
                        t => expectedTrades.Add(t)),
                    { ManageProject: { } mp } => book.ManageCrewProject(
                        mp, commerce, ids.Known, DepSeq, 0, 0, sc, lc, restore: true,
                        t => expectedTrades.Add(t)),
                    { RustPolicy: { } rp } => book.SetSkillRustPolicy(rp, 0, 0, sc, lc, restore: true),
                    { Talent: { } tl } => book.SetSkillTalent(tl, ids.Known, DepSeq, 0, 0, sc, lc, restore: true),
                    { StartingSkill: { } ss } => book.SetStartingSkill(ss, ids.Known, DepSeq, 0, 0, sc, lc, restore: true),
                    _ => false
                };
                if (!applied)
                    throw new InvalidDataException("Duplicate skills event in checkpoint.");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException or OverflowException)
        {
            throw new InvalidDataException("Invalid skills history in checkpoint.", ex);
        }

        if ((economy?.ApprenticeshipPaymentCount ?? 0) != expectedPayments)
            throw new InvalidDataException("Unmatched apprenticeship ledger payment in checkpoint.");

        var actualTrades = commerce?.SkillsTrades.ToArray() ?? [];
        if (actualTrades.Length != expectedTrades.Count)
            throw new InvalidDataException("Orphaned or missing skills commerce trade in checkpoint.");
        for (int i = 0; i < expectedTrades.Count; i++)
        {
            if (actualTrades[i] != expectedTrades[i])
                throw new InvalidDataException("Skills commerce ledger mismatch in checkpoint.");
        }

        while (socCursor < socEvents.Length)
        {
            var ev = socEvents[socCursor++];
            if (ev.Kind == "exit") socExited.Add(ev.ActorId);
        }
        while (lcCursor < lcEvents.Length)
        {
            var ev = lcEvents[lcCursor++];
            if (ev.Kind is "migrate" or "death") lcActive[ev.ActorId] = false;
            else if (ev.Kind is "arrive" or "seed" or "birth") lcActive[ev.ActorId] = true;
        }
        foreach (var proj in book.projects.Values)
        {
            if (proj.Status != "active") continue;
            if (socExited.Contains(proj.CoordinatorId) ||
                (lcActive.TryGetValue(proj.CoordinatorId, out bool act) && !act) ||
                retiredWithoutExit.ContainsKey(proj.CoordinatorId))
                throw new InvalidDataException("Active crew project coordinator has departed in checkpoint.");
        }

        var rebuilt = book.Capture();
        if (!rebuilt.Skills.SequenceEqual(image.Skills))
            throw new InvalidDataException("Tampered or mismatched skill mastery summary in checkpoint.");
        if (!SameRustPolicies(rebuilt.RustPolicies, image.RustPolicies))
            throw new InvalidDataException("Tampered or mismatched skill rust policy summary in checkpoint.");
        return book;
    }
}
