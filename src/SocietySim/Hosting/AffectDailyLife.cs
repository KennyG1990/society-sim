using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

/// <summary>Configures when a passive Behavior need percent level contributes to an actor's target morale.</summary>
public sealed record MoodNeedRule(
    string NeedId,
    int MinPercent,
    int MaxPercent,
    int Contribution,
    string? Code = null);

/// <summary>Configures a deterministic host-offered response option when an actor enters a mood stage.</summary>
public sealed record MoodStageOption(
    string OptionId,
    int BaseWeight = 100,
    string[]? PreferredTags = null,
    string[]? AvoidedTags = null,
    int TagBonus = 50,
    int TagPenalty = 50,
    int? MinCaution = null,
    int? MaxCaution = null,
    int? MinLoyalty = null,
    int? MaxLoyalty = null,
    int? MinSelfInterest = null,
    int? MaxSelfInterest = null,
    int? MinHonesty = null,
    int? MaxHonesty = null,
    int DispositionBonus = 40);

/// <summary>Configures a morale threshold stage with minimum dwell time, warning delay, exit hysteresis, and options.</summary>
public sealed record MoodStageRule(
    string StageId,
    int ThresholdMorale,
    long MinDurationTicks,
    long? WarningAfterTicks = null,
    int? ExitMorale = null,
    string Direction = "atOrBelow",
    MoodStageOption[]? Options = null);

/// <summary>Configures relation-weighted loss spreading across active survivors when a death or loss occurs.</summary>
public sealed record MoodLossSpreadPolicy(
    string CauseCode,
    int? BaseStrength = null,
    long? DurationTicks = null,
    int CloseKinWeightBps = 10_000,
    int CloseFriendWeightBps = 7_500,
    int AcquaintanceWeightBps = 3_000,
    int StrangerWeightBps = 0,
    int RivalWeightBps = 0,
    int CloseFriendAffinity = 40,
    int CloseFriendTrust = 75,
    int AcquaintanceAffinity = 10,
    int AcquaintanceTrust = 60,
    int MaxAffectedActors = 64);

/// <summary>Configures daily-life baseline morale, clock-scaled drift speed, need rules, stages, and loss spreading.</summary>
public sealed record MoodPolicyRequest(
    long Tick,
    int BaselineMorale = 50,
    int RisePerWindow = 1,
    int FallPerWindow = 1,
    long SpeedWindowTicks = 1,
    MoodNeedRule[]? NeedRules = null,
    MoodStageRule[]? Stages = null,
    MoodLossSpreadPolicy? LossSpread = null,
    string? EventId = null);

/// <summary>Defines a host-authored daily mood cause code with strength, duration, and repeat stacking rules.</summary>
public sealed record MoodCauseDefinitionRequest(
    string Code,
    int Strength,
    long DurationTicks,
    string RepeatMode = "replace",
    int MaxStacks = 1,
    int? MaxTotalContribution = null,
    bool Private = false);

/// <summary>Applies a defined daily mood cause to an actor or spreads a weighted loss across connected peers.</summary>
public sealed record MoodCauseRecordRequest(
    string EventId,
    long Tick,
    string ActorId,
    string Code,
    int? Strength = null,
    long? DurationTicks = null,
    string? EvidenceId = null,
    string? OtherActorId = null,
    string? Site = null,
    bool? Private = null,
    bool SpreadByRelation = false);

/// <summary>Advances daily mood drift, need evaluation, and stage timers up to the given tick.</summary>
public sealed record AdvanceMoodRequest(long Tick, string[]? ActorIds = null, string? EventId = null);

/// <summary>Explains one active contribution toward an actor's target morale.</summary>
public sealed record MoodReasonView(
    string Code,
    string Source,
    int Contribution,
    int Stacks = 1,
    long? UntilTick = null,
    string? OtherActorId = null,
    string? Site = null,
    bool Private = false);

/// <summary>Describes an actor's current warning or active mood stage state.</summary>
public sealed record MoodStageView(
    string StageId,
    string State,
    long ElapsedTicks,
    long? EnteredAtTick = null,
    string? ChosenOptionId = null);

/// <summary>Summarizes one actor's mood transition produced by advancing daily mood.</summary>
public sealed record MoodAdvanceActorView(
    string ActorId,
    int PreviousMorale,
    int Morale,
    int BaselineMorale,
    int TargetMorale,
    int UncappedTargetMorale,
    MoodReasonView[] Reasons,
    MoodStageView[] Stages);

/// <summary>Summarizes a daily mood advance batch and any triggered warnings or stage transitions.</summary>
public sealed record MoodAdvanceView(
    long Tick,
    int ActorsEvaluated,
    int WarningsTriggered,
    int StagesEntered,
    int StagesExited,
    MoodAdvanceActorView[] Actors)
{
    public bool Applied { get; init; } = true;
}

internal sealed record DailyCauseStackState(
    int Strength,
    long AppliedTick,
    long UntilTick,
    bool Private);

internal sealed record DailyCauseBucketState(
    string Code,
    string Source,
    DailyCauseStackState[] Stacks,
    string? OtherActorId = null,
    string? Site = null)
{
    // Only there if a private cause changed what others would see otherwise.
    public DailyPublicCauseState? Public { get; init; }
}

internal sealed record DailyPublicCauseState(string Source, DailyCauseStackState[] Stacks);

internal sealed record DailyActorImage(
    string ActorId,
    long LastMoodTick,
    int CurrentMorale,
    long MoveAccumulator,
    int MoveDirection,
    int PublicMorale,
    long PublicMoveAccumulator,
    int PublicMoveDirection,
    int LastTargetMorale,
    int LastUncappedTargetMorale,
    bool Departed,
    DailyCauseBucketState[] ActiveCauses,
    MoodReasonView[] LastReasons,
    MoodStageView[] StageStates,
    MoodStageView[] PublicStageStates,
    bool? PrivateOnly = null);

internal sealed record DailyRecentEventImage(string EventId, string PayloadHash);

internal sealed record DailyRecentAdvanceImage(
    string EventId,
    string PayloadHash,
    long Tick,
    int ActorsEvaluated,
    int WarningsTriggered,
    int StagesEntered,
    int StagesExited);

internal sealed record AffectDailyImage(
    long Tick,
    MoodCauseDefinitionRequest[] Definitions,
    DailyActorImage[] Actors,
    DailyRecentEventImage[] RecentEvents,
    string Digest,
    MoodPolicyRequest? Policy = null,
    DailyRecentAdvanceImage[]? RecentAdvances = null);

/// <summary>Host-configured daily-life mood subsystem attached lazily to AffectBook when daily mood APIs are used.</summary>
internal sealed class AffectDailyBook
{
    internal const long MaxTick = 1_000_000_000_000L;
    internal const int MaxCauseDefinitions = 256;
    internal const int MaxNeedRules = 64;
    internal const int MaxStages = 32;
    internal const int MaxStageOptions = 32;
    internal const int MaxOptionTags = 32;
    internal const int MaxActorActiveCauses = 64;
    private static readonly Limit CauseDefinitionLimit = new("moodCauses", MaxCauseDefinitions);
    private static readonly Limit ActiveCauseLimit = new("activeMoodCauses", MaxActorActiveCauses, "actor");
    internal LimitUse[] Limits() =>
        [CauseDefinitionLimit.Use(definitions.Count), ActiveCauseLimit.Fullest(actors.Select(a => (a.Key, ActiveCauses(a.Value, Tick))))];
    internal const int MaxStacksLimit = 16;
    internal const long MaxDurationTicks = 10_000_000L;
    internal const int MaxRecentEvents = 4096;
    internal const int MaxRecentAdvances = 256;
    internal const int MaxActorsPerAdvance = 4096;

    internal sealed record DailyDelta(
        long Tick,
        string Kind,
        string ActorId,
        string? OtherActorId,
        string? SiteId,
        string? SubjectId,
        string? ReferenceId,
        long? Amount,
        bool Private);

    private sealed class CauseBucket(string code, string source, string? otherActorId, string? site)
    {
        public string Code { get; } = code;
        public string Source { get; set; } = source;
        public string? OtherActorId { get; } = otherActorId;
        public string? Site { get; } = site;
        public List<DailyCauseStackState> Stacks { get; } = [];
        // What there would be without the private causes. Null as long as it's simply the public ones among the stacks.
        public CauseBucket? Public { get; set; }

        public bool ActiveAt(long tick) => Stacks.Any(s => s.UntilTick > tick) || Public != null && Public.Stacks.Any(s => s.UntilTick > tick);

        public CauseBucket Seen()
        {
            if (Public != null) return Public;
            var seen = new CauseBucket(Code, Source, OtherActorId, Site);
            seen.Stacks.AddRange(Stacks.Where(s => !s.Private));
            return seen;
        }

        public void KeepIfDifferent(CauseBucket seen)
        {
            var among = Stacks.Where(s => !s.Private);
            Public = seen.Stacks.Count == 0 || seen.Source == Source && seen.Stacks.SequenceEqual(among) ? null : seen;
        }

        public CauseBucket Clone()
        {
            var copy = new CauseBucket(Code, Source, OtherActorId, Site) { Public = Public?.Clone() };
            copy.Stacks.AddRange(Stacks);
            return copy;
        }
    }

    private sealed class StageState(string stageId)
    {
        public string StageId { get; } = stageId;
        public string State { get; set; } = "inactive";
        public long ElapsedTicks { get; set; }
        public long? EnteredAtTick { get; set; }
        public string? ChosenOptionId { get; set; }

        public StageState Clone() => new(StageId)
        {
            State = State,
            ElapsedTicks = ElapsedTicks,
            EnteredAtTick = EnteredAtTick,
            ChosenOptionId = ChosenOptionId
        };

        public MoodStageView ToView() => new(StageId, State, ElapsedTicks, EnteredAtTick, ChosenOptionId);
    }

    private sealed class ActorMoodState(string actorId, int baselineMorale, long atTick)
    {
        public string ActorId { get; } = actorId;
        public long LastMoodTick { get; set; } = atTick;
        public int CurrentMorale { get; set; } = baselineMorale;
        public long MoveAccumulator { get; set; }
        public int MoveDirection { get; set; }
        public int PublicMorale { get; set; } = baselineMorale;
        public long PublicMoveAccumulator { get; set; }
        public int PublicMoveDirection { get; set; }
        public int LastTargetMorale { get; set; } = baselineMorale;
        public int LastUncappedTargetMorale { get; set; } = baselineMorale;
        public bool Departed { get; set; }
        public bool PrivateOnly { get; set; }
        public Dictionary<(string Code, string? OtherActorId, string? Site), CauseBucket> Causes { get; } = [];
        public Dictionary<string, StageState> Stages { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, StageState> PublicStages { get; } = new(StringComparer.Ordinal);
        public List<MoodReasonView> LastReasons { get; } = [];

        public ActorMoodState Clone()
        {
            var copy = new ActorMoodState(ActorId, CurrentMorale, LastMoodTick)
            {
                MoveAccumulator = MoveAccumulator,
                MoveDirection = MoveDirection,
                PublicMorale = PublicMorale,
                PublicMoveAccumulator = PublicMoveAccumulator,
                PublicMoveDirection = PublicMoveDirection,
                LastTargetMorale = LastTargetMorale,
                LastUncappedTargetMorale = LastUncappedTargetMorale,
                Departed = Departed,
                PrivateOnly = PrivateOnly
            };
            foreach (var (k, b) in Causes) copy.Causes[k] = b.Clone();
            foreach (var (k, s) in Stages) copy.Stages[k] = s.Clone();
            foreach (var (k, s) in PublicStages) copy.PublicStages[k] = s.Clone();
            copy.LastReasons.AddRange(LastReasons);
            return copy;
        }

        public ActorMoodState CloneForMoraleOnly()
        {
            var copy = new ActorMoodState(ActorId, CurrentMorale, LastMoodTick)
            {
                MoveAccumulator = MoveAccumulator,
                MoveDirection = MoveDirection,
                PublicMorale = PublicMorale,
                PublicMoveAccumulator = PublicMoveAccumulator,
                PublicMoveDirection = PublicMoveDirection,
                LastTargetMorale = LastTargetMorale,
                LastUncappedTargetMorale = LastUncappedTargetMorale,
                Departed = Departed,
                PrivateOnly = PrivateOnly
            };
            foreach (var (k, b) in Causes) copy.Causes[k] = b.Clone();
            return copy;
        }
    }

    private sealed record AdvanceCounters(int Warnings, int Entered, int Exited)
    {
        public int Warnings { get; set; } = Warnings;
        public int Entered { get; set; } = Entered;
        public int Exited { get; set; } = Exited;
    }

    private readonly Dictionary<string, MoodCauseDefinitionRequest> definitions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ActorMoodState> actors = new(StringComparer.Ordinal);
    private readonly Queue<string> recentQueue = [];
    private readonly Dictionary<string, string> recentHashes = new(StringComparer.Ordinal);
    private readonly Queue<string> advanceQueue = [];
    private readonly Dictionary<string, DailyRecentAdvanceImage> advanceCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Tick, bool Active, int OwnMorale, int PubMorale)> quickCache = new(StringComparer.Ordinal);

    private MoodPolicyRequest? policy;
    private MoodNeedRule[] resolvedNeedRules = [];
    private string[] resolvedNeedCodes = [];
    private MoodStageRule[] resolvedStages = [];
    private Dictionary<string, MoodStageRule> stageById = new(StringComparer.Ordinal);

