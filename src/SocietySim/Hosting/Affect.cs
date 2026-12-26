namespace SocietySim.Hosting;

public sealed record AffectEventRequest(
    string EventId,
    long Tick,
    string ActorId,
    string Kind,
    string EvidenceId,
    string? OtherActorId = null,
    string? Site = null,
    int Intensity = 2,
    bool Private = false);

public sealed record AffectSupportRequest(
    string EventId,
    long Tick,
    string SupporterId,
    string RecipientId,
    string? EvidenceId = null,
    string? Site = null,
    int Strength = 2);

public sealed record AffectQuery(string? ActorId = null, long? AsOfTick = null, string? ListenerId = null);

public sealed record AffectCauseView(
    string EventId,
    long Tick,
    string Kind,
    string EvidenceId,
    string Basis,
    string? OtherActorId = null,
    string? Site = null);

public sealed record AffectSnapshot(
    int Stress,
    int Grief,
    int Resentment,
    int Morale,
    string Mood,
    AffectCauseView[] VisibleCauses)
{
    public int? BaselineMorale { get; init; }
    public int? TargetMorale { get; init; }
    public int? UncappedTargetMorale { get; init; }
    public MoodReasonView[]? Reasons { get; init; }
    public MoodStageView[]? Stages { get; init; }
}

public sealed record ActorAffectView(
    string ActorId,
    long Tick,
    int Stress,
    int Grief,
    int Resentment,
    int Morale,
    string Mood,
    AffectCauseView[] VisibleCauses)
{
    public int? BaselineMorale { get; init; }
    public int? TargetMorale { get; init; }
    public int? UncappedTargetMorale { get; init; }
    public MoodReasonView[]? Reasons { get; init; }
    public MoodStageView[]? Stages { get; init; }
}

public sealed record AffectStatusView(long Tick, ActorAffectView[] Actors);

internal sealed record ActorAffectBounds(
    string ActorId,
    long LastTick,
    int Stress,
    int Grief,
    int Resentment,
    int Morale);

internal sealed record AffectJournalEntry(
    AffectEventRequest? Event = null,
    AffectSupportRequest? Support = null,
    int? SocialCount = null,
    int? LifecycleCount = null,
    bool AutoHook = false);

internal sealed record AffectImage(
    AffectJournalEntry[] Events,
    ActorAffectBounds[] States,
    Dictionary<string, int>? RetiredCounts = null,
    AffectDailyImage? Daily = null);

internal sealed partial class AffectBook
{
    private const long MaxTick = 1_000_000_000_000;

    private sealed record AppliedDelta(
        long Tick,
        int DStress,
        int DGrief,
        int DResentment,
        int DMorale,
        AffectCauseView Cause,
        bool Private);

    private sealed class ActorState(string actorId)
    {
        public string ActorId { get; } = actorId;
        public long LastTick { get; set; }
        public int Stress { get; set; }
        public int Grief { get; set; }
        public int Resentment { get; set; }
        public int Morale { get; set; } = 50;
        public long PublicLastTick { get; set; }
        public int PublicStress { get; set; }
        public int PublicGrief { get; set; }
        public int PublicResentment { get; set; }
        public int PublicMorale { get; set; } = 50;
        public List<AppliedDelta> History { get; } = [];
    }

    private readonly List<AffectJournalEntry> ordered = [];
    private readonly Dictionary<string, AffectJournalEntry> byEventId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ActorState> states = new(StringComparer.Ordinal);
    private readonly HashSet<(string ActorId, string Kind, string CanonicalId)> citedEvidence = [];
    private readonly Dictionary<(string SupporterId, string RecipientId), long> lastSupportTick = [];
    private readonly Dictionary<string, int> retiredAfterCount = new(StringComparer.Ordinal);
    private AffectDailyBook? daily;
    internal LimitUse[] Limits() => (daily ?? new AffectDailyBook()).Limits();
    private long legacyTick, publicTick;
    private Behavior? contextBehavior;
    private ActorIdentities? contextIdentities;
    private Social? contextSocial;
    private Func<string, int?>? contextActiveDepSeq;
    private Action<AffectDailyBook.DailyDelta>? contextEmitDailyDelta;
    /// <summary>Gets who is moved, by which evidence, when, and by how much in all.</summary>
    internal Action<string, string, long, int>? Felt { get; set; }

