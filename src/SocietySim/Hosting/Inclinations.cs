using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record InclinationUpdate(
    string ActorId,
    string Family,
    int Affinity,
    long Revision,
    long Tick,
    string Source,
    long? Until = null,
    string? Reason = null,
    bool Disclosable = false,
    string[]? DiscloseTo = null)
{
    public bool Equals(InclinationUpdate? other) =>
        other is not null &&
        ActorId == other.ActorId &&
        Family == other.Family &&
        Affinity == other.Affinity &&
        Revision == other.Revision &&
        Tick == other.Tick &&
        Source == other.Source &&
        Until == other.Until &&
        Reason == other.Reason &&
        Disclosable == other.Disclosable &&
        (DiscloseTo == null
            ? other.DiscloseTo == null
            : other.DiscloseTo != null && DiscloseTo.SequenceEqual(other.DiscloseTo, StringComparer.Ordinal));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ActorId, StringComparer.Ordinal);
        hash.Add(Family, StringComparer.Ordinal);
        hash.Add(Affinity);
        hash.Add(Revision);
        hash.Add(Tick);
        hash.Add(Source, StringComparer.Ordinal);
        hash.Add(Until);
        hash.Add(Reason, StringComparer.Ordinal);
        hash.Add(Disclosable);
        if (DiscloseTo != null)
            foreach (var d in DiscloseTo) hash.Add(d, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

public sealed record FamilyExperienceReport(
    string EventId,
    string ActorId,
    string Family,
    long Tick,
    bool Positive,
    string Source,
    string? EvidenceId = null,
    string? SiteId = null,
    string? OtherActorId = null,
    string? Reason = null,
    bool Disclosable = false,
    string[]? DiscloseTo = null)
{
    public bool Equals(FamilyExperienceReport? other) =>
        other is not null &&
        EventId == other.EventId &&
        ActorId == other.ActorId &&
        Family == other.Family &&
        Tick == other.Tick &&
        Positive == other.Positive &&
        Source == other.Source &&
        EvidenceId == other.EvidenceId &&
        SiteId == other.SiteId &&
        OtherActorId == other.OtherActorId &&
        Reason == other.Reason &&
        Disclosable == other.Disclosable &&
        (DiscloseTo == null
            ? other.DiscloseTo == null
            : other.DiscloseTo != null && DiscloseTo.SequenceEqual(other.DiscloseTo, StringComparer.Ordinal));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(EventId, StringComparer.Ordinal);
        hash.Add(ActorId, StringComparer.Ordinal);
        hash.Add(Family, StringComparer.Ordinal);
        hash.Add(Tick);
        hash.Add(Positive);
        hash.Add(Source, StringComparer.Ordinal);
        hash.Add(EvidenceId, StringComparer.Ordinal);
        hash.Add(SiteId, StringComparer.Ordinal);
        hash.Add(OtherActorId, StringComparer.Ordinal);
        hash.Add(Reason, StringComparer.Ordinal);
        hash.Add(Disclosable);
        if (DiscloseTo != null)
            foreach (var d in DiscloseTo) hash.Add(d, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}

public sealed record InclinationQuery(
    string? ActorId = null,
    string? Family = null,
    string? ListenerId = null,
    long? AsOfTick = null);

public sealed record NeedPressureView(string NeedId, int Level, int Capacity, int Deficit, int Weight);

public sealed record ActorMoodSummary(int Stress, int Grief, int Resentment, int Morale, string Mood);

public sealed record FamilyPreferenceSummary(
    string Family,
    int ExplicitAffinity,
    int ExplicitBps,
    int ExperienceWins,
    int ExperienceLosses,
    int ExperienceBps,
    int CombinedBps,
    bool Active);

public sealed record ActorChoiceFactors(
    NeedPressureView[] NeedPressure,
    ActorSkillView[] Proficiency,
    FamilyPreferenceSummary[] Preferences,
    ActorMoodSummary? Mood = null);

public sealed record ActorInclinationView(
    string Family,
    int Affinity,
    long Revision,
    long Tick,
    string Source,
    bool Active,
    bool Disclosable,
    long? Until = null,
    string? Reason = null,
    string[]? DiscloseTo = null);

public sealed record WitnessedReasonView(
    string EventId,
    long Tick,
    bool Positive,
    string Source,
    string? EvidenceId = null,
    string? SiteId = null,
    string? OtherActorId = null,
    string? Reason = null);

public sealed record FamilyExperienceView(
    string Family,
    int Wins,
    int Losses,
    int MultiplierBps,
    long LastTick,
    WitnessedReasonView[] WitnessedReasons);

public sealed record ActorInclinationDiagnostics(
    string ActorId,
    string Perspective,
    ActorInclinationView[] Inclinations,
    FamilyExperienceView[] FamilyExperience,
    string? ListenerId = null,
    ActorChoiceFactors? Factors = null);

public sealed record InclinationStatusView(long Tick, ActorInclinationDiagnostics[] Actors)
{
    // Older entries dropped at the history limit. Null until that happens, and always null for a listener.
    public long? FoldedInclinations { get; init; }
    public long? FoldedExperiences { get; init; }
}

internal sealed record FamilyExperienceRecord(string ActorId, string Family, int Wins, int Losses, long LastTick);

internal sealed record FirsthandExperienceRecord(string ActorId, string Family, long Tick, bool Win, long WitnessedCount = 0);

internal sealed record InclinationImage(
    InclinationUpdate[]? History = null,
    FamilyExperienceRecord[]? Experience = null,
    FamilyExperienceReport[]? WitnessedEvents = null,
    string Digest = "",
    FirsthandExperienceRecord[]? FirsthandOutcomes = null,
    long? FoldedHistory = null,
    long? FoldedWitnessed = null);

public sealed partial class EngineSession
{
    public bool SetInclination(InclinationUpdate input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (!Decisions.HasInclinationRevision(input.ActorId, input.Family, input.Revision))
        {
            if (NetworkInTransit(input.ActorId))
                throw new ArgumentException("In-transit participant cannot receive local inclination updates.");
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Inclination update predates existing settlement network history.");
        }
        return RecordApplied(Decisions.SetInclination(input, identities!), input.Tick, "behavior", "setInclination",
            actorId: input.ActorId, subjectId: input.Family,
            isPrivate: !input.Disclosable || input.DiscloseTo != null);
    }

    public bool RecordFamilyExperience(FamilyExperienceReport input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (!Decisions.HasFamilyExperience(input.EventId))
        {
            if (NetworkInTransit(input.ActorId))
                throw new ArgumentException("In-transit participant cannot record local family experience.");
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Family experience predates existing settlement network history.");
        }
        return RecordApplied(Decisions.RecordFamilyExperience(input, identities!), input.Tick, "behavior",
            "recordFamilyExperience", actorId: input.ActorId, otherActorId: input.OtherActorId, siteId: input.SiteId,
            subjectId: input.Family, referenceId: input.EventId,
            isPrivate: !input.Disclosable || input.DiscloseTo != null);
    }

    public InclinationStatusView InclinationStatus(InclinationQuery? query = null) =>
        Decisions.InclinationStatus(query ?? new(), identities!, skills, affect, CanListenerSeeAffectEvidence);
}

internal sealed partial class Behavior
{
    private const int MaxActorFamilies = 64;
    private const int MaxInclinationHistory = 8192;
    private const int MaxWitnessedExperiences = 8192;
    private const long MaxFoldedInclinations = long.MaxValue / 2;
    private const int MaxFirsthandOutcomes = 8192;

    private readonly List<InclinationUpdate> inclinationHistory = [];
    private readonly Dictionary<(string ActorId, string Family), InclinationUpdate> latestInclinations = [];
    private readonly Dictionary<string, HashSet<string>> actorInclinationFamilies = new(StringComparer.Ordinal);
    private readonly Dictionary<(string ActorId, string Family), FamilyExperienceRecord> familyExperience = [];
    private readonly Dictionary<string, HashSet<string>> actorExperienceFamilies = new(StringComparer.Ordinal);
    private readonly List<FamilyExperienceReport> witnessedExperiences = [];
    private readonly Dictionary<string, FamilyExperienceReport> witnessedById = new(StringComparer.Ordinal);
    private readonly List<FirsthandExperienceRecord> firsthandOutcomes = [];
    // How many older entries each full history has dropped. A witnessed event's position is this plus its index.
    private long foldedInclinations;
    private long foldedWitnessed;

    internal bool HasInclinationRevision(string? actorId, string? family, long revision) =>
        actorId != null && family != null &&
        latestInclinations.TryGetValue((actorId, family), out var prior) && prior.Revision == revision;

    internal bool HasFamilyExperience(string? eventId) => eventId != null && witnessedById.ContainsKey(eventId);

    internal bool HasTrackedNeeds(string actorId) =>
        actors.TryGetValue(actorId, out var a) && a.Levels.Length > 0;

    internal bool HasAnyFamilyPreference(string actorId) =>
        actorInclinationFamilies.ContainsKey(actorId) ||
        actorExperienceFamilies.ContainsKey(actorId) ||
        (Traits != null && Traits.HasEffectiveFamilyModifier(
            actorId,
            ignoreAll: traitCfActor == actorId && traitCfIgnoreAll,
            ignoreSingle: traitCfActor == actorId ? traitCfIgnoreSingle : null));

    internal bool HasFamilySignal(string actorId, string? family) =>
        family != null &&
        ((actorInclinationFamilies.TryGetValue(actorId, out var inc) && inc.Contains(family)) ||
         (actorExperienceFamilies.TryGetValue(actorId, out var exp) && exp.Contains(family)) ||
         TraitFamilyPreferenceBps(actorId, family) != TraitsBook.NeutralBps);

    internal static (int Wins, int Losses) StepPreferenceCounter(int wins, int losses, bool win)
    {
        if (wins + losses >= 64)
        {
            wins /= 2;
            losses /= 2;
        }
        if (win) wins++;
        else losses++;
        return (wins, losses);
    }

    internal static long ApplyPreferenceRatio(long score, int wins, int losses) =>
        score <= 0 ? score : score * 2 * (wins + 1) / (wins + losses + 2);

    internal int FamilyPreferenceBps(string actorId, string? family, long atTick)
    {
        if (family == null || !HasAnyFamilyPreference(actorId)) return 10_000;
        int explicitBps = latestInclinations.TryGetValue((actorId, family), out var inc) &&
            inc.Tick <= atTick && (inc.Until == null || atTick < inc.Until)
            ? 10_000 + inc.Affinity * 50
            : 10_000;
        int expBps = familyExperience.TryGetValue((actorId, family), out var exp) && exp.Wins + exp.Losses > 0
            ? Math.Clamp((int)ApplyPreferenceRatio(10_000L, exp.Wins, exp.Losses), 6_500, 13_500)
            : 10_000;
        int traitBps = TraitFamilyPreferenceBps(actorId, family);
        if (explicitBps == 10_000 && expBps == 10_000 && traitBps == 10_000) return 10_000;
        if (traitBps == 10_000)
            return Math.Clamp((int)((long)explicitBps * expBps / 10_000L), 3_500, 20_000);
        long combined = (long)((System.Numerics.BigInteger)explicitBps * expBps * traitBps / 100_000_000);
        return Math.Clamp((int)combined, TraitsBook.MinPreferenceBps, TraitsBook.MaxPreferenceBps);
    }

    private static string[]? NormalizeDiscloseTo(bool disclosable, string[]? discloseTo)
    {
        if (discloseTo == null) return null;
        Require(disclosable, "Cannot specify discloseTo recipients when disclosable is false.");
        Require(discloseTo.Length is > 0 and <= 32, "DiscloseTo recipients must contain between 1 and 32 IDs.");
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var recipient in discloseTo)
        {
            ModuleCatalog.CheckId(recipient, "discloseTo");
            Require(set.Add(recipient), "Duplicate discloseTo recipient.");
        }
        return [.. set.Order(StringComparer.Ordinal)];
    }

    private static string? NormalizeOptionalReason(string? reason)
    {
        if (reason == null) return null;
        Require(!string.IsNullOrWhiteSpace(reason) && reason.Length <= 128,
            "Supply a non-empty reason up to 128 characters.");
        return reason;
    }

    internal bool SetInclination(InclinationUpdate input, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.Family, "family");
        ModuleCatalog.CheckId(input.Source, "source");
        Require(input.Affinity is >= -100 and <= 100 && input.Revision > 0 &&
            (input.Until == null || (input.Until > input.Tick && input.Until <= MaxTick)),
            "Invalid inclination affinity, revision, or duration.");
        string? reason = NormalizeOptionalReason(input.Reason);
        string[]? discloseTo = NormalizeDiscloseTo(input.Disclosable, input.DiscloseTo);
        var normalized = input with { Reason = reason, DiscloseTo = discloseTo };

        var key = (normalized.ActorId, normalized.Family);
        if (latestInclinations.TryGetValue(key, out var prior))
        {
            if (normalized.Revision == prior.Revision)
            {
                if (normalized == prior) return false;
                throw new ArgumentException("Conflicting inclination revision.");
            }
            Require(normalized.Revision == prior.Revision + 1, "Expected next inclination revision.");
        }
        else
        {
            Require(normalized.Revision == 1, "Initial inclination must start at revision 1.");
            InclinationFamilyLimit.Require(actorInclinationFamilies.GetValueOrDefault(normalized.ActorId)?.Count ?? 0, normalized.ActorId);
        }

        Require(normalized.Tick == tick, "Inclination update tick must match behavior clock.");
        Require(ids.Resolve(new(ActorId: normalized.ActorId)) != null &&
            ActorDeparted?.Invoke(normalized.ActorId) != true &&
            (!minds.TryGetValue(normalized.ActorId, out var m) || m.RetiredAt == null),
            "Unknown, departed, or retired actor.");
        if (inclinationHistory.Count >= MaxInclinationHistory)
        {
            // Only a replaced revision may go, including the one this update replaces. Current state is never dropped.
            int replaced = inclinationHistory.FindIndex(u =>
                (u.ActorId, u.Family) == key || !ReferenceEquals(latestInclinations[(u.ActorId, u.Family)], u));
            Require(replaced >= 0 && foldedInclinations < MaxFoldedInclinations, InclinationLimit.Reached());
            inclinationHistory.RemoveAt(replaced);
            foldedInclinations++;
        }

        inclinationHistory.Add(normalized);
        latestInclinations[key] = normalized;
        if (!actorInclinationFamilies.TryGetValue(normalized.ActorId, out var famSet))
            actorInclinationFamilies.Add(normalized.ActorId, famSet = new(StringComparer.Ordinal));
        famSet.Add(normalized.Family);
        if (carrying.ContainsKey(normalized.ActorId)) WakeHolder(normalized.ActorId);
        return true;
    }

    internal bool RecordFamilyExperience(FamilyExperienceReport input, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.ActorId, "actorId");
        ModuleCatalog.CheckId(input.Family, "family");
        ModuleCatalog.CheckId(input.Source, "source");
        if (input.EvidenceId != null) ModuleCatalog.CheckId(input.EvidenceId, "evidenceId");
        if (input.SiteId != null) ModuleCatalog.CheckId(input.SiteId, "siteId");
        if (input.OtherActorId != null) ModuleCatalog.CheckId(input.OtherActorId, "otherActorId");
        string? reason = NormalizeOptionalReason(input.Reason);
        string[]? discloseTo = NormalizeDiscloseTo(input.Disclosable, input.DiscloseTo);
        var normalized = input with { Reason = reason, DiscloseTo = discloseTo };

        if (witnessedById.TryGetValue(normalized.EventId, out var prior))
        {
            if (normalized == prior) return false;
            throw new ArgumentException("Conflicting family experience event ID.");
        }

        Require(normalized.Tick == tick, "Family experience tick must match behavior clock.");
        Require(ids.Resolve(new(ActorId: normalized.ActorId)) != null &&
            ActorDeparted?.Invoke(normalized.ActorId) != true &&
            (!minds.TryGetValue(normalized.ActorId, out var m) || m.RetiredAt == null),
            "Unknown, departed, or retired actor.");
        if (normalized.OtherActorId != null)
            Require(ids.Resolve(new(ActorId: normalized.OtherActorId)) != null, "Unknown counterparty actor.");
        if (normalized.SiteId != null)
            Require(habitat != null && sites.ContainsKey(normalized.SiteId), "Unknown site in family experience.");
        // A dropped event loses its repeat protection, so its tick must have passed: the tick check above then refuses it.
        bool full = witnessedExperiences.Count >= MaxWitnessedExperiences;
        Require(!full || witnessedExperiences[0].Tick < tick, "Witnessed family experience limit reached.");
        if (!familyExperience.ContainsKey((normalized.ActorId, normalized.Family)) &&
            actorExperienceFamilies.TryGetValue(normalized.ActorId, out var expSet))
            ExperienceFamilyLimit.Require(expSet.Count, normalized.ActorId);

        if (full)
        {
            witnessedById.Remove(witnessedExperiences[0].EventId);
            witnessedExperiences.RemoveAt(0);
            foldedWitnessed++;
        }
        witnessedExperiences.Add(normalized);
        witnessedById.Add(normalized.EventId, normalized);
        RecordFamilyOutcome(normalized.ActorId, normalized.Family, normalized.Positive, normalized.Tick, witnessed: true);
        if (carrying.ContainsKey(normalized.ActorId)) WakeHolder(normalized.ActorId);
        return true;
    }

    private static void ApplyExperienceStep(
        Dictionary<string, (int Wins, int Losses, long LastTick)> map,
        string family,
        bool win,
        long atTick)
    {
        if (!map.TryGetValue(family, out var rec))
        {
            if (map.Count >= MaxActorFamilies)
            {
                string? oldest = null;
                long oldestTick = long.MaxValue;
                foreach (var kv in map)
                {
                    if (kv.Value.LastTick < oldestTick ||
                        (kv.Value.LastTick == oldestTick && string.CompareOrdinal(kv.Key, oldest) < 0))
                    {
                        oldestTick = kv.Value.LastTick;
                        oldest = kv.Key;
                    }
                }
                if (oldest != null) map.Remove(oldest);
            }
            rec = (0, 0, atTick);
        }
        var (wins, losses) = StepPreferenceCounter(rec.Wins, rec.Losses, win);
        map[family] = (wins, losses, Math.Max(rec.LastTick, atTick));
    }

    internal void RecordFamilyOutcome(string actorId, string? family, bool win, long atTick, bool witnessed = false)
    {
        if (family == null) return;
        if (!witnessed)
        {
            if (firsthandOutcomes.Count >= MaxFirsthandOutcomes)
                firsthandOutcomes.RemoveAt(0);
            firsthandOutcomes.Add(new(actorId, family, atTick, win, foldedWitnessed + witnessedExperiences.Count));
        }
        var key = (actorId, family);
        if (!actorExperienceFamilies.TryGetValue(actorId, out var fams))
            actorExperienceFamilies.Add(actorId, fams = new(StringComparer.Ordinal));
        if (!familyExperience.TryGetValue(key, out var rec))
        {
            if (fams.Count >= MaxActorFamilies)
            {
                string? oldest = null;
                long oldestTick = long.MaxValue;
                foreach (var f in fams)
                {
                    var candidate = familyExperience[(actorId, f)];
                    if (candidate.LastTick < oldestTick ||
                        (candidate.LastTick == oldestTick && string.CompareOrdinal(f, oldest) < 0))
                    {
                        oldestTick = candidate.LastTick;
                        oldest = f;
                    }
                }
                if (oldest != null)
                {
                    fams.Remove(oldest);
                    familyExperience.Remove((actorId, oldest));
                }
            }
            rec = new(actorId, family, 0, 0, atTick);
        }
        var (wins, losses) = StepPreferenceCounter(rec.Wins, rec.Losses, win);
        familyExperience[key] = rec with { Wins = wins, Losses = losses, LastTick = Math.Max(rec.LastTick, atTick) };
        fams.Add(family);
    }

    private static bool CanDiscloseInclination(bool disclosable, string[]? discloseTo, string? listenerId, string actorId)
    {
        if (listenerId == null || listenerId == actorId) return true;
        return disclosable && (discloseTo == null || discloseTo.Contains(listenerId, StringComparer.Ordinal));
    }

    internal NeedPressureView[] NeedPressureAt(string actorId, long asOfTick)
    {
        if (!actors.TryGetValue(actorId, out var actor)) return [];
        return actor.Levels
            .OrderBy(l => l.NeedId, StringComparer.Ordinal)
            .Select(l =>
            {
                var nr = needs[l.NeedId];
                long evalTick = Math.Max(l.At, asOfTick);
                int cur = Level(actorId, l, evalTick);
                int effWeight = (int)ScaleNeedUtility(actorId, l.NeedId, nr.Weight);
                return new NeedPressureView(l.NeedId, cur, nr.Capacity, nr.Capacity - cur, effWeight);
            })
            .ToArray();
    }

    internal ActorInclinationDiagnostics? InspectActorInclinations(
        string actorId,
        long asOfTick,
        string? listenerId,
        SkillsBook? skillsBook,
        AffectBook? affectBook,
        Func<string, string, long, bool>? affectListenerCanSee,
        string? familyFilter = null,
        bool returnWhenEmpty = false)
    {
        bool external = listenerId != null && listenerId != actorId;
        bool hasTraitFam = !external && Traits != null &&
            (familyFilter == null ? Traits.HasEffectiveFamilyModifier(actorId) : TraitFamilyPreferenceBps(actorId, familyFilter) != TraitsBook.NeutralBps);
        bool hasData = actorInclinationFamilies.ContainsKey(actorId) || actorExperienceFamilies.ContainsKey(actorId) || hasTraitFam;
        if (!hasData && !returnWhenEmpty) return null;

        string perspective = listenerId == null ? "world" : external ? "observer" : "self";

        var activeByFam = new SortedDictionary<string, InclinationUpdate>(StringComparer.Ordinal);
        foreach (var u in inclinationHistory)
        {
            if (u.ActorId != actorId || u.Tick > asOfTick) continue;
            if (familyFilter != null && u.Family != familyFilter) continue;
            activeByFam[u.Family] = u;
        }

        var witnessedByFam = new Dictionary<string, List<WitnessedReasonView>>(StringComparer.Ordinal);
        foreach (var ev in witnessedExperiences)
        {
            if (ev.ActorId != actorId || ev.Tick > asOfTick) continue;
            if (familyFilter != null && ev.Family != familyFilter) continue;
            if (!CanDiscloseInclination(ev.Disclosable, ev.DiscloseTo, listenerId, actorId)) continue;
            if (!witnessedByFam.TryGetValue(ev.Family, out var rlist))
                witnessedByFam.Add(ev.Family, rlist = []);
            rlist.Add(new(ev.EventId, ev.Tick, ev.Positive, ev.Source, ev.EvidenceId, ev.SiteId, ev.OtherActorId, ev.Reason));
        }

        var expViews = new List<FamilyExperienceView>();
        if (external)
        {
            foreach (var fam in witnessedByFam.Keys.Order(StringComparer.Ordinal))
            {
                var reasons = witnessedByFam[fam].ToArray();
                if (reasons.Length == 0) continue;
                int wins = 0, losses = 0;
                foreach (var r in reasons)
                    (wins, losses) = StepPreferenceCounter(wins, losses, r.Positive);
                long lastTick = reasons[^1].Tick;
                int multBps = wins + losses > 0
                    ? Math.Clamp((int)ApplyPreferenceRatio(10_000L, wins, losses), 6_500, 13_500)
                    : 10_000;
                expViews.Add(new(fam, wins, losses, multBps, lastTick, reasons));
            }
        }
        else if (asOfTick >= tick)
        {
            if (actorExperienceFamilies.TryGetValue(actorId, out var liveFams))
            {
                foreach (var fam in liveFams.Order(StringComparer.Ordinal))
                {
                    if (familyFilter != null && fam != familyFilter) continue;
                    if (!familyExperience.TryGetValue((actorId, fam), out var rec)) continue;
                    var reasons = witnessedByFam.GetValueOrDefault(fam)?.ToArray() ?? [];
                    int multBps = rec.Wins + rec.Losses > 0
                        ? Math.Clamp((int)ApplyPreferenceRatio(10_000L, rec.Wins, rec.Losses), 6_500, 13_500)
                        : 10_000;
                    expViews.Add(new(fam, rec.Wins, rec.Losses, multBps, rec.LastTick, reasons));
                }
            }
        }
        else
        {
            var histExp = new Dictionary<string, (int Wins, int Losses, long LastTick)>(StringComparer.Ordinal);
            int wi = 0, fi = 0;
            while (wi < witnessedExperiences.Count || fi < firsthandOutcomes.Count)
            {
                while (wi < witnessedExperiences.Count &&
                    (witnessedExperiences[wi].ActorId != actorId || witnessedExperiences[wi].Tick > asOfTick)) wi++;
                while (fi < firsthandOutcomes.Count &&
                    (firsthandOutcomes[fi].ActorId != actorId || firsthandOutcomes[fi].Tick > asOfTick)) fi++;
                if (wi >= witnessedExperiences.Count && fi >= firsthandOutcomes.Count) break;
                bool takeWitnessed = fi >= firsthandOutcomes.Count ||
                    (wi < witnessedExperiences.Count &&
                     (witnessedExperiences[wi].Tick < firsthandOutcomes[fi].Tick ||
                      (witnessedExperiences[wi].Tick == firsthandOutcomes[fi].Tick &&
                       foldedWitnessed + wi < firsthandOutcomes[fi].WitnessedCount)));
                if (takeWitnessed)
                {
                    var ev = witnessedExperiences[wi++];
                    ApplyExperienceStep(histExp, ev.Family, ev.Positive, ev.Tick);
                }
                else
                {
                    var fh = firsthandOutcomes[fi++];
                    ApplyExperienceStep(histExp, fh.Family, fh.Win, fh.Tick);
                }
            }
            var histFams = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var fam in histExp.Keys)
                if (familyFilter == null || fam == familyFilter) histFams.Add(fam);
            if (actorExperienceFamilies.TryGetValue(actorId, out var liveFams))
                foreach (var fam in liveFams)
                    if ((familyFilter == null || fam == familyFilter) &&
                        familyExperience.TryGetValue((actorId, fam), out var lr) && lr.LastTick <= asOfTick)
                        histFams.Add(fam);
            foreach (var fam in histFams)
            {
                int wins, losses;
                long lastTick;
                if (familyExperience.TryGetValue((actorId, fam), out var liveRec) && liveRec.LastTick <= asOfTick)
                {
                    wins = liveRec.Wins;
                    losses = liveRec.Losses;
                    lastTick = liveRec.LastTick;
                }
                else if (histExp.TryGetValue(fam, out var hRec))
                {
                    wins = hRec.Wins;
                    losses = hRec.Losses;
                    lastTick = hRec.LastTick;
                }
                else
                {
                    continue;
                }
                var reasons = witnessedByFam.GetValueOrDefault(fam)?.ToArray() ?? [];
                int multBps = wins + losses > 0
                    ? Math.Clamp((int)ApplyPreferenceRatio(10_000L, wins, losses), 6_500, 13_500)
                    : 10_000;
                expViews.Add(new(fam, wins, losses, multBps, lastTick, reasons));
            }
        }

        var incViews = new List<ActorInclinationView>(activeByFam.Count);
        foreach (var kv in activeByFam)
        {
            var u = kv.Value;
            if (!CanDiscloseInclination(u.Disclosable, u.DiscloseTo, listenerId, actorId)) continue;
            bool isActive = u.Until == null || asOfTick < u.Until.Value;
            incViews.Add(new(
                u.Family, u.Affinity, u.Revision, u.Tick, u.Source, isActive, u.Disclosable,
                u.Until, u.Reason, external ? null : u.DiscloseTo?.ToArray()));
        }

        if (!returnWhenEmpty && incViews.Count == 0 && expViews.Count == 0 && !hasTraitFam)
            return null;

        ActorChoiceFactors? factors = null;
        if (!external)
        {
            var needPressure = NeedPressureAt(actorId, asOfTick);
            var skillRows = skillsBook?.SkillStatus(new(ActorId: actorId, AsOfTick: asOfTick)).Skills ?? [];
            ActorMoodSummary? mood = null;
            if (affectBook != null && affectListenerCanSee != null)
            {
                var snap = affectBook.SnapshotFor(actorId, asOfTick, listenerId, affectListenerCanSee);
                mood = new(snap.Stress, snap.Grief, snap.Resentment, snap.Morale, snap.Mood);
            }
            var summaryFams = new SortedSet<string>(activeByFam.Keys, StringComparer.Ordinal);
            foreach (var ev in expViews) summaryFams.Add(ev.Family);
            if (Traits != null)
            {
                foreach (var tf in Traits.ModifiedFamilies(actorId))
                    if (familyFilter == null || tf == familyFilter)
                        summaryFams.Add(tf);
            }
            var expByFam = expViews.ToDictionary(x => x.Family, StringComparer.Ordinal);
            var prefSummaries = new List<FamilyPreferenceSummary>(summaryFams.Count);
            foreach (var fam in summaryFams)
            {
                int affinity = 0;
                int expBpsExplicit = 10_000;
                bool activeInc = false;
                if (activeByFam.TryGetValue(fam, out var inc) && (inc.Until == null || asOfTick < inc.Until.Value))
                {
                    affinity = inc.Affinity;
                    expBpsExplicit = 10_000 + affinity * 50;
                    activeInc = true;
                }
                int wins = 0, losses = 0, expBps = 10_000;
                if (expByFam.TryGetValue(fam, out var ev))
                {
                    wins = ev.Wins;
                    losses = ev.Losses;
                    expBps = ev.MultiplierBps;
                }
                int traitBps = TraitFamilyPreferenceBps(actorId, fam);
                int combinedBps = traitBps == 10_000
                    ? (expBpsExplicit == 10_000 && expBps == 10_000
                        ? 10_000
                        : Math.Clamp((int)((long)expBpsExplicit * expBps / 10_000L), 3_500, 20_000))
                    : Math.Clamp((int)((System.Numerics.BigInteger)expBpsExplicit * expBps * traitBps / 100_000_000),
                        TraitsBook.MinPreferenceBps, TraitsBook.MaxPreferenceBps);
                prefSummaries.Add(new(fam, affinity, expBpsExplicit, wins, losses, expBps, combinedBps,
                    activeInc || wins + losses > 0 || traitBps != 10_000));
            }
            factors = new(needPressure, skillRows, [.. prefSummaries], mood);
        }

        return new(actorId, perspective, [.. incViews], [.. expViews], listenerId, factors);
    }

    internal InclinationStatusView InclinationStatus(
        InclinationQuery query,
        ActorIdentities ids,
        SkillsBook? skillsBook,
        AffectBook? affectBook,
        Func<string, string, long, bool>? affectListenerCanSee)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.ActorId != null) ModuleCatalog.CheckId(query.ActorId, "actorId");
        if (query.Family != null) ModuleCatalog.CheckId(query.Family, "family");
        if (query.ListenerId != null) ModuleCatalog.CheckId(query.ListenerId, "listenerId");
        if (query.AsOfTick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative asOfTick within bounds.");
        long asOf = query.AsOfTick ?? tick;

        IEnumerable<string> targetIds;
        if (query.ActorId != null)
        {
            bool known = actorInclinationFamilies.ContainsKey(query.ActorId) ||
                actorExperienceFamilies.ContainsKey(query.ActorId) ||
                actors.ContainsKey(query.ActorId) ||
                minds.ContainsKey(query.ActorId) ||
                ids.Resolve(new(ActorId: query.ActorId)) != null;
            targetIds = known ? [query.ActorId] : [];
        }
        else
        {
            var all = new SortedSet<string>(actorInclinationFamilies.Keys, StringComparer.Ordinal);
            foreach (var k in actorExperienceFamilies.Keys) all.Add(k);
            if (Traits != null)
            {
                if (query.ListenerId == null)
                {
                    foreach (var a in Traits.ActorsWithFamilyModifiers())
                        all.Add(a);
                }
                else if (Traits.HasEffectiveFamilyModifier(query.ListenerId))
                {
                    all.Add(query.ListenerId);
                }
            }
            targetIds = all;
        }

        var rows = targetIds
            .Select(id => InspectActorInclinations(id, asOf, query.ListenerId, skillsBook, affectBook,
                affectListenerCanSee, query.Family, returnWhenEmpty: query.ActorId != null)!)
            .Where(v => v != null)
            .ToArray();
        return new(tick, rows)
        {
            FoldedInclinations = query.ListenerId == null && foldedInclinations > 0 ? foldedInclinations : null,
            FoldedExperiences = query.ListenerId == null && foldedWitnessed > 0 ? foldedWitnessed : null
        };
    }

    private InclinationImage? CaptureInclinations()
    {
        if (inclinationHistory.Count == 0 && familyExperience.Count == 0 &&
            witnessedExperiences.Count == 0 && firsthandOutcomes.Count == 0)
            return null;
        var img = new InclinationImage(
            inclinationHistory.Count == 0 ? null : inclinationHistory.Select(u => u with { DiscloseTo = u.DiscloseTo?.ToArray() }).ToArray(),
            familyExperience.Count == 0 ? null : familyExperience.Values
                .OrderBy(x => x.ActorId, StringComparer.Ordinal)
                .ThenBy(x => x.Family, StringComparer.Ordinal)
                .ToArray(),
            witnessedExperiences.Count == 0 ? null : witnessedExperiences.Select(e => e with { DiscloseTo = e.DiscloseTo?.ToArray() }).ToArray(),
            "",
            firsthandOutcomes.Count == 0 ? null : firsthandOutcomes.ToArray(),
            foldedInclinations == 0 ? null : foldedInclinations,
            foldedWitnessed == 0 ? null : foldedWitnessed);
        return img with { Digest = Hash(img) };
    }

    private void RestoreInclinations(InclinationImage? img, ActorIdentities ids)
    {
        if (img == null) return;
        Require(Hash(img with { Digest = "" }) == img.Digest, "Corrupt saved inclination checkpoint.");
        Require((img.FoldedHistory == null || (img.FoldedHistory is > 0 and <= MaxFoldedInclinations && img.History?.Length == MaxInclinationHistory)) &&
            (img.FoldedWitnessed == null || (img.FoldedWitnessed > 0 && img.WitnessedEvents?.Length == MaxWitnessedExperiences)),
            "Invalid saved inclination folding.");
        foldedInclinations = img.FoldedHistory ?? 0;
        foldedWitnessed = img.FoldedWitnessed ?? 0;
        long unexplained = foldedInclinations;

        if (img.History is { } hist)
        {
            Require(hist.Length <= MaxInclinationHistory, "Too many saved inclination records.");
            long prevHistTick = 0;
            foreach (var raw in hist)
            {
                ArgumentNullException.ThrowIfNull(raw);
                ModuleCatalog.CheckId(raw.ActorId, "actorId");
                ModuleCatalog.CheckId(raw.Family, "family");
                ModuleCatalog.CheckId(raw.Source, "source");
                Require(ids.Resolve(new(ActorId: raw.ActorId)) != null &&
                    raw.Affinity is >= -100 and <= 100 &&
                    raw.Revision > 0 && raw.Tick >= prevHistTick && raw.Tick <= tick &&
                    (raw.Until == null || (raw.Until > raw.Tick && raw.Until <= MaxTick)),
                    "Invalid saved inclination update.");
                if (raw.Reason != null)
                    Require(!string.IsNullOrWhiteSpace(raw.Reason) && raw.Reason.Length <= 128,
                        "Invalid saved inclination reason.");
                if (raw.DiscloseTo != null)
                {
                    Require(raw.Disclosable && raw.DiscloseTo.Length is > 0 and <= 32,
                        "Invalid saved inclination discloseTo.");
                    string? prevRec = null;
                    foreach (var d in raw.DiscloseTo)
                    {
                        ModuleCatalog.CheckId(d, "discloseTo");
                        Require(prevRec == null || string.CompareOrdinal(prevRec, d) < 0,
                            "Unsorted or duplicate saved discloseTo.");
                        prevRec = d;
                    }
                }
                var key = (raw.ActorId, raw.Family);
                if (latestInclinations.TryGetValue(key, out var prior))
                {
                    Require(raw.Revision == prior.Revision + 1 && raw.Tick >= prior.Tick,
                        "Invalid saved inclination sequence.");
                }
                else
                {
                    // Dropping always takes the oldest revision first, so the missing ones are exactly those before this.
                    Require(raw.Revision - 1 <= unexplained, "Invalid initial saved inclination revision.");
                    unexplained -= raw.Revision - 1;
                }
                var stored = raw with { DiscloseTo = raw.DiscloseTo?.ToArray() };
                inclinationHistory.Add(stored);
                prevHistTick = stored.Tick;
                latestInclinations[key] = stored;
                if (!actorInclinationFamilies.TryGetValue(stored.ActorId, out var fams))
                    actorInclinationFamilies.Add(stored.ActorId, fams = new(StringComparer.Ordinal));
                Require(fams.Count < MaxActorFamilies || fams.Contains(stored.Family),
                    "Too many saved inclination families for actor.");
                fams.Add(stored.Family);
            }
        }
        Require(unexplained == 0, "Saved inclination folding does not match its revisions.");

        if (img.Experience is { } expList)
        {
            (string ActorId, string Family)? prevKey = null;
            foreach (var rec in expList)
            {
                ArgumentNullException.ThrowIfNull(rec);
                ModuleCatalog.CheckId(rec.ActorId, "actorId");
                ModuleCatalog.CheckId(rec.Family, "family");
                Require(ids.Resolve(new(ActorId: rec.ActorId)) != null &&
                    rec.Wins >= 0 && rec.Losses >= 0 && rec.Wins + rec.Losses is > 0 and <= 64 &&
                    rec.LastTick >= 0 && rec.LastTick <= tick,
                    "Invalid saved family experience record.");
                if (prevKey is { } pk)
                {
                    int cmpActor = string.CompareOrdinal(pk.ActorId, rec.ActorId);
                    Require(cmpActor < 0 || (cmpActor == 0 && string.CompareOrdinal(pk.Family, rec.Family) < 0),
                        "Unsorted or duplicate saved family experience.");
                }
                prevKey = (rec.ActorId, rec.Family);
                var key = (rec.ActorId, rec.Family);
                familyExperience.Add(key, rec);
                if (!actorExperienceFamilies.TryGetValue(rec.ActorId, out var fams))
                    actorExperienceFamilies.Add(rec.ActorId, fams = new(StringComparer.Ordinal));
                Require(fams.Count < MaxActorFamilies, "Too many saved experience families for actor.");
                fams.Add(rec.Family);
            }
        }

        if (img.WitnessedEvents is { } events)
        {
            Require(events.Length <= MaxWitnessedExperiences, "Too many saved witnessed family experiences.");
            long prevEvTick = 0;
            foreach (var raw in events)
            {
                ArgumentNullException.ThrowIfNull(raw);
                ModuleCatalog.CheckId(raw.EventId, "eventId");
                ModuleCatalog.CheckId(raw.ActorId, "actorId");
                ModuleCatalog.CheckId(raw.Family, "family");
                ModuleCatalog.CheckId(raw.Source, "source");
                if (raw.EvidenceId != null) ModuleCatalog.CheckId(raw.EvidenceId, "evidenceId");
                if (raw.SiteId != null) ModuleCatalog.CheckId(raw.SiteId, "siteId");
                if (raw.OtherActorId != null) ModuleCatalog.CheckId(raw.OtherActorId, "otherActorId");
                Require(ids.Resolve(new(ActorId: raw.ActorId)) != null &&
                    (raw.OtherActorId == null || ids.Resolve(new(ActorId: raw.OtherActorId)) != null) &&
                    (raw.SiteId == null || (habitat != null && sites.ContainsKey(raw.SiteId))) &&
                    raw.Tick >= prevEvTick && raw.Tick <= tick,
                    "Invalid saved witnessed family experience.");
                if (raw.Reason != null)
                    Require(!string.IsNullOrWhiteSpace(raw.Reason) && raw.Reason.Length <= 128,
                        "Invalid saved witnessed experience reason.");
                if (raw.DiscloseTo != null)
                {
                    Require(raw.Disclosable && raw.DiscloseTo.Length is > 0 and <= 32,
                        "Invalid saved witnessed experience discloseTo.");
                    string? prevRec = null;
                    foreach (var d in raw.DiscloseTo)
                    {
                        ModuleCatalog.CheckId(d, "discloseTo");
                        Require(prevRec == null || string.CompareOrdinal(prevRec, d) < 0,
                            "Unsorted or duplicate saved witnessed discloseTo.");
                        prevRec = d;
                    }
                }
                var stored = raw with { DiscloseTo = raw.DiscloseTo?.ToArray() };
                Require(witnessedById.TryAdd(stored.EventId, stored), "Duplicate saved witnessed experience ID.");
                witnessedExperiences.Add(stored);
                prevEvTick = stored.Tick;

                int famCount = actorExperienceFamilies.GetValueOrDefault(stored.ActorId)?.Count ?? 0;
                if (familyExperience.TryGetValue((stored.ActorId, stored.Family), out var expRec))
                    Require(expRec.LastTick >= stored.Tick,
                        "Saved witnessed experience postdates family experience record.");
                else
                    Require(famCount == MaxActorFamilies,
                        "Saved witnessed experience missing corresponding family experience record.");
            }
        }

        // One tick accepts at most a full log of events, so the oldest retained tick limits how many can have been dropped.
        if (foldedWitnessed > 0)
        {
            long oldest = witnessedExperiences[0].Tick;
            Require(foldedWitnessed <= MaxWitnessedExperiences * (oldest + 1) - witnessedExperiences.TakeWhile(e => e.Tick == oldest).Count(),
                "Saved witnessed experience folding exceeds what its ticks allow.");
        }

        if (img.FirsthandOutcomes is { } fhList)
        {
            Require(fhList.Length <= MaxFirsthandOutcomes, "Too many saved firsthand family outcomes.");
            long prevFhTick = 0;
            long prevFhWit = 0;
            foreach (var raw in fhList)
            {
                ArgumentNullException.ThrowIfNull(raw);
                ModuleCatalog.CheckId(raw.ActorId, "actorId");
                ModuleCatalog.CheckId(raw.Family, "family");
                Require(ids.Resolve(new(ActorId: raw.ActorId)) != null &&
                    raw.Tick >= prevFhTick && raw.Tick <= tick &&
                    raw.WitnessedCount >= prevFhWit && raw.WitnessedCount <= foldedWitnessed + witnessedExperiences.Count,
                    "Invalid saved firsthand family outcome.");
                firsthandOutcomes.Add(raw);
                prevFhTick = raw.Tick;
                prevFhWit = raw.WitnessedCount;
                int famCount = actorExperienceFamilies.GetValueOrDefault(raw.ActorId)?.Count ?? 0;
                if (familyExperience.TryGetValue((raw.ActorId, raw.Family), out var expRec))
                    Require(expRec.LastTick >= raw.Tick,
                        "Saved firsthand outcome postdates family experience record.");
                else
                    Require(famCount == MaxActorFamilies,
                        "Saved firsthand outcome missing corresponding family experience record.");
            }
        }
    }
}