    public long Tick { get; private set; }
    internal int Version { get; private set; }
    internal bool HasPolicy => policy != null;
    internal bool HasLossSpread => policy?.LossSpread != null;
    internal bool HasEvent(string eventId) => recentHashes.ContainsKey(eventId);

    private static string CanonicalHash<T>(T value) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, EngineSession.Json)));

    private static void CheckTick(long tick)
    {
        if (tick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative affect tick within bounds.");
    }

    private bool CheckIdempotentOp(string eventId, string payloadHash, bool commit, out bool replayed)
    {
        if (recentHashes.TryGetValue(eventId, out string? existing))
        {
            if (!StringComparer.Ordinal.Equals(existing, payloadHash))
                throw new InvalidOperationException($"Mood event ID '{eventId}' already identifies a different request.");
            replayed = true;
            return false;
        }
        replayed = false;
        if (commit)
            RecordRecentHash(eventId, payloadHash);
        return true;
    }

    private void RecordRecentHash(string eventId, string payloadHash)
    {
        if (recentHashes.ContainsKey(eventId)) return;
        recentQueue.Enqueue(eventId);
        recentHashes[eventId] = payloadHash;
        while (recentQueue.Count > MaxRecentEvents)
        {
            string oldest = recentQueue.Dequeue();
            recentHashes.Remove(oldest);
            advanceCache.Remove(oldest);
        }
    }

    internal void InvalidateQuickCache(string? actorId = null)
    {
        if (actorId == null) quickCache.Clear();
        else quickCache.Remove(actorId);
    }

    private void RecordRecentAdvance(string eventId, string payloadHash, MoodAdvanceView view)
    {
        RecordRecentHash(eventId, payloadHash);
        if (advanceCache.ContainsKey(eventId)) return;
        while (advanceQueue.Count > 0 && (!advanceCache.ContainsKey(advanceQueue.Peek()) || advanceCache.Count >= MaxRecentAdvances))
        {
            string oldest = advanceQueue.Dequeue();
            advanceCache.Remove(oldest);
        }
        advanceQueue.Enqueue(eventId);
        advanceCache[eventId] = new DailyRecentAdvanceImage(
            eventId,
            payloadHash,
            view.Tick,
            view.ActorsEvaluated,
            view.WarningsTriggered,
            view.StagesEntered,
            view.StagesExited);
    }

    private static string[] NormalizeOptionTags(string[]? tags, string label)
    {
        if (tags == null || tags.Length == 0) return [];
        if (tags.Length > MaxOptionTags)
            throw new ArgumentException($"Supply at most {MaxOptionTags} tags in {label}.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string t in tags)
        {
            ModuleCatalog.CheckId(t, label);
            if (!seen.Add(t))
                throw new ArgumentException($"Duplicate tag '{t}' in {label}.");
        }
        return [.. seen.Order(StringComparer.Ordinal)];
    }

    private static void ValidateDispRange(int? min, int? max, string name)
    {
        if (min is < 0 or > 100 || max is < 0 or > 100)
            throw new ArgumentException($"Supply {name} disposition bounds in 0..100.");
        if (min != null && max != null && min > max)
            throw new ArgumentException($"Minimum {name} cannot exceed maximum {name}.");
    }

    private static (MoodNeedRule[] Rules, string[] Codes, MoodStageRule[] Stages, Dictionary<string, MoodStageRule> StageMap)
        ValidatePolicy(MoodPolicyRequest req, IReadOnlyDictionary<string, MoodCauseDefinitionRequest> defs, bool restoring)
    {
        CheckTick(req.Tick);
        if (req.EventId != null)
        {
            ModuleCatalog.CheckId(req.EventId, "eventId");
            if (!restoring && req.EventId.StartsWith("auto/", StringComparison.Ordinal))
                throw new ArgumentException("Host eventId cannot use reserved 'auto/' prefix.");
        }
        if (req.BaselineMorale is < 0 or > 100)
            throw new ArgumentException("Supply baselineMorale in 0..100.");
        if (req.RisePerWindow is < 1 or > 100 || req.FallPerWindow is < 1 or > 100)
            throw new ArgumentException("Supply risePerWindow and fallPerWindow in 1..100.");
        if (req.SpeedWindowTicks is < 1 or > MaxDurationTicks)
            throw new ArgumentException($"Supply speedWindowTicks in 1..{MaxDurationTicks}.");

        var needRules = req.NeedRules == null ? [] : req.NeedRules.ToArray();
        if (needRules.Length > MaxNeedRules)
            throw new ArgumentException($"Supply at most {MaxNeedRules} need rules per mood policy.");
        var implicitCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in needRules)
        {
            if (r == null) throw new ArgumentException("Need rule cannot be null.");
            ModuleCatalog.CheckId(r.NeedId, "needId");
            if (r.Code != null) ModuleCatalog.CheckId(r.Code, "code");
            if (r.MinPercent is < 0 or > 100 || r.MaxPercent is < 0 or > 100 || r.MinPercent > r.MaxPercent)
                throw new ArgumentException($"Need rule '{r.NeedId}' bounds must satisfy 0 <= minPercent <= maxPercent <= 100.");
            if (r.Contribution == 0 || r.Contribution is < -100 or > 100)
                throw new ArgumentException($"Need rule '{r.NeedId}' contribution must be non-zero in -100..100.");
            if (r.Code == null)
                implicitCounts[r.NeedId] = implicitCounts.GetValueOrDefault(r.NeedId) + 1;
        }
        var byNeed = needRules.GroupBy(r => r.NeedId, StringComparer.Ordinal);
        foreach (var g in byNeed)
        {
            var sorted = g.OrderBy(r => r.MinPercent).ThenBy(r => r.MaxPercent).ToArray();
            for (int i = 1; i < sorted.Length; i++)
            {
                if (sorted[i].MinPercent <= sorted[i - 1].MaxPercent)
                    throw new ArgumentException($"Overlapping mood need bands for need '{g.Key}'.");
            }
        }
        var codes = new string[needRules.Length];
        var usedNeedCodes = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < needRules.Length; i++)
        {
            var r = needRules[i];
            string rawCode = r.Code ?? (implicitCounts.GetValueOrDefault(r.NeedId) == 1
                ? $"need:{r.NeedId}"
                : $"need:{r.NeedId}:{r.MinPercent}-{r.MaxPercent}");
            string code = rawCode.Length <= 256
                ? rawCode
                : $"need:{Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawCode)))[..32]}";
            ModuleCatalog.CheckId(code, "code");
            if (!usedNeedCodes.Add(code))
                throw new ArgumentException($"Duplicate mood need rule code '{code}'.");
            codes[i] = code;
        }

        var rawStages = req.Stages ?? [];
        if (rawStages.Length > MaxStages)
            throw new ArgumentException($"Supply at most {MaxStages} stages per mood policy.");
        var stageMap = new Dictionary<string, MoodStageRule>(StringComparer.Ordinal);
        var normalizedStages = new MoodStageRule[rawStages.Length];
        for (int i = 0; i < rawStages.Length; i++)
        {
            var st = rawStages[i] ?? throw new ArgumentException("Mood stage rule cannot be null.");
            ModuleCatalog.CheckId(st.StageId, "stageId");
            if (stageMap.ContainsKey(st.StageId))
                throw new ArgumentException($"Duplicate mood stageId '{st.StageId}'.");
            if (st.Direction is not ("atOrBelow" or "atOrAbove"))
                throw new ArgumentException("Stage direction must be 'atOrBelow' or 'atOrAbove'.");
            if (st.MinDurationTicks is < 0 or > MaxDurationTicks)
                throw new ArgumentException($"Stage minDurationTicks must be in 0..{MaxDurationTicks}.");
            if (st.MinDurationTicks == 0)
            {
                if (st.WarningAfterTicks is not (null or 0))
                    throw new ArgumentException("Zero-duration mood stages cannot define a nonzero warning delay.");
            }
            else if (st.WarningAfterTicks != null && (st.WarningAfterTicks < 0 || st.WarningAfterTicks >= st.MinDurationTicks))
            {
                throw new ArgumentException("Stage warningAfterTicks must satisfy 0 <= warningAfterTicks < minDurationTicks.");
            }

            if (st.Direction == "atOrBelow")
            {
                if (st.ThresholdMorale is < 0 or > 99)
                    throw new ArgumentException("ThresholdMorale for 'atOrBelow' stage must be in 0..99.");
                if (st.ExitMorale != null && (st.ExitMorale <= st.ThresholdMorale || st.ExitMorale > 100))
                    throw new ArgumentException("ExitMorale for 'atOrBelow' stage must exceed thresholdMorale and be <= 100.");
            }
            else
            {
                if (st.ThresholdMorale is < 1 or > 100)
                    throw new ArgumentException("ThresholdMorale for 'atOrAbove' stage must be in 1..100.");
                if (st.ExitMorale != null && (st.ExitMorale < 0 || st.ExitMorale >= st.ThresholdMorale))
                    throw new ArgumentException("ExitMorale for 'atOrAbove' stage must be >= 0 and below thresholdMorale.");
            }

            var rawOpts = st.Options ?? [];
            if (rawOpts.Length > MaxStageOptions)
                throw new ArgumentException($"Supply at most {MaxStageOptions} options per mood stage.");
            var seenOpts = new HashSet<string>(StringComparer.Ordinal);
            var normOpts = new MoodStageOption[rawOpts.Length];
            for (int j = 0; j < rawOpts.Length; j++)
            {
                var opt = rawOpts[j] ?? throw new ArgumentException("Mood stage option cannot be null.");
                ModuleCatalog.CheckId(opt.OptionId, "optionId");
                if (!seenOpts.Add(opt.OptionId))
                    throw new ArgumentException($"Duplicate optionId '{opt.OptionId}' in stage '{st.StageId}'.");
                if (opt.BaseWeight is < 1 or > 10_000)
                    throw new ArgumentException("Option baseWeight must be in 1..10000.");
                if (opt.TagBonus is < 0 or > 10_000 || opt.TagPenalty is < 0 or > 10_000 || opt.DispositionBonus is < 0 or > 10_000)
                    throw new ArgumentException("Option tag and disposition bonuses/penalties must be in 0..10000.");
                var pref = NormalizeOptionTags(opt.PreferredTags, "preferredTags");
                var avoid = NormalizeOptionTags(opt.AvoidedTags, "avoidedTags");
                ValidateDispRange(opt.MinCaution, opt.MaxCaution, "caution");
                ValidateDispRange(opt.MinLoyalty, opt.MaxLoyalty, "loyalty");
                ValidateDispRange(opt.MinSelfInterest, opt.MaxSelfInterest, "selfInterest");
                ValidateDispRange(opt.MinHonesty, opt.MaxHonesty, "honesty");
                normOpts[j] = opt with { PreferredTags = pref, AvoidedTags = avoid };
            }
            var normStage = st with { Options = normOpts };
            normalizedStages[i] = normStage;
            stageMap[st.StageId] = normStage;
        }

        if (req.LossSpread is { } ls)
        {
            ModuleCatalog.CheckId(ls.CauseCode, "lossSpread.causeCode");
            if (!defs.TryGetValue(ls.CauseCode, out var def))
                throw new ArgumentException($"LossSpread causeCode '{ls.CauseCode}' must be defined via defineMoodCause first.");
            int effectiveStrength = ls.BaseStrength ?? def.Strength;
            if (effectiveStrength >= 0 || effectiveStrength < -100)
                throw new ArgumentException("LossSpread base strength must be negative in -100..-1.");
            if (ls.DurationTicks is < 1 or > MaxDurationTicks)
                throw new ArgumentException($"LossSpread durationTicks must be in 1..{MaxDurationTicks}.");
            if (ls.CloseKinWeightBps is < 0 or > 10_000 ||
                ls.CloseFriendWeightBps is < 0 or > 10_000 ||
                ls.AcquaintanceWeightBps is < 0 or > 10_000 ||
                ls.StrangerWeightBps is < 0 or > 10_000 ||
                ls.RivalWeightBps is < 0 or > 10_000)
                throw new ArgumentException("LossSpread relation weights must be in 0..10000 bps.");
            if (ls.AcquaintanceAffinity is < 0 or > 100 || ls.CloseFriendAffinity is < 0 or > 100 ||
                ls.AcquaintanceAffinity > ls.CloseFriendAffinity ||
                ls.AcquaintanceTrust is < 0 or > 100 || ls.CloseFriendTrust is < 0 or > 100 ||
                ls.AcquaintanceTrust > ls.CloseFriendTrust)
                throw new ArgumentException("LossSpread friend and acquaintance thresholds must satisfy 0 <= acquaintance <= closeFriend <= 100.");
            if (ls.MaxAffectedActors is < 1 or > MaxActorsPerAdvance)
                throw new ArgumentException($"LossSpread maxAffectedActors must be in 1..{MaxActorsPerAdvance}.");
        }

        return (needRules, codes, normalizedStages, stageMap);
    }

    private static void ValidateCauseDefinition(MoodCauseDefinitionRequest req)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.Code, "code");
        if (req.Strength == 0 || req.Strength is < -100 or > 100)
            throw new ArgumentException("Mood cause strength must be non-zero in -100..100.");
        if (req.DurationTicks is < 1 or > MaxDurationTicks)
            throw new ArgumentException($"Mood cause durationTicks must be in 1..{MaxDurationTicks}.");
        if (req.RepeatMode is not ("replace" or "extend" or "stack"))
            throw new ArgumentException("Mood cause repeatMode must be 'replace', 'extend', or 'stack'.");
        int absStrength = Math.Abs(req.Strength);
        if (req.RepeatMode is "replace" or "extend")
        {
            if (req.MaxStacks != 1)
                throw new ArgumentException($"Mood cause repeatMode '{req.RepeatMode}' requires maxStacks == 1.");
            if (req.MaxTotalContribution != null && (req.MaxTotalContribution < absStrength || req.MaxTotalContribution > 100))
                throw new ArgumentException("Mood cause maxTotalContribution must be between |strength| and 100.");
        }
        else
        {
            if (req.MaxStacks is < 1 or > MaxStacksLimit)
                throw new ArgumentException($"Mood cause stack limit maxStacks must be in 1..{MaxStacksLimit}.");
            if (req.MaxTotalContribution != null && (req.MaxTotalContribution < absStrength || req.MaxTotalContribution > 100))
                throw new ArgumentException("Mood cause maxTotalContribution must be between |strength| and 100.");
        }
    }

    /// <summary>Defines or idempotently re-confirms a reusable daily mood cause code.</summary>
    public bool DefineCause(MoodCauseDefinitionRequest request)
    {
        ValidateCauseDefinition(request);
        if (definitions.TryGetValue(request.Code, out var prior))
        {
            if (prior == request) return false;
            throw new InvalidOperationException($"Mood cause '{request.Code}' is already defined differently.");
        }
        if (definitions.Count >= MaxCauseDefinitions)
            throw new InvalidOperationException(CauseDefinitionLimit.Reached());
        definitions[request.Code] = request;
        Version++;
        return true;
    }

    /// <summary>Sets or updates the world's daily mood baseline, drift speed, need rules, stages, and loss spread policy.</summary>
    public bool SetPolicy(
        MoodPolicyRequest request,
        IEnumerable<string> activeKnownActors,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        Action<DailyDelta> emitDelta)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (needRules, needCodes, normStages, stageMap) = ValidatePolicy(request, definitions, restoring: false);
        string? policyHash = null;
        if (request.EventId != null)
        {
            policyHash = CanonicalHash(new { Op = "setMoodPolicy", Request = request });
            if (!CheckIdempotentOp(request.EventId, policyHash, commit: false, out _))
                return false;
        }
        if (request.Tick < Tick)
            throw new ArgumentException("Daily mood policy tick cannot move backward.");

        InvalidateQuickCache();
        var oldPolicy = policy;
        if (oldPolicy != null)
        {
            var deltas = new List<DailyDelta>();
            var counters = new AdvanceCounters(0, 0, 0);
            var activeSet = activeKnownActors.Order(StringComparer.Ordinal).ToArray();
            foreach (string actorId in activeSet)
            {
                var st = GetOrCreateActor(actorId, oldPolicy.BaselineMorale, oldPolicy.Tick);
                AdvanceActorTo(st, request.Tick, oldPolicy, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
                    behavior, identities, social, legacyAffect, deltas, counters);
            }
            foreach (var d in deltas) emitDelta(d);
        }

        policy = request with
        {
            NeedRules = request.NeedRules == null ? null : needRules,
            Stages = normStages
        };
        resolvedNeedRules = needRules;
        resolvedNeedCodes = needCodes;
        resolvedStages = normStages;
        stageById = stageMap;

        long newW = request.SpeedWindowTicks;
        var postDeltas = new List<DailyDelta>();
        var postCounters = new AdvanceCounters(0, 0, 0);
        var activeActors = new HashSet<string>(activeKnownActors, StringComparer.Ordinal);
        foreach (string actorId in activeActors.Order(StringComparer.Ordinal))
        {
            var st = GetOrCreateActor(actorId, request.BaselineMorale, request.Tick);
            if (oldPolicy == null || oldPolicy.SpeedWindowTicks != newW)
            {
                st.MoveAccumulator = 0;
                st.MoveDirection = 0;
                st.PublicMoveAccumulator = 0;
                st.PublicMoveDirection = 0;
            }
            RecomputeActorStageSet(st, normStages, postDeltas, postCounters, request.Tick);
            EvaluateSnapshotAt(st, request.Tick, policy, needRules, needCodes, normStages,
                behavior, identities, social, legacyAffect, postDeltas, postCounters);
            NormalizeDirectionAccumulators(st, request.Tick, policy, needRules, needCodes, behavior, legacyAffect);
        }
        foreach (var st in actors.Values)
        {
            if (activeActors.Contains(st.ActorId)) continue;
            RecomputeActorStageSet(st, normStages, deltas: null, counters: null, request.Tick);
            if (oldPolicy == null || oldPolicy.SpeedWindowTicks != newW)
            {
                st.MoveAccumulator = 0;
                st.MoveDirection = 0;
                st.PublicMoveAccumulator = 0;
                st.PublicMoveDirection = 0;
            }
            var (depTarget, depUncapped, _) = ComputeTargets(st, st.LastMoodTick, policy, needRules, needCodes, behavior: null, legacyAffect, out var depReasons);
            st.LastTargetMorale = depTarget;
            st.LastUncappedTargetMorale = depUncapped;
            st.LastReasons.Clear();
            st.LastReasons.AddRange(depReasons);
        }
        foreach (var d in postDeltas) emitDelta(d);

        if (request.EventId != null && policyHash != null)
            RecordRecentHash(request.EventId, policyHash);
        Tick = Math.Max(Tick, request.Tick);
        Version++;
        return true;
    }

    /// <summary>Applies a single daily mood cause or relation-weighted loss spread at the specified tick.</summary>
    public bool RecordCause(
        MoodCauseRecordRequest request,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        IEnumerable<string> activeKnownActors,
        HashSet<string>? kinAndHousehold,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        Action<DailyDelta> emitDelta,
        out bool effectivePrivate,
        bool autoHook = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        effectivePrivate = false;
        ModuleCatalog.CheckId(request.EventId, "eventId");
        if (!autoHook && request.EventId.StartsWith("auto/", StringComparison.Ordinal))
            throw new ArgumentException("Affect event IDs starting with 'auto/' are reserved for engine hooks.");
        CheckTick(request.Tick);
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        ModuleCatalog.CheckId(request.Code, "code");
        if (request.EvidenceId != null) ModuleCatalog.CheckId(request.EvidenceId, "evidenceId");
        if (request.OtherActorId != null) ModuleCatalog.CheckId(request.OtherActorId, "otherActorId");
        if (request.Site != null) ModuleCatalog.CheckId(request.Site, "site");
        if (!isKnownActor(request.ActorId))
            throw new ArgumentException($"Unknown actor '{request.ActorId}'.");
        if (request.OtherActorId != null && !isKnownActor(request.OtherActorId))
            throw new ArgumentException($"Unknown otherActorId '{request.OtherActorId}'.");
        if (!definitions.TryGetValue(request.Code, out var def))
            throw new ArgumentException($"Mood cause '{request.Code}' is not defined.");
        effectivePrivate = request.Private ?? def.Private;

        int baseStrength = request.Strength ?? def.Strength;
        if (baseStrength == 0 || baseStrength is < -100 or > 100 || Math.Sign(baseStrength) != Math.Sign(def.Strength))
            throw new ArgumentException($"Override strength for '{request.Code}' must stay non-zero in -100..100 with matching sign.");
        long duration = request.DurationTicks ?? def.DurationTicks;
        if (duration is < 1 or > MaxDurationTicks)
            throw new ArgumentException($"Override durationTicks must be in 1..{MaxDurationTicks}.");

        string payloadHash = CanonicalHash(new { Op = "recordMoodCause", Request = request });
        if (!CheckIdempotentOp(request.EventId, payloadHash, commit: false, out _))
            return false;
        if (policy == null)
            throw new InvalidOperationException("Set a daily mood policy via setMoodPolicy before recording daily mood causes.");
        if (request.Tick < Tick)
            throw new ArgumentException("Daily mood cause tick cannot move backward.");

        if (request.SpreadByRelation)
        {
            if (request.OtherActorId != null)
                throw new ArgumentException("SpreadByRelation loss cause targets a lost actor via actorId; omit otherActorId.");
            var spreadPolicy = policy.LossSpread
                ?? throw new InvalidOperationException("Configure lossSpread on setMoodPolicy before spreading a loss.");
            InvalidateQuickCache();
            ApplyLossSpreadCore(
                request.Tick,
                request.ActorId,
                def,
                baseStrength,
                duration,
                effectivePrivate,
                request.Site,
                request.EventId,
                spreadPolicy,
                activeKnownActors,
                kinAndHousehold ?? [],
                behavior,
                identities,
                social,
                legacyAffect,
                emitDelta,
                request.EvidenceId);
            RecordRecentHash(request.EventId, payloadHash);
            Tick = Math.Max(Tick, request.Tick);
            Version++;
            return true;
        }

        if (activeDepSeq(request.ActorId) == null)
            throw new ArgumentException($"Actor '{request.ActorId}' has exited, migrated, or died.");

        EnsureCauseSlotAvailable(request.ActorId, def.Code, request.OtherActorId, request.Site, request.Tick);
        InvalidateQuickCache(request.ActorId);

        var deltas = new List<DailyDelta>();
        var counters = new AdvanceCounters(0, 0, 0);
        var st = GetOrCreateActor(request.ActorId, policy.BaselineMorale, Math.Min(request.Tick, policy.Tick), privateOnly: effectivePrivate);
        AdvanceActorTo(st, request.Tick, policy, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
            behavior, identities, social, legacyAffect, deltas, counters);

        long until = Math.Min(MaxTick, request.Tick + duration);
        ApplyBucketCause(st, def, "cause", baseStrength, request.Tick, until, request.OtherActorId, request.Site, effectivePrivate);

        EvaluateSnapshotAt(st, request.Tick, policy, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
            behavior, identities, social, legacyAffect, deltas, counters);
        foreach (var d in deltas) emitDelta(d);
        if (request.EvidenceId != null) legacyAffect?.Felt?.Invoke(request.ActorId, request.EvidenceId, request.Tick, Math.Abs(baseStrength));

        RecordRecentHash(request.EventId, payloadHash);
        Tick = Math.Max(Tick, request.Tick);
        Version++;
        return true;
    }

    internal void ValidateDeathLossSpread(
        long tick,
        string deceasedActorId,
        string lifecycleEventId,
        string? site,
        IEnumerable<string> activeKnownActors,
        HashSet<string> kinAndHousehold,
        Social? social)
    {
        if (policy?.LossSpread is not { } spreadPolicy) return;
        if (tick < Tick)
            throw new ArgumentException("Daily death loss tick cannot move backward.");
        if (!definitions.TryGetValue(spreadPolicy.CauseCode, out var def))
            throw new InvalidOperationException($"Missing loss spread cause definition '{spreadPolicy.CauseCode}'.");

        string evId = AffectBook.MakeAutoHookId($"auto/moodLoss/{lifecycleEventId}/{deceasedActorId}");
        string hash = CanonicalHash(new { evId, tick, deceasedActorId, site, spreadPolicy.CauseCode });
        if (!CheckIdempotentOp(evId, hash, commit: false, out _))
            return;

        int baseStrength = spreadPolicy.BaseStrength ?? def.Strength;
        var weighted = SelectLossSpreadTargets(tick, deceasedActorId, baseStrength, spreadPolicy, activeKnownActors, kinAndHousehold, social);
        int limit = Math.Min(weighted.Count, spreadPolicy.MaxAffectedActors);
        for (int i = 0; i < limit; i++)
            EnsureCauseSlotAvailable(weighted[i].ActorId, def.Code, deceasedActorId, site, tick);
    }

    /// <summary>Spreads bereavement-style daily mood impact weighted by kin/household and social ties.</summary>
    public bool SpreadDeathLoss(
        long tick,
        string deceasedActorId,
        string lifecycleEventId,
        string? site,
        IEnumerable<string> activeKnownActors,
        HashSet<string> kinAndHousehold,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        Action<DailyDelta> emitDelta)
    {
        if (policy?.LossSpread is not { } spreadPolicy) return false;
        if (tick < Tick)
            throw new ArgumentException("Daily death loss tick cannot move backward.");
        if (!definitions.TryGetValue(spreadPolicy.CauseCode, out var def))
            throw new InvalidOperationException($"Missing loss spread cause definition '{spreadPolicy.CauseCode}'.");

        string evId = AffectBook.MakeAutoHookId($"auto/moodLoss/{lifecycleEventId}/{deceasedActorId}");
        string hash = CanonicalHash(new { evId, tick, deceasedActorId, site, spreadPolicy.CauseCode });
        if (!CheckIdempotentOp(evId, hash, commit: false, out _))
            return false;

        InvalidateQuickCache();
        int baseStrength = spreadPolicy.BaseStrength ?? def.Strength;
        long duration = spreadPolicy.DurationTicks ?? def.DurationTicks;
        ApplyLossSpreadCore(
            tick,
            deceasedActorId,
            def,
            baseStrength,
            duration,
            def.Private,
            site,
            lifecycleEventId,
            spreadPolicy,
            activeKnownActors,
            kinAndHousehold,
            behavior,
            identities,
            social,
            legacyAffect,
            emitDelta);
        RecordRecentHash(evId, hash);
        Tick = Math.Max(Tick, tick);
        Version++;
        return true;
    }

    /// <summary>Advances tracked or specified active actors' mood trajectories to the target tick.</summary>
    public MoodAdvanceView Advance(
        AdvanceMoodRequest request,
        IEnumerable<string> activeKnownActors,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        Action<DailyDelta> emitDelta)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckTick(request.Tick);
        if (request.EventId != null)
        {
            ModuleCatalog.CheckId(request.EventId, "eventId");
            if (request.EventId.StartsWith("auto/", StringComparison.Ordinal))
                throw new ArgumentException("Host eventId cannot use reserved 'auto/' prefix.");
        }

        string[]? normalizedReqIds = null;
        if (request.ActorIds != null)
        {
            if (request.ActorIds.Length > MaxActorsPerAdvance)
                throw new ArgumentException($"Supply at most {MaxActorsPerAdvance} actorIds per advanceMood call.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in request.ActorIds)
            {
                ModuleCatalog.CheckId(id, "actorIds");
                if (!seen.Add(id))
                    throw new ArgumentException($"Duplicate actorId '{id}' in advanceMood.");
            }
            normalizedReqIds = [.. seen.Order(StringComparer.Ordinal)];
        }

        string? opHash = null;
        if (request.EventId != null)
        {
            opHash = CanonicalHash(new { Op = "advanceMood", request.Tick, ActorIds = normalizedReqIds });
            if (!CheckIdempotentOp(request.EventId, opHash, commit: false, out _))
            {
                if (advanceCache.TryGetValue(request.EventId, out var cached))
                    return new(cached.Tick, cached.ActorsEvaluated, cached.WarningsTriggered, cached.StagesEntered, cached.StagesExited, []) { Applied = false };
                return new(request.Tick, 0, 0, 0, 0, []) { Applied = false };
            }
        }

        if (policy == null)
            throw new InvalidOperationException("Set a daily mood policy via setMoodPolicy before advancing daily mood.");
        if (request.Tick < Tick)
            throw new ArgumentException("Daily mood advance tick cannot move backward.");

        string[] targets;
        if (normalizedReqIds != null)
        {
            foreach (string id in normalizedReqIds)
            {
                if (!isKnownActor(id))
                    throw new ArgumentException($"Unknown actor '{id}'.");
                if (activeDepSeq(id) == null)
                    throw new ArgumentException($"Actor '{id}' has exited, migrated, or died.");
            }
            targets = normalizedReqIds;
            foreach (string id in targets) InvalidateQuickCache(id);
        }
        else
        {
            targets = activeKnownActors.Where(id => activeDepSeq(id) != null).Order(StringComparer.Ordinal).ToArray();
            InvalidateQuickCache();
        }

        var deltas = new List<DailyDelta>();
        var counters = new AdvanceCounters(0, 0, 0);
        var results = new List<MoodAdvanceActorView>(targets.Length);
        foreach (string actorId in targets)
        {
            var st = GetOrCreateActor(actorId, policy.BaselineMorale, policy.Tick);
            int prevMorale = st.CurrentMorale;
            AdvanceActorTo(st, request.Tick, policy, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
                behavior, identities, social, legacyAffect, deltas, counters);
            results.Add(new(
                actorId,
                prevMorale,
                st.CurrentMorale,
                policy.BaselineMorale,
                st.LastTargetMorale,
                st.LastUncappedTargetMorale,
                [.. st.LastReasons],
                [.. resolvedStages.Select(s => st.Stages[s.StageId].ToView())]));
        }

        foreach (var d in deltas) emitDelta(d);
        var view = new MoodAdvanceView(request.Tick, results.Count, counters.Warnings, counters.Entered, counters.Exited, [.. results]);
        if (opHash != null && request.EventId != null)
            RecordRecentAdvance(request.EventId, opHash, view);

        Tick = Math.Max(Tick, request.Tick);
        Version++;
        return view;
    }

    /// <summary>Advances one actor right before Behavior overwrites their Need LevelState so timeline steps stay invariant.</summary>
    internal void SyncActorBeforeNeedChange(
        string actorId,
        long atTick,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        Action<DailyDelta> emitDelta)
    {
        InvalidateQuickCache(actorId);
        if (policy == null) return;
        var st = GetOrCreateActor(actorId, policy.BaselineMorale, Math.Min(atTick, policy.Tick));
        if (st.Departed || atTick <= st.LastMoodTick) return;
        var deltas = new List<DailyDelta>();
        var counters = new AdvanceCounters(0, 0, 0);
        AdvanceActorTo(st, atTick, policy, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
            behavior, identities, social, legacyAffect, deltas, counters);
        foreach (var d in deltas) emitDelta(d);
        Tick = Math.Max(Tick, atTick);
        Version++;
    }

    /// <summary>Advances one actor right before legacy affect commits a morale delta at atTick.</summary>
    internal void SyncActorBeforeAffectChange(
        string actorId,
        long atTick,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        Action<DailyDelta>? emitDelta,
        bool isPrivate = false)
    {
        InvalidateQuickCache(actorId);
        if (policy == null) return;
        var st = GetOrCreateActor(actorId, policy.BaselineMorale, Math.Min(atTick, policy.Tick), privateOnly: isPrivate);
        if (st.Departed || atTick <= st.LastMoodTick) return;
        var deltas = new List<DailyDelta>();
        var counters = new AdvanceCounters(0, 0, 0);
        AdvanceActorTo(st, atTick, policy, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
            behavior, identities, social, legacyAffect, deltas, counters);
        if (emitDelta != null)
            foreach (var d in deltas) emitDelta(d);
        Tick = Math.Max(Tick, atTick);
        Version++;
    }

    /// <summary>Refreshes an actor's target morale, reasons, and zero-duration stages immediately after legacy affect mutates.</summary>
    internal void RefreshActorAfterAffectChange(
        string actorId,
        long atTick,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        Action<DailyDelta>? emitDelta,
        bool isPrivate = false)
    {
        InvalidateQuickCache(actorId);
        if (policy == null) return;
        var st = GetOrCreateActor(actorId, policy.BaselineMorale, Math.Min(atTick, policy.Tick), privateOnly: isPrivate);
        if (st.Departed) return;
        var deltas = new List<DailyDelta>();
        var counters = new AdvanceCounters(0, 0, 0);
        EvaluateSnapshotAt(st, st.LastMoodTick, policy, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
            behavior, identities, social, legacyAffect, deltas, counters);
        if (emitDelta != null)
            foreach (var d in deltas) emitDelta(d);
        Tick = Math.Max(Tick, atTick);
        Version++;
    }

    /// <summary>Advances and freezes a departing or dying actor so post-mortem ticks never accumulate passive penalties.</summary>
    internal void FreezeActorAt(
        string actorId,
        long atTick,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        Action<DailyDelta> emitDelta)
    {
        InvalidateQuickCache(actorId);
        if (policy == null) return;
        var st = GetOrCreateActor(actorId, policy.BaselineMorale, Math.Min(atTick, policy.Tick));
        if (st.Departed) return;
        if (atTick > st.LastMoodTick)
        {
            var deltas = new List<DailyDelta>();
            var counters = new AdvanceCounters(0, 0, 0);
            AdvanceActorTo(st, atTick, policy, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
                behavior, identities, social, legacyAffect, deltas, counters);
            foreach (var d in deltas) emitDelta(d);
        }
        st.Departed = true;
        var (frozenTarget, frozenUncapped, _) = ComputeTargets(st, st.LastMoodTick, policy, resolvedNeedRules, resolvedNeedCodes, behavior: null, legacyAffect, out var frozenReasons);
        st.LastTargetMorale = frozenTarget;
        st.LastUncappedTargetMorale = frozenUncapped;
        st.LastReasons.Clear();
        st.LastReasons.AddRange(frozenReasons);
        Tick = Math.Max(Tick, atTick);
        Version++;
    }

    /// <summary>Restores a migrated actor returning to active world membership without charging absent ticks.</summary>
    internal void ReanchorActorAt(
        string actorId,
        long atTick,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        Action<DailyDelta> emitDelta)
    {
        InvalidateQuickCache(actorId);
        if (policy == null) return;
        if (!actors.TryGetValue(actorId, out var st))
        {
            st = GetOrCreateActor(actorId, policy.BaselineMorale, atTick);
        }
        else
        {
            st.Departed = false;
            if (atTick > st.LastMoodTick)
                st.LastMoodTick = atTick;
        }
        var deltas = new List<DailyDelta>();
        var counters = new AdvanceCounters(0, 0, 0);
        EvaluateSnapshotAt(st, st.LastMoodTick, policy, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
            behavior, identities, social, legacyAffect, deltas, counters);
        NormalizeDirectionAccumulators(st, st.LastMoodTick, policy, resolvedNeedRules, resolvedNeedCodes, behavior, legacyAffect);
        foreach (var d in deltas) emitDelta(d);
        Tick = Math.Max(Tick, atTick);
        Version++;
    }

    private void NormalizeDirectionAccumulators(
        ActorMoodState st,
        long tick,
        MoodPolicyRequest activePolicy,
        MoodNeedRule[] needRules,
        string[] needCodes,
        Behavior? behavior,
        AffectBook? legacyAffect)
    {
        int newDir = Math.Sign(st.LastTargetMorale - st.CurrentMorale);
        if (newDir == 0 || newDir != st.MoveDirection)
        {
            st.MoveAccumulator = 0;
            st.MoveDirection = 0;
        }
        var (_, _, newPubTarget) = ComputeTargets(st, tick, activePolicy, needRules, needCodes, behavior, legacyAffect, out _);
        int newPubDir = Math.Sign(newPubTarget - st.PublicMorale);
        if (newPubDir == 0 || newPubDir != st.PublicMoveDirection)
        {
            st.PublicMoveAccumulator = 0;
            st.PublicMoveDirection = 0;
        }
    }

    internal IEnumerable<string> TrackedActorIds => actors.Keys;

    internal IEnumerable<string> TrackedPublicActorIds(string? listenerId) =>
        listenerId == null
            ? actors.Keys
            : actors.Values.Where(st => !st.PrivateOnly || st.ActorId == listenerId).Select(st => st.ActorId);

    internal (int Morale, int BaselineMorale, int TargetMorale, int UncappedTargetMorale,
        MoodReasonView[] Reasons, MoodStageView[] Stages, int PublicMorale)
        ProjectForView(
            string actorId,
            long asOfTick,
            string? listenerId,
            bool defaultOwn,
            bool active,
            Behavior? behavior,
            ActorIdentities identities,
            Social? social,
            AffectBook? legacyAffect)
    {
        if (policy == null)
            return (50, 50, 50, 50, [], [], 50);
        if (asOfTick < Tick)
            throw new ArgumentException("Daily mood status cannot query before the latest daily mood tick.");

        var st = GetActorReadOnly(actorId, asOfTick, active ? behavior : null, identities, social, legacyAffect, active);
        bool own = listenerId == null ? defaultOwn : listenerId == actorId;
        if (own)
        {
            return (
                st.CurrentMorale,
                policy.BaselineMorale,
                st.LastTargetMorale,
                st.LastUncappedTargetMorale,
                [.. st.LastReasons],
                [.. resolvedStages.Select(s => st.Stages[s.StageId].ToView())],
                st.PublicMorale);
        }

        // Listener view omits private causes and recomputes target and stages from visible reasons and public morale.
        bool frozen = st.Departed || !active;
        long reasonTick = frozen ? st.LastMoodTick : asOfTick;
        var pubReasons = ComputeReasons(st, reasonTick, includePrivate: false, policy, resolvedNeedRules, resolvedNeedCodes, frozen ? null : behavior, legacyAffect);
        int pubUncapped = policy.BaselineMorale;
        foreach (var r in pubReasons) pubUncapped += r.Contribution;
        int pubTarget = Math.Clamp(pubUncapped, 0, 100);
        return (
            st.PublicMorale,
            policy.BaselineMorale,
            pubTarget,
            pubUncapped,
            [.. pubReasons],
            [.. resolvedStages.Select(s => st.PublicStages[s.StageId].ToView())],
            st.PublicMorale);
    }

    internal int QuickMorale(
        string actorId,
        long asOfTick,
        bool active,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect)
    {
        if (policy == null) return 50;
        if (asOfTick < Tick)
            return actors.TryGetValue(actorId, out var existing) ? existing.CurrentMorale : policy.BaselineMorale;
        return GetMoraleOnlyReadOnly(actorId, asOfTick, active, active ? behavior : null, identities, social, legacyAffect).OwnMorale;
    }

    internal int QuickPublicMorale(
        string actorId,
        long asOfTick,
        bool active,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect)
    {
        if (policy == null) return 50;
        if (asOfTick < Tick)
            return actors.TryGetValue(actorId, out var existing) ? existing.PublicMorale : policy.BaselineMorale;
        return GetMoraleOnlyReadOnly(actorId, asOfTick, active, active ? behavior : null, identities, social, legacyAffect).PubMorale;
    }

    private ActorMoodState GetOrCreateActor(string actorId, int baseline, long initTick, bool privateOnly = false)
    {
        if (actors.TryGetValue(actorId, out var st))
        {
            if (!privateOnly) st.PrivateOnly = false;
            return st;
        }
        st = new ActorMoodState(actorId, baseline, initTick)
        {
            LastTargetMorale = baseline,
            LastUncappedTargetMorale = baseline,
            PrivateOnly = privateOnly
        };
        foreach (var sr in resolvedStages)
        {
            st.Stages[sr.StageId] = new StageState(sr.StageId);
            st.PublicStages[sr.StageId] = new StageState(sr.StageId);
        }
        actors[actorId] = st;
        return st;
    }

    private (int OwnMorale, int PubMorale) GetMoraleOnlyReadOnly(
        string actorId,
        long asOfTick,
        bool active,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect)
    {
        if (quickCache.TryGetValue(actorId, out var cached) &&
            cached.Tick == asOfTick && cached.Active == active)
            return (cached.OwnMorale, cached.PubMorale);

        var st = actors.TryGetValue(actorId, out var existing)
            ? existing.CloneForMoraleOnly()
            : new ActorMoodState(actorId, policy!.BaselineMorale, policy.Tick);
        if (!st.Departed && active && asOfTick >= st.LastMoodTick)
        {
            AdvanceActorTo(st, asOfTick, policy!, resolvedNeedRules, resolvedNeedCodes, [],
                behavior, identities, social, legacyAffect, deltas: null, counters: null);
        }
        var pair = (st.CurrentMorale, st.PublicMorale);
        quickCache[actorId] = (asOfTick, active, pair.CurrentMorale, pair.PublicMorale);
        return pair;
    }

    private ActorMoodState GetActorReadOnly(
        string actorId,
        long asOfTick,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        bool active = true)
    {
        var st = actors.TryGetValue(actorId, out var existing)
            ? existing.Clone()
            : new ActorMoodState(actorId, policy!.BaselineMorale, policy.Tick);
        foreach (var sr in resolvedStages)
        {
            if (!st.Stages.ContainsKey(sr.StageId))
                st.Stages[sr.StageId] = new StageState(sr.StageId);
            if (!st.PublicStages.ContainsKey(sr.StageId))
                st.PublicStages[sr.StageId] = new StageState(sr.StageId);
        }
        if (!st.Departed && active && asOfTick >= st.LastMoodTick)
        {
            AdvanceActorTo(st, asOfTick, policy!, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
                behavior, identities, social, legacyAffect, deltas: null, counters: null);
        }
        return st;
    }

    private static void RecomputeActorStageSet(
        ActorMoodState st,
        MoodStageRule[] stages,
        List<DailyDelta>? deltas,
        AdvanceCounters? counters,
        long tick)
    {
        static bool OptionInvalid(StageState s, MoodStageRule sr) =>
            s.State == "active" &&
            ((s.ChosenOptionId != null && (sr.Options == null || !sr.Options.Any(o => o.OptionId == s.ChosenOptionId))) ||
             (s.ChosenOptionId == null && sr.Options is { Length: > 0 }));

        var valid = new HashSet<string>(stages.Length, StringComparer.Ordinal);
        foreach (var sr in stages)
        {
            valid.Add(sr.StageId);
            bool existedPub = st.PublicStages.TryGetValue(sr.StageId, out var ps);
            if (!existedPub)
                st.PublicStages[sr.StageId] = new StageState(sr.StageId);

            bool existedOwn = st.Stages.TryGetValue(sr.StageId, out var ss);
            if (!existedOwn)
            {
                st.Stages[sr.StageId] = new StageState(sr.StageId);
                continue;
            }

            bool pubExited = false;
            string? pubOpt = null;
            if (existedPub && ps != null && OptionInvalid(ps, sr))
            {
                pubExited = true;
                pubOpt = ps.ChosenOptionId;
                ps.State = "inactive";
                ps.ElapsedTicks = 0;
                ps.EnteredAtTick = null;
                ps.ChosenOptionId = null;
            }
            if (OptionInvalid(ss!, sr))
            {
                if (counters != null) counters.Exited++;
                bool isPriv = !(pubExited && pubOpt == ss!.ChosenOptionId && st.CurrentMorale == st.PublicMorale);
                deltas?.Add(new(tick, "moodStageExited", st.ActorId, null, null, sr.StageId, ss!.ChosenOptionId, st.CurrentMorale, isPriv));
                ss!.State = "inactive";
                ss.ElapsedTicks = 0;
                ss.EnteredAtTick = null;
                ss.ChosenOptionId = null;
            }
        }
        foreach (string staleId in st.Stages.Keys.Where(k => !valid.Contains(k)).ToArray())
        {
            var prev = st.Stages[staleId];
            st.PublicStages.TryGetValue(staleId, out var prevPub);
            if (prev.State == "warning")
            {
                bool isPriv = !(prevPub?.State == "warning" && st.CurrentMorale == st.PublicMorale);
                deltas?.Add(new(tick, "moodStageWarningCleared", st.ActorId, null, null, staleId, null, st.CurrentMorale, isPriv));
            }
            else if (prev.State == "active")
            {
                if (counters != null) counters.Exited++;
                bool isPriv = !(prevPub?.State == "active" && prevPub.ChosenOptionId == prev.ChosenOptionId && st.CurrentMorale == st.PublicMorale);
                deltas?.Add(new(tick, "moodStageExited", st.ActorId, null, null, staleId, prev.ChosenOptionId, st.CurrentMorale, isPriv));
            }
            st.Stages.Remove(staleId);
            st.PublicStages.Remove(staleId);
        }
        foreach (string stalePub in st.PublicStages.Keys.Where(k => !valid.Contains(k)).ToArray())
            st.PublicStages.Remove(stalePub);
    }

    private static int ActiveCauses(ActorMoodState st, long tick) => st.Causes.Values.Count(b => b.ActiveAt(tick));

    private void EnsureCauseSlotAvailable(string targetActorId, string code, string? otherActorId, string? site, long tick)
    {
        if (!actors.TryGetValue(targetActorId, out var existingSt)) return;
        var key = (code, otherActorId, site);
        if (existingSt.Causes.TryGetValue(key, out var eb) && eb.ActiveAt(tick)) return;
        if (ActiveCauses(existingSt, tick) >= MaxActorActiveCauses)
            throw new InvalidOperationException(ActiveCauseLimit.Reached(targetActorId));
    }

    private static List<(string ActorId, int ScaledStrength)> SelectLossSpreadTargets(
        long tick,
        string lostActorId,
        int baseStrength,
        MoodLossSpreadPolicy spreadPolicy,
        IEnumerable<string> activeKnownActors,
        HashSet<string> kinAndHousehold,
        Social? social)
    {
        var weighted = new List<(string ActorId, int ScaledStrength)>();
        foreach (string candidate in activeKnownActors)
        {
            if (candidate == lostActorId) continue;
            int bps;
            if (kinAndHousehold.Contains(candidate))
            {
                bps = spreadPolicy.CloseKinWeightBps;
            }
            else if (social != null)
            {
                var (trust, affinity, rivalry, ostracized, _) = social.RelationshipSignals(candidate, lostActorId, tick);
                if (rivalry || ostracized || affinity < 0)
                    bps = spreadPolicy.RivalWeightBps;
                else if (affinity >= spreadPolicy.CloseFriendAffinity && trust >= spreadPolicy.CloseFriendTrust)
                    bps = spreadPolicy.CloseFriendWeightBps;
                else if (affinity >= spreadPolicy.AcquaintanceAffinity && trust >= spreadPolicy.AcquaintanceTrust)
                    bps = spreadPolicy.AcquaintanceWeightBps;
                else
                    bps = spreadPolicy.StrangerWeightBps;
            }
            else
            {
                bps = spreadPolicy.StrangerWeightBps;
            }
            int scaled = (int)((long)baseStrength * bps / 10_000L);
            if (scaled != 0)
                weighted.Add((candidate, scaled));
        }

        weighted.Sort((a, b) =>
        {
            int c = Math.Abs(b.ScaledStrength).CompareTo(Math.Abs(a.ScaledStrength));
            return c != 0 ? c : StringComparer.Ordinal.Compare(a.ActorId, b.ActorId);
        });
        return weighted;
    }

    private void ApplyLossSpreadCore(
        long tick,
        string lostActorId,
        MoodCauseDefinitionRequest def,
        int baseStrength,
        long durationTicks,
        bool isPrivate,
        string? site,
        string referenceId,
        MoodLossSpreadPolicy spreadPolicy,
        IEnumerable<string> activeKnownActors,
        HashSet<string> kinAndHousehold,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        Action<DailyDelta> emitDelta,
        string? evidenceId = null)
    {
        var weighted = SelectLossSpreadTargets(tick, lostActorId, baseStrength, spreadPolicy, activeKnownActors, kinAndHousehold, social);
        int limit = Math.Min(weighted.Count, spreadPolicy.MaxAffectedActors);
        long until = Math.Min(MaxTick, tick + durationTicks);

        for (int i = 0; i < limit; i++)
            EnsureCauseSlotAvailable(weighted[i].ActorId, def.Code, lostActorId, site, tick);

        var deltas = new List<DailyDelta>();
        var counters = new AdvanceCounters(0, 0, 0);
        for (int i = 0; i < limit; i++)
        {
            var (targetActor, scaledStrength) = weighted[i];
            var st = GetOrCreateActor(targetActor, policy!.BaselineMorale, Math.Min(tick, policy.Tick), privateOnly: isPrivate);
            AdvanceActorTo(st, tick, policy, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
                behavior, identities, social, legacyAffect, deltas, counters);
            ApplyBucketCause(st, def, "loss", scaledStrength, tick, until, lostActorId, site, isPrivate);
            EvaluateSnapshotAt(st, tick, policy, resolvedNeedRules, resolvedNeedCodes, resolvedStages,
                behavior, identities, social, legacyAffect, deltas, counters);
            deltas.Add(new(tick, "moodLossSpread", targetActor, lostActorId, site, def.Code, referenceId, scaledStrength, isPrivate));
            if (evidenceId != null) legacyAffect?.Felt?.Invoke(targetActor, evidenceId, tick, Math.Abs(scaledStrength));
        }
        foreach (var d in deltas) emitDelta(d);
    }

    private static void ApplyBucketCause(
        ActorMoodState st,
        MoodCauseDefinitionRequest def,
        string source,
        int strength,
        long tick,
        long until,
        string? otherActorId,
        string? site,
        bool isPrivate)
    {
        PruneExpiredCauses(st, tick);
        var key = (def.Code, otherActorId, site);
        if (!st.Causes.TryGetValue(key, out var bucket))
        {
            if (st.Causes.Count >= MaxActorActiveCauses)
                throw new InvalidOperationException(ActiveCauseLimit.Reached(st.ActorId));
            bucket = new CauseBucket(def.Code, source, otherActorId, site);
            st.Causes[key] = bucket;
        }

        // A secret must not show in what others see, so that goes on as if there were none.
        var seen = bucket.Seen();
        Repeat(bucket, def, source, strength, tick, until, isPrivate);
        if (!isPrivate) Repeat(seen, def, source, strength, tick, until, false);
        bucket.KeepIfDifferent(seen);
    }

    private static void Repeat(CauseBucket bucket, MoodCauseDefinitionRequest def, string source, int strength, long tick, long until, bool isPrivate)
    {
        // It may be empty already and only still be here because others think that it goes on, or the other way round.
        if (source == "loss" || bucket.Stacks.Count == 0) bucket.Source = source;
        if (def.RepeatMode == "replace")
        {
            bucket.Stacks.Clear();
            bucket.Stacks.Add(new(strength, tick, until, isPrivate));
            return;
        }
        if (def.RepeatMode == "extend")
        {
            if (bucket.Stacks.Count == 0)
            {
                bucket.Stacks.Add(new(strength, tick, until, isPrivate));
            }
            else
            {
                var cur = bucket.Stacks[0];
                long extUntil = Math.Min(MaxTick, Math.Min(tick + MaxDurationTicks, cur.UntilTick + (until - tick)));
                int effStrength = Math.Abs(strength) >= Math.Abs(cur.Strength) ? strength : cur.Strength;
                bucket.Stacks[0] = new(effStrength, tick, extUntil, cur.Private || isPrivate);
            }
            return;
        }

        // stack mode: enforce MaxStacks by replacing the earliest expiring stack.
        bucket.Stacks.Add(new(strength, tick, until, isPrivate));
        while (bucket.Stacks.Count > def.MaxStacks)
        {
            int evictIdx = 0;
            for (int i = 1; i < bucket.Stacks.Count; i++)
            {
                if (bucket.Stacks[i].UntilTick < bucket.Stacks[evictIdx].UntilTick)
                    evictIdx = i;
            }
            bucket.Stacks.RemoveAt(evictIdx);
        }
    }

    private static void PruneExpiredCauses(ActorMoodState st, long atTick)
    {
        if (st.Causes.Count == 0) return;
        foreach (var key in st.Causes.Keys.ToArray())
        {
            var bucket = st.Causes[key];
            bucket.Stacks.RemoveAll(s => s.UntilTick <= atTick);
            if (bucket.Public is { } seen)
            {
                seen.Stacks.RemoveAll(s => s.UntilTick <= atTick);
                bucket.KeepIfDifferent(seen);
            }
            if (bucket.Stacks.Count == 0 && bucket.Public == null)
                st.Causes.Remove(key);
        }
    }

    private List<MoodReasonView> ComputeReasons(
        ActorMoodState st,
        long atTick,
        bool includePrivate,
        MoodPolicyRequest activePolicy,
        MoodNeedRule[] needRules,
        string[] needCodes,
        Behavior? behavior,
        AffectBook? legacyAffect)
    {
        var list = new List<MoodReasonView>(st.Causes.Count + needRules.Length + 1);
        foreach (var cause in st.Causes.Values)
        {
            var bucket = includePrivate ? cause : cause.Public ?? cause;
            int sum = 0;
            int count = 0;
            long? maxUntil = null;
            bool allPriv = true;
            foreach (var s in bucket.Stacks)
            {
                if (s.UntilTick <= atTick) continue;
                if (!includePrivate && s.Private) continue;
                sum += s.Strength;
                count++;
                if (maxUntil == null || s.UntilTick > maxUntil.Value) maxUntil = s.UntilTick;
                if (!s.Private) allPriv = false;
            }
            if (count == 0) continue;
            if (definitions.TryGetValue(bucket.Code, out var def) && def.MaxTotalContribution is int cap)
                sum = def.Strength > 0 ? Math.Min(sum, cap) : Math.Max(sum, -cap);
            if (sum == 0) continue;
            list.Add(new(bucket.Code, bucket.Source, sum, count, maxUntil, bucket.OtherActorId, bucket.Site, count > 0 && allPriv));
        }

        if (legacyAffect != null)
        {
            var (ownDelta, pubDelta) = legacyAffect.LegacyMoraleOffsetAt(st.ActorId, atTick);
            int delta = includePrivate ? ownDelta : pubDelta;
            if (delta != 0)
            {
                long until = Math.Min(MaxTick, atTick + Math.Abs(delta));
                bool isPriv = includePrivate && pubDelta == 0;
                list.Add(new("affect:morale", "affect", delta, Stacks: 1, UntilTick: until, OtherActorId: null, Site: null, Private: isPriv));
            }
        }

        if (behavior != null && needRules.Length > 0)
        {
            for (int i = 0; i < needRules.Length; i++)
            {
                var rule = needRules[i];
                if (behavior.TryReadNeedPercent(st.ActorId, rule.NeedId, atTick, out int pct) &&
                    pct >= rule.MinPercent && pct <= rule.MaxPercent)
                {
                    list.Add(new(needCodes[i], "need", rule.Contribution));
                }
            }
        }

        list.Sort((a, b) =>
        {
            int c = StringComparer.Ordinal.Compare(a.Source, b.Source);
            if (c != 0) return c;
            c = StringComparer.Ordinal.Compare(a.Code, b.Code);
            if (c != 0) return c;
            c = StringComparer.Ordinal.Compare(a.OtherActorId, b.OtherActorId);
            return c != 0 ? c : StringComparer.Ordinal.Compare(a.Site, b.Site);
        });
        return list;
    }

    private (int Target, int Uncapped, int PubTarget) ComputeTargets(
        ActorMoodState st,
        long atTick,
        MoodPolicyRequest activePolicy,
        MoodNeedRule[] needRules,
        string[] needCodes,
        Behavior? behavior,
        AffectBook? legacyAffect,
        out List<MoodReasonView> ownReasons)
    {
        ownReasons = ComputeReasons(st, atTick, includePrivate: true, activePolicy, needRules, needCodes, behavior, legacyAffect);
        int uncapped = activePolicy.BaselineMorale;
        foreach (var r in ownReasons) uncapped += r.Contribution;
        int target = Math.Clamp(uncapped, 0, 100);

        bool hasPriv = false;
        foreach (var r in ownReasons) if (r.Private) { hasPriv = true; break; }
        bool legacyDiffers = legacyAffect != null &&
            legacyAffect.LegacyMoraleOffsetAt(st.ActorId, atTick) is var (od, pd) && od != pd;
        if (!hasPriv && !legacyDiffers && !HasAnyPrivateStackInMixedBucket(st, atTick))
            return (target, uncapped, target);

        var pubReasons = ComputeReasons(st, atTick, includePrivate: false, activePolicy, needRules, needCodes, behavior, legacyAffect);
        int pubUncapped = activePolicy.BaselineMorale;
        foreach (var r in pubReasons) pubUncapped += r.Contribution;
        return (target, uncapped, Math.Clamp(pubUncapped, 0, 100));
    }

    private static bool HasAnyPrivateStackInMixedBucket(ActorMoodState st, long atTick)
    {
        foreach (var bucket in st.Causes.Values)
        {
            if (bucket.Public != null) return true;
            foreach (var s in bucket.Stacks)
                if (s.UntilTick > atTick && s.Private)
                    return true;
        }
        return false;
    }

    private void AdvanceActorTo(
        ActorMoodState st,
        long toTick,
        MoodPolicyRequest activePolicy,
        MoodNeedRule[] needRules,
        string[] needCodes,
        MoodStageRule[] stages,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        List<DailyDelta>? deltas,
        AdvanceCounters? counters)
    {
        long cur = st.LastMoodTick;
        if (toTick <= cur)
        {
            EvaluateSnapshotAt(st, cur, activePolicy, needRules, needCodes, stages, behavior, identities, social, legacyAffect, deltas, counters);
            return;
        }

        var knots = new SortedSet<long>();
        foreach (var bucket in st.Causes.Values)
        {
            foreach (var s in bucket.Stacks)
            {
                if (s.UntilTick > cur && s.UntilTick < toTick)
                    knots.Add(s.UntilTick);
            }
            if (bucket.Public == null) continue;
            foreach (var s in bucket.Public.Stacks)
            {
                if (s.UntilTick > cur && s.UntilTick < toTick)
                    knots.Add(s.UntilTick);
            }
        }
        legacyAffect?.CollectLegacyMoraleKnots(st.ActorId, cur, toTick, knots);
        if (behavior != null && needRules.Length > 0)
        {
            for (int i = 0; i < needRules.Length; i++)
            {
                var r = needRules[i];
                if (!behavior.TryReadNeedTimeline(st.ActorId, r.NeedId, out int level, out long at, out int decay, out int cap))
                    continue;
                if (decay <= 0 || cap <= 0 || at > toTick) continue;
                long vMax = r.MaxPercent == 100 ? cap : ((long)(r.MaxPercent + 1) * cap - 1) / 100;
                long vMin = ((long)r.MinPercent * cap + 99) / 100;
                if (level > vMax)
                {
                    long dtEnter = (level - vMax + decay - 1) / decay;
                    if (dtEnter < toTick - at)
                    {
                        long tEnter = at + dtEnter;
                        if (tEnter > cur && tEnter < toTick) knots.Add(tEnter);
                    }
                }
                if (vMin > 0 && level >= vMin)
                {
                    long dtExit = (level - (vMin - 1) + decay - 1) / decay;
                    if (dtExit < toTick - at)
                    {
                        long tExit = at + dtExit;
                        if (tExit > cur && tExit < toTick) knots.Add(tExit);
                    }
                }
            }
        }
        knots.Add(toTick);

        long segStart = cur;
        foreach (long segEnd in knots)
        {
            AdvanceSegment(st, segStart, segEnd, activePolicy, needRules, needCodes, stages, behavior, identities, social, legacyAffect, deltas, counters);
            segStart = segEnd;
        }

        st.LastMoodTick = toTick;
        EvaluateSnapshotAt(st, toTick, activePolicy, needRules, needCodes, stages, behavior, identities, social, legacyAffect, deltas, counters);
    }

    private void EvaluateSnapshotAt(
        ActorMoodState st,
        long tick,
        MoodPolicyRequest activePolicy,
        MoodNeedRule[] needRules,
        string[] needCodes,
        MoodStageRule[] stages,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        List<DailyDelta>? deltas,
        AdvanceCounters? counters)
    {
        PruneExpiredCauses(st, tick);
        var (target, uncapped, _) = ComputeTargets(st, tick, activePolicy, needRules, needCodes, behavior, legacyAffect, out var ownReasons);
        st.LastTargetMorale = target;
        st.LastUncappedTargetMorale = uncapped;
        st.LastReasons.Clear();
        st.LastReasons.AddRange(ownReasons);
        if (stages.Length > 0)
            EvaluateStagesAtTick(st, stages, tick, identities, social, deltas, counters);
    }

    private void AdvanceSegment(
        ActorMoodState st,
        long segStart,
        long segEnd,
        MoodPolicyRequest activePolicy,
        MoodNeedRule[] needRules,
        string[] needCodes,
        MoodStageRule[] stages,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        AffectBook? legacyAffect,
        List<DailyDelta>? deltas,
        AdvanceCounters? counters)
    {
        PruneExpiredCauses(st, segStart);
        var (target, _, pubTarget) = ComputeTargets(st, segStart, activePolicy, needRules, needCodes, behavior, legacyAffect, out _);
        long t = segStart;
        while (t < segEnd)
        {
            if (stages.Length > 0)
                EvaluateStagesAtTick(st, stages, t, identities, social, deltas, counters);

            long tNext = segEnd;
            if (stages.Length > 0)
            {
                if (st.CurrentMorale != target)
                    ConsiderStageCrossings(st.CurrentMorale, target, st.MoveDirection, st.MoveAccumulator, stages, activePolicy, t, ref tNext);
                if (st.PublicMorale != pubTarget)
                    ConsiderStageCrossings(st.PublicMorale, pubTarget, st.PublicMoveDirection, st.PublicMoveAccumulator, stages, activePolicy, t, ref tNext);

                for (int i = 0; i < stages.Length; i++)
                {
                    var sr = stages[i];
                    long warnAfter = sr.WarningAfterTicks ?? 0L;
                    ConsiderStageTimer(st.Stages[sr.StageId], sr, warnAfter, t, ref tNext);
                    ConsiderStageTimer(st.PublicStages[sr.StageId], sr, warnAfter, t, ref tNext);
                }
            }

            long dt = tNext - t;
            if (stages.Length > 0)
            {
                for (int i = 0; i < stages.Length; i++)
                {
                    string stageId = stages[i].StageId;
                    var ss = st.Stages[stageId];
                    if (ss.State is "pending" or "warning") ss.ElapsedTicks += dt;
                    var ps = st.PublicStages[stageId];
                    if (ps.State is "pending" or "warning") ps.ElapsedTicks += dt;
                }
            }

            int m = st.CurrentMorale;
            long mAcc = st.MoveAccumulator;
            int mDir = st.MoveDirection;
            StepMorale(ref m, ref mAcc, ref mDir, target, dt, activePolicy.RisePerWindow, activePolicy.FallPerWindow, activePolicy.SpeedWindowTicks);
            st.CurrentMorale = m;
            st.MoveAccumulator = mAcc;
            st.MoveDirection = mDir;

            int pm = st.PublicMorale;
            long pmAcc = st.PublicMoveAccumulator;
            int pmDir = st.PublicMoveDirection;
            StepMorale(ref pm, ref pmAcc, ref pmDir, pubTarget, dt, activePolicy.RisePerWindow, activePolicy.FallPerWindow, activePolicy.SpeedWindowTicks);
            st.PublicMorale = pm;
            st.PublicMoveAccumulator = pmAcc;
            st.PublicMoveDirection = pmDir;

            t = tNext;
        }
        if (stages.Length > 0)
            EvaluateStagesAtTick(st, stages, segEnd, identities, social, deltas, counters);
    }

    private static void ConsiderStageCrossings(
        int current,
        int target,
        int moveDir,
        long moveAcc,
        MoodStageRule[] stages,
        MoodPolicyRequest activePolicy,
        long t,
        ref long tNext)
    {
        int dir = current < target ? 1 : -1;
        long rate = dir > 0 ? activePolicy.RisePerWindow : activePolicy.FallPerWindow;
        long acc = moveDir == dir ? moveAcc : 0L;
        long win = activePolicy.SpeedWindowTicks;
        for (int i = 0; i < stages.Length; i++)
        {
            var sr = stages[i];
            ConsiderCrossing(current, target, dir, acc, rate, win, t, sr.ThresholdMorale, ref tNext);
            int leaveTrigger = sr.Direction == "atOrBelow" ? sr.ThresholdMorale + 1 : sr.ThresholdMorale - 1;
            if (leaveTrigger is >= 0 and <= 100)
                ConsiderCrossing(current, target, dir, acc, rate, win, t, leaveTrigger, ref tNext);
            int exitMorale = EffectiveExitMorale(sr);
            ConsiderCrossing(current, target, dir, acc, rate, win, t, exitMorale, ref tNext);
        }
    }

    private static void ConsiderStageTimer(StageState ss, MoodStageRule sr, long warnAfter, long t, ref long tNext)
    {
        if (ss.State == "pending")
        {
            long remWarn = warnAfter - ss.ElapsedTicks;
            if (remWarn > 0 && remWarn < tNext - t) tNext = t + remWarn;
            long remAct = sr.MinDurationTicks - ss.ElapsedTicks;
            if (remAct > 0 && remAct < tNext - t) tNext = t + remAct;
        }
        else if (ss.State == "warning")
        {
            long remAct = sr.MinDurationTicks - ss.ElapsedTicks;
            if (remAct > 0 && remAct < tNext - t) tNext = t + remAct;
        }
    }

    private static void ConsiderCrossing(
        int current, int target, int dir, long acc, long rate, long window,
        long t, int level, ref long tNext)
    {
        if (dir > 0)
        {
            if (level <= current || level > target) return;
        }
        else
        {
            if (level >= current || level < target) return;
        }
        long k = Math.Abs((long)level - current);
        Int128 needed = (Int128)k * window - acc;
        Int128 dtHit = (needed + rate - 1) / rate;
        Int128 tHit = (Int128)t + dtHit;
        if (tHit > t && tHit < tNext) tNext = (long)tHit;
    }

    private static void StepMorale(
        ref int morale,
        ref long acc,
        ref int moveDir,
        int target,
        long dt,
        long risePerWindow,
        long fallPerWindow,
        long windowTicks)
    {
        if (dt <= 0) return;
        if (morale == target)
        {
            acc = 0;
            moveDir = 0;
            return;
        }
        int dir = morale < target ? 1 : -1;
        if (moveDir != dir)
        {
            acc = 0;
            moveDir = dir;
        }
        long rate = dir > 0 ? risePerWindow : fallPerWindow;
        Int128 total = (Int128)acc + (Int128)dt * rate;
        Int128 steps128 = total / windowTicks;
        long rem = (long)(total % windowTicks);
        int dist = Math.Abs(target - morale);
        if (steps128 >= dist)
        {
            morale = target;
            acc = 0;
            moveDir = 0;
        }
        else
        {
            morale += (int)(dir * (long)steps128);
            acc = rem;
        }
    }

    private static int EffectiveExitMorale(MoodStageRule sr) =>
        sr.ExitMorale ?? (sr.Direction == "atOrBelow" ? Math.Min(100, sr.ThresholdMorale + 1) : Math.Max(0, sr.ThresholdMorale - 1));

    private static bool TriggerConditionMet(MoodStageRule sr, int morale) =>
        sr.Direction == "atOrBelow" ? morale <= sr.ThresholdMorale : morale >= sr.ThresholdMorale;

    private static bool ExitConditionMet(MoodStageRule sr, int morale)
    {
        int ex = EffectiveExitMorale(sr);
        return sr.Direction == "atOrBelow" ? morale >= ex : morale <= ex;
    }

    private static (string? DeltaKind, string? OptionId) StepStage(
        StageState ss,
        MoodStageRule sr,
        int morale,
        long tick,
        string actorId,
        ActorIdentities identities,
        Social? social)
    {
        bool triggered = TriggerConditionMet(sr, morale);
        if (ss.State == "active")
        {
            if (ExitConditionMet(sr, morale))
            {
                string? priorOpt = ss.ChosenOptionId;
                ss.State = "inactive";
                ss.ElapsedTicks = 0;
                ss.EnteredAtTick = null;
                ss.ChosenOptionId = null;
                return ("moodStageExited", priorOpt);
            }
            return (null, null);
        }

        if (ss.State is "pending" or "warning" && !triggered)
        {
            bool wasWarning = ss.State == "warning";
            ss.State = "inactive";
            ss.ElapsedTicks = 0;
            return wasWarning ? ("moodStageWarningCleared", null) : (null, null);
        }

        long warnAfter = sr.WarningAfterTicks ?? 0L;
        if (ss.State == "inactive" && triggered)
        {
            if (sr.MinDurationTicks == 0)
            {
                ss.State = "active";
                ss.ElapsedTicks = 0;
                ss.EnteredAtTick = tick;
                ss.ChosenOptionId = ChooseStageOption(actorId, sr.Options, identities, social);
                return ("moodStageEntered", ss.ChosenOptionId);
            }
            if (warnAfter == 0)
            {
                ss.State = "warning";
                ss.ElapsedTicks = 0;
                return ("moodStageWarning", null);
            }
            ss.State = "pending";
            ss.ElapsedTicks = 0;
            return (null, null);
        }

        if (ss.State == "pending" && triggered)
        {
            if (ss.ElapsedTicks >= sr.MinDurationTicks)
            {
                ss.State = "active";
                ss.EnteredAtTick = tick;
                ss.ChosenOptionId = ChooseStageOption(actorId, sr.Options, identities, social);
                return ("moodStageEntered", ss.ChosenOptionId);
            }
            if (ss.ElapsedTicks >= warnAfter)
            {
                ss.State = "warning";
                return ("moodStageWarning", null);
            }
            return (null, null);
        }

        if (ss.State == "warning" && triggered && ss.ElapsedTicks >= sr.MinDurationTicks)
        {
            ss.State = "active";
            ss.EnteredAtTick = tick;
            ss.ChosenOptionId = ChooseStageOption(actorId, sr.Options, identities, social);
            return ("moodStageEntered", ss.ChosenOptionId);
        }

        return (null, null);
    }

    private static void EvaluateStagesAtTick(
        ActorMoodState st,
        MoodStageRule[] stages,
        long tick,
        ActorIdentities identities,
        Social? social,
        List<DailyDelta>? deltas,
        AdvanceCounters? counters)
    {
        for (int i = 0; i < stages.Length; i++)
        {
            var sr = stages[i];
            var ps = st.PublicStages[sr.StageId];
            var ss = st.Stages[sr.StageId];
            var (pubKind, pubOpt) = StepStage(ps, sr, st.PublicMorale, tick, st.ActorId, identities, social);
            var (ownKind, ownOpt) = StepStage(ss, sr, st.CurrentMorale, tick, st.ActorId, identities, social);
            if (ownKind == null) continue;
            if (counters != null)
            {
                if (ownKind == "moodStageWarning") counters.Warnings++;
                else if (ownKind == "moodStageEntered") counters.Entered++;
                else if (ownKind == "moodStageExited") counters.Exited++;
            }
            if (deltas != null)
            {
                bool isPrivate = !(pubKind == ownKind && pubOpt == ownOpt && st.CurrentMorale == st.PublicMorale);
                deltas.Add(new(tick, ownKind, st.ActorId, null, null, sr.StageId, ownOpt, st.CurrentMorale, isPrivate));
            }
        }
    }

    private static string? ChooseStageOption(
        string actorId,
        MoodStageOption[]? options,
        ActorIdentities identities,
        Social? social)
    {
        if (options is not { Length: > 0 }) return null;
        var identity = identities.FindUnsafe(actorId);
        HashSet<string>? traits = null;
        if (identity != null && (identity.Tags.Length > 0 || identity.Roles.Length > 0))
        {
            traits = new HashSet<string>(identity.Tags, StringComparer.Ordinal);
            foreach (string r in identity.Roles) traits.Add(r);
        }
        var disp = social?.PersonalityOf(actorId) ?? new Disposition();

        string? bestId = null;
        long bestScore = long.MinValue;
        foreach (var opt in options)
        {
            long score = opt.BaseWeight;
            if (traits != null)
            {
                if (opt.PreferredTags != null)
                    foreach (string tag in opt.PreferredTags)
                        if (traits.Contains(tag)) score += opt.TagBonus;
                if (opt.AvoidedTags != null)
                    foreach (string tag in opt.AvoidedTags)
                        if (traits.Contains(tag)) score -= opt.TagPenalty;
            }
            bool hasDispRule = opt.MinCaution != null || opt.MaxCaution != null ||
                opt.MinLoyalty != null || opt.MaxLoyalty != null ||
                opt.MinSelfInterest != null || opt.MaxSelfInterest != null ||
                opt.MinHonesty != null || opt.MaxHonesty != null;
            if (hasDispRule)
            {
                bool ok = (opt.MinCaution == null || disp.Caution >= opt.MinCaution.Value) &&
                          (opt.MaxCaution == null || disp.Caution <= opt.MaxCaution.Value) &&
                          (opt.MinLoyalty == null || disp.Loyalty >= opt.MinLoyalty.Value) &&
                          (opt.MaxLoyalty == null || disp.Loyalty <= opt.MaxLoyalty.Value) &&
                          (opt.MinSelfInterest == null || disp.SelfInterest >= opt.MinSelfInterest.Value) &&
                          (opt.MaxSelfInterest == null || disp.SelfInterest <= opt.MaxSelfInterest.Value) &&
                          (opt.MinHonesty == null || disp.Honesty >= opt.MinHonesty.Value) &&
                          (opt.MaxHonesty == null || disp.Honesty <= opt.MaxHonesty.Value);
                score += ok ? opt.DispositionBonus : -opt.DispositionBonus;
            }
            if (bestId == null || score > bestScore || (score == bestScore && StringComparer.Ordinal.Compare(opt.OptionId, bestId) < 0))
            {
                bestId = opt.OptionId;
                bestScore = score;
            }
        }
        return bestId;
    }

    private static string ComputeImageDigest(AffectDailyImage img) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(img with { Digest = "" }, EngineSession.Json)));

    /// <summary>Captures a canonically ordered, SHA-256 sealed snapshot of daily-life mood state.</summary>
    public AffectDailyImage Capture()
    {
        var defs = definitions.Values.OrderBy(d => d.Code, StringComparer.Ordinal).ToArray();
        var actorImages = actors.Values.OrderBy(a => a.ActorId, StringComparer.Ordinal).Select(st =>
        {
            var buckets = st.Causes.Values
                .OrderBy(b => b.Source, StringComparer.Ordinal)
                .ThenBy(b => b.Code, StringComparer.Ordinal)
                .ThenBy(b => b.OtherActorId, StringComparer.Ordinal)
                .ThenBy(b => b.Site, StringComparer.Ordinal)
                .Select(b => new DailyCauseBucketState(b.Code, b.Source, [.. b.Stacks], b.OtherActorId, b.Site)
                {
                    Public = b.Public == null ? null : new(b.Public.Source, [.. b.Public.Stacks])
                })
                .ToArray();
            var stageViews = st.Stages.Values
                .OrderBy(s => s.StageId, StringComparer.Ordinal)
                .Select(s => s.ToView())
                .ToArray();
            var pubStageViews = st.PublicStages.Values
                .OrderBy(s => s.StageId, StringComparer.Ordinal)
                .Select(s => s.ToView())
                .ToArray();
            return new DailyActorImage(
                st.ActorId,
                st.LastMoodTick,
                st.CurrentMorale,
                st.MoveAccumulator,
                st.MoveDirection,
                st.PublicMorale,
                st.PublicMoveAccumulator,
                st.PublicMoveDirection,
                st.LastTargetMorale,
                st.LastUncappedTargetMorale,
                st.Departed,
                buckets,
                [.. st.LastReasons],
                stageViews,
                pubStageViews,
                st.PrivateOnly ? true : null);
        }).ToArray();
        var recents = recentQueue.Select(id => new DailyRecentEventImage(id, recentHashes[id])).ToArray();
        var advances = advanceQueue
            .Where(advanceCache.ContainsKey)
            .Select(id => advanceCache[id])
            .ToArray();
        var draft = new AffectDailyImage(Tick, defs, actorImages, recents, "", policy, advances.Length == 0 ? null : advances);
        return draft with { Digest = ComputeImageDigest(draft) };
    }

    private static void ValidateAndPopulateStages(
        MoodStageView[] stageViews,
        Dictionary<string, StageState> dest,
        string label,
        string actorId,
        long actorLastMoodTick,
        AffectDailyBook book)
    {
        foreach (var sv in stageViews)
        {
            if (sv == null || !book.stageById.TryGetValue(sv.StageId, out var sr) ||
                sv.State is not ("inactive" or "pending" or "warning" or "active") ||
                sv.ElapsedTicks < 0)
                throw new InvalidDataException($"Invalid {label} state '{sv?.StageId}' on actor '{actorId}'.");
            if (sv.State == "active")
            {
                if (sv.EnteredAtTick == null || sv.EnteredAtTick < 0 || sv.EnteredAtTick > actorLastMoodTick)
                    throw new InvalidDataException($"Active mood {label} '{sv.StageId}' lacks valid enteredAtTick.");
                if (sr.Options is { Length: > 0 } opts)
                {
                    if (sv.ChosenOptionId == null || !opts.Any(o => o.OptionId == sv.ChosenOptionId))
                        throw new InvalidDataException($"Active mood {label} '{sv.StageId}' holds invalid chosenOptionId.");
                }
                else if (sv.ChosenOptionId != null)
                {
                    throw new InvalidDataException($"Active mood {label} '{sv.StageId}' unexpectedly holds chosenOptionId.");
                }
            }
            else if (sv.EnteredAtTick != null || sv.ChosenOptionId != null)
            {
                throw new InvalidDataException($"Non-active mood {label} '{sv.StageId}' holds enteredAtTick or chosenOptionId.");
            }
            if (!dest.TryAdd(sv.StageId, new StageState(sv.StageId)
            {
                State = sv.State,
                ElapsedTicks = sv.ElapsedTicks,
                EnteredAtTick = sv.EnteredAtTick,
                ChosenOptionId = sv.ChosenOptionId
            }))
                throw new InvalidDataException($"Duplicate {label} state '{sv.StageId}' on actor '{actorId}'.");
        }
        if (dest.Count != book.resolvedStages.Length)
            throw new InvalidDataException($"Incomplete mood {label} set on actor '{actorId}'.");
    }

    /// <summary>Restores daily mood state and rejects corrupt digests or forged semantic invariants.</summary>
    public static AffectDailyBook Restore(AffectDailyImage image, ActorIdentities ids, AffectBook? legacyAffect = null)
    {
        if (image == null || image.Definitions == null || image.Actors == null || image.RecentEvents == null)
            throw new InvalidDataException("Missing daily mood checkpoint fields.");
        if (string.IsNullOrWhiteSpace(image.Digest) || !StringComparer.Ordinal.Equals(image.Digest, ComputeImageDigest(image)))
            throw new InvalidDataException("Daily mood checkpoint digest mismatch.");
        if (image.Tick is < 0 or > MaxTick)
            throw new InvalidDataException("Invalid daily mood tick in checkpoint.");
        if (image.Definitions.Length > MaxCauseDefinitions)
            throw new InvalidDataException("Too many daily mood cause definitions in checkpoint.");

        var book = new AffectDailyBook { Tick = image.Tick };
        try
        {
            foreach (var d in image.Definitions)
            {
                ValidateCauseDefinition(d);
                if (!book.definitions.TryAdd(d.Code, d))
                    throw new InvalidDataException($"Duplicate mood cause definition '{d.Code}' in checkpoint.");
            }
            if (image.Policy != null)
            {
                if (image.Policy.Tick > image.Tick)
                    throw new InvalidDataException("Daily mood policy tick exceeds saved tick in checkpoint.");
                var (needRules, needCodes, normStages, stageMap) = ValidatePolicy(image.Policy, book.definitions, restoring: true);
                book.policy = image.Policy with { Stages = normStages };
                book.resolvedNeedRules = needRules;
                book.resolvedNeedCodes = needCodes;
                book.resolvedStages = normStages;
                book.stageById = stageMap;
            }
            else if (image.Actors.Length > 0)
            {
                throw new InvalidDataException("Daily mood actors present without a policy in checkpoint.");
            }

            if (image.RecentEvents.Length > MaxRecentEvents)
                throw new InvalidDataException("Too many recent daily mood event hashes in checkpoint.");
            foreach (var re in image.RecentEvents)
            {
                if (re == null || string.IsNullOrWhiteSpace(re.EventId) || string.IsNullOrWhiteSpace(re.PayloadHash))
                    throw new InvalidDataException("Invalid recent daily mood event record in checkpoint.");
                ModuleCatalog.CheckId(re.EventId, "eventId");
                if (book.recentHashes.ContainsKey(re.EventId))
                    throw new InvalidDataException($"Duplicate recent mood eventId '{re.EventId}' in checkpoint.");
                book.recentQueue.Enqueue(re.EventId);
                book.recentHashes[re.EventId] = re.PayloadHash;
            }
            if (image.RecentAdvances != null)
            {
                if (image.RecentAdvances.Length > MaxRecentAdvances)
                    throw new InvalidDataException("Too many recent daily mood advances in checkpoint.");
                foreach (var ra in image.RecentAdvances)
                {
                    if (ra == null || string.IsNullOrWhiteSpace(ra.EventId) || string.IsNullOrWhiteSpace(ra.PayloadHash))
                        throw new InvalidDataException("Invalid recent daily mood advance record in checkpoint.");
                    ModuleCatalog.CheckId(ra.EventId, "eventId");
                    if (ra.EventId.StartsWith("auto/", StringComparison.Ordinal))
                        throw new InvalidDataException($"Reserved auto/ eventId '{ra.EventId}' in recent daily mood advances.");
                    if (!book.recentHashes.TryGetValue(ra.EventId, out string? expectedHash) ||
                        !StringComparer.Ordinal.Equals(expectedHash, ra.PayloadHash))
                        throw new InvalidDataException($"Recent daily mood advance '{ra.EventId}' disagrees with recent event hashes.");
                    if (book.advanceCache.ContainsKey(ra.EventId))
                        throw new InvalidDataException($"Duplicate recent daily mood advance '{ra.EventId}' in checkpoint.");
                    if (ra.Tick is < 0 || ra.Tick > image.Tick ||
                        ra.ActorsEvaluated < 0 ||
                        ra.WarningsTriggered < 0 || ra.StagesEntered < 0 || ra.StagesExited < 0)
                        throw new InvalidDataException($"Invalid cached mood advance view '{ra.EventId}' in checkpoint.");
                    book.advanceQueue.Enqueue(ra.EventId);
                    book.advanceCache[ra.EventId] = ra;
                }
            }

            long speedWin = book.policy?.SpeedWindowTicks ?? 1L;
            int baseline = book.policy?.BaselineMorale ?? 50;
            foreach (var ai in image.Actors)
            {
                if (ai == null || string.IsNullOrWhiteSpace(ai.ActorId) || !ids.Known(ai.ActorId))
                    throw new InvalidDataException("Unknown or null actor in daily mood checkpoint.");
                if (book.actors.ContainsKey(ai.ActorId))
                    throw new InvalidDataException($"Duplicate actor '{ai.ActorId}' in daily mood checkpoint.");
                if (ai.LastMoodTick < 0 || ai.LastMoodTick > image.Tick ||
                    ai.CurrentMorale is < 0 or > 100 || ai.PublicMorale is < 0 or > 100 ||
                    ai.MoveAccumulator < 0 || ai.MoveAccumulator >= speedWin ||
                    ai.PublicMoveAccumulator < 0 || ai.PublicMoveAccumulator >= speedWin ||
                    ai.MoveDirection is < -1 or > 1 || ai.PublicMoveDirection is < -1 or > 1 ||
                    (ai.MoveDirection == 0 && ai.MoveAccumulator != 0) ||
                    (ai.PublicMoveDirection == 0 && ai.PublicMoveAccumulator != 0) ||
                    ai.LastTargetMorale is < 0 or > 100)
                    throw new InvalidDataException($"Out-of-range daily mood bounds for actor '{ai.ActorId}'.");
                if (ai.ActiveCauses == null || ai.ActiveCauses.Length > MaxActorActiveCauses ||
                    ai.LastReasons == null || ai.StageStates == null || ai.PublicStageStates == null)
                    throw new InvalidDataException($"Missing daily mood collections for actor '{ai.ActorId}'.");

                if (ai.PrivateOnly == false)
                    throw new InvalidDataException($"Invalid privateOnly flag in daily mood checkpoint for actor '{ai.ActorId}'.");

                var st = new ActorMoodState(ai.ActorId, ai.CurrentMorale, ai.LastMoodTick)
                {
                    MoveAccumulator = ai.MoveAccumulator,
                    MoveDirection = ai.MoveDirection,
                    PublicMorale = ai.PublicMorale,
                    PublicMoveAccumulator = ai.PublicMoveAccumulator,
                    PublicMoveDirection = ai.PublicMoveDirection,
                    LastTargetMorale = ai.LastTargetMorale,
                    LastUncappedTargetMorale = ai.LastUncappedTargetMorale,
                    Departed = ai.Departed,
                    PrivateOnly = ai.PrivateOnly == true
                };

                foreach (var cb in ai.ActiveCauses)
                {
                    if (cb == null || string.IsNullOrWhiteSpace(cb.Code) || cb.Source is not ("cause" or "loss") ||
                        !book.definitions.TryGetValue(cb.Code, out var def) || cb.Stacks == null ||
                        cb.Stacks.Length == 0 && cb.Public == null || cb.Stacks.Length > def.MaxStacks ||
                        cb.Public is { } pub && (pub.Source is not ("cause" or "loss") || pub.Stacks == null || pub.Stacks.Length == 0 || pub.Stacks.Length > def.MaxStacks))
                        throw new InvalidDataException($"Invalid saved cause bucket '{cb?.Code}' on actor '{ai.ActorId}'.");
                    ModuleCatalog.CheckId(cb.Code, "code");
                    if (cb.OtherActorId != null)
                    {
                        ModuleCatalog.CheckId(cb.OtherActorId, "otherActorId");
                        if (!ids.Known(cb.OtherActorId))
                            throw new InvalidDataException($"Unknown otherActorId '{cb.OtherActorId}' in saved cause '{cb.Code}'.");
                    }
                    if (cb.Site != null) ModuleCatalog.CheckId(cb.Site, "site");
                    var b = new CauseBucket(cb.Code, cb.Source, cb.OtherActorId, cb.Site);
                    foreach (var sk in cb.Stacks.Concat(cb.Public?.Stacks ?? []))
                    {
                        if (sk == null || sk.Strength == 0 || sk.Strength is < -100 or > 100 ||
                            Math.Sign(sk.Strength) != Math.Sign(def.Strength) ||
                            sk.AppliedTick < 0 || sk.AppliedTick > ai.LastMoodTick ||
                            sk.UntilTick <= ai.LastMoodTick || sk.UntilTick > MaxTick ||
                            sk.UntilTick - sk.AppliedTick > MaxDurationTicks)
                            throw new InvalidDataException($"Invalid saved cause stack in '{cb.Code}' on actor '{ai.ActorId}'.");
                    }
                    b.Stacks.AddRange(cb.Stacks);
                    if (cb.Public != null)
                    {
                        var seen = new CauseBucket(cb.Code, cb.Public.Source, cb.OtherActorId, cb.Site);
                        seen.Stacks.AddRange(cb.Public.Stacks);
                        b.KeepIfDifferent(seen);
                        if (b.Public == null || seen.Stacks.Any(sk => sk.Private))
                            throw new InvalidDataException($"Invalid public causes in '{cb.Code}' on actor '{ai.ActorId}'.");
                    }
                    if (!st.Causes.TryAdd((cb.Code, cb.OtherActorId, cb.Site), b))
                        throw new InvalidDataException($"Duplicate cause bucket '{cb.Code}' on actor '{ai.ActorId}'.");
                }

                var usedNeedIndices = new HashSet<int>();
                var usedNeedIds = new HashSet<string>(StringComparer.Ordinal);
                var matchedBuckets = new HashSet<(string Code, string? OtherActorId, string? Site)>();
                bool seenAffectReason = false;
                int reasonSum = baseline;
                foreach (var r in ai.LastReasons)
                {
                    if (r == null || string.IsNullOrWhiteSpace(r.Code) ||
                        r.Contribution == 0 ||
                        r.Source is not ("need" or "cause" or "loss" or "affect"))
                        throw new InvalidDataException($"Invalid saved reason on actor '{ai.ActorId}'.");
                    ModuleCatalog.CheckId(r.Code, "code");
                    if (r.OtherActorId != null) ModuleCatalog.CheckId(r.OtherActorId, "otherActorId");
                    if (r.Site != null) ModuleCatalog.CheckId(r.Site, "site");

                    if (r.Source == "need")
                    {
                        if (r.OtherActorId != null || r.Site != null || r.Stacks != 1 || r.UntilTick != null || r.Private)
                            throw new InvalidDataException($"Invalid saved need reason '{r.Code}' on actor '{ai.ActorId}'.");
                        int matchIdx = -1;
                        for (int idx = 0; idx < book.resolvedNeedRules.Length; idx++)
                        {
                            if (usedNeedIndices.Contains(idx) || usedNeedIds.Contains(book.resolvedNeedRules[idx].NeedId))
                                continue;
                            if (StringComparer.Ordinal.Equals(book.resolvedNeedCodes[idx], r.Code) &&
                                book.resolvedNeedRules[idx].Contribution == r.Contribution)
                            {
                                matchIdx = idx;
                                break;
                            }
                        }
                        if (matchIdx < 0)
                            throw new InvalidDataException($"Saved need reason '{r.Code}' has no matching policy rule on actor '{ai.ActorId}'.");
                        usedNeedIndices.Add(matchIdx);
                        usedNeedIds.Add(book.resolvedNeedRules[matchIdx].NeedId);
                    }
                    else if (r.Source == "affect")
                    {
                        if (seenAffectReason || r.OtherActorId != null || r.Site != null || r.Stacks != 1 || r.UntilTick == null || legacyAffect == null)
                            throw new InvalidDataException($"Invalid saved affect reason '{r.Code}' on actor '{ai.ActorId}'.");
                        var (ownDelta, pubDelta) = legacyAffect.LegacyMoraleOffsetAt(ai.ActorId, ai.LastMoodTick);
                        long expectedUntil = Math.Min(MaxTick, ai.LastMoodTick + Math.Abs(ownDelta));
                        if (ownDelta == 0 || r.Code != "affect:morale" || r.Contribution != ownDelta ||
                            r.UntilTick != expectedUntil || r.Private != (pubDelta == 0))
                            throw new InvalidDataException($"Saved affect reason '{r.Code}' disagrees with affect state on actor '{ai.ActorId}'.");
                        seenAffectReason = true;
                    }
                    else
                    {
                        var key = (r.Code, r.OtherActorId, r.Site);
                        if (!matchedBuckets.Add(key) ||
                            !st.Causes.TryGetValue(key, out var bucket) || bucket.Stacks.Count == 0 ||
                            !StringComparer.Ordinal.Equals(bucket.Source, r.Source))
                            throw new InvalidDataException($"Saved cause reason '{r.Code}' disagrees with active causes on actor '{ai.ActorId}'.");
                        var def = book.definitions[bucket.Code];
                        int expectedSum = 0;
                        long maxUntil = 0;
                        bool allPriv = true;
                        foreach (var sk in bucket.Stacks)
                        {
                            expectedSum += sk.Strength;
                            if (sk.UntilTick > maxUntil) maxUntil = sk.UntilTick;
                            if (!sk.Private) allPriv = false;
                        }
                        if (def.MaxTotalContribution is int cap)
                            expectedSum = def.Strength > 0 ? Math.Min(expectedSum, cap) : Math.Max(expectedSum, -cap);
                        if (r.Contribution != expectedSum ||
                            r.Stacks != bucket.Stacks.Count ||
                            r.UntilTick != maxUntil ||
                            r.Private != allPriv)
                            throw new InvalidDataException($"Saved cause reason '{r.Code}' details disagree with bucket state on actor '{ai.ActorId}'.");
                    }

                    reasonSum += r.Contribution;
                    st.LastReasons.Add(r);
                }
                if (matchedBuckets.Count != st.Causes.Values.Count(b => b.Stacks.Count > 0))
                    throw new InvalidDataException($"Active cause buckets missing from saved reasons on actor '{ai.ActorId}'.");
                int expectedAffectDelta = legacyAffect?.LegacyMoraleOffsetAt(ai.ActorId, ai.LastMoodTick).OwnDelta ?? 0;
                if (expectedAffectDelta != 0 && !seenAffectReason)
                    throw new InvalidDataException($"Active affect morale delta missing from saved reasons on actor '{ai.ActorId}'.");
                if (reasonSum != ai.LastUncappedTargetMorale || Math.Clamp(reasonSum, 0, 100) != ai.LastTargetMorale)
                    throw new InvalidDataException($"Saved daily mood reasons disagree with target morale for actor '{ai.ActorId}'.");

                if (st.PrivateOnly && (st.Departed || st.Causes.Values.Any(b => b.Seen().Stacks.Count > 0)))
                    throw new InvalidDataException($"Inconsistent privateOnly flag for actor '{ai.ActorId}'.");

                ValidateAndPopulateStages(ai.StageStates, st.Stages, "stage", ai.ActorId, ai.LastMoodTick, book);
                ValidateAndPopulateStages(ai.PublicStageStates, st.PublicStages, "public stage", ai.ActorId, ai.LastMoodTick, book);

                book.actors[ai.ActorId] = st;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid daily mood checkpoint state.", ex);
        }
        return book;
    }
}