    public long Tick => Math.Max(legacyTick, daily?.Tick ?? 0L);
    internal int EvidenceVersion => ordered.Count + (daily?.Version ?? 0);
    internal bool HasEvent(string eventId) => byEventId.ContainsKey(eventId);
    internal bool HasCited(string actorId, string kind, string canonicalId) => citedEvidence.Contains((actorId, kind, canonicalId));
    internal bool HasDailyEvent(string eventId) => daily?.HasEvent(eventId) == true;
    internal bool HasDailyPolicy => daily?.HasPolicy == true;
    internal bool HasLossSpread => daily?.HasLossSpread == true;
    internal static string MakeAutoHookId(string raw) => raw.Length <= 256 ? raw :
        "auto/" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));

    internal void AttachDailyContext(
        Behavior? beh,
        ActorIdentities? ids,
        Social? soc,
        Func<string, int?>? activeDepSeq,
        Action<AffectDailyBook.DailyDelta>? emitDailyDelta)
    {
        contextBehavior = beh;
        contextIdentities = ids;
        contextSocial = soc;
        contextActiveDepSeq = activeDepSeq;
        contextEmitDailyDelta = emitDailyDelta;
        daily?.InvalidateQuickCache();
    }

    internal bool SetMoodPolicy(
        MoodPolicyRequest request,
        IEnumerable<string> activeKnownActors,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        Action<AffectDailyBook.DailyDelta> emitDelta)
    {
        var book = daily ?? new AffectDailyBook();
        bool applied = book.SetPolicy(request, activeKnownActors, behavior, identities, social, this, emitDelta);
        if (daily == null) daily = book;
        return applied;
    }

    internal bool DefineMoodCause(MoodCauseDefinitionRequest request)
    {
        var book = daily ?? new AffectDailyBook();
        bool applied = book.DefineCause(request);
        if (daily == null) daily = book;
        return applied;
    }

    internal bool RecordMoodCause(
        MoodCauseRecordRequest request,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        IEnumerable<string> activeKnownActors,
        HashSet<string>? kinAndHousehold,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        Action<AffectDailyBook.DailyDelta> emitDelta,
        out bool effectivePrivate)
    {
        var book = daily ?? new AffectDailyBook();
        bool applied = book.RecordCause(request, isKnownActor, activeDepSeq, activeKnownActors, kinAndHousehold,
            behavior, identities, social, this, emitDelta, out effectivePrivate);
        if (daily == null && applied) daily = book;
        return applied;
    }

    internal void ValidateDeathLossSpread(
        long tick,
        string deceasedActorId,
        string lifecycleEventId,
        string? site,
        IEnumerable<string> activeKnownActors,
        HashSet<string> kinAndHousehold,
        Social? social) =>
        daily?.ValidateDeathLossSpread(tick, deceasedActorId, lifecycleEventId, site, activeKnownActors, kinAndHousehold, social);

    internal bool SpreadDeathLoss(
        long tick,
        string deceasedActorId,
        string lifecycleEventId,
        string? site,
        IEnumerable<string> activeKnownActors,
        HashSet<string> kinAndHousehold,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        Action<AffectDailyBook.DailyDelta> emitDelta) =>
        daily?.SpreadDeathLoss(tick, deceasedActorId, lifecycleEventId, site, activeKnownActors,
            kinAndHousehold, behavior, identities, social, this, emitDelta) ?? false;

    internal MoodAdvanceView AdvanceDailyMood(
        AdvanceMoodRequest request,
        IEnumerable<string> activeKnownActors,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        Behavior? behavior,
        ActorIdentities identities,
        Social? social,
        Action<AffectDailyBook.DailyDelta> emitDelta)
    {
        if (daily == null)
            throw new InvalidOperationException("Set a daily mood policy via setMoodPolicy before advancing daily mood.");
        return daily.Advance(request, activeKnownActors, isKnownActor, activeDepSeq, behavior, identities, social, this, emitDelta);
    }

    internal void SyncActorBeforeNeedChange(
        string actorId,
        long atTick,
        Behavior? behavior,
        ActorIdentities? identities,
        Social? social,
        Action<AffectDailyBook.DailyDelta> emitDelta)
    {
        if (identities != null)
            daily?.SyncActorBeforeNeedChange(actorId, atTick, behavior, identities, social, this, emitDelta);
    }

    internal void FreezeActorAt(
        string actorId,
        long atTick,
        Behavior? behavior,
        ActorIdentities? identities,
        Social? social,
        Action<AffectDailyBook.DailyDelta> emitDelta)
    {
        if (identities != null)
            daily?.FreezeActorAt(actorId, atTick, behavior, identities, social, this, emitDelta);
    }

    internal void ReanchorActorAt(
        string actorId,
        long atTick,
        Behavior? behavior,
        ActorIdentities? identities,
        Social? social,
        Action<AffectDailyBook.DailyDelta> emitDelta)
    {
        if (identities != null)
            daily?.ReanchorActorAt(actorId, atTick, behavior, identities, social, this, emitDelta);
    }
    internal void MarkRetiredWithoutExit(string actorId) => retiredAfterCount[actorId] = ordered.Count;
    internal string[] ReferencedEvidenceIds() =>
        ordered.Select(e => e.Event?.EvidenceId ?? e.Support?.EvidenceId)
            .Where(id => id != null)
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static void CheckTick(long tick)
    {
        if (tick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative affect tick within bounds.");
    }

    private static (int Stress, int Grief, int Resentment, int Morale) Decay(
        int stress, int grief, int resentment, int morale, long fromTick, long toTick)
    {
        if (toTick <= fromTick) return (stress, grief, resentment, morale);
        long rawDt = toTick - fromTick;
        long dt = Math.Min(rawDt, 1_000L);
        int s = Math.Clamp((int)(stress - dt * 2L), 0, 100);
        long dgSteps = rawDt > 1_000L ? 500L : ((toTick / 2L) - (fromTick / 2L));
        int g = Math.Clamp((int)(grief - dgSteps), 0, 100);
        int r = Math.Clamp((int)(resentment - dt), 0, 100);
        int m = morale > 50
            ? Math.Clamp((int)Math.Max(50L, morale - dt), 0, 100)
            : Math.Clamp((int)Math.Min(50L, morale + dt), 0, 100);
        return (s, g, r, m);
    }

    private static string MoodLabel(int stress, int grief, int resentment, int morale)
    {
        if (grief >= 30 && grief >= stress && grief >= resentment) return "grieving";
        if (stress >= 35) return "distressed";
        if (resentment >= 35) return "resentful";
        if (morale >= 65 && stress < 20 && grief < 20) return "uplifted";
        return "steady";
    }

    private static int ScaleHalf(int delta) => delta == 0 ? 0 : (delta > 0 ? Math.Max(1, delta / 2) : Math.Min(-1, delta / 2));

    private bool CheckIdempotent(string eventId, AffectJournalEntry desired)
    {
        if (!byEventId.TryGetValue(eventId, out var prior)) return true;
        if (prior.Event != desired.Event || prior.Support != desired.Support || prior.AutoHook != desired.AutoHook)
            throw new InvalidOperationException($"Affect event ID '{eventId}' already identifies a different record.");
        return false;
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

    private static int DecayMoraleOnly(int morale, long fromTick, long toTick)
    {
        if (toTick <= fromTick) return morale;
        long dt = Math.Min(toTick - fromTick, 1_000L);
        return morale > 50
            ? Math.Clamp((int)Math.Max(50L, morale - dt), 0, 100)
            : Math.Clamp((int)Math.Min(50L, morale + dt), 0, 100);
    }

    internal (int OwnDelta, int PubDelta) LegacyMoraleOffsetAt(string actorId, long atTick)
    {
        if (!states.TryGetValue(actorId, out var st) || st.History.Count == 0)
            return (0, 0);
        if (atTick >= st.LastTick)
        {
            if (st.Morale == 50 && st.PublicMorale == 50) return (0, 0);
            int own = DecayMoraleOnly(st.Morale, st.LastTick, atTick) - 50;
            int pub = DecayMoraleOnly(st.PublicMorale, st.PublicLastTick, atTick) - 50;
            return (own, pub);
        }
        int cs = 50, cp = 50;
        long prevOwn = 0, prevPub = 0;
        foreach (var h in st.History)
        {
            if (h.Tick > atTick) break;
            cs = Math.Clamp(DecayMoraleOnly(cs, prevOwn, h.Tick) + h.DMorale, 0, 100);
            prevOwn = h.Tick;
            if (!h.Private)
            {
                cp = Math.Clamp(DecayMoraleOnly(cp, prevPub, h.Tick) + h.DMorale, 0, 100);
                prevPub = h.Tick;
            }
        }
        cs = DecayMoraleOnly(cs, prevOwn, atTick);
        cp = DecayMoraleOnly(cp, prevPub, atTick);
        return (cs - 50, cp - 50);
    }

    internal void CollectLegacyMoraleKnots(string actorId, long cur, long toTick, SortedSet<long> knots)
    {
        if (toTick <= cur || !states.TryGetValue(actorId, out var st) || st.History.Count == 0)
            return;
        void AddDecayKnots(long anchor)
        {
            var (own, pub) = LegacyMoraleOffsetAt(actorId, anchor);
            int span = Math.Max(Math.Abs(own), Math.Abs(pub));
            for (int k = 1; k <= span; k++)
            {
                long t = anchor + k;
                if (t >= toTick) break;
                if (t > cur) knots.Add(t);
            }
        }
        AddDecayKnots(cur);
        foreach (var h in st.History)
        {
            if (h.Tick <= cur) continue;
            if (h.Tick >= toTick) break;
            knots.Add(h.Tick);
            AddDecayKnots(h.Tick);
        }
    }

    private void CommitDelta(string actorId, long tick, int ds, int dg, int dr, int dm, AffectCauseView cause, bool isPrivate)
    {
        if (!states.TryGetValue(actorId, out var st))
            states[actorId] = st = new(actorId);
        var (s, g, r, m) = Decay(st.Stress, st.Grief, st.Resentment, st.Morale, st.LastTick, tick);
        st.Stress = Math.Clamp(s + ds, 0, 100);
        st.Grief = Math.Clamp(g + dg, 0, 100);
        st.Resentment = Math.Clamp(r + dr, 0, 100);
        st.Morale = Math.Clamp(m + dm, 0, 100);
        st.LastTick = tick;
        if (!isPrivate)
        {
            var (ps, pg, pr, pm) = Decay(st.PublicStress, st.PublicGrief, st.PublicResentment, st.PublicMorale, st.PublicLastTick, tick);
            st.PublicStress = Math.Clamp(ps + ds, 0, 100);
            st.PublicGrief = Math.Clamp(pg + dg, 0, 100);
            st.PublicResentment = Math.Clamp(pr + dr, 0, 100);
            st.PublicMorale = Math.Clamp(pm + dm, 0, 100);
            st.PublicLastTick = tick;
        }
        st.History.Add(new(tick, ds, dg, dr, dm, cause, isPrivate));
    }

    public bool Record(
        AffectEventRequest input,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        Func<string, string, string, string?, string?, long, (string? Basis, string? CanonicalId)> evidenceBasis,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool autoHook = false,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        if (!autoHook && input.EventId.StartsWith("auto/", StringComparison.Ordinal))
            throw new ArgumentException("Affect event IDs starting with 'auto/' are reserved for engine hooks.");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.Kind, "kind");
        ModuleCatalog.CheckId(input.EvidenceId, "evidenceId");
        if (input.OtherActorId != null) ModuleCatalog.CheckId(input.OtherActorId, "otherActorId");
        if (input.Site != null) ModuleCatalog.CheckId(input.Site, "site");
        if (input.Kind is not ("bereavement" or "insolvency" or "betrayal" or "hardship" or "rescue" or "recognition"))
            throw new ArgumentException("Select affect kind bereavement, insolvency, betrayal, hardship, rescue, or recognition.");
        if (input.Intensity is < 1 or > 3)
            throw new ArgumentException("Supply affect intensity in 1..3.");
        CheckTick(input.Tick);

        var entry = new AffectJournalEntry(Event: input, SocialCount: socialCount, LifecycleCount: lifecycleCount, AutoHook: autoHook);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick)
            throw new ArgumentException("Affect tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Affect tick precedes social or lifecycle clock.");

        RequireKnownActive(input.ActorId, "actorId", isKnownActor, activeDepSeq);
        if (input.OtherActorId != null && !isKnownActor(input.OtherActorId))
            throw new ArgumentException($"Unknown otherActorId '{input.OtherActorId}'.");

        var (basis, canonicalId) = evidenceBasis(input.ActorId, input.Kind, input.EvidenceId, input.OtherActorId, input.Site, input.Tick);
        if (basis is not ("witnessed" or "hearsay") || string.IsNullOrEmpty(canonicalId))
            throw new ArgumentException("Actor holds no valid witnessed or attributed evidence for this affect event.");

        var citeKey = (input.ActorId, input.Kind, canonicalId);
        if (!citedEvidence.Add(citeKey))
            throw new InvalidOperationException("This evidence has already been cited for this actor and affect kind.");

        int i = input.Intensity;
        var (bs, bg, br, bm) = input.Kind switch
        {
            "bereavement" => (8 * i, 14 * i, 0, -10 * i),
            "insolvency" => (12 * i, 0, 0, -10 * i),
            "betrayal" => (6 * i, 0, 14 * i, -8 * i),
            "hardship" => (10 * i, 0, 0, -6 * i),
            "rescue" => (-8 * i, -4 * i, -4 * i, 10 * i),
            _ => (-5 * i, 0, 0, 12 * i)
        };
        if (basis == "hearsay")
        {
            bs = ScaleHalf(bs);
            bg = ScaleHalf(bg);
            br = ScaleHalf(br);
            bm = ScaleHalf(bm);
        }

        var cause = new AffectCauseView(input.EventId, input.Tick, input.Kind, input.EvidenceId, basis, input.OtherActorId, input.Site);
        bool syncDaily = !restore && daily?.HasPolicy == true && contextIdentities != null;
        if (syncDaily)
            daily!.SyncActorBeforeAffectChange(input.ActorId, input.Tick, contextBehavior, contextIdentities!, contextSocial, this, contextEmitDailyDelta, isPrivate: input.Private);
        CommitDelta(input.ActorId, input.Tick, bs, bg, br, bm, cause, input.Private);

        byEventId.Add(input.EventId, entry);
        ordered.Add(entry);
        legacyTick = input.Tick;
        if (!input.Private) publicTick = input.Tick;
        if (syncDaily)
            daily!.RefreshActorAfterAffectChange(input.ActorId, input.Tick, contextBehavior, contextIdentities!, contextSocial, this, contextEmitDailyDelta, isPrivate: input.Private);
        Felt?.Invoke(input.ActorId, input.EvidenceId, input.Tick, Math.Abs(bs) + Math.Abs(bg) + Math.Abs(br) + Math.Abs(bm));
        return true;
    }

    public bool Support(
        AffectSupportRequest input,
        Social? social,
        Func<string, bool> isKnownActor,
        Func<string, int?> activeDepSeq,
        Func<string, string, string, string?, string?, long, (string? Basis, string? CanonicalId)>? evidenceBasis = null,
        long socialTick = 0,
        long lifecycleTick = 0,
        int socialCount = 0,
        int lifecycleCount = 0,
        bool restore = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        if (input.EventId.StartsWith("auto/", StringComparison.Ordinal))
            throw new ArgumentException("Affect event IDs starting with 'auto/' are reserved for engine hooks.");
        ModuleCatalog.CheckId(input.SupporterId, "supporterId");
        ModuleCatalog.CheckId(input.RecipientId, "recipientId");
        if (input.EvidenceId != null) ModuleCatalog.CheckId(input.EvidenceId, "evidenceId");
        if (input.Site != null) ModuleCatalog.CheckId(input.Site, "site");
        if (input.SupporterId == input.RecipientId)
            throw new ArgumentException("Supporter and recipient must be distinct actors.");
        if (input.Strength is < 1 or > 3)
            throw new ArgumentException("Supply affect support strength in 1..3.");
        CheckTick(input.Tick);

        var entry = new AffectJournalEntry(Support: input, SocialCount: socialCount, LifecycleCount: lifecycleCount);
        if (!CheckIdempotent(input.EventId, entry)) return false;
        if (input.Tick < Tick)
            throw new ArgumentException("Affect tick cannot move backward.");
        if (!restore && (input.Tick < socialTick || input.Tick < lifecycleTick))
            throw new ArgumentException("Affect tick precedes social or lifecycle clock.");

        RequireKnownActive(input.SupporterId, "supporterId", isKnownActor, activeDepSeq);
        RequireKnownActive(input.RecipientId, "recipientId", isKnownActor, activeDepSeq);

        var pairKey = (input.SupporterId, input.RecipientId);
        if (lastSupportTick.TryGetValue(pairKey, out long prevTick) && input.Tick < prevTick + 4L)
            throw new InvalidOperationException("Affect support from the same supporter requires a 4-tick cooldown.");

        if (social != null)
        {
            if (social.HasRivalry(input.RecipientId, input.SupporterId))
                throw new InvalidOperationException("Rivalry prevents social support recovery.");
            if (social.BaseTrust(input.RecipientId, input.SupporterId) < 25)
                throw new InvalidOperationException("Insufficient recipient trust for social support recovery.");
        }

        string basis = "witnessed";
        if (input.EvidenceId != null)
        {
            if (evidenceBasis == null)
                throw new ArgumentException("Supplied evidence cannot be verified.");
            var (resolvedBasis, canonicalId) = evidenceBasis(input.RecipientId, "rescue", input.EvidenceId, input.SupporterId, input.Site, input.Tick);
            if (resolvedBasis is not ("witnessed" or "hearsay") || string.IsNullOrEmpty(canonicalId))
                throw new ArgumentException("Support evidence is invalid or ungrounded.");
            basis = resolvedBasis;
        }

        int s = input.Strength;
        var cause = new AffectCauseView(input.EventId, input.Tick, "support", input.EvidenceId ?? input.EventId,
            basis, input.SupporterId, input.Site);
        bool syncDaily = !restore && daily?.HasPolicy == true && contextIdentities != null;
        if (syncDaily)
            daily!.SyncActorBeforeAffectChange(input.RecipientId, input.Tick, contextBehavior, contextIdentities!, contextSocial, this, contextEmitDailyDelta);
        CommitDelta(input.RecipientId, input.Tick, -6 * s, -5 * s, -4 * s, 6 * s, cause, isPrivate: false);
        lastSupportTick[pairKey] = input.Tick;

        byEventId.Add(input.EventId, entry);
        ordered.Add(entry);
        legacyTick = publicTick = input.Tick;
        if (syncDaily)
            daily!.RefreshActorAfterAffectChange(input.RecipientId, input.Tick, contextBehavior, contextIdentities!, contextSocial, this, contextEmitDailyDelta);
        if (input.EvidenceId != null) Felt?.Invoke(input.RecipientId, input.EvidenceId, input.Tick, (6 + 5 + 4 + 6) * s);
        return true;
    }

    private (int Stress, int Grief, int Resentment, int Morale, List<AppliedDelta> Causes) EvaluateAt(ActorState st, long atTick)
    {
        if (atTick >= st.LastTick)
        {
            var (s, g, r, m) = Decay(st.Stress, st.Grief, st.Resentment, st.Morale, st.LastTick, atTick);
            return (s, g, r, m, st.History);
        }
        int cs = 0, cg = 0, cr = 0, cm = 50;
        long prev = 0;
        var causes = new List<AppliedDelta>();
        foreach (var h in st.History)
        {
            if (h.Tick > atTick) break;
            (cs, cg, cr, cm) = Decay(cs, cg, cr, cm, prev, h.Tick);
            cs = Math.Clamp(cs + h.DStress, 0, 100);
            cg = Math.Clamp(cg + h.DGrief, 0, 100);
            cr = Math.Clamp(cr + h.DResentment, 0, 100);
            cm = Math.Clamp(cm + h.DMorale, 0, 100);
            prev = h.Tick;
            causes.Add(h);
        }
        (cs, cg, cr, cm) = Decay(cs, cg, cr, cm, prev, atTick);
        return (cs, cg, cr, cm, causes);
    }

    private (int Stress, int Grief, int Resentment, int Morale) EvaluatePublicAt(ActorState st, long atTick)
    {
        if (atTick >= st.PublicLastTick)
            return Decay(st.PublicStress, st.PublicGrief, st.PublicResentment, st.PublicMorale, st.PublicLastTick, atTick);
        int cs = 0, cg = 0, cr = 0, cm = 50;
        long prev = 0;
        foreach (var h in st.History)
        {
            if (h.Tick > atTick) break;
            if (h.Private) continue;
            (cs, cg, cr, cm) = Decay(cs, cg, cr, cm, prev, h.Tick);
            cs = Math.Clamp(cs + h.DStress, 0, 100);
            cg = Math.Clamp(cg + h.DGrief, 0, 100);
            cr = Math.Clamp(cr + h.DResentment, 0, 100);
            cm = Math.Clamp(cm + h.DMorale, 0, 100);
            prev = h.Tick;
        }
        return Decay(cs, cg, cr, cm, prev, atTick);
    }

    internal StepCause[] TopStepCauses(string actorId, long atTick, int maxCount = 4)
    {
        if (maxCount <= 0 || !states.TryGetValue(actorId, out var st) || st.History.Count == 0)
            return [];
        var (s, g, r, m, rawCauses) = EvaluateAt(st, atTick);
        if (s == 0 && g == 0 && r == 0 && m == 50)
            return [];
        var ranked = new List<(int Weight, long Tick, AppliedDelta Delta)>(rawCauses.Count);
        foreach (var h in rawCauses)
        {
            if (h.Tick > atTick) continue;
            int w = Math.Abs(h.DStress) + Math.Abs(h.DGrief) + Math.Abs(h.DResentment) + Math.Abs(h.DMorale);
            if (w <= 0) continue;
            ranked.Add((w, h.Tick, h));
        }
        ranked.Sort((a, b) =>
        {
            int c = b.Weight.CompareTo(a.Weight);
            if (c != 0) return c;
            c = b.Tick.CompareTo(a.Tick);
            return c != 0 ? c : string.CompareOrdinal(a.Delta.Cause.EventId, b.Delta.Cause.EventId);
        });
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<StepCause>(Math.Min(maxCount, ranked.Count));
        foreach (var item in ranked)
        {
            var cause = item.Delta.Cause;
            if (!seen.Add(cause.EvidenceId)) continue;
            list.Add(new("affect", cause.EvidenceId,
                SubjectId: cause.OtherActorId,
                SiteId: cause.Site,
                Tick: item.Tick,
                Weight: item.Weight));
            if (list.Count >= maxCount) break;
        }
        return [.. list];
    }

    internal int ScoreMultiplierBps(string actorId, ActionRule action, long atTick)
    {
        bool hasDaily = daily?.HasPolicy == true && contextIdentities != null;
        if (!states.TryGetValue(actorId, out var st) && !hasDaily) return 10_000;
        int s = 0, g = 0, r = 0, m = 50;
        if (st != null) (s, g, r, m, _) = EvaluateAt(st, atTick);
        if (hasDaily)
        {
            bool active = contextActiveDepSeq?.Invoke(actorId) != null;
            m = daily!.QuickMorale(actorId, atTick, active, contextBehavior, contextIdentities!, contextSocial, this);
        }
        if (s == 0 && g == 0 && r == 0 && m == 50) return 10_000;
        int effort = action.Cost + action.Duration;
        int bps = 10_000 + (m - 50) * 20;
        if (effort <= 2) bps += (s + g) * 10;
        else if (effort >= 4) bps -= (s + g) * 15;
        return Math.Clamp(bps, 7_000, 12_000);
    }

    internal (int Stress, int Grief, int Resentment, int Morale, string Mood) QuickState(string actorId, long atTick)
    {
        bool hasDaily = daily?.HasPolicy == true && contextIdentities != null;
        int s = 0, g = 0, r = 0, m = 50;
        if (states.TryGetValue(actorId, out var st))
            (s, g, r, m, _) = EvaluateAt(st, atTick);
        if (hasDaily)
        {
            bool active = contextActiveDepSeq?.Invoke(actorId) != null;
            m = daily!.QuickMorale(actorId, atTick, active, contextBehavior, contextIdentities!, contextSocial, this);
        }
        return (s, g, r, m, MoodLabel(s, g, r, m));
    }

    internal string PublicTone(string actorId, long atTick)
    {
        int cs = 0, cg = 0, cr = 0, cm = 50;
        if (states.TryGetValue(actorId, out var st) && st.History.Count > 0)
            (cs, cg, cr, cm) = EvaluatePublicAt(st, atTick);
        if (daily?.HasPolicy == true && contextIdentities != null)
        {
            bool active = contextActiveDepSeq?.Invoke(actorId) != null;
            cm = daily.QuickPublicMorale(actorId, atTick, active, contextBehavior, contextIdentities, contextSocial, this);
        }
        return MoodLabel(cs, cg, cr, cm);
    }

    internal int PeerResentment(string actorId, string otherActorId, long atTick)
    {
        if (!states.TryGetValue(actorId, out var st)) return 0;
        var (_, _, totalR, _, _) = EvaluateAt(st, atTick);
        if (totalR <= 0) return 0;
        int cur = 0;
        long prev = 0;
        foreach (var h in st.History)
        {
            if (h.Tick > atTick) break;
            if (h.Cause.OtherActorId != otherActorId || h.DResentment == 0) continue;
            long dt = Math.Min(h.Tick - prev, 1_000L);
            cur = Math.Clamp((int)(cur - dt), 0, 100);
            cur = Math.Clamp(cur + h.DResentment, 0, 100);
            prev = h.Tick;
        }
        if (atTick > prev && cur > 0)
        {
            long dt = Math.Min(atTick - prev, 1_000L);
            cur = Math.Clamp((int)(cur - dt), 0, 100);
        }
        return Math.Min(cur, totalR);
    }

    public AffectSnapshot SnapshotFor(
        string actorId,
        long asOfTick,
        string? listenerId,
        Func<string, string, long, bool> listenerCanSee,
        bool defaultOwn = true) =>
        SnapshotForCore(actorId, asOfTick, listenerId, listenerCanSee, defaultOwn,
            allowDaily: daily?.HasPolicy == true && asOfTick >= daily.Tick);

    private AffectSnapshot SnapshotForCore(
        string actorId,
        long asOfTick,
        string? listenerId,
        Func<string, string, long, bool> listenerCanSee,
        bool defaultOwn,
        bool allowDaily)
    {
        bool hasDaily = allowDaily && daily?.HasPolicy == true && contextIdentities != null;
        if (!states.TryGetValue(actorId, out var st) && !hasDaily)
            return new(0, 0, 0, 50, "steady", []);

        bool own = listenerId == null ? defaultOwn : listenerId == actorId;
        int s = 0, g = 0, r = 0, m = 50;
        AffectCauseView[] visible = [];
        if (st != null)
        {
            List<AppliedDelta> rawCauses;
            if (own)
            {
                (s, g, r, m, rawCauses) = EvaluateAt(st, asOfTick);
            }
            else
            {
                (s, g, r, m) = EvaluatePublicAt(st, asOfTick);
                rawCauses = st.History;
            }
            visible = rawCauses
                .Where(c => c.Tick <= asOfTick && (own ||
                    (listenerId != null && !c.Private && ((c.Cause.Kind == "support" && c.Cause.OtherActorId == listenerId) ||
                        listenerCanSee(listenerId, c.Cause.EvidenceId, asOfTick)))))
                .Select(c => c.Cause)
                .ToArray();
        }
        if (!hasDaily)
            return new(s, g, r, m, MoodLabel(s, g, r, m), visible);

        bool active = contextActiveDepSeq?.Invoke(actorId) != null;
        var dProj = daily!.ProjectForView(actorId, asOfTick, listenerId, defaultOwn, active, contextBehavior, contextIdentities!, contextSocial, this);
        return new(s, g, r, dProj.Morale, MoodLabel(s, g, r, dProj.Morale), visible)
        {
            BaselineMorale = dProj.BaselineMorale,
            TargetMorale = dProj.TargetMorale,
            UncappedTargetMorale = dProj.UncappedTargetMorale,
            Reasons = dProj.Reasons,
            Stages = dProj.Stages
        };
    }

    public AffectStatusView View(
        AffectQuery? query,
        Func<string, string, long, bool> listenerCanSee)
    {
        var q = query ?? new();
        if (q.ActorId != null) ModuleCatalog.CheckId(q.ActorId, "actorId");
        if (q.ListenerId != null) ModuleCatalog.CheckId(q.ListenerId, "listenerId");
        if (q.AsOfTick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative asOfTick within bounds.");
        // The latest private event must not show in when a listener's answer is for. The daily clock moves with those too.
        if (q.ListenerId != null && q.AsOfTick == null && daily?.HasPolicy == true)
            throw new ArgumentException("Supply asOfTick for a listener's daily mood status.");
        long asOf = q.AsOfTick ?? (q.ListenerId == null ? Tick
            : Math.Max(publicTick, states.TryGetValue(q.ListenerId, out var self) ? self.LastTick : 0));
        if (daily?.HasPolicy == true && asOf < daily.Tick)
            throw new ArgumentException("Daily mood status cannot query before the latest daily mood tick.");

        IEnumerable<string> stateKeys = q.ListenerId == null
            ? states.Keys
            : states.Keys.Where(id => id == q.ListenerId || states[id].History.Any(h => !h.Private));
        IEnumerable<string> targetIds;
        if (q.ActorId != null)
        {
            targetIds = [q.ActorId];
        }
        else if (daily?.HasPolicy == true)
        {
            targetIds = stateKeys.Concat(daily.TrackedPublicActorIds(q.ListenerId)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        }
        else
        {
            targetIds = stateKeys.Order(StringComparer.Ordinal);
        }
        var views = targetIds
            .Select(id =>
            {
                var snap = SnapshotFor(id, asOf, q.ListenerId, listenerCanSee);
                return new ActorAffectView(id, asOf, snap.Stress, snap.Grief, snap.Resentment, snap.Morale, snap.Mood, snap.VisibleCauses)
                {
                    BaselineMorale = snap.BaselineMorale,
                    TargetMorale = snap.TargetMorale,
                    UncappedTargetMorale = snap.UncappedTargetMorale,
                    Reasons = snap.Reasons,
                    Stages = snap.Stages
                };
            })
            .ToArray();
        return new(q.ListenerId == null ? Tick : asOf, views);
    }

    public IEnumerable<Evidence> Visible(
        ContextQuery query,
        Func<string, string, long, bool> listenerCanSee)
    {
        bool dailyInRange = daily?.HasPolicy == true && contextIdentities != null && query.AsOfTick >= daily.Tick;
        if (!states.TryGetValue(query.ActorId, out var st) && !dailyInRange) yield break;

        bool own = query.ListenerId != null && query.ListenerId == query.ActorId;
        long? latest = null;
        if (st != null)
        {
            foreach (var c in st.History)
            {
                if (c.Tick > query.AsOfTick) break;
                if (!own && c.Private) continue;
                if (latest == null || c.Tick > latest.Value)
                    latest = c.Tick;
            }
        }
        if (latest == null && dailyInRange)
            latest = query.AsOfTick;
        if (latest == null) yield break;

        var snap = SnapshotForCore(query.ActorId, query.AsOfTick, query.ListenerId, listenerCanSee, defaultOwn: false, allowDaily: dailyInRange);
        string causesSummary = snap.VisibleCauses.Length == 0
            ? "none"
            : string.Join("; ", snap.VisibleCauses.Select(c =>
                c.OtherActorId != null
                    ? $"{c.Kind}:{c.OtherActorId}@{c.Tick}({c.EvidenceId})"
                    : $"{c.Kind}@{c.Tick}({c.EvidenceId})"));
        string reasonsPart = snap.Reasons is { Length: > 0 } rs
            ? "; daily reasons: " + string.Join(", ", rs.Select(x => $"{x.Code}({x.Contribution:+#;-#;0})"))
            : HasDailyPolicy && !dailyInRange ? "; daily mood isn't counted this far back" : "";
        string text = $"Affect mood {snap.Mood} (stress {snap.Stress}, grief {snap.Grief}, resentment {snap.Resentment}, morale {snap.Morale}); causes: {causesSummary}{reasonsPart}";
        yield return new($"affect/{query.ActorId}/summary", "persona", "witnessed", query.ActorId,
            latest.Value, text, Site: null, Kind: "affect", Subject: query.ActorId);
    }

    public AffectImage Capture() => new(
        ordered.ToArray(),
        states.Values.OrderBy(s => s.ActorId, StringComparer.Ordinal)
            .Select(s => new ActorAffectBounds(s.ActorId, s.LastTick, s.Stress, s.Grief, s.Resentment, s.Morale))
            .ToArray(),
        retiredAfterCount.Count == 0 ? null : new Dictionary<string, int>(retiredAfterCount, StringComparer.Ordinal),
        daily?.Capture());

    public static AffectBook Restore(
        AffectImage image,
        ActorIdentities ids,
        Social? social,
        LifecycleBook? lifecycle,
        PersonalMemory? memory,
        IReadOnlyDictionary<string, long> retiredWithoutExit)
    {
        if (image?.Events == null || image.States == null)
            throw new InvalidDataException("Missing affect checkpoint state.");
        foreach (var bs in image.States)
        {
            if (bs == null || string.IsNullOrWhiteSpace(bs.ActorId) || !ids.Known(bs.ActorId) ||
                bs.LastTick is < 0 or > MaxTick ||
                bs.Stress is < 0 or > 100 || bs.Grief is < 0 or > 100 ||
                bs.Resentment is < 0 or > 100 || bs.Morale is < 0 or > 100)
                throw new InvalidDataException("Invalid or out-of-range actor affect bounds in checkpoint.");
        }

        var book = new AffectBook();
        if (image.RetiredCounts != null)
        {
            foreach (var (actorId, cut) in image.RetiredCounts)
            {
                if (!ids.Known(actorId) || !retiredWithoutExit.ContainsKey(actorId) ||
                    cut < 0 || cut > image.Events.Length)
                    throw new InvalidDataException("Invalid retired affect cutoff in checkpoint.");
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
        var lcHomeSite = new Dictionary<string, string?>(StringComparer.Ordinal);
        var depCount = new Dictionary<string, int>(StringComparer.Ordinal);
        var lcDeathTies = new Dictionary<string, (string DeceasedActor, long Tick, string? HomeSite, HashSet<string> Linked)>(StringComparer.Ordinal);

        try
        {
            for (int rowIndex = 0; rowIndex < image.Events.Length; rowIndex++)
            {
                var row = image.Events[rowIndex];
                if (row == null || (row.Event != null) == (row.Support != null))
                    throw new InvalidDataException("Affect journal entry must carry exactly one operation.");
                if (row.SocialCount is not int sc || row.LifecycleCount is not int lc)
                    throw new InvalidDataException("Missing cross-module event counters on affect journal entry.");
                if (sc < socCursor || sc > socEvents.Length || lc < lcCursor || lc > lcEvents.Length)
                    throw new InvalidDataException("Affect checkpoint module counters are out of order.");

                long entryTick = row.Event?.Tick ?? row.Support!.Tick;

                while (socCursor < sc)
                {
                    var ev = socEvents[socCursor++];
                    if (ev.Tick > entryTick)
                        throw new InvalidDataException("Affect social counter ahead of entry tick.");
                    if (!replaySoc!.Apply(ev, ids, null, restoring: true))
                        throw new InvalidDataException("Inconsistent social history during affect restore.");
                    if (ev.Kind == "exit")
                    {
                        socExited.Add(ev.ActorId);
                        depCount[ev.ActorId] = depCount.GetValueOrDefault(ev.ActorId) + 1;
                    }
                }
                if (socCursor < socEvents.Length && socEvents[socCursor].Tick < entryTick)
                    throw new InvalidDataException("Affect social counter trails prior social history.");

                while (lcCursor < lc)
                {
                    var ev = lcEvents[lcCursor++];
                    if (ev.Tick > entryTick)
                        throw new InvalidDataException("Affect lifecycle counter ahead of entry tick.");
                    switch (ev.Kind)
                    {
                        case "seed" or "birth":
                            lcNeedsCare[ev.ActorId] = ev.NeedsCare ?? (ev.Kind == "birth");
                            lcActive[ev.ActorId] = true;
                            lcGuardian[ev.ActorId] = ev.GuardianId;
                            if (ev.HomeSite != null) lcHomeSite[ev.ActorId] = ev.HomeSite;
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
                            if (ev.HomeSite != null) lcHomeSite[ev.ActorId] = ev.HomeSite;
                            break;
                        }
                        case "stage":
                        {
                            bool nextCare = ev.NeedsCare ?? lcNeedsCare.GetValueOrDefault(ev.ActorId);
                            lcNeedsCare[ev.ActorId] = nextCare;
                            if (!nextCare) lcGuardian[ev.ActorId] = null;
                            else if (ev.GuardianId != null) lcGuardian[ev.ActorId] = ev.GuardianId;
                            if (ev.HomeSite != null) lcHomeSite[ev.ActorId] = ev.HomeSite;
                            break;
                        }
                        case "assignGuardian":
                            lcNeedsCare[ev.ActorId] = true;
                            if (ev.GuardianId != null) lcGuardian[ev.ActorId] = ev.GuardianId;
                            if (ev.HomeSite != null) lcHomeSite[ev.ActorId] = ev.HomeSite;
                            break;
                        case "handoffCare":
                            if (ev.GuardianId != null) lcGuardian[ev.ActorId] = ev.GuardianId;
                            if (ev.HomeSite != null) lcHomeSite[ev.ActorId] = ev.HomeSite;
                            break;
                        case "migrate":
                            lcActive[ev.ActorId] = false;
                            lcGuardian[ev.ActorId] = null;
                            depCount[ev.ActorId] = depCount.GetValueOrDefault(ev.ActorId) + 1;
                            break;
                        case "death":
                            var linked = new HashSet<string>(StringComparer.Ordinal);
                            if (lcGuardian.TryGetValue(ev.ActorId, out var g) && g != null && lcActive.GetValueOrDefault(g))
                                linked.Add(g);
                            foreach (var (depId, guardId) in lcGuardian)
                                if (guardId == ev.ActorId && lcActive.GetValueOrDefault(depId))
                                    linked.Add(depId);
                            lcDeathTies[ev.EventId] = (ev.ActorId, ev.Tick, ev.HomeSite ?? lcHomeSite.GetValueOrDefault(ev.ActorId), linked);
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
                    throw new InvalidDataException("Affect lifecycle counter trails prior lifecycle history.");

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

                (string? Basis, string? CanonicalId) Evidence(
                    string actorId, string kind, string evidenceId, string? otherActorId, string? site, long tick)
                {
                    if (kind == "bereavement" && lcDeathTies.TryGetValue(evidenceId, out var dTie) &&
                        dTie.Tick <= tick && dTie.Linked.Contains(actorId) &&
                        (otherActorId == null || dTie.DeceasedActor == otherActorId) &&
                        (site == null || dTie.HomeSite == site))
                        return ("witnessed", "lc:" + evidenceId);
                    if (memory?.TryGetWitnessedAtOrBefore(actorId, evidenceId, tick, out var obs) == true &&
                        (site == null || obs!.Site == site) &&
                        (otherActorId == null || obs!.Subject == otherActorId))
                        return ("witnessed", "mem:" + obs!.EventId);
                    if (site != null || replaySoc == null) return (null, null);
                    var (sBasis, sCanonical) = replaySoc.AffectEvidenceBasis(actorId, kind, evidenceId, otherActorId, tick);
                    return sBasis != null && sCanonical != null ? (sBasis, "soc:" + sCanonical) : (null, null);
                }

                if (row.Event is { } evRow)
                {
                    if (row.AutoHook != evRow.EventId.StartsWith("auto/", StringComparison.Ordinal))
                        throw new InvalidDataException("Invalid affect autoHook flag in checkpoint.");
                    if (!book.Record(evRow, ids.Known, DepSeq, Evidence, 0, 0, sc, lc, row.AutoHook, restore: true))
                        throw new InvalidDataException("Duplicate affect event in checkpoint.");
                }
                else if (row.Support is { } supRow)
                {
                    if (row.AutoHook)
                        throw new InvalidDataException("Affect support entry cannot set autoHook.");
                    if (!book.Support(supRow, replaySoc, ids.Known, DepSeq, Evidence, 0, 0, sc, lc, restore: true))
                        throw new InvalidDataException("Duplicate affect support event in checkpoint.");
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("Invalid affect history in checkpoint.", ex);
        }

        var rebuilt = book.Capture().States;
        if (!rebuilt.SequenceEqual(image.States))
            throw new InvalidDataException("Tampered or mismatched affect state summary in checkpoint.");
        if (image.Daily != null)
            book.daily = AffectDailyBook.Restore(image.Daily, ids, book);
        return book;
    }
}
