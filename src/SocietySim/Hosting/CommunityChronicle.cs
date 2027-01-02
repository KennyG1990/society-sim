using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record CommunityFact(
    string EventId,
    long Tick,
    string CommunityId,
    string Kind,
    string? ActorId = null,
    string? RelatedActorId = null,
    string? TargetId = null,
    string? Occupation = null,
    string? Stage = null,
    string? Summary = null,
    int Salience = 50,
    string Visibility = "public",
    string[]? Witnesses = null,
    string[]? EvidenceIds = null,
    string? RetractsEventId = null,
    bool? Authorized = null,
    string? RelationKind = null,
    string? Outcome = null);

public sealed record CommunityHistoryQuery(
    string World,
    string CommunityId,
    string Audience = "authorized",
    string? ViewerId = null,
    long? AsOfTick = null,
    long? SinceTick = null,
    string? Kind = null,
    string? ActorId = null,
    int? MinSalience = null,
    int Limit = 32,
    string? Cursor = null);

public sealed record CommunityHistoryItem(
    string EventId,
    long Tick,
    string Source,
    string Kind,
    int Salience,
    string Summary,
    string Visibility,
    string Basis,
    string[] Actors,
    string[] EvidenceIds,
    string? TargetId = null,
    string? Outcome = null);

public sealed record CommunityHistoryView(
    int ContractVersion,
    string World,
    string CommunityId,
    string Audience,
    long AsOfTick,
    bool Authorized,
    int TotalCount,
    CommunityHistoryItem[] Items,
    string? NextCursor = null,
    string? DeniedReason = null);

public sealed record CommunityFamiliesQuery(
    string World,
    string CommunityId,
    string Audience = "authorized",
    string? ViewerId = null,
    long? AsOfTick = null,
    string? ActorId = null,
    int Limit = 32,
    string? Cursor = null);

public sealed record FamilyLinkView(
    string LinkId,
    string Kind,
    string ActorId,
    string RelatedActorId,
    long SinceTick,
    long? EndedTick,
    bool Active,
    string Visibility,
    string Basis,
    string[] EvidenceIds,
    string? ActorName = null,
    string? RelatedActorName = null);

public sealed record CommunityFamilyMemberView(
    string ActorId,
    string? DisplayName,
    string Status,
    string Stage,
    bool HasUnknownParents,
    FamilyLinkView[] Parents,
    FamilyLinkView[] Children,
    FamilyLinkView[] Partners,
    FamilyLinkView[] Guardians,
    FamilyLinkView[] Dependents);

public sealed record CommunityFamiliesView(
    int ContractVersion,
    string World,
    string CommunityId,
    string Audience,
    long AsOfTick,
    bool Authorized,
    int TotalMembers,
    CommunityFamilyMemberView[] Members,
    string? NextCursor = null,
    string? DeniedReason = null);

public sealed record CommunityCensusQuery(
    string World,
    string CommunityId,
    string Audience = "authorized",
    string? ViewerId = null,
    long? PeriodStart = null,
    long? AsOfTick = null);

public sealed record CensusCountBucket(string Key, int Count);

public sealed record CommunityCensusView(
    int ContractVersion,
    string World,
    string CommunityId,
    string Audience,
    long PeriodStart,
    long AsOfTick,
    bool Authorized,
    int Opening,
    int Births,
    int Arrivals,
    int Deaths,
    int Departures,
    int Closing,
    bool Reconciled,
    CensusCountBucket[] ByStage,
    CensusCountBucket[] ByOccupation,
    string? DeniedReason = null);

public sealed record CommunityMemorialsQuery(
    string World,
    string CommunityId,
    string Audience = "authorized",
    string? ViewerId = null,
    long? AsOfTick = null,
    string? ActorId = null,
    int Limit = 32,
    string? Cursor = null);

public sealed record MemorialAccomplishmentView(
    string EventId,
    long Tick,
    string Kind,
    string Summary,
    string[] EvidenceIds);

public sealed record CommunityMemorialView(
    string ActorId,
    string? DisplayName,
    long DeathTick,
    string DeathEventId,
    string? DeathSummary,
    string LastStage,
    string[] LastRoles,
    MemorialAccomplishmentView[] PublicAccomplishments,
    FamilyLinkView[] Relatives,
    string[] EvidenceIds);

public sealed record CommunityMemorialsView(
    int ContractVersion,
    string World,
    string CommunityId,
    string Audience,
    long AsOfTick,
    bool Authorized,
    int TotalCount,
    CommunityMemorialView[] Memorials,
    string? NextCursor = null,
    string? DeniedReason = null);

internal sealed record CommunityChronicleImage(CommunityFact[] Facts)
{
    public CommunityChronicleCompaction? Compacted { get; init; }
}

internal sealed partial class CommunityChronicleBook
{
    internal const int CurrentContractVersion = 1;
    private const long MaxTick = 1_000_000_000_000;
    private const int DefaultLimit = 32;
    private const int MaxLimit = 128;

    private readonly List<CommunityFact> ordered = [];
    private readonly Dictionary<string, CommunityFact> byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> lastTickByCommunity = new(StringComparer.Ordinal);
    private readonly HashSet<string> retractedTargets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> retractTickByTarget = new(StringComparer.Ordinal);
    private readonly HashSet<string> deceasedActors = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Community, string Actor), string> actorState = [];
    private readonly Dictionary<(string Community, string Actor), string> currentGuardian = [];
    private readonly Dictionary<(string Community, string Pair), bool> activePartner = [];
    private readonly Dictionary<(string Community, string Child), List<string>> parentEdges = [];
    private readonly HashSet<string> knownViewers = new(StringComparer.Ordinal);

    internal long LastTick { get; private set; }
    internal bool HasFacts => ordered.Count > 0;
    internal bool IsDeceased(string actorId) => deceasedActors.Contains(actorId);
    internal bool IsFoldedProtected(string id) => foldedPrivateIds.Contains(id);

    private sealed record CursorToken(
        int V,
        string View,
        string World,
        string CommunityId,
        string Audience,
        long AsOfTick,
        long LastTick,
        string LastId,
        string LastSource,
        string? ViewerId = null,
        long? SinceTick = null,
        string? Kind = null,
        string? ActorId = null,
        int? MinSalience = null);

    internal bool HasFact(string eventId) => byId.ContainsKey(eventId);
    internal bool TryGetFact(string eventId, out CommunityFact fact) => byId.TryGetValue(eventId, out fact!);

    internal HashSet<string> ReferencedEvidenceIds()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in ordered)
        {
            ids.Add(f.EventId);
            foreach (string ev in f.EvidenceIds!)
                ids.Add(ev);
        }
        return ids;
    }

    internal CommunityChronicleImage? Capture() =>
        ordered.Count == 0 && foldedCount == 0
            ? null
            : new(ordered.ToArray()) { Compacted = BuildCompactionMetadata() };

    internal void RestoreFrom(CommunityChronicleImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        RestoreCompactedMetadata(image.Compacted);
        if (image.Facts == null || image.Facts.Length == 0)
            throw new InvalidDataException("Invalid saved community chronicle facts.");
        foreach (var raw in image.Facts)
        {
            if (raw != null && foldedHashes.ContainsKey(raw.EventId))
                throw new InvalidDataException($"Community fact '{raw.EventId}' duplicates compacted metadata.");
            if (!Record(raw!, null, null, null, restoring: true))
                throw new InvalidDataException($"Duplicate community chronicle fact '{raw?.EventId}'.");
        }
        foreach (var (commId, floor) in foldedByCommunity)
        {
            if (floor.FoldedThroughTick > lastTickByCommunity.GetValueOrDefault(commId, -1))
                lastTickByCommunity[commId] = floor.FoldedThroughTick;
        }
        if (foldedThroughTick > LastTick) LastTick = foldedThroughTick;
    }

    internal void ValidateIdentities(ActorIdentities ids)
    {
        var seenViewers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in ordered)
        {
            if (f.Kind == "setAccess")
                seenViewers.Add(f.ActorId!);
            if (f.Kind != "setAccess" && f.ActorId != null && !ids.Known(f.ActorId))
                throw new InvalidDataException($"Unknown actor '{f.ActorId}' in community chronicle.");
            if (f.RelatedActorId != null && !ids.Known(f.RelatedActorId))
                throw new InvalidDataException($"Unknown related actor '{f.RelatedActorId}' in community chronicle.");
            foreach (string w in f.Witnesses!)
                if (!ids.Known(w) && !seenViewers.Contains(w))
                    throw new InvalidDataException($"Unknown witness '{w}' in community chronicle.");
        }
    }

    internal void ValidateWitnesses(Func<string, bool> isKnownWitness)
    {
        var seenViewers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in ordered)
        {
            if (f.Kind == "setAccess")
                seenViewers.Add(f.ActorId!);
            foreach (string w in f.Witnesses!)
                if (!isKnownWitness(w) && !seenViewers.Contains(w))
                    throw new InvalidDataException($"Unknown witness '{w}' in community chronicle.");
        }
    }

    internal void ValidateWithLifecycle(LifecycleBook? lifecycle)
    {
        var cfDeathTickByActor = new Dictionary<string, long>(StringComparer.Ordinal);
        if (lifecycle != null)
        {
            foreach (string dead in deceasedActors)
            {
                if (lifecycle.IsDeceased(dead))
                    throw new InvalidDataException($"Conflicting death record for '{dead}' across lifecycle and community chronicle.");
            }
        }
        var activeComm = new HashSet<(string Community, string Actor)>();
        foreach (var f in ordered)
        {
            if (f.Kind == "death" && f.ActorId != null)
                cfDeathTickByActor[f.ActorId] = f.Tick;
            bool checkActorDeath = f.Kind is "joinCommunity" or "leaveCommunity" or "setStage" or "setOccupation" ||
                (f.Kind == "partner" && f.Outcome == "begin") ||
                (f.Kind == "guardian" && f.Outcome == "assign");
            if (lifecycle != null && checkActorDeath)
            {
                if (f.ActorId != null && lifecycle.DiedAt(f.ActorId) is long dt1 && dt1 < f.Tick)
                    throw new InvalidDataException($"Community fact '{f.EventId}' for actor '{f.ActorId}' conflicts with prior lifecycle death.");
                if (f.Kind is "partner" or "guardian" && f.RelatedActorId != null &&
                    lifecycle.DiedAt(f.RelatedActorId) is long dt2 && dt2 < f.Tick)
                    throw new InvalidDataException($"Community fact '{f.EventId}' for actor '{f.RelatedActorId}' conflicts with prior lifecycle death.");
            }
            if (lifecycle != null && f.Kind == "death" &&
                HasLifecycleDepartedCommunity(lifecycle, f.CommunityId, f.ActorId!, f.Tick))
            {
                throw new InvalidDataException($"Community death '{f.EventId}' for actor '{f.ActorId}' conflicts with lifecycle departure or migration.");
            }
            if (lifecycle != null && f.Kind is "joinCommunity" or "setStage" or "setOccupation" &&
                !CanCommunityFactOccurWithLifecycleOnTick(lifecycle, f.CommunityId, f.ActorId!, f.Tick))
            {
                throw new InvalidDataException($"Community fact '{f.EventId}' for actor '{f.ActorId}' conflicts with lifecycle departure or migration.");
            }
            if (f.Kind == "joinCommunity")
            {
                activeComm.Add((f.CommunityId, f.ActorId!));
            }
            else if (f.Kind == "death")
            {
                activeComm.Remove((f.CommunityId, f.ActorId!));
            }
            else if (f.Kind == "leaveCommunity")
            {
                bool viaFact = activeComm.Remove((f.CommunityId, f.ActorId!));
                if ((!viaFact && !WasLifecycleActiveOnTick(lifecycle, f.CommunityId, f.ActorId!, f.Tick)) ||
                    (lifecycle != null && !CanCommunityFactOccurWithLifecycleOnTick(lifecycle, f.CommunityId, f.ActorId!, f.Tick)))
                    throw new InvalidDataException($"Invalid community departure for non-active actor '{f.ActorId}' in '{f.CommunityId}'.");
            }
        }
        if (lifecycle != null && cfDeathTickByActor.Count > 0)
        {
            foreach (var ev in lifecycle.EventsSnapshot())
            {
                if (cfDeathTickByActor.TryGetValue(ev.ActorId, out long cfTick) && ev.Tick > cfTick)
                    throw new InvalidDataException($"Lifecycle event '{ev.EventId}' for actor '{ev.ActorId}' conflicts with prior community chronicle death.");
                if (ev.GuardianId != null && cfDeathTickByActor.TryGetValue(ev.GuardianId, out long gTick) && ev.Tick > gTick)
                    throw new InvalidDataException($"Lifecycle event '{ev.EventId}' for guardian '{ev.GuardianId}' conflicts with prior community chronicle death.");
            }
        }
    }

    private static CommunityFact ValidateAndNormalize(CommunityFact input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.EventId, "eventId");
        ModuleCatalog.CheckId(input.CommunityId, "communityId");
        ModuleCatalog.CheckId(input.Kind, "kind");
        if (input.Tick is < 0 or > MaxTick)
            throw new ArgumentException("Supply a nonnegative tick within bounds.", "tick");
        if (input.Salience is < 1 or > 100)
            throw new ArgumentException("Supply salience between 1 and 100.", "salience");
        if (input.Visibility is not ("public" or "witnessed"))
            throw new ArgumentException("Select visibility 'public' or 'witnessed'.", "visibility");
        if (input.ActorId != null) ModuleCatalog.CheckId(input.ActorId, "actorId");
        if (input.RelatedActorId != null) ModuleCatalog.CheckId(input.RelatedActorId, "relatedActorId");
        if (input.TargetId != null) ModuleCatalog.CheckId(input.TargetId, "targetId");
        if (input.Occupation != null) ModuleCatalog.CheckId(input.Occupation, "occupation");
        if (input.Stage != null) ModuleCatalog.CheckId(input.Stage, "stage");
        if (input.RetractsEventId != null) ModuleCatalog.CheckId(input.RetractsEventId, "retractsEventId");
        if (input.RelationKind != null) ModuleCatalog.CheckId(input.RelationKind, "relationKind");
        if (input.Outcome != null) ModuleCatalog.CheckId(input.Outcome, "outcome");
        string? summary = null;
        if (input.Summary != null)
        {
            if (string.IsNullOrWhiteSpace(input.Summary) || input.Summary.Length > 512)
                throw new ArgumentException("Supply a nonblank summary of up to 512 characters.", "summary");
            summary = input.Summary;
        }
        var witnesses = ChronicleBook.NormalizeIds(input.Witnesses, "witnesses");
        var evidenceIds = ChronicleBook.NormalizeIds(input.EvidenceIds, "evidenceIds");

        string? relationKind = input.RelationKind;
        string? outcome = input.Outcome;
        void NoField(object? value, string name)
        {
            if (value != null) throw new ArgumentException($"Field '{name}' is not valid for community fact kind '{input.Kind}'.", name);
        }
        void RequireField(object? value, string name)
        {
            if (value == null) throw new ArgumentException($"Field '{name}' is required for community fact kind '{input.Kind}'.", name);
        }

        switch (input.Kind)
        {
            case "setAccess":
                RequireField(input.ActorId, "actorId");
                RequireField(input.Authorized, "authorized");
                if (input.Visibility != "public")
                    throw new ArgumentException("Access updates must use 'public' visibility.", "visibility");
                if (witnesses.Length > 0 || evidenceIds.Length > 0)
                    throw new ArgumentException("Access updates cannot carry witnesses or evidenceIds.");
                NoField(input.RelatedActorId, "relatedActorId");
                NoField(input.TargetId, "targetId");
                NoField(input.Occupation, "occupation");
                NoField(input.Stage, "stage");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.RelationKind, "relationKind");
                NoField(input.Outcome, "outcome");
                break;

            case "retract":
                RequireField(input.RetractsEventId, "retractsEventId");
                if (input.Visibility != "public")
                    throw new ArgumentException("Retractions must use 'public' visibility.", "visibility");
                if (witnesses.Length > 0 || evidenceIds.Length > 0)
                    throw new ArgumentException("Retractions cannot carry witnesses or evidenceIds.");
                NoField(input.ActorId, "actorId");
                NoField(input.RelatedActorId, "relatedActorId");
                NoField(input.TargetId, "targetId");
                NoField(input.Occupation, "occupation");
                NoField(input.Stage, "stage");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                NoField(input.Outcome, "outcome");
                break;

            case "joinCommunity":
                RequireField(input.ActorId, "actorId");
                NoField(input.RelatedActorId, "relatedActorId");
                NoField(input.TargetId, "targetId");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                outcome ??= "arrival";
                if (outcome is not ("seed" or "birth" or "arrival"))
                    throw new ArgumentException("Use outcome 'seed', 'birth', or 'arrival' for joinCommunity.", "outcome");
                break;

            case "leaveCommunity":
                RequireField(input.ActorId, "actorId");
                NoField(input.RelatedActorId, "relatedActorId");
                NoField(input.TargetId, "targetId");
                NoField(input.Occupation, "occupation");
                NoField(input.Stage, "stage");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                outcome ??= "departure";
                if (outcome is not ("departure" or "move" or "dismissal"))
                    throw new ArgumentException("Use outcome 'departure', 'move', or 'dismissal' for leaveCommunity.", "outcome");
                break;

            case "death":
                RequireField(input.ActorId, "actorId");
                NoField(input.RelatedActorId, "relatedActorId");
                NoField(input.TargetId, "targetId");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                outcome ??= "confirmed";
                if (outcome != "confirmed")
                    throw new ArgumentException("Confirmed deaths must use outcome 'confirmed'.", "outcome");
                break;

            case "setStage":
                RequireField(input.ActorId, "actorId");
                RequireField(input.Stage, "stage");
                NoField(input.RelatedActorId, "relatedActorId");
                NoField(input.TargetId, "targetId");
                NoField(input.Occupation, "occupation");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                NoField(input.Outcome, "outcome");
                break;

            case "setOccupation":
                RequireField(input.ActorId, "actorId");
                RequireField(input.Occupation, "occupation");
                NoField(input.RelatedActorId, "relatedActorId");
                NoField(input.TargetId, "targetId");
                NoField(input.Stage, "stage");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                NoField(input.Outcome, "outcome");
                break;

            case "constructionComplete":
                RequireField(input.TargetId, "targetId");
                NoField(input.RelatedActorId, "relatedActorId");
                NoField(input.Occupation, "occupation");
                NoField(input.Stage, "stage");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                outcome ??= "completed";
                if (outcome != "completed")
                    throw new ArgumentException("Only host-attested 'completed' construction outcomes are admissible; a plan is not a completed structure.", "outcome");
                break;

            case "accomplishment":
                RequireField(input.ActorId, "actorId");
                if (summary == null && input.TargetId == null)
                    throw new ArgumentException("Accomplishment requires a summary or targetId.", "summary");
                NoField(input.RelatedActorId, "relatedActorId");
                NoField(input.Occupation, "occupation");
                NoField(input.Stage, "stage");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                break;

            case "workOutcome":
                RequireField(input.Outcome, "outcome");
                if (input.Outcome!.Trim().ToLowerInvariant() is "plan" or "intent" or "planned")
                    throw new ArgumentException("Only host-attested work outcomes are admissible; a plan or intent is not an outcome.", "outcome");
                if (summary == null && input.TargetId == null && input.ActorId == null)
                    throw new ArgumentException("Work outcome requires actorId, targetId, or summary.", "summary");
                NoField(input.RelatedActorId, "relatedActorId");
                NoField(input.Stage, "stage");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                break;

            case "defenseOutcome":
                RequireField(input.Outcome, "outcome");
                if (summary == null && input.TargetId == null && input.ActorId == null)
                    throw new ArgumentException("Defense outcome requires actorId, targetId, or summary.", "summary");
                NoField(input.Occupation, "occupation");
                NoField(input.Stage, "stage");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                break;

            case "event":
                if (summary == null && input.Outcome == null && input.TargetId == null)
                    throw new ArgumentException("Community event requires summary, targetId, or outcome.", "summary");
                NoField(input.Occupation, "occupation");
                NoField(input.Stage, "stage");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                break;

            case "parent":
                RequireField(input.ActorId, "actorId");
                RequireField(input.RelatedActorId, "relatedActorId");
                if (input.ActorId == input.RelatedActorId)
                    throw new ArgumentException("An actor cannot be their own parent.", "relatedActorId");
                relationKind ??= "biological";
                if (relationKind is not ("biological" or "adoptive"))
                    throw new ArgumentException("Parentage relationKind must be 'biological' or 'adoptive'.", "relationKind");
                NoField(input.TargetId, "targetId");
                NoField(input.Occupation, "occupation");
                NoField(input.Stage, "stage");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.Outcome, "outcome");
                break;

            case "partner":
                RequireField(input.ActorId, "actorId");
                RequireField(input.RelatedActorId, "relatedActorId");
                if (input.ActorId == input.RelatedActorId)
                    throw new ArgumentException("An actor cannot be their own partner.", "relatedActorId");
                outcome ??= "begin";
                if (outcome is not ("begin" or "end"))
                    throw new ArgumentException("Partnership outcome must be 'begin' or 'end'.", "outcome");
                NoField(input.TargetId, "targetId");
                NoField(input.Occupation, "occupation");
                NoField(input.Stage, "stage");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                break;

            case "guardian":
                RequireField(input.ActorId, "actorId");
                RequireField(input.RelatedActorId, "relatedActorId");
                if (input.ActorId == input.RelatedActorId)
                    throw new ArgumentException("An actor cannot be their own guardian.", "relatedActorId");
                outcome ??= "assign";
                if (outcome is not ("assign" or "end"))
                    throw new ArgumentException("Guardian outcome must be 'assign' or 'end'.", "outcome");
                NoField(input.TargetId, "targetId");
                NoField(input.Occupation, "occupation");
                NoField(input.Stage, "stage");
                NoField(input.RetractsEventId, "retractsEventId");
                NoField(input.Authorized, "authorized");
                NoField(input.RelationKind, "relationKind");
                break;

            default:
                throw new ArgumentException($"Unsupported community fact kind '{input.Kind}'.", "kind");
        }

        return new CommunityFact(
            input.EventId,
            input.Tick,
            input.CommunityId,
            input.Kind,
            input.ActorId,
            input.RelatedActorId,
            input.TargetId,
            input.Occupation,
            input.Stage,
            summary,
            input.Salience,
            input.Visibility,
            witnesses,
            evidenceIds,
            input.RetractsEventId,
            input.Authorized,
            relationKind,
            outcome);
    }

    private static bool SameNormalized(CommunityFact a, CommunityFact b) =>
        a.EventId == b.EventId &&
        a.Tick == b.Tick &&
        a.CommunityId == b.CommunityId &&
        a.Kind == b.Kind &&
        a.ActorId == b.ActorId &&
        a.RelatedActorId == b.RelatedActorId &&
        a.TargetId == b.TargetId &&
        a.Occupation == b.Occupation &&
        a.Stage == b.Stage &&
        a.Summary == b.Summary &&
        a.Salience == b.Salience &&
        a.Visibility == b.Visibility &&
        a.Witnesses!.SequenceEqual(b.Witnesses!) &&
        a.EvidenceIds!.SequenceEqual(b.EvidenceIds!) &&
        a.RetractsEventId == b.RetractsEventId &&
        a.Authorized == b.Authorized &&
        a.RelationKind == b.RelationKind &&
        a.Outcome == b.Outcome;

    private static string CanonicalPair(string a, string b) =>
        string.CompareOrdinal(a, b) <= 0 ? a + "\u001f" + b : b + "\u001f" + a;

    private bool HasPathTo(string communityId, string startNode, string goalNode)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        stack.Push(startNode);
        while (stack.Count > 0)
        {
            string cur = stack.Pop();
            if (cur == goalNode) return true;
            if (!visited.Add(cur)) continue;
            if (parentEdges.TryGetValue((communityId, cur), out var parents))
            {
                foreach (string p in parents)
                    stack.Push(p);
            }
        }
        return false;
    }

    private bool IsDeceasedInContext(string actorId, LifecycleBook? lifecycle) =>
        deceasedActors.Contains(actorId) || lifecycle?.IsDeceased(actorId) == true;

    public bool Record(
        CommunityFact input,
        Func<string, bool>? isKnownActor,
        Func<string, bool>? isKnownWitness,
        LifecycleBook? lifecycle,
        bool restoring = false)
    {
        var fact = ValidateAndNormalize(input);
        if (byId.TryGetValue(fact.EventId, out var prior))
        {
            if (SameNormalized(prior, fact)) return false;
            throw new InvalidOperationException($"Community fact ID '{fact.EventId}' already identifies a different record.");
        }
        if (foldedHashes.TryGetValue(fact.EventId, out string? foldedHash))
        {
            if (string.Equals(FactFingerprint(fact), foldedHash, StringComparison.Ordinal)) return false;
            throw new InvalidOperationException($"Community fact ID '{fact.EventId}' already identifies a different record.");
        }

        if (lastTickByCommunity.TryGetValue(fact.CommunityId, out long commTick) && fact.Tick < commTick)
            throw new ArgumentException($"Community '{fact.CommunityId}' tick cannot move backward ({fact.Tick} < {commTick}).", "tick");

        if (!restoring)
        {
            if (isKnownActor != null)
            {
                if (fact.Kind != "setAccess" && fact.ActorId != null && !isKnownActor(fact.ActorId))
                    throw new ArgumentException($"Unknown actor '{fact.ActorId}'.", "actorId");
                if (fact.RelatedActorId != null && !isKnownActor(fact.RelatedActorId))
                    throw new ArgumentException($"Unknown related actor '{fact.RelatedActorId}'.", "relatedActorId");
                foreach (string w in fact.Witnesses!)
                    if (!isKnownActor(w) && !knownViewers.Contains(w))
                        throw new ArgumentException($"Unknown witness '{w}'.", "witnesses");
            }
            else if (isKnownWitness != null)
            {
                foreach (string w in fact.Witnesses!)
                    if (!isKnownWitness(w) && !knownViewers.Contains(w))
                        throw new ArgumentException($"Register witness '{w}' before recording community fact.", "witnesses");
            }
        }

        RebuiltRelationState? rebuiltForRetract = null;
        switch (fact.Kind)
        {
            case "setAccess":
                knownViewers.Add(fact.ActorId!);
                break;

            case "retract":
                if (!byId.TryGetValue(fact.RetractsEventId!, out var target) || target.CommunityId != fact.CommunityId)
                    throw new ArgumentException($"Unknown retraction target '{fact.RetractsEventId}' in community '{fact.CommunityId}'.");
                if (target.Tick > fact.Tick)
                    throw new ArgumentException("Cannot retract an event from the future.");
                if (target.Kind is "retract" or "setAccess" or "joinCommunity" or "leaveCommunity" or "death")
                    throw new ArgumentException($"Community fact kind '{target.Kind}' cannot be retracted.");
                if (retractedTargets.Contains(target.EventId))
                    throw new InvalidOperationException($"Community fact '{target.EventId}' was already retracted.");
                rebuiltForRetract = ValidateAndRebuildForRetraction(fact.CommunityId, target.EventId);
                break;

            case "joinCommunity":
            {
                if (IsDeceasedInContext(fact.ActorId!, lifecycle))
                    throw new InvalidOperationException($"Deceased actor '{fact.ActorId}' cannot join community '{fact.CommunityId}'.");
                if (!restoring && HasLifecycleDepartedCommunity(lifecycle, fact.CommunityId, fact.ActorId!, fact.Tick))
                    throw new InvalidOperationException($"Actor '{fact.ActorId}' departed or migrated from community '{fact.CommunityId}' in lifecycle; return via lifecycle before joining.");
                if (actorState.TryGetValue((fact.CommunityId, fact.ActorId!), out string? prev))
                {
                    if (prev == "active")
                        throw new InvalidOperationException($"Actor '{fact.ActorId}' is already active in community '{fact.CommunityId}'.");
                    if (fact.Outcome is "seed" or "birth")
                        throw new ArgumentException($"Previously tracked actor '{fact.ActorId}' must rejoin as 'arrival'.", "outcome");
                }
                else if (fact.Outcome == "arrival" && !restoring)
                {
                    // Arrival is allowed as first entry when migrating in from elsewhere or legacy saves.
                }
                actorState[(fact.CommunityId, fact.ActorId!)] = "active";
                break;
            }

            case "leaveCommunity":
            {
                if (IsDeceasedInContext(fact.ActorId!, lifecycle))
                    throw new InvalidOperationException($"Deceased actor '{fact.ActorId}' cannot leave community '{fact.CommunityId}'.");
                string? curState = actorState.GetValueOrDefault((fact.CommunityId, fact.ActorId!));
                if (curState is "departed" or "deceased")
                    throw new InvalidOperationException($"Actor '{fact.ActorId}' is not currently active in community '{fact.CommunityId}'.");
                if (!restoring && ((curState != "active" && !IsCommunityMemberAt(fact.CommunityId, fact.ActorId!, fact.Tick, lifecycle)) ||
                                   HasLifecycleDepartedCommunity(lifecycle, fact.CommunityId, fact.ActorId!, fact.Tick)))
                    throw new InvalidOperationException($"Actor '{fact.ActorId}' is not currently active in community '{fact.CommunityId}'.");
                actorState[(fact.CommunityId, fact.ActorId!)] = "departed";
                break;
            }

            case "death":
            {
                if (IsDeceasedInContext(fact.ActorId!, lifecycle))
                    throw new InvalidOperationException($"Death was already recorded for actor '{fact.ActorId}'.");
                if (actorState.GetValueOrDefault((fact.CommunityId, fact.ActorId!)) == "departed")
                    throw new InvalidOperationException($"Departed actor '{fact.ActorId}' is no longer in community '{fact.CommunityId}'.");
                if (!restoring && lifecycle != null)
                {
                    if (HasLifecycleDepartedCommunity(lifecycle, fact.CommunityId, fact.ActorId!, fact.Tick))
                        throw new InvalidOperationException($"Actor '{fact.ActorId}' has departed or migrated from community '{fact.CommunityId}' in lifecycle.");
                    foreach (var ev in lifecycle.EventsSnapshot())
                    {
                        if (ev.Tick > fact.Tick && (ev.ActorId == fact.ActorId || ev.GuardianId == fact.ActorId))
                            throw new InvalidOperationException($"Community death for '{fact.ActorId}' cannot predate later lifecycle event '{ev.EventId}'.");
                    }
                }
                actorState[(fact.CommunityId, fact.ActorId!)] = "deceased";
                deceasedActors.Add(fact.ActorId!);
                foreach (var key in activePartner.Keys.Where(k => k.Community == fact.CommunityId).ToArray())
                {
                    int sep = key.Pair.IndexOf('\u001f');
                    if (key.Pair[..sep] == fact.ActorId || key.Pair[(sep + 1)..] == fact.ActorId)
                        activePartner[key] = false;
                }
                currentGuardian.Remove((fact.CommunityId, fact.ActorId!));
                foreach (var key in currentGuardian.Where(kv => kv.Key.Community == fact.CommunityId && kv.Value == fact.ActorId).Select(kv => kv.Key).ToArray())
                    currentGuardian.Remove(key);
                break;
            }

            case "setStage":
            case "setOccupation":
            {
                if (IsDeceasedInContext(fact.ActorId!, lifecycle))
                    throw new InvalidOperationException($"Cannot update {fact.Kind} for deceased actor '{fact.ActorId}'.");
                string? curStageState = actorState.GetValueOrDefault((fact.CommunityId, fact.ActorId!));
                if (curStageState == "departed" || (!restoring && HasLifecycleDepartedCommunity(lifecycle, fact.CommunityId, fact.ActorId!, fact.Tick)))
                    throw new InvalidOperationException($"Cannot update {fact.Kind} for departed actor '{fact.ActorId}'.");
                break;
            }

            case "parent":
            {
                if (HasPathTo(fact.CommunityId, fact.RelatedActorId!, fact.ActorId!))
                    throw new ArgumentException($"Parentage link from '{fact.RelatedActorId}' to '{fact.ActorId}' would introduce a cycle.");
                if (!parentEdges.TryGetValue((fact.CommunityId, fact.ActorId!), out var pList))
                    parentEdges[(fact.CommunityId, fact.ActorId!)] = pList = [];
                if (pList.Contains(fact.RelatedActorId!, StringComparer.Ordinal))
                    throw new InvalidOperationException($"Parentage link from '{fact.RelatedActorId}' to '{fact.ActorId}' is already active.");
                pList.Add(fact.RelatedActorId!);
                break;
            }

            case "partner":
            {
                string pair = CanonicalPair(fact.ActorId!, fact.RelatedActorId!);
                bool isActive = activePartner.GetValueOrDefault((fact.CommunityId, pair));
                if (fact.Outcome == "begin")
                {
                    if (IsDeceasedInContext(fact.ActorId!, lifecycle) || IsDeceasedInContext(fact.RelatedActorId!, lifecycle))
                        throw new InvalidOperationException("Deceased actors cannot begin a partnership.");
                    if (isActive)
                        throw new InvalidOperationException("Actors already have an active partnership.");
                    activePartner[(fact.CommunityId, pair)] = true;
                }
                else
                {
                    if (!isActive)
                        throw new InvalidOperationException("No active partnership exists to end.");
                    activePartner[(fact.CommunityId, pair)] = false;
                }
                break;
            }

            case "guardian":
            {
                string? curGuard = currentGuardian.GetValueOrDefault((fact.CommunityId, fact.ActorId!));
                if (fact.Outcome == "assign")
                {
                    if (IsDeceasedInContext(fact.ActorId!, lifecycle) || IsDeceasedInContext(fact.RelatedActorId!, lifecycle))
                        throw new InvalidOperationException("Deceased actors cannot be assigned guardian links.");
                    if (curGuard == fact.RelatedActorId)
                        throw new InvalidOperationException($"Actor '{fact.RelatedActorId}' is already the active guardian of '{fact.ActorId}'.");
                    currentGuardian[(fact.CommunityId, fact.ActorId!)] = fact.RelatedActorId!;
                }
                else
                {
                    if (curGuard != fact.RelatedActorId)
                        throw new InvalidOperationException($"Actor '{fact.RelatedActorId}' is not the active guardian of '{fact.ActorId}'.");
                    currentGuardian.Remove((fact.CommunityId, fact.ActorId!));
                }
                break;
            }
        }

        if (rebuiltForRetract is { } rebuilt)
        {
            retractedTargets.Add(fact.RetractsEventId!);
            retractTickByTarget[fact.RetractsEventId!] = fact.Tick;
            ApplyRebuiltRelationState(fact.CommunityId, rebuilt);
        }

        byId.Add(fact.EventId, fact);
        ordered.Add(fact);
        lastTickByCommunity[fact.CommunityId] = fact.Tick;
        if (fact.Tick > LastTick) LastTick = fact.Tick;
        return true;
    }

    private sealed record RebuiltRelationState(
        Dictionary<string, List<string>> Parents,
        Dictionary<string, bool> Partners,
        Dictionary<string, string> Guardians);

    private static bool TempHasPathTo(Dictionary<string, List<string>> parentsByChild, string startNode, string goalNode)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        stack.Push(startNode);
        while (stack.Count > 0)
        {
            string cur = stack.Pop();
            if (cur == goalNode) return true;
            if (!visited.Add(cur)) continue;
            if (parentsByChild.TryGetValue(cur, out var ps))
                foreach (string p in ps)
                    stack.Push(p);
        }
        return false;
    }

    private RebuiltRelationState ValidateAndRebuildForRetraction(string communityId, string retractEventId)
    {
        var tempParents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var tempPartners = new Dictionary<string, bool>(StringComparer.Ordinal);
        var tempGuardians = new Dictionary<string, string>(StringComparer.Ordinal);
        var tempDead = new HashSet<string>(StringComparer.Ordinal);

        void Fail() => throw new InvalidOperationException(
            $"Cannot retract '{retractEventId}' while dependent relation events remain active.");

        foreach (var f in ordered)
        {
            if (f.CommunityId != communityId || f.EventId == retractEventId || retractedTargets.Contains(f.EventId))
                continue;
            switch (f.Kind)
            {
                case "parent":
                {
                    if (TempHasPathTo(tempParents, f.RelatedActorId!, f.ActorId!)) Fail();
                    if (!tempParents.TryGetValue(f.ActorId!, out var pList))
                        tempParents[f.ActorId!] = pList = [];
                    if (pList.Contains(f.RelatedActorId!, StringComparer.Ordinal)) Fail();
                    pList.Add(f.RelatedActorId!);
                    break;
                }
                case "partner":
                {
                    string pair = CanonicalPair(f.ActorId!, f.RelatedActorId!);
                    if (f.Outcome == "begin")
                    {
                        if (tempDead.Contains(f.ActorId!) || tempDead.Contains(f.RelatedActorId!) ||
                            tempPartners.GetValueOrDefault(pair)) Fail();
                        tempPartners[pair] = true;
                    }
                    else
                    {
                        if (!tempPartners.GetValueOrDefault(pair)) Fail();
                        tempPartners[pair] = false;
                    }
                    break;
                }
                case "guardian":
                    if (f.Outcome == "assign")
                    {
                        if (tempDead.Contains(f.ActorId!) || tempDead.Contains(f.RelatedActorId!) ||
                            tempGuardians.GetValueOrDefault(f.ActorId!) == f.RelatedActorId) Fail();
                        tempGuardians[f.ActorId!] = f.RelatedActorId!;
                    }
                    else
                    {
                        if (tempGuardians.GetValueOrDefault(f.ActorId!) != f.RelatedActorId) Fail();
                        tempGuardians.Remove(f.ActorId!);
                    }
                    break;
                case "death":
                    tempDead.Add(f.ActorId!);
                    foreach (string pairKey in tempPartners.Keys.ToArray())
                    {
                        int sep = pairKey.IndexOf('\u001f');
                        if (pairKey[..sep] == f.ActorId || pairKey[(sep + 1)..] == f.ActorId)
                            tempPartners[pairKey] = false;
                    }
                    tempGuardians.Remove(f.ActorId!);
                    foreach (string depKey in tempGuardians.Where(kv => kv.Value == f.ActorId).Select(kv => kv.Key).ToArray())
                        tempGuardians.Remove(depKey);
                    break;
            }
        }
        return new(tempParents, tempPartners, tempGuardians);
    }

    private void ApplyRebuiltRelationState(string communityId, RebuiltRelationState rebuilt)
    {
        foreach (var key in parentEdges.Keys.Where(k => k.Community == communityId).ToArray())
            parentEdges.Remove(key);
        foreach (var (child, parents) in rebuilt.Parents)
            parentEdges[(communityId, child)] = parents;

        foreach (var key in activePartner.Keys.Where(k => k.Community == communityId).ToArray())
            activePartner.Remove(key);
        foreach (var (pair, active) in rebuilt.Partners)
            activePartner[(communityId, pair)] = active;

        foreach (var key in currentGuardian.Keys.Where(k => k.Community == communityId).ToArray())
            currentGuardian.Remove(key);
        foreach (var (child, guard) in rebuilt.Guardians)
            currentGuardian[(communityId, child)] = guard;
    }

    private static int NormalizeLimit(int limit)
    {
        if (limit < 1 || limit > MaxLimit)
            throw new ArgumentException($"Limit must be between 1 and {MaxLimit}.", nameof(limit));
        return limit;
    }

    private static string EncodeCursor(CursorToken token)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(token, EngineSession.Json);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static CursorToken DecodeCursor(
        string cursor,
        string view,
        string world,
        string communityId,
        string audience,
        string? viewerId,
        long asOfTick,
        long? sinceTick,
        string? kind,
        string? actorId,
        int? minSalience)
    {
        if (string.IsNullOrWhiteSpace(cursor))
            throw new ArgumentException("Continuation cursor cannot be blank.", nameof(cursor));
        try
        {
            string b64 = cursor.Replace('-', '+').Replace('_', '/');
            int mod = b64.Length % 4;
            if (mod == 2) b64 += "==";
            else if (mod == 3) b64 += "=";
            else if (mod == 1) throw new ArgumentException("Malformed continuation cursor.");
            byte[] bytes = Convert.FromBase64String(b64);
            var decoded = JsonSerializer.Deserialize<CursorToken>(bytes, EngineSession.Json)
                ?? throw new ArgumentException("Malformed continuation cursor.");
            if (decoded.V != CurrentContractVersion ||
                decoded.View != view ||
                decoded.World != world ||
                decoded.CommunityId != communityId ||
                decoded.Audience != audience ||
                decoded.ViewerId != viewerId ||
                decoded.AsOfTick != asOfTick ||
                decoded.SinceTick != sinceTick ||
                decoded.Kind != kind ||
                decoded.ActorId != actorId ||
                decoded.MinSalience != minSalience)
                throw new ArgumentException("Continuation cursor does not match the query scope.");
            return decoded;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new ArgumentException("Malformed continuation cursor.", nameof(cursor), ex);
        }
    }

    private bool IsRetractedAt(string eventId, long asOfTick) =>
        retractTickByTarget.TryGetValue(eventId, out long rTick) && rTick <= asOfTick;

    private bool? AccessOverrideAt(string communityId, string viewerId, long cutoffTick)
    {
        bool? latest = null;
        long latestTick = -1;
        int latestSeq = -1;
        for (int i = 0; i < ordered.Count; i++)
        {
            var f = ordered[i];
            if (f.Kind != "setAccess" || f.CommunityId != communityId || f.ActorId != viewerId || f.Tick > cutoffTick)
                continue;
            if (f.Tick > latestTick || (f.Tick == latestTick && i > latestSeq))
            {
                latestTick = f.Tick;
                latestSeq = i;
                latest = f.Authorized;
            }
        }
        return latest;
    }

    private static bool LifecycleTransitionChangesCommunity(
        LifecycleEvent ev, string? prev, string? next, string communityId) =>
        ev.Kind == "migrate" ||
        (prev == communityId && next != communityId) ||
        (ev.HomeSite != null && ev.HomeSite != communityId && ev.Kind is not ("seed" or "birth"));

    private bool IsCommunityMemberAt(string communityId, string actorId, long cutoffTick, LifecycleBook? lifecycle)
    {
        var timeline = new List<(long Tick, int Layer, int Seq, bool IsLc, string Kind, string? HomeSite, string? PrevSite, string? NextSite)>();
        var lastEntryLayerByTick = new Dictionary<long, int>();

        if (lifecycle != null)
        {
            var lcEvents = lifecycle.EventsSnapshot();
            string? lcSite = null;
            long curLayerTick = -1;
            int baseLayer = 0;

            for (int i = 0; i < lcEvents.Length; i++)
            {
                var ev = lcEvents[i];
                if (ev.Tick > cutoffTick) break;
                if (ev.ActorId != actorId) continue;

                string? prev = lcSite;
                string? next = ev.HomeSite ?? prev;
                lcSite = next;

                if (ev.Tick != curLayerTick)
                {
                    curLayerTick = ev.Tick;
                    baseLayer = 0;
                }

                bool relocOut = LifecycleTransitionChangesCommunity(ev, prev, next, communityId);
                bool seedOrBirthReloc = ev.HomeSite != null && ev.HomeSite != communityId && ev.Kind is "seed" or "birth";
                bool touchesComm = prev == communityId || next == communityId || relocOut || seedOrBirthReloc || ev.Kind == "death";

                int layer;
                if (ev.Kind == "death")
                {
                    layer = int.MaxValue - 1;
                }
                else if (relocOut)
                {
                    layer = baseLayer + 2;
                    baseLayer += 3;
                }
                else
                {
                    layer = baseLayer;
                    if (next == communityId)
                        lastEntryLayerByTick[ev.Tick] = layer;
                }

                if (touchesComm)
                    timeline.Add((ev.Tick, layer, i, true, ev.Kind, ev.HomeSite, prev, next));
            }
        }

        for (int i = 0; i < ordered.Count; i++)
        {
            var f = ordered[i];
            if (f.CommunityId != communityId || f.Tick > cutoffTick || f.ActorId != actorId)
                continue;
            if (f.Kind is not ("joinCommunity" or "leaveCommunity" or "death") || IsRetractedAt(f.EventId, cutoffTick))
                continue;
            int layer = f.Kind == "death"
                ? int.MaxValue - 2
                : lastEntryLayerByTick.GetValueOrDefault(f.Tick, 0) + 1;
            timeline.Add((f.Tick, layer, i, false, f.Kind, null, null, null));
        }

        timeline.Sort(static (a, b) =>
        {
            int cmp = a.Tick.CompareTo(b.Tick);
            if (cmp != 0) return cmp;
            cmp = a.Layer.CompareTo(b.Layer);
            return cmp != 0 ? cmp : a.Seq.CompareTo(b.Seq);
        });

        string state = "none";
        foreach (var item in timeline)
        {
            if (state == "deceased") break;
            if (!item.IsLc)
            {
                state = item.Kind switch
                {
                    "joinCommunity" => "active",
                    "leaveCommunity" => "departed",
                    "death" => "deceased",
                    _ => state
                };
            }
            else
            {
                bool inTarget = item.NextSite == communityId;
                switch (item.Kind)
                {
                    case "seed":
                    case "birth":
                        if (inTarget) state = "active";
                        else if (state == "active" && item.HomeSite != null) state = "departed";
                        break;
                    case "arrive":
                        if (inTarget) state = "active";
                        else if (state == "active" && item.HomeSite != null) state = "departed";
                        break;
                    case "stage":
                    case "assignGuardian":
                    case "handoffCare":
                        if (item.PrevSite != item.NextSite)
                        {
                            if (inTarget) state = "active";
                            else if (state == "active") state = "departed";
                        }
                        else if (state == "active" && !inTarget && item.HomeSite != null)
                        {
                            state = "departed";
                        }
                        break;
                    case "migrate":
                        if (state == "active") state = "departed";
                        break;
                    case "death":
                        if (state == "active") state = "deceased";
                        break;
                }
            }
        }
        return state == "active";
    }

    private long? EarliestJoinTick(string communityId, string actorId, long cutoffTick)
    {
        long? earliest = null;
        foreach (var f in ordered)
        {
            if (f.CommunityId != communityId || f.ActorId != actorId || f.Tick > cutoffTick) continue;
            if (f.Kind == "joinCommunity" && !IsRetractedAt(f.EventId, cutoffTick))
            {
                if (earliest == null || f.Tick < earliest.Value)
                    earliest = f.Tick;
            }
        }
        return earliest;
    }

    private static void ApplyLifecycleStep(LifecycleEvent ev, ref string lcStatus, ref string? lcSite)
    {
        switch (ev.Kind)
        {
            case "seed":
            case "birth":
                lcStatus = "active";
                lcSite = ev.HomeSite;
                break;
            case "arrive":
                lcStatus = "active";
                if (ev.HomeSite != null) lcSite = ev.HomeSite;
                break;
            case "stage":
            case "assignGuardian":
            case "handoffCare":
                if (ev.HomeSite != null) lcSite = ev.HomeSite;
                break;
            case "migrate":
                lcStatus = "migrated";
                if (ev.HomeSite != null) lcSite = ev.HomeSite;
                break;
            case "death":
                lcStatus = "deceased";
                if (ev.HomeSite != null) lcSite = ev.HomeSite;
                break;
        }
    }

    private (string Status, string? Site, bool EverAtCommunity) LifecycleStateAt(
        LifecycleBook? lifecycle, string communityId, string actorId, long cutoffTick)
    {
        if (lifecycle == null) return ("none", null, false);
        long? earliestJoinTick = EarliestJoinTick(communityId, actorId, cutoffTick);
        var lcEvents = lifecycle.EventsSnapshot();
        string? lcSite = null;
        string lcStatus = "none";
        bool everAt = false;
        foreach (var ev in lcEvents)
        {
            if (ev.Tick > cutoffTick) break;
            if (ev.ActorId != actorId) continue;
            ApplyLifecycleStep(ev, ref lcStatus, ref lcSite);
            if (lcSite == communityId ||
                (earliestJoinTick is long jt &&
                 (ev.Kind == "migrate" || (ev.HomeSite != null && ev.HomeSite != communityId)) &&
                 (ev.Kind is "seed" or "birth" ? ev.Tick > jt : ev.Tick >= jt)))
                everAt = true;
        }
        return (lcStatus, lcSite, everAt);
    }

    private bool IsLifecycleActiveAt(LifecycleBook? lifecycle, string communityId, string actorId, long cutoffTick)
    {
        var (status, site, _) = LifecycleStateAt(lifecycle, communityId, actorId, cutoffTick);
        return status == "active" && site == communityId;
    }

    private bool HasLifecycleDepartedCommunity(LifecycleBook? lifecycle, string communityId, string actorId, long cutoffTick)
    {
        var (status, site, everAt) = LifecycleStateAt(lifecycle, communityId, actorId, cutoffTick);
        return status == "migrated" || (everAt && !(status == "active" && site == communityId));
    }

    private bool CanCommunityFactOccurWithLifecycleOnTick(
        LifecycleBook? lifecycle, string communityId, string actorId, long tick)
    {
        if (lifecycle == null) return true;
        long? earliestJoinTick = EarliestJoinTick(communityId, actorId, tick);
        var lcEvents = lifecycle.EventsSnapshot();
        string? lcSite = null;
        string lcStatus = "none";
        bool everAt = false;
        bool okOnTick = false;

        bool IsOk() =>
            lcStatus is not ("migrated" or "deceased") &&
            !(everAt && !(lcStatus == "active" && lcSite == communityId));

        foreach (var ev in lcEvents)
        {
            if (ev.Tick > tick) break;
            if (ev.ActorId != actorId) continue;
            if (ev.Tick == tick && IsOk())
                okOnTick = true;
            ApplyLifecycleStep(ev, ref lcStatus, ref lcSite);
            if (lcSite == communityId ||
                (earliestJoinTick is long jt &&
                 (ev.Kind == "migrate" || (ev.HomeSite != null && ev.HomeSite != communityId)) &&
                 (ev.Kind is "seed" or "birth" ? ev.Tick > jt : ev.Tick >= jt)))
                everAt = true;
            if (ev.Tick == tick && IsOk())
                okOnTick = true;
        }
        if (IsOk()) okOnTick = true;
        return okOnTick;
    }

    private static bool WasLifecycleActiveOnTick(
        LifecycleBook? lifecycle, string communityId, string actorId, long tick)
    {
        if (lifecycle == null) return false;
        var lcEvents = lifecycle.EventsSnapshot();
        string? lcSite = null;
        string lcStatus = "none";
        bool activeOnTick = false;

        foreach (var ev in lcEvents)
        {
            if (ev.Tick > tick) break;
            if (ev.ActorId != actorId) continue;
            if (ev.Tick == tick && lcStatus == "active" && lcSite == communityId)
                activeOnTick = true;
            ApplyLifecycleStep(ev, ref lcStatus, ref lcSite);
            if (ev.Tick == tick && lcStatus == "active" && lcSite == communityId)
                activeOnTick = true;
        }
        if (lcStatus == "active" && lcSite == communityId)
            activeOnTick = true;
        return activeOnTick;
    }

    private bool CheckAudienceAndAuthorization(
        string sessionWorld,
        string queryWorld,
        string communityId,
        string audience,
        string? viewerId,
        long currentTick,
        LifecycleBook? lifecycle,
        out string? deniedReason)
    {
        ModuleCatalog.CheckId(queryWorld, "world");
        ModuleCatalog.CheckId(communityId, "communityId");
        if (queryWorld != sessionWorld)
            throw new ArgumentException($"Requested world '{queryWorld}' does not match session world '{sessionWorld}'.", "world");
        if (audience is not ("authorized" or "public" or "world"))
            throw new ArgumentException("Select audience 'authorized', 'public', or 'world'.", "audience");

        deniedReason = null;
        if (audience == "world")
        {
            if (viewerId != null)
                throw new ArgumentException("Audience 'world' cannot specify viewerId.", "viewerId");
            return true;
        }
        if (viewerId != null) ModuleCatalog.CheckId(viewerId, "viewerId");

        if (audience == "public")
        {
            if (viewerId != null && AccessOverrideAt(communityId, viewerId, currentTick) == false)
            {
                deniedReason = "unauthorized_viewer";
                return false;
            }
            return true;
        }

        if (viewerId == null)
            throw new ArgumentException("Audience 'authorized' requires viewerId.", "viewerId");

        bool? curAccess = AccessOverrideAt(communityId, viewerId, currentTick);
        if (curAccess == false)
        {
            deniedReason = "unauthorized_viewer";
            return false;
        }
        if (curAccess != true && !IsCommunityMemberAt(communityId, viewerId, currentTick, lifecycle))
        {
            deniedReason = "unauthorized_viewer";
            return false;
        }
        return true;
    }

    private string? ResolveVisibilityBasis(
        string audience,
        string? viewerId,
        string visibility,
        string[] witnesses,
        string[] evidenceIds,
        long asOfTick,
        KnownThrough? through)
    {
        if (audience == "world") return "world";
        if (visibility == "public") return "public";
        if (audience == "public" || viewerId == null) return null;
        if (Array.BinarySearch(witnesses, viewerId, StringComparer.Ordinal) >= 0)
            return "witnessed";
        if (through != null)
        {
            bool anyHearsay = false;
            foreach (string evId in evidenceIds)
            {
                string? basis = through.Evidence(viewerId, evId, asOfTick);
                if (basis == "witnessed") return "witnessed";
                if (basis == "hearsay") anyHearsay = true;
            }
            if (anyHearsay) return "hearsay";
        }
        return null;
    }

    private string[] VisibleEvidenceIds(
        string communityId,
        string audience,
        string? viewerId,
        string[] evidenceIds,
        long asOfTick,
        KnownThrough? through,
        Func<string, bool>? isProtectedEvidence,
        Func<string, string, long, bool>? canViewerSeeProtectedEvidence = null)
    {
        if (evidenceIds.Length == 0 || audience == "world")
            return [.. evidenceIds];
        List<string> visible = [];
        foreach (string evId in evidenceIds)
        {
            if (isProtectedEvidence?.Invoke(evId) == true)
            {
                bool viewerSaw = audience == "authorized" && viewerId != null &&
                    (through?.Evidence(viewerId, evId, asOfTick) != null ||
                     (byId.TryGetValue(evId, out var refFact) && refFact.CommunityId == communityId &&
                      refFact.Tick <= asOfTick && !IsRetractedAt(refFact.EventId, asOfTick) &&
                      Array.BinarySearch(refFact.Witnesses!, viewerId, StringComparer.Ordinal) >= 0) ||
                     canViewerSeeProtectedEvidence?.Invoke(evId, viewerId, asOfTick) == true);
                if (viewerSaw)
                    visible.Add(evId);
                continue;
            }
            visible.Add(evId);
        }
        return visible.ToArray();
    }

    private string? ActorDisplayName(string actorId, ActorIdentities? identities) =>
        identities?.DisplayNameOf(actorId);

    private static string DefaultSummary(CommunityFact f) => f.Kind switch
    {
        "joinCommunity" => $"{f.ActorId} joined {f.CommunityId} ({f.Outcome}).",
        "leaveCommunity" => $"{f.ActorId} left {f.CommunityId} ({f.Outcome}).",
        "death" => $"{f.ActorId} died (confirmed).",
        "setStage" => $"{f.ActorId} reached stage {f.Stage}.",
        "setOccupation" => $"{f.ActorId} began work as {f.Occupation}.",
        "constructionComplete" => $"Completed structure {f.TargetId}.",
        "accomplishment" => $"{f.ActorId} achieved {f.TargetId ?? "milestone"}.",
        "workOutcome" => $"{f.ActorId ?? "Worker"} work {f.Outcome}{(f.TargetId != null ? " on " + f.TargetId : "")}.",
        "defenseOutcome" => $"Defense {f.Outcome}{(f.TargetId != null ? " at " + f.TargetId : "")}.",
        "parent" => $"{f.RelatedActorId} recorded as {f.RelationKind} parent of {f.ActorId}.",
        "partner" => $"Partnership {f.Outcome} between {f.ActorId} and {f.RelatedActorId}.",
        "guardian" => $"Guardian {f.Outcome} for {f.ActorId}: {f.RelatedActorId}.",
        _ => f.Outcome != null ? $"Event {f.Outcome}." : "Community event."
    };

    private static int CompareHistoryItems(CommunityHistoryItem a, CommunityHistoryItem b)
    {
        int cmp = a.Tick.CompareTo(b.Tick);
        if (cmp != 0) return cmp;
        cmp = string.CompareOrdinal(a.EventId, b.EventId);
        if (cmp != 0) return cmp;
        return string.CompareOrdinal(a.Source, b.Source);
    }

    private static bool AfterHistoryCursor(CommunityHistoryItem item, CursorToken cursor)
    {
        int cmp = item.Tick.CompareTo(cursor.LastTick);
        if (cmp != 0) return cmp > 0;
        cmp = string.CompareOrdinal(item.EventId, cursor.LastId);
        if (cmp != 0) return cmp > 0;
        return string.CompareOrdinal(item.Source, cursor.LastSource) > 0;
    }

    public CommunityHistoryView QueryHistory(
        CommunityHistoryQuery query,
        string sessionWorld,
        long currentTick,
        ChronicleBook? chronicle,
        LifecycleBook? lifecycle,
        HouseholdEvent[]? householdEvents,
        KnownThrough? through,
        Func<string, bool>? isProtectedEvidence = null,
        Func<string, string, long, bool>? canViewerSeeProtectedEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        long asOf = query.AsOfTick ?? currentTick;
        if (asOf < 0) throw new ArgumentException("asOfTick must be nonnegative.", nameof(query));
        int limit = NormalizeLimit(query.Limit);
        if (query.SinceTick is < 0) throw new ArgumentException("sinceTick must be nonnegative.", nameof(query));
        if (query.Kind != null) ModuleCatalog.CheckId(query.Kind, "kind");
        if (query.ActorId != null) ModuleCatalog.CheckId(query.ActorId, "actorId");
        if (query.MinSalience is < 1 or > 100) throw new ArgumentException("minSalience must be between 1 and 100.", nameof(query));

        if (!CheckAudienceAndAuthorization(sessionWorld, query.World, query.CommunityId, query.Audience,
            query.ViewerId, currentTick, lifecycle, out string? deniedReason))
        {
            return new(CurrentContractVersion, query.World, query.CommunityId, query.Audience, asOf,
                false, 0, [], null, deniedReason);
        }

        CursorToken? decoded = query.Cursor == null ? null : DecodeCursor(
            query.Cursor, "history", query.World, query.CommunityId, query.Audience, query.ViewerId,
            asOf, query.SinceTick, query.Kind, query.ActorId, query.MinSalience);

        List<CommunityHistoryItem> items = [];
        HashSet<string> seenIds = new(StringComparer.Ordinal);

        // 1. Committed host facts in this community.
        foreach (var f in ordered)
        {
            if (f.CommunityId != query.CommunityId || f.Tick > asOf || f.Kind is "setAccess" or "retract")
                continue;
            if (IsRetractedAt(f.EventId, asOf))
                continue;
            string[] actors = new[] { f.ActorId, f.RelatedActorId }
                .Where(a => a != null).Select(a => a!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            string? basis = ResolveVisibilityBasis(query.Audience, query.ViewerId, f.Visibility, f.Witnesses!, f.EvidenceIds!, asOf, through);
            if (basis == null) continue;
            seenIds.Add(f.EventId);
            if (query.SinceTick != null && f.Tick < query.SinceTick.Value) continue;
            if (query.Kind != null && f.Kind != query.Kind) continue;
            if (query.ActorId != null && !actors.Contains(query.ActorId, StringComparer.Ordinal)) continue;
            if (query.MinSalience != null && f.Salience < query.MinSalience.Value) continue;
            items.Add(new(
                f.EventId, f.Tick, "community", f.Kind, f.Salience,
                f.Summary ?? DefaultSummary(f), f.Visibility, basis, actors,
                VisibleEvidenceIds(query.CommunityId, query.Audience, query.ViewerId, f.EvidenceIds!, asOf, through, isProtectedEvidence, canViewerSeeProtectedEvidence),
                f.TargetId, f.Outcome));
        }

        // 2. Causal Chronicle entries scoped to this community.
        if (chronicle != null)
        {
            foreach (var entry in chronicle.EntriesSnapshot())
            {
                if (entry.Site != query.CommunityId || entry.Tick > asOf) continue;
                if (!seenIds.Add(entry.EntryId)) continue;
                string? basis = query.Audience == "world"
                    ? "world"
                    : entry.Visibility == "public"
                        ? "public"
                        : query.Audience == "authorized" && query.ViewerId != null
                            ? ResolveVisibilityBasis(query.Audience, query.ViewerId, "witnessed", entry.Witnesses!,
                                entry.EvidenceIds!.Append(entry.EntryId).ToArray(), asOf, through)
                            : null;
                if (basis == null) continue;
                if (query.SinceTick != null && entry.Tick < query.SinceTick.Value) continue;
                if (query.Kind != null && entry.Kind != query.Kind) continue;
                if (query.ActorId != null && Array.BinarySearch(entry.Actors!, query.ActorId, StringComparer.Ordinal) < 0) continue;
                if (query.MinSalience != null && entry.Salience < query.MinSalience.Value) continue;
                items.Add(new(
                    entry.EntryId, entry.Tick, "chronicle", entry.Kind, entry.Salience,
                    entry.Summary, entry.Visibility, basis, [.. entry.Actors!],
                    VisibleEvidenceIds(query.CommunityId, query.Audience, query.ViewerId, entry.EvidenceIds!, asOf, through, isProtectedEvidence, canViewerSeeProtectedEvidence)));
            }
        }

        // 3. Lifecycle events scoped to this community (deduplicated).
        if (lifecycle != null)
        {
            var actorSite = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var ev in lifecycle.EventsSnapshot())
            {
                if (ev.Tick > asOf) break;
                string? prevSite = actorSite.GetValueOrDefault(ev.ActorId);
                string? nextSite = ev.HomeSite ?? prevSite;
                if (ev.Kind is "seed" or "birth" or "arrive" or "stage" or "assignGuardian" or "handoffCare" or "migrate" or "death")
                    actorSite[ev.ActorId] = nextSite;
                if (prevSite != query.CommunityId && nextSite != query.CommunityId) continue;
                if (!seenIds.Add(ev.EventId)) continue;
                string basis = query.Audience == "world" ? "world" : "public";
                string[] actors = new[] { ev.ActorId, ev.GuardianId }
                    .Where(a => a != null).Select(a => a!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                string histKind = "lifecycle." + ev.Kind;
                if (query.SinceTick != null && ev.Tick < query.SinceTick.Value) continue;
                if (query.Kind != null && histKind != query.Kind && ev.Kind != query.Kind) continue;
                if (query.ActorId != null && !actors.Contains(query.ActorId, StringComparer.Ordinal)) continue;
                if (query.MinSalience != null && 60 < query.MinSalience.Value) continue;
                string summary = ev.Reason ?? $"Lifecycle {ev.Kind} for {ev.ActorId}.";
                items.Add(new(ev.EventId, ev.Tick, "lifecycle", histKind, 60, summary, "public", basis, actors, [], null, ev.Stage ?? ev.Kind));
            }
        }

        // 4. Household events scoped to this community (History only; never used in Families).
        if (householdEvents != null)
        {
            var hhSite = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var ev in householdEvents)
            {
                if (ev.Tick > asOf) break;
                string? prevSite = hhSite.GetValueOrDefault(ev.HouseholdId);
                string? nextSite = ev.Kind is "form" or "relocate" ? ev.Site ?? prevSite : prevSite;
                if (nextSite != null) hhSite[ev.HouseholdId] = nextSite;
                if (prevSite != query.CommunityId && nextSite != query.CommunityId) continue;
                if (!seenIds.Add(ev.EventId)) continue;
                string basis = query.Audience == "world" ? "world" : "public";
                string[] actors = new[] { ev.ActorId, ev.DependentId, ev.CaregiverId }
                    .Where(a => a != null).Select(a => a!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                string histKind = "household." + ev.Kind;
                if (query.SinceTick != null && ev.Tick < query.SinceTick.Value) continue;
                if (query.Kind != null && histKind != query.Kind && ev.Kind != query.Kind) continue;
                if (query.ActorId != null && !actors.Contains(query.ActorId, StringComparer.Ordinal)) continue;
                if (query.MinSalience != null && 40 < query.MinSalience.Value) continue;
                items.Add(new(ev.EventId, ev.Tick, "household", histKind, 40,
                    $"Household {ev.HouseholdId} {ev.Kind}.", "public", basis, actors, [], ev.HouseholdId, ev.Kind));
            }
        }

        items.Sort(CompareHistoryItems);
        int total = items.Count;
        IEnumerable<CommunityHistoryItem> filtered = decoded == null
            ? items
            : items.Where(i => AfterHistoryCursor(i, decoded));
        var page = filtered.Take(limit + 1).ToArray();
        bool hasMore = page.Length > limit;
        if (hasMore) page = page[..limit];
        string? nextCursor = hasMore && page.Length > 0
            ? EncodeCursor(new(CurrentContractVersion, "history", query.World, query.CommunityId, query.Audience,
                asOf, page[^1].Tick, page[^1].EventId, page[^1].Source,
                query.ViewerId, query.SinceTick, query.Kind, query.ActorId, query.MinSalience))
            : null;
        return new(CurrentContractVersion, query.World, query.CommunityId, query.Audience, asOf,
            true, total, page, nextCursor, null);
    }

    private sealed class ActorStatusInfo
    {
        internal string Status = "unknown";
        internal string Stage = "unknown";
        internal long? DeathTick;
        internal string? DeathEventId;
        internal string? DeathSummary;
        internal string LastStageBeforeDeath = "unknown";
        internal string? LastOccupation;
    }

    private readonly record struct TimelineItem(
        long Tick,
        int Layer,
        int SeqIndex,
        CommunityFact? Fact,
        LifecycleEvent? Lc,
        string? PrevSite,
        string? NextSite);

    private List<TimelineItem> CollectCommunityTimeline(
        string communityId,
        string audience,
        string? viewerId,
        long asOfTick,
        LifecycleBook? lifecycle,
        KnownThrough? through,
        Func<CommunityFact, bool> factFilter,
        Func<LifecycleEvent, bool> lcFilter)
    {
        var timeline = new List<TimelineItem>();
        var lastActorEntryLayer = new Dictionary<(string ActorId, long Tick), int>();
        var commJoinedActors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in ordered)
        {
            if (f.CommunityId == communityId && f.Tick <= asOfTick && f.ActorId != null &&
                f.Kind == "joinCommunity" && !IsRetractedAt(f.EventId, asOfTick) &&
                ResolveVisibilityBasis(audience, viewerId, f.Visibility, f.Witnesses!, f.EvidenceIds!, asOfTick, through) != null)
                commJoinedActors.Add(f.ActorId);
        }
        if (lifecycle != null)
        {
            var lcEvents = lifecycle.EventsSnapshot();
            var lcSite = new Dictionary<string, string?>(StringComparer.Ordinal);
            var actorLayerState = new Dictionary<string, (long Tick, int BaseLayer)>(StringComparer.Ordinal);
            for (int i = 0; i < lcEvents.Length; i++)
            {
                var ev = lcEvents[i];
                if (ev.Tick > asOfTick) break;
                string? prev = lcSite.GetValueOrDefault(ev.ActorId);
                string? next = ev.HomeSite ?? prev;
                lcSite[ev.ActorId] = next;
                bool relocOut = LifecycleTransitionChangesCommunity(ev, prev, next, communityId);
                bool seedOrBirthReloc = ev.HomeSite != null && ev.HomeSite != communityId && ev.Kind is "seed" or "birth";
                if (prev != communityId && next != communityId &&
                    !(commJoinedActors.Contains(ev.ActorId) && (relocOut || seedOrBirthReloc || ev.Kind == "death")))
                    continue;

                int baseLayer = actorLayerState.TryGetValue(ev.ActorId, out var curState) && curState.Tick == ev.Tick
                    ? curState.BaseLayer
                    : 0;
                int layer;
                if (ev.Kind == "death")
                {
                    layer = int.MaxValue - 1;
                }
                else if (relocOut)
                {
                    layer = baseLayer + 2;
                    actorLayerState[ev.ActorId] = (ev.Tick, baseLayer + 3);
                }
                else
                {
                    layer = baseLayer;
                    actorLayerState[ev.ActorId] = (ev.Tick, baseLayer);
                    if (next == communityId)
                        lastActorEntryLayer[(ev.ActorId, ev.Tick)] = layer;
                }
                if (lcFilter(ev))
                    timeline.Add(new(ev.Tick, layer, i, null, ev, prev, next));
            }
        }
        for (int i = 0; i < ordered.Count; i++)
        {
            var f = ordered[i];
            if (f.CommunityId == communityId && f.Tick <= asOfTick && factFilter(f) && !IsRetractedAt(f.EventId, asOfTick))
            {
                int layer;
                if (f.Kind == "death")
                {
                    layer = int.MaxValue - 2;
                }
                else if (f.Kind is "parent" or "partner")
                {
                    layer = 1;
                }
                else
                {
                    int baseLayer = f.ActorId != null
                        ? lastActorEntryLayer.GetValueOrDefault((f.ActorId, f.Tick), 0)
                        : 0;
                    layer = baseLayer + 1;
                }
                timeline.Add(new(f.Tick, layer, i, f, null, null, null));
            }
        }
        timeline.Sort(static (a, b) =>
        {
            int cmp = a.Tick.CompareTo(b.Tick);
            if (cmp != 0) return cmp;
            cmp = a.Layer.CompareTo(b.Layer);
            return cmp != 0 ? cmp : a.SeqIndex.CompareTo(b.SeqIndex);
        });
        return timeline;
    }

    private Dictionary<string, ActorStatusInfo> BuildActorStatuses(
        string communityId,
        string audience,
        string? viewerId,
        long asOfTick,
        LifecycleBook? lifecycle,
        KnownThrough? through)
    {
        var map = new Dictionary<string, ActorStatusInfo>(StringComparer.Ordinal);
        ActorStatusInfo Get(string id)
        {
            if (!map.TryGetValue(id, out var s)) map[id] = s = new();
            return s;
        }

        var timeline = CollectCommunityTimeline(
            communityId,
            audience,
            viewerId,
            asOfTick,
            lifecycle,
            through,
            static f => f.Kind is not ("setAccess" or "retract"),
            static _ => true);

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in timeline)
        {
            string eventId = entry.Fact?.EventId ?? entry.Lc!.EventId;
            if (entry.Fact is { } f)
            {
                if (ResolveVisibilityBasis(audience, viewerId, f.Visibility, f.Witnesses!, f.EvidenceIds!, asOfTick, through) == null)
                    continue;
                if (!seenIds.Add(eventId)) continue;
                if (f.ActorId != null)
                {
                    var st = Get(f.ActorId);
                    switch (f.Kind)
                    {
                        case "joinCommunity":
                            st.Status = "active";
                            if (f.Stage != null) { st.Stage = f.Stage; st.LastStageBeforeDeath = f.Stage; }
                            if (f.Occupation != null) st.LastOccupation = f.Occupation;
                            break;
                        case "leaveCommunity":
                            st.Status = "departed";
                            break;
                        case "death":
                            if (f.Stage != null) { st.Stage = f.Stage; st.LastStageBeforeDeath = f.Stage; }
                            else st.LastStageBeforeDeath = st.Stage;
                            if (f.Occupation != null) st.LastOccupation = f.Occupation;
                            st.Status = "deceased";
                            st.DeathTick = f.Tick;
                            st.DeathEventId = f.EventId;
                            st.DeathSummary = f.Summary ?? DefaultSummary(f);
                            break;
                        case "setStage":
                            st.Stage = f.Stage!;
                            st.LastStageBeforeDeath = f.Stage!;
                            break;
                        case "setOccupation":
                            st.LastOccupation = f.Occupation!;
                            break;
                    }
                }
                if (f.RelatedActorId != null)
                    _ = Get(f.RelatedActorId);
            }
            else if (entry.Lc is { } lc)
            {
                if (!seenIds.Add(eventId)) continue;
                bool inTarget = entry.NextSite == communityId;
                bool wasAtTarget = entry.PrevSite == communityId;
                if (!inTarget && !wasAtTarget && !map.ContainsKey(lc.ActorId))
                    continue;
                if (lc.Kind == "death")
                {
                    if (!map.TryGetValue(lc.ActorId, out var curSt))
                    {
                        if (!inTarget && !wasAtTarget) continue;
                        curSt = Get(lc.ActorId);
                    }
                    if (curSt.Status is "departed" or "unknown" && !inTarget && !wasAtTarget) continue;
                    if (curSt.Status == "departed") continue;
                    curSt.LastStageBeforeDeath = curSt.Stage;
                    curSt.Status = "deceased";
                    curSt.DeathTick ??= lc.Tick;
                    curSt.DeathEventId ??= lc.EventId;
                    curSt.DeathSummary ??= lc.Reason ?? $"{lc.ActorId} died (confirmed).";
                    continue;
                }
                var st = Get(lc.ActorId);
                switch (lc.Kind)
                {
                    case "seed":
                    case "birth":
                        if (inTarget)
                        {
                            st.Status = "active";
                            st.Stage = lc.Stage ?? (lc.Kind == "birth" ? "infant" : "adult");
                            st.LastStageBeforeDeath = st.Stage;
                        }
                        else if (st.Status == "active" && lc.HomeSite != null)
                        {
                            st.Status = "departed";
                        }
                        break;
                    case "arrive":
                        if (st.Status == "deceased") break;
                        st.Status = inTarget ? "active" : "departed";
                        if (inTarget && lc.Stage != null) { st.Stage = lc.Stage; st.LastStageBeforeDeath = lc.Stage; }
                        break;
                    case "stage":
                        if (st.Status == "deceased") break;
                        if (entry.PrevSite != entry.NextSite)
                            st.Status = inTarget ? "active" : "departed";
                        else if (!inTarget && st.Status == "active" && lc.HomeSite != null)
                            st.Status = "departed";
                        if (inTarget && lc.Stage != null) { st.Stage = lc.Stage; st.LastStageBeforeDeath = lc.Stage; }
                        break;
                    case "assignGuardian":
                    case "handoffCare":
                        if (st.Status == "deceased") break;
                        if (entry.PrevSite != entry.NextSite)
                            st.Status = inTarget ? "active" : "departed";
                        else if (!inTarget && st.Status == "active" && lc.HomeSite != null)
                            st.Status = "departed";
                        if (inTarget && lc.Stage != null) { st.Stage = lc.Stage; st.LastStageBeforeDeath = lc.Stage; }
                        if (lc.GuardianId != null && inTarget) _ = Get(lc.GuardianId);
                        break;
                    case "migrate":
                        if (st.Status == "deceased") break;
                        st.Status = "departed";
                        break;
                }
            }
        }
        return map;
    }

    private List<FamilyLinkView> BuildFamilyLinks(
        string communityId,
        string audience,
        string? viewerId,
        long asOfTick,
        LifecycleBook? lifecycle,
        ActorIdentities? identities,
        KnownThrough? through,
        Func<string, bool>? isProtectedEvidence,
        Func<string, string, long, bool>? canViewerSeeProtectedEvidence = null)
    {
        var events = CollectCommunityTimeline(
            communityId,
            audience,
            viewerId,
            asOfTick,
            lifecycle,
            through,
            static f => f.Kind is "joinCommunity" or "leaveCommunity" or "parent" or "partner" or "guardian" or "death",
            static ev => ev.Kind is "seed" or "birth" or "arrive" or "stage" or "assignGuardian" or "handoffCare" or "migrate" or "death");

        List<FamilyLinkView> result = [];
        var activePartners = new Dictionary<string, int>(StringComparer.Ordinal);
        var activeGuardians = new Dictionary<string, int>(StringComparer.Ordinal);
        var actorCommStatus = new Dictionary<string, string>(StringComparer.Ordinal);
        var seenEventIds = new HashSet<string>(StringComparer.Ordinal);

        void CloseLink(int idx, long tick)
        {
            var cur = result[idx];
            if (cur.Active)
                result[idx] = cur with { Active = false, EndedTick = tick };
        }

        void CloseAllForActor(string actorId, long tick)
        {
            foreach (var kv in activePartners.ToArray())
            {
                var l = result[kv.Value];
                if (l.ActorId == actorId || l.RelatedActorId == actorId)
                {
                    CloseLink(kv.Value, tick);
                    activePartners.Remove(kv.Key);
                }
            }
            if (activeGuardians.Remove(actorId, out int gIdx))
                CloseLink(gIdx, tick);
            foreach (var kv in activeGuardians.Where(kv => result[kv.Value].RelatedActorId == actorId).ToArray())
            {
                CloseLink(kv.Value, tick);
                activeGuardians.Remove(kv.Key);
            }
        }

        foreach (var item in events)
        {
            string eventId = item.Fact?.EventId ?? item.Lc!.EventId;
            if (item.Fact is { } f)
            {
                string? basis = ResolveVisibilityBasis(audience, viewerId, f.Visibility, f.Witnesses!, f.EvidenceIds!, asOfTick, through);
                if (basis == null) continue;
                if (!seenEventIds.Add(eventId)) continue;
                if (f.Kind == "joinCommunity")
                {
                    actorCommStatus[f.ActorId!] = "active";
                    continue;
                }
                if (f.Kind == "leaveCommunity")
                {
                    actorCommStatus[f.ActorId!] = "departed";
                    continue;
                }
                if (f.Kind == "death")
                {
                    actorCommStatus[f.ActorId!] = "deceased";
                    CloseAllForActor(f.ActorId!, f.Tick);
                    continue;
                }
                string? actorName = ActorDisplayName(f.ActorId!, identities);
                string? relName = ActorDisplayName(f.RelatedActorId!, identities);

                if (f.Kind == "parent")
                {
                    string kind = f.RelationKind == "adoptive" ? "adoptiveParent" : "parent";
                    result.Add(new(f.EventId, kind, f.ActorId!, f.RelatedActorId!, f.Tick, null, true,
                        f.Visibility, basis, VisibleEvidenceIds(communityId, audience, viewerId, f.EvidenceIds!, asOfTick, through, isProtectedEvidence, canViewerSeeProtectedEvidence),
                        actorName, relName));
                }
                else if (f.Kind == "partner")
                {
                    string pair = CanonicalPair(f.ActorId!, f.RelatedActorId!);
                    if (f.Outcome == "begin")
                    {
                        result.Add(new(f.EventId, "partner", f.ActorId!, f.RelatedActorId!, f.Tick, null, true,
                            f.Visibility, basis, VisibleEvidenceIds(communityId, audience, viewerId, f.EvidenceIds!, asOfTick, through, isProtectedEvidence, canViewerSeeProtectedEvidence),
                            actorName, relName));
                        activePartners[pair] = result.Count - 1;
                    }
                    else if (activePartners.Remove(pair, out int idx))
                    {
                        CloseLink(idx, f.Tick);
                    }
                }
                else if (f.Kind == "guardian")
                {
                    if (f.Outcome == "assign")
                    {
                        if (activeGuardians.Remove(f.ActorId!, out int prevIdx))
                            CloseLink(prevIdx, f.Tick);
                        result.Add(new(f.EventId, "guardian", f.ActorId!, f.RelatedActorId!, f.Tick, null, true,
                            f.Visibility, basis, VisibleEvidenceIds(communityId, audience, viewerId, f.EvidenceIds!, asOfTick, through, isProtectedEvidence, canViewerSeeProtectedEvidence),
                            actorName, relName));
                        activeGuardians[f.ActorId!] = result.Count - 1;
                    }
                    else if (activeGuardians.TryGetValue(f.ActorId!, out int idx) && result[idx].RelatedActorId == f.RelatedActorId)
                    {
                        activeGuardians.Remove(f.ActorId!);
                        CloseLink(idx, f.Tick);
                    }
                }
            }
            else if (item.Lc is { } lc)
            {
                if (!seenEventIds.Add(eventId)) continue;
                bool inTarget = item.NextSite == communityId;
                bool wasAtTarget = item.PrevSite == communityId;
                if (lc.Kind is "death")
                {
                    string curCommStatus = actorCommStatus.GetValueOrDefault(lc.ActorId, "unknown");
                    if (curCommStatus == "departed" || (!inTarget && !wasAtTarget && curCommStatus != "active"))
                        continue;
                    actorCommStatus[lc.ActorId] = "deceased";
                    CloseAllForActor(lc.ActorId, lc.Tick);
                    continue;
                }
                switch (lc.Kind)
                {
                    case "seed":
                    case "birth":
                        if (inTarget) actorCommStatus[lc.ActorId] = "active";
                        else if (actorCommStatus.GetValueOrDefault(lc.ActorId) == "active" && lc.HomeSite != null)
                            actorCommStatus[lc.ActorId] = "departed";
                        break;
                    case "arrive":
                        if (inTarget) actorCommStatus[lc.ActorId] = "active";
                        else if (wasAtTarget || (actorCommStatus.GetValueOrDefault(lc.ActorId) == "active" && lc.HomeSite != null))
                            actorCommStatus[lc.ActorId] = "departed";
                        break;
                    case "stage":
                    case "assignGuardian":
                    case "handoffCare":
                        if (item.PrevSite != item.NextSite)
                            actorCommStatus[lc.ActorId] = inTarget ? "active" : "departed";
                        else if (!inTarget && actorCommStatus.GetValueOrDefault(lc.ActorId) == "active" && lc.HomeSite != null)
                            actorCommStatus[lc.ActorId] = "departed";
                        break;
                    case "migrate":
                        actorCommStatus[lc.ActorId] = "departed";
                        break;
                }
                string basis = audience == "world" ? "world" : "public";
                if (lc.Kind is "migrate") continue;
                bool clearedCare = lc.NeedsCare == false;
                if (clearedCare && activeGuardians.Remove(lc.ActorId, out int clrIdx))
                    CloseLink(clrIdx, lc.Tick);
                if (item.NextSite == communityId && lc.GuardianId != null && lc.Kind is "seed" or "birth" or "arrive" or "stage" or "assignGuardian" or "handoffCare")
                {
                    if (activeGuardians.TryGetValue(lc.ActorId, out int prevIdx) &&
                        result[prevIdx].RelatedActorId != lc.GuardianId)
                    {
                        CloseLink(prevIdx, lc.Tick);
                        activeGuardians.Remove(lc.ActorId);
                    }
                    if (!activeGuardians.ContainsKey(lc.ActorId))
                    {
                        result.Add(new(lc.EventId, "guardian", lc.ActorId, lc.GuardianId, lc.Tick, null, true,
                            "public", basis, [], ActorDisplayName(lc.ActorId, identities), ActorDisplayName(lc.GuardianId, identities)));
                        activeGuardians[lc.ActorId] = result.Count - 1;
                    }
                }
            }
        }
        return result;
    }

    public CommunityFamiliesView QueryFamilies(
        CommunityFamiliesQuery query,
        string sessionWorld,
        long currentTick,
        LifecycleBook? lifecycle,
        ActorIdentities? identities,
        KnownThrough? through,
        Func<string, bool>? isProtectedEvidence = null,
        Func<string, string, long, bool>? canViewerSeeProtectedEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        long asOf = query.AsOfTick ?? currentTick;
        if (asOf < 0) throw new ArgumentException("asOfTick must be nonnegative.", nameof(query));
        int limit = NormalizeLimit(query.Limit);
        if (query.ActorId != null) ModuleCatalog.CheckId(query.ActorId, "actorId");

        if (!CheckAudienceAndAuthorization(sessionWorld, query.World, query.CommunityId, query.Audience,
            query.ViewerId, currentTick, lifecycle, out string? deniedReason))
        {
            return new(CurrentContractVersion, query.World, query.CommunityId, query.Audience, asOf,
                false, 0, [], null, deniedReason);
        }

        CursorToken? decoded = query.Cursor == null ? null : DecodeCursor(
            query.Cursor, "families", query.World, query.CommunityId, query.Audience, query.ViewerId,
            asOf, null, null, query.ActorId, null);

        var statuses = BuildActorStatuses(query.CommunityId, query.Audience, query.ViewerId, asOf, lifecycle, through);
        var links = BuildFamilyLinks(query.CommunityId, query.Audience, query.ViewerId, asOf, lifecycle, identities, through, isProtectedEvidence, canViewerSeeProtectedEvidence);
        foreach (var l in links)
        {
            if (!statuses.ContainsKey(l.ActorId)) statuses[l.ActorId] = new();
            if (!statuses.ContainsKey(l.RelatedActorId)) statuses[l.RelatedActorId] = new();
        }

        var memberIds = statuses.Keys
            .Where(id => query.ActorId == null || id == query.ActorId)
            .Order(StringComparer.Ordinal)
            .ToArray();
        int total = memberIds.Length;
        IEnumerable<string> pagedIds = decoded == null
            ? memberIds
            : memberIds.Where(id => string.CompareOrdinal(id, decoded.LastId) > 0);
        var taken = pagedIds.Take(limit + 1).ToArray();
        bool hasMore = taken.Length > limit;
        if (hasMore) taken = taken[..limit];

        CommunityFamilyMemberView BuildMember(string id)
        {
            var st = statuses[id];
            var parents = links.Where(l => l.Kind is "parent" or "adoptiveParent" && l.ActorId == id).ToArray();
            var children = links.Where(l => l.Kind is "parent" or "adoptiveParent" && l.RelatedActorId == id).ToArray();
            var partners = links.Where(l => l.Kind == "partner" && (l.ActorId == id || l.RelatedActorId == id)).ToArray();
            var guardians = links.Where(l => l.Kind == "guardian" && l.ActorId == id).ToArray();
            var dependents = links.Where(l => l.Kind == "guardian" && l.RelatedActorId == id).ToArray();
            return new(
                id,
                ActorDisplayName(id, identities),
                st.Status,
                st.Stage,
                parents.Length == 0,
                parents,
                children,
                partners,
                guardians,
                dependents);
        }

        var views = taken.Select(BuildMember).ToArray();
        string? nextCursor = hasMore && views.Length > 0
            ? EncodeCursor(new(CurrentContractVersion, "families", query.World, query.CommunityId, query.Audience,
                asOf, 0, views[^1].ActorId, "families",
                query.ViewerId, ActorId: query.ActorId))
            : null;
        return new(CurrentContractVersion, query.World, query.CommunityId, query.Audience, asOf,
            true, total, views, nextCursor, null);
    }

    public CommunityCensusView QueryCensus(
        CommunityCensusQuery query,
        string sessionWorld,
        long currentTick,
        LifecycleBook? lifecycle,
        KnownThrough? through = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        long pStart = query.PeriodStart ?? 0;
        long asOf = query.AsOfTick ?? currentTick;
        if (pStart < 0 || asOf < pStart)
            throw new ArgumentException("Supply a valid census interval (0 <= periodStart <= asOfTick).");

        if (!CheckAudienceAndAuthorization(sessionWorld, query.World, query.CommunityId, query.Audience,
            query.ViewerId, currentTick, lifecycle, out string? deniedReason))
        {
            return new(CurrentContractVersion, query.World, query.CommunityId, query.Audience, pStart, asOf,
                false, 0, 0, 0, 0, 0, 0, true, [], [], deniedReason);
        }

        var timeline = CollectCommunityTimeline(
            query.CommunityId,
            query.Audience,
            query.ViewerId,
            asOf,
            lifecycle,
            through,
            static f => f.Kind is "joinCommunity" or "leaveCommunity" or "death" or "setStage" or "setOccupation",
            static _ => true);

        var seenEventIds = new HashSet<string>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        var stageMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var occMap = new Dictionary<string, string>(StringComparer.Ordinal);
        int opening = 0, births = 0, arrivals = 0, deaths = 0, departures = 0;

        void Enter(string actorId, string flowKind, long tick, string? stage, string? occupation)
        {
            if (stage != null) stageMap[actorId] = stage;
            if (occupation != null) occMap[actorId] = occupation;
            if (!active.Add(actorId)) return;
            bool inWindow = tick >= pStart && flowKind != "seed";
            if (inWindow)
            {
                if (flowKind == "birth") births++;
                else arrivals++;
            }
            else
            {
                opening++;
            }
        }

        void Exit(string actorId, bool isDeath, long tick)
        {
            if (!active.Remove(actorId)) return;
            if (tick >= pStart)
            {
                if (isDeath) deaths++;
                else departures++;
            }
            else
            {
                opening--;
            }
        }

        foreach (var entry in timeline)
        {
            string eventId = entry.Fact?.EventId ?? entry.Lc!.EventId;
            if (entry.Fact is { } f)
            {
                if (ResolveVisibilityBasis(query.Audience, query.ViewerId, f.Visibility, f.Witnesses!, f.EvidenceIds!, asOf, through) == null)
                    continue;
                if (!seenEventIds.Add(eventId)) continue;
                switch (f.Kind)
                {
                    case "joinCommunity":
                        Enter(f.ActorId!, f.Outcome ?? "arrival", f.Tick, f.Stage, f.Occupation);
                        break;
                    case "leaveCommunity":
                        Exit(f.ActorId!, isDeath: false, f.Tick);
                        break;
                    case "death":
                        if (f.Stage != null) stageMap[f.ActorId!] = f.Stage;
                        if (f.Occupation != null) occMap[f.ActorId!] = f.Occupation;
                        Exit(f.ActorId!, isDeath: true, f.Tick);
                        break;
                    case "setStage":
                        stageMap[f.ActorId!] = f.Stage!;
                        break;
                    case "setOccupation":
                        occMap[f.ActorId!] = f.Occupation!;
                        break;
                }
            }
            else if (entry.Lc is { } lc)
            {
                if (!seenEventIds.Add(eventId)) continue;
                switch (lc.Kind)
                {
                    case "seed":
                        if (entry.NextSite == query.CommunityId)
                            Enter(lc.ActorId, "seed", lc.Tick, lc.Stage ?? "adult", null);
                        else if (lc.HomeSite != null)
                            Exit(lc.ActorId, isDeath: false, lc.Tick);
                        break;
                    case "birth":
                        if (entry.NextSite == query.CommunityId)
                            Enter(lc.ActorId, "birth", lc.Tick, lc.Stage ?? "infant", null);
                        else if (lc.HomeSite != null)
                            Exit(lc.ActorId, isDeath: false, lc.Tick);
                        break;
                    case "arrive":
                        if (entry.NextSite == query.CommunityId)
                            Enter(lc.ActorId, "arrival", lc.Tick, lc.Stage, null);
                        else if (entry.PrevSite == query.CommunityId || lc.HomeSite != null)
                            Exit(lc.ActorId, isDeath: false, lc.Tick);
                        break;
                    case "stage":
                    case "assignGuardian":
                    case "handoffCare":
                        if (entry.NextSite == query.CommunityId && entry.PrevSite != entry.NextSite)
                            Enter(lc.ActorId, "arrival", lc.Tick, lc.Stage, null);
                        else if (entry.NextSite != query.CommunityId &&
                                 (entry.PrevSite == query.CommunityId || lc.HomeSite != null))
                            Exit(lc.ActorId, isDeath: false, lc.Tick);
                        if (entry.NextSite == query.CommunityId && lc.Stage != null)
                            stageMap[lc.ActorId] = lc.Stage;
                        break;
                    case "migrate":
                        Exit(lc.ActorId, isDeath: false, lc.Tick);
                        break;
                    case "death":
                        Exit(lc.ActorId, isDeath: true, lc.Tick);
                        break;
                }
            }
        }

        int closing = opening + births + arrivals - deaths - departures;
        bool reconciled = closing == active.Count;
        var stageCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var occCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (string a in active)
        {
            string st = stageMap.GetValueOrDefault(a) ?? "unknown";
            string oc = occMap.GetValueOrDefault(a) ?? "unknown";
            stageCounts[st] = stageCounts.GetValueOrDefault(st) + 1;
            occCounts[oc] = occCounts.GetValueOrDefault(oc) + 1;
        }
        return new(
            CurrentContractVersion,
            query.World,
            query.CommunityId,
            query.Audience,
            pStart,
            asOf,
            true,
            opening,
            births,
            arrivals,
            deaths,
            departures,
            closing,
            reconciled,
            stageCounts.Select(kv => new CensusCountBucket(kv.Key, kv.Value)).ToArray(),
            occCounts.Select(kv => new CensusCountBucket(kv.Key, kv.Value)).ToArray(),
            null);
    }

    public CommunityMemorialsView QueryMemorials(
        CommunityMemorialsQuery query,
        string sessionWorld,
        long currentTick,
        ChronicleBook? chronicle,
        LifecycleBook? lifecycle,
        ActorIdentities? identities,
        KnownThrough? through,
        Func<string, bool>? isProtectedEvidence = null,
        Func<string, string, long, bool>? canViewerSeeProtectedEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        long asOf = query.AsOfTick ?? currentTick;
        if (asOf < 0) throw new ArgumentException("asOfTick must be nonnegative.", nameof(query));
        int limit = NormalizeLimit(query.Limit);
        if (query.ActorId != null) ModuleCatalog.CheckId(query.ActorId, "actorId");

        if (!CheckAudienceAndAuthorization(sessionWorld, query.World, query.CommunityId, query.Audience,
            query.ViewerId, currentTick, lifecycle, out string? deniedReason))
        {
            return new(CurrentContractVersion, query.World, query.CommunityId, query.Audience, asOf,
                false, 0, [], null, deniedReason);
        }

        CursorToken? decoded = query.Cursor == null ? null : DecodeCursor(
            query.Cursor, "memorials", query.World, query.CommunityId, query.Audience, query.ViewerId,
            asOf, null, null, query.ActorId, null);

        var statuses = BuildActorStatuses(query.CommunityId, query.Audience, query.ViewerId, asOf, lifecycle, through);
        var familyLinks = BuildFamilyLinks(query.CommunityId, query.Audience, query.ViewerId, asOf, lifecycle, identities, through, isProtectedEvidence, canViewerSeeProtectedEvidence);
        var deathFacts = ordered.Where(f => f.CommunityId == query.CommunityId && f.Kind == "death" && f.Tick <= asOf)
            .ToDictionary(f => f.ActorId!, StringComparer.Ordinal);

        List<CommunityMemorialView> memorials = [];
        foreach (var (actorId, st) in statuses)
        {
            if (st.Status != "deceased" || st.DeathTick == null || st.DeathEventId == null)
                continue;
            if (query.ActorId != null && actorId != query.ActorId)
                continue;

            string[] deathEvidence = [];
            if (deathFacts.TryGetValue(actorId, out var df))
            {
                string? visBasis = ResolveVisibilityBasis(query.Audience, query.ViewerId, df.Visibility,
                    df.Witnesses!, df.EvidenceIds!, asOf, through);
                if (visBasis == null) continue;
                deathEvidence = VisibleEvidenceIds(query.CommunityId, query.Audience, query.ViewerId, df.EvidenceIds!, asOf, through, isProtectedEvidence, canViewerSeeProtectedEvidence);
            }

            // Collect strictly PUBLIC accomplishments up to asOf (never private memories or witnessed-only facts).
            List<MemorialAccomplishmentView> accomplishments = [];
            HashSet<string> seenAccIds = new(StringComparer.Ordinal);
            foreach (var f in ordered)
            {
                if (f.CommunityId != query.CommunityId || f.Tick > asOf || IsRetractedAt(f.EventId, asOf))
                    continue;
                if (f.Visibility != "public")
                    continue;
                if (f.Kind is not ("accomplishment" or "constructionComplete"))
                    continue;
                if (f.ActorId != actorId && f.RelatedActorId != actorId)
                    continue;
                seenAccIds.Add(f.EventId);
                accomplishments.Add(new(f.EventId, f.Tick, f.Kind, f.Summary ?? DefaultSummary(f),
                    VisibleEvidenceIds(query.CommunityId, query.Audience, query.ViewerId, f.EvidenceIds!, asOf, through, isProtectedEvidence, canViewerSeeProtectedEvidence)));
            }
            if (chronicle != null)
            {
                foreach (var ce in chronicle.EntriesSnapshot())
                {
                    if (ce.Site != query.CommunityId || ce.Tick > asOf || ce.Visibility != "public")
                        continue;
                    if (!seenAccIds.Add(ce.EntryId))
                        continue;
                    if (Array.BinarySearch(ce.Actors!, actorId, StringComparer.Ordinal) < 0)
                        continue;
                    accomplishments.Add(new(ce.EntryId, ce.Tick, ce.Kind, ce.Summary,
                        VisibleEvidenceIds(query.CommunityId, query.Audience, query.ViewerId, ce.EvidenceIds!, asOf, through, isProtectedEvidence, canViewerSeeProtectedEvidence)));
                }
            }
            accomplishments.Sort((a, b) =>
            {
                int cmp = a.Tick.CompareTo(b.Tick);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.EventId, b.EventId);
            });

            var relatives = familyLinks
                .Where(l => l.ActorId == actorId || l.RelatedActorId == actorId)
                .ToArray();
            string[] lastRoles = st.LastOccupation != null ? [st.LastOccupation] : [];

            memorials.Add(new(
                actorId,
                ActorDisplayName(actorId, identities),
                st.DeathTick.Value,
                st.DeathEventId,
                st.DeathSummary,
                st.LastStageBeforeDeath,
                lastRoles,
                accomplishments.ToArray(),
                relatives,
                deathEvidence));
        }

        memorials.Sort((a, b) =>
        {
            int cmp = a.DeathTick.CompareTo(b.DeathTick);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.ActorId, b.ActorId);
        });
        int total = memorials.Count;
        IEnumerable<CommunityMemorialView> filtered = decoded == null
            ? memorials
            : memorials.Where(m => m.DeathTick > decoded.LastTick ||
                (m.DeathTick == decoded.LastTick && string.CompareOrdinal(m.ActorId, decoded.LastId) > 0));
        var page = filtered.Take(limit + 1).ToArray();
        bool hasMore = page.Length > limit;
        if (hasMore) page = page[..limit];
        string? nextCursor = hasMore && page.Length > 0
            ? EncodeCursor(new(CurrentContractVersion, "memorials", query.World, query.CommunityId, query.Audience,
                asOf, page[^1].DeathTick, page[^1].ActorId, "memorials",
                query.ViewerId, ActorId: query.ActorId))
            : null;
        return new(CurrentContractVersion, query.World, query.CommunityId, query.Audience, asOf,
            true, total, page, nextCursor, null);
    }
}
