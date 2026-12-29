using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record CommunityVisitSummaryQuery(
    string World,
    string CommunityId,
    string Audience = "authorized",
    string? ViewerId = null,
    long? AsOfTick = null,
    int Limit = 32,
    string? Cursor = null,
    int? MinSalience = null);

public sealed record VisitPopulationNetView(
    long BaselineTick,
    long AsOfTick,
    int BaselinePopulation,
    int Seeds,
    int Births,
    int Arrivals,
    int Deaths,
    int Departures,
    int ClosingPopulation,
    int NetDelta,
    bool Reconciled);

public sealed record VisitHouseholdDeltaView(
    string HouseholdId,
    string Action,
    string[] JoinedActors,
    string[] LeftActors,
    int MemberNetDelta,
    long Tick,
    string[] EventIds);

public sealed record VisitOccupationDeltaView(
    string ActorId,
    string? DisplayName,
    string? PreviousOccupation,
    string CurrentOccupation,
    long Tick,
    string EventId);

public sealed record VisitCategorySummaryView(
    int SignificantEventsCount,
    int MovesCount,
    int BirthsCount,
    int DeathsCount,
    int PartnershipChangesCount,
    int AdoptionChangesCount,
    int GuardianChangesCount,
    int WorkOutcomesCount,
    int BuildingOutcomesCount,
    int HouseholdDeltasCount,
    int OccupationDeltasCount,
    int DefenseOutcomesCount,
    VisitHouseholdDeltaView[] HouseholdDeltas,
    VisitOccupationDeltaView[] OccupationDeltas,
    string[] RetractedEventIds);

public sealed record CommunityVisitItem(
    string EventId,
    long Tick,
    string Source,
    string Category,
    string Kind,
    int Salience,
    string Summary,
    string Visibility,
    string Basis,
    string[] Actors,
    string[] EvidenceIds,
    string? TargetId = null,
    string? Outcome = null);

public sealed record CommunityVisitSummaryView(
    int ContractVersion,
    string World,
    string CommunityId,
    string Audience,
    long BaselineTick,
    long AsOfTick,
    bool Authorized,
    bool Unchanged,
    bool HistoryGap,
    string? GapReason,
    long? RetainedFromTick,
    long? RewoundFromTick,
    int TotalItems,
    bool HasMore,
    VisitPopulationNetView PopulationNet,
    VisitCategorySummaryView Summary,
    CommunityVisitItem[] Items,
    string? NextCursor = null,
    string? DeniedReason = null);

internal sealed record CommunityFoldedFloor(int FoldedCount, long FoldedThroughTick);

internal sealed record CommunityChronicleCompaction(
    int FoldedCount,
    long FoldedThroughTick,
    Dictionary<string, string> FoldedHashes,
    Dictionary<string, CommunityFoldedFloor> ByCommunity)
{
    public string[]? PrivateFoldedIds { get; init; }
}

internal sealed partial class CommunityChronicleBook
{
    private int foldedCount;
    private long foldedThroughTick = -1;
    private readonly Dictionary<string, string> foldedHashes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommunityFoldedFloor> foldedByCommunity = new(StringComparer.Ordinal);
    private readonly HashSet<string> foldedPrivateIds = new(StringComparer.Ordinal);

    private sealed record VisitCursorToken(
        int V,
        string Scope,
        string World,
        string CommunityId,
        string Audience,
        long AnchorTick,
        int CommTotalEver,
        int CommFoldedSeen,
        int ChronCount,
        int LcCount,
        int HhCount,
        long DipTotalEver,
        long DipFoldedSeen,
        string PrefixFingerprint,
        bool IsPageCursor,
        bool PageIsInitialVisit = false,
        string? ViewerId = null,
        int? MinSalience = null,
        string[]? AnchorWitnessedIds = null,
        string[]? AnchorTickEventIds = null,
        string[]? AnchorRetractedIds = null,
        long? PageBaselineTick = null,
        long? PageAsOfTick = null,
        long? PageLastTick = null,
        string? PageLastId = null,
        string? PageLastSource = null,
        string? PageGapReason = null,
        long? PageRetainedFromTick = null,
        long? PageRewoundFromTick = null,
        int AnchorPermStructuralCount = 0,
        string[]? AnchorDipTickHashes = null);

    private readonly record struct VisitCandidate(
        string EventId,
        long Tick,
        string Source,
        string Category,
        string Kind,
        int Salience,
        string Summary,
        string Visibility,
        string Basis,
        string[] Actors,
        string[] EvidenceIds,
        string? TargetId,
        string? Outcome,
        int StreamSeq,
        bool InWindow,
        CommunityFact? CommFact,
        HouseholdEvent? HhEvent,
        string? HhPrevSite,
        string? HhNextSite);

    private sealed record ScopedSources(
        List<(CommunityFact Fact, int CommIdx)> CommFacts,
        List<(ChronicleEntry Entry, int ChronIdx)> ChronEntries,
        List<(LifecycleEvent Ev, string? PrevSite, string? NextSite, int LcIdx, bool IsCrossSite)> LcEvents,
        List<(HouseholdEvent Ev, string? PrevSite, string? NextSite, int HhIdx)> HhEvents,
        List<(EncounterView Enc, int DipIdx)> DipEncounters);

    private static string FactFingerprint(CommunityFact f) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(f, EngineSession.Json))).ToLowerInvariant();

    private static bool IsFoldableKind(string kind) =>
        kind is "event" or "accomplishment" or "constructionComplete" or "workOutcome" or "defenseOutcome";

    private CommunityChronicleCompaction? BuildCompactionMetadata()
    {
        if (foldedCount == 0) return null;
        return new(
            foldedCount,
            foldedThroughTick,
            new Dictionary<string, string>(foldedHashes, StringComparer.Ordinal),
            new Dictionary<string, CommunityFoldedFloor>(foldedByCommunity, StringComparer.Ordinal))
        {
            PrivateFoldedIds = foldedPrivateIds.Count == 0
                ? null
                : foldedPrivateIds.Order(StringComparer.Ordinal).ToArray()
        };
    }

    private void RestoreCompactedMetadata(CommunityChronicleCompaction? compacted)
    {
        if (compacted == null) return;
        if (compacted.FoldedCount <= 0 ||
            compacted.FoldedThroughTick is < 0 or > MaxTick ||
            compacted.FoldedHashes == null ||
            compacted.FoldedHashes.Count != compacted.FoldedCount ||
            compacted.ByCommunity == null)
            throw new InvalidDataException("Invalid community chronicle compaction header.");

        foreach (var (id, hash) in compacted.FoldedHashes)
        {
            if (!ModuleCatalog.ValidId(id) ||
                string.IsNullOrEmpty(hash) ||
                hash.Length != 64 ||
                !hash.All(ch => ch is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
                throw new InvalidDataException($"Invalid folded community fact hash for '{id}'.");
            foldedHashes[id] = hash;
        }

        int commSum = 0;
        long maxFloorTick = -1;
        foreach (var (commId, floor) in compacted.ByCommunity)
        {
            if (!ModuleCatalog.ValidId(commId) ||
                floor == null ||
                floor.FoldedCount <= 0 ||
                floor.FoldedThroughTick < 0 ||
                floor.FoldedThroughTick > compacted.FoldedThroughTick)
                throw new InvalidDataException($"Invalid community compaction floor for '{commId}'.");
            commSum = checked(commSum + floor.FoldedCount);
            if (floor.FoldedThroughTick > maxFloorTick) maxFloorTick = floor.FoldedThroughTick;
            foldedByCommunity[commId] = floor;
        }
        if (commSum != compacted.FoldedCount || maxFloorTick != compacted.FoldedThroughTick)
            throw new InvalidDataException("Community chronicle compaction counts do not reconcile.");

        if (compacted.PrivateFoldedIds != null)
        {
            foreach (string pid in compacted.PrivateFoldedIds)
            {
                if (!ModuleCatalog.ValidId(pid) ||
                    !foldedHashes.ContainsKey(pid) ||
                    !foldedPrivateIds.Add(pid))
                    throw new InvalidDataException($"Invalid protected folded ID '{pid}' in community chronicle.");
            }
        }

        foldedCount = compacted.FoldedCount;
        foldedThroughTick = compacted.FoldedThroughTick;
    }

    internal CommunityChronicleImage? CaptureCompacted(int? retainCommunityFacts)
    {
        if (retainCommunityFacts == null)
            return Capture();

        int keepLimit = retainCommunityFacts.Value;
        List<int> foldableIndices = [];
        for (int i = 0; i < ordered.Count; i++)
        {
            if (IsFoldableKind(ordered[i].Kind))
                foldableIndices.Add(i);
        }

        if (foldableIndices.Count <= keepLimit)
            return Capture();

        int dropCount = foldableIndices.Count - keepLimit;
        var dropEventIds = new HashSet<string>(StringComparer.Ordinal);
        var foldIndices = new HashSet<int>();
        for (int i = 0; i < dropCount; i++)
        {
            int idx = foldableIndices[i];
            foldIndices.Add(idx);
            dropEventIds.Add(ordered[idx].EventId);
        }
        for (int i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].Kind == "retract" && dropEventIds.Contains(ordered[i].RetractsEventId!))
                foldIndices.Add(i);
        }

        var nextHashes = new Dictionary<string, string>(foldedHashes, StringComparer.Ordinal);
        var nextPrivate = new HashSet<string>(foldedPrivateIds, StringComparer.Ordinal);
        var nextByComm = new Dictionary<string, CommunityFoldedFloor>(foldedByCommunity, StringComparer.Ordinal);
        long nextThrough = foldedThroughTick;

        for (int i = 0; i < ordered.Count; i++)
        {
            if (!foldIndices.Contains(i)) continue;
            var f = ordered[i];
            nextHashes[f.EventId] = FactFingerprint(f);
            if (f.Visibility != "public") nextPrivate.Add(f.EventId);
            if (f.Tick > nextThrough) nextThrough = f.Tick;
            if (nextByComm.TryGetValue(f.CommunityId, out var prev))
                nextByComm[f.CommunityId] = new(prev.FoldedCount + 1, Math.Max(prev.FoldedThroughTick, f.Tick));
            else
                nextByComm[f.CommunityId] = new(1, f.Tick);
        }

        var kept = new List<CommunityFact>(ordered.Count - foldIndices.Count);
        for (int i = 0; i < ordered.Count; i++)
        {
            if (!foldIndices.Contains(i))
                kept.Add(ordered[i]);
        }

        var compaction = new CommunityChronicleCompaction(nextHashes.Count, nextThrough, nextHashes, nextByComm)
        {
            PrivateFoldedIds = nextPrivate.Count == 0 ? null : nextPrivate.Order(StringComparer.Ordinal).ToArray()
        };
        return new(kept.ToArray()) { Compacted = compaction };
    }

    private static string EncodeVisitCursor(VisitCursorToken token)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(token, EngineSession.Json);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static VisitCursorToken DecodeVisitCursor(
        string cursor,
        string world,
        string communityId,
        string audience,
        string? viewerId,
        int? minSalience,
        long asOf)
    {
        if (string.IsNullOrWhiteSpace(cursor))
            throw new ArgumentException("Visit cursor cannot be blank.", nameof(cursor));
        try
        {
            string b64 = cursor.Replace('-', '+').Replace('_', '/');
            int mod = b64.Length % 4;
            if (mod == 2) b64 += "==";
            else if (mod == 3) b64 += "=";
            else if (mod == 1) throw new ArgumentException("Malformed visit cursor.");
            byte[] bytes = Convert.FromBase64String(b64);
            var decoded = JsonSerializer.Deserialize<VisitCursorToken>(bytes, EngineSession.Json)
                ?? throw new ArgumentException("Malformed visit cursor.");
            if (decoded.V != CurrentContractVersion ||
                decoded.Scope != "visitSummary" ||
                decoded.World != world ||
                decoded.CommunityId != communityId ||
                decoded.Audience != audience ||
                decoded.ViewerId != viewerId ||
                decoded.MinSalience != minSalience ||
                decoded.AnchorTick < 0 ||
                decoded.CommTotalEver < 0 ||
                decoded.CommFoldedSeen < 0 ||
                decoded.CommFoldedSeen > decoded.CommTotalEver ||
                decoded.ChronCount < 0 ||
                decoded.LcCount < 0 ||
                decoded.HhCount < 0 ||
                decoded.DipTotalEver < 0 ||
                decoded.DipFoldedSeen < 0 ||
                decoded.DipFoldedSeen > decoded.DipTotalEver ||
                (decoded.AnchorDipTickHashes?.Length ?? 0) > decoded.DipTotalEver - decoded.DipFoldedSeen ||
                decoded.AnchorPermStructuralCount < 0 ||
                decoded.PrefixFingerprint == null ||
                (decoded.IsPageCursor && (decoded.PageAsOfTick != asOf ||
                    decoded.PageBaselineTick is null or < 0 ||
                    decoded.PageLastTick is null or < 0 ||
                    string.IsNullOrEmpty(decoded.PageLastId) ||
                    string.IsNullOrEmpty(decoded.PageLastSource))))
                throw new ArgumentException("Visit cursor does not match the query scope.");
            if (decoded.AnchorDipTickHashes != null)
            {
                string? prevHash = null;
                foreach (string h in decoded.AnchorDipTickHashes)
                {
                    if (string.IsNullOrEmpty(h) || (prevHash != null && string.CompareOrdinal(prevHash, h) >= 0))
                        throw new ArgumentException("Visit cursor does not match the query scope.");
                    prevHash = h;
                }
            }
            return decoded;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new ArgumentException("Malformed visit cursor.", nameof(cursor), ex);
        }
    }

    private ScopedSources CollectScopedSources(
        string communityId,
        long asOf,
        ChronicleBook? chronicle,
        LifecycleBook? lifecycle,
        HouseholdEvent[]? householdEvents,
        EncounterView[] encounters)
    {
        List<(CommunityFact Fact, int CommIdx)> commFacts = [];
        int commIdx = 0;
        foreach (var f in ordered)
        {
            if (f.CommunityId != communityId || f.Tick > asOf) continue;
            commFacts.Add((f, commIdx++));
        }

        List<(ChronicleEntry Entry, int ChronIdx)> chronEntries = [];
        if (chronicle != null)
        {
            int cIdx = 0;
            foreach (var ce in chronicle.EntriesSnapshot())
            {
                if (ce.Site != communityId || ce.Tick > asOf) continue;
                chronEntries.Add((ce, cIdx++));
            }
        }

        var allCommJoinedMinTick = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var (f, _) in commFacts)
        {
            if (f.Kind != "joinCommunity" || f.ActorId == null || IsRetractedAt(f.EventId, asOf)) continue;
            if (!allCommJoinedMinTick.TryGetValue(f.ActorId, out long prevTick) || f.Tick < prevTick)
                allCommJoinedMinTick[f.ActorId] = f.Tick;
        }

        List<(LifecycleEvent Ev, string? PrevSite, string? NextSite, int LcIdx, bool IsCrossSite)> lcEvents = [];
        if (lifecycle != null)
        {
            var actorSite = new Dictionary<string, string?>(StringComparer.Ordinal);
            int lIdx = 0;
            foreach (var ev in lifecycle.EventsSnapshot())
            {
                if (ev.Tick > asOf) break;
                string? prevSite = actorSite.GetValueOrDefault(ev.ActorId);
                string? nextSite = ev.HomeSite ?? prevSite;
                if (ev.Kind is "seed" or "birth" or "arrive" or "stage" or "assignGuardian" or "handoffCare" or "migrate" or "death")
                    actorSite[ev.ActorId] = nextSite;
                bool directScope = prevSite == communityId || nextSite == communityId;
                bool relocOut = LifecycleTransitionChangesCommunity(ev, prevSite, nextSite, communityId);
                bool seedOrBirthReloc = ev.HomeSite != null && ev.HomeSite != communityId && ev.Kind is "seed" or "birth";
                bool afterJoin = allCommJoinedMinTick.TryGetValue(ev.ActorId, out long joinTick) &&
                    (ev.Kind is "seed" or "birth" ? ev.Tick > joinTick : ev.Tick >= joinTick);
                bool crossSiteScope = !directScope && afterJoin && (relocOut || seedOrBirthReloc || ev.Kind == "death");
                if (directScope || crossSiteScope)
                    lcEvents.Add((ev, prevSite, nextSite, lIdx++, crossSiteScope));
            }
        }

        List<(HouseholdEvent Ev, string? PrevSite, string? NextSite, int HhIdx)> hhEvents = [];
        if (householdEvents != null)
        {
            var hhSite = new Dictionary<string, string?>(StringComparer.Ordinal);
            int hIdx = 0;
            foreach (var ev in householdEvents)
            {
                if (ev.Tick > asOf) break;
                string? prevSite = hhSite.GetValueOrDefault(ev.HouseholdId);
                string? nextSite = ev.Kind is "form" or "relocate" ? ev.Site ?? prevSite : prevSite;
                if (nextSite != null) hhSite[ev.HouseholdId] = nextSite;
                if (prevSite == communityId || nextSite == communityId)
                    hhEvents.Add((ev, prevSite, nextSite, hIdx++));
            }
        }

        List<(EncounterView Enc, int DipIdx)> dipEncounters = [];
        int dIdx = 0;
        foreach (var enc in encounters)
        {
            if (enc.SiteId == communityId && enc.Tick <= asOf)
                dipEncounters.Add((enc, dIdx++));
        }

        return new(commFacts, chronEntries, lcEvents, hhEvents, dipEncounters);
    }

    private static void AppendFramedRecord(IncrementalHash inc, params ReadOnlySpan<string?> fields)
    {
        Span<byte> hdr = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(hdr, fields.Length);
        inc.AppendData(hdr);
        foreach (string? field in fields)
        {
            if (field == null)
            {
                inc.AppendData([(byte)0]);
                continue;
            }
            byte[] utf8 = Encoding.UTF8.GetBytes(field);
            inc.AppendData([(byte)1]);
            BinaryPrimitives.WriteInt32LittleEndian(hdr, utf8.Length);
            inc.AppendData(hdr);
            inc.AppendData(utf8);
        }
    }

    private static void AppendFramedBytes(IncrementalHash inc, ReadOnlySpan<byte> payload)
    {
        Span<byte> hdr = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(hdr, payload.Length);
        inc.AppendData(hdr);
        inc.AppendData(payload);
    }

    private static string DipTickEntryHash(EncounterView enc)
    {
        using var inc = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendFramedRecord(inc, "dp");
        AppendFramedBytes(inc, JsonSerializer.SerializeToUtf8Bytes(enc, EngineSession.Json));
        return Convert.ToHexString(inc.GetHashAndReset()).ToLowerInvariant();
    }

    private static string ComputePrefixFingerprint(
        ScopedSources sources,
        long anchorTick,
        int commLimit,
        int chronLimit,
        int lcLimit,
        int hhLimit,
        int dipLimit)
    {
        using var inc = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (f, idx) in sources.CommFacts)
        {
            if (idx >= commLimit || f.Tick > anchorTick) break;
            AppendFramedRecord(inc, "cf", idx.ToString(CultureInfo.InvariantCulture));
            AppendFramedBytes(inc, JsonSerializer.SerializeToUtf8Bytes(f, EngineSession.Json));
        }
        foreach (var (ce, idx) in sources.ChronEntries)
        {
            if (idx >= chronLimit || ce.Tick > anchorTick) break;
            AppendFramedRecord(inc, "ch", idx.ToString(CultureInfo.InvariantCulture));
            AppendFramedBytes(inc, JsonSerializer.SerializeToUtf8Bytes(ce, EngineSession.Json));
        }
        foreach (var (ev, prev, next, idx, _) in sources.LcEvents)
        {
            if (idx >= lcLimit || ev.Tick > anchorTick) break;
            AppendFramedRecord(inc, "lc", idx.ToString(CultureInfo.InvariantCulture), prev, next);
            AppendFramedBytes(inc, JsonSerializer.SerializeToUtf8Bytes(ev, EngineSession.Json));
        }
        foreach (var (ev, prev, next, idx) in sources.HhEvents)
        {
            if (idx >= hhLimit || ev.Tick > anchorTick) break;
            AppendFramedRecord(inc, "hh", idx.ToString(CultureInfo.InvariantCulture), prev, next);
            AppendFramedBytes(inc, JsonSerializer.SerializeToUtf8Bytes(ev, EngineSession.Json));
        }
        foreach (var (enc, idx) in sources.DipEncounters)
        {
            if (idx >= dipLimit || enc.Tick >= anchorTick) break;
            AppendFramedRecord(inc, "dp", idx.ToString(CultureInfo.InvariantCulture));
            AppendFramedBytes(inc, JsonSerializer.SerializeToUtf8Bytes(enc, EngineSession.Json));
        }
        return Convert.ToHexString(inc.GetHashAndReset()).ToLowerInvariant();
    }

    private static string ClassifyCommunityFactCategory(CommunityFact f) => f.Kind switch
    {
        "joinCommunity" => f.Outcome switch
        {
            "birth" => "birth",
            "arrival" => "move",
            _ => "significant"
        },
        "leaveCommunity" => "move",
        "death" => "death",
        "partner" => "partnership",
        "parent" => f.RelationKind == "adoptive" ? "adoption" : "family",
        "guardian" => "guardian",
        "workOutcome" => "work",
        "constructionComplete" => "building",
        "setOccupation" => "occupation",
        "defenseOutcome" => "defense",
        _ => "significant"
    };

    private static string ClassifyLifecycleCategory(
        LifecycleEvent ev,
        string? prevSite,
        string? nextSite,
        bool isCrossSite = false)
    {
        if (isCrossSite)
            return ev.Kind == "death" ? "death" : "move";
        return ev.Kind switch
        {
            "birth" => "birth",
            "arrive" or "migrate" => "move",
            "death" => "death",
            "assignGuardian" or "handoffCare" => prevSite != nextSite ? "move" : "guardian",
            "stage" => prevSite != nextSite ? "move" : "significant",
            _ => "significant"
        };
    }

    private static int CompareVisitItems(CommunityVisitItem a, CommunityVisitItem b)
    {
        int cmp = a.Tick.CompareTo(b.Tick);
        if (cmp != 0) return cmp;
        cmp = string.CompareOrdinal(a.EventId, b.EventId);
        if (cmp != 0) return cmp;
        return string.CompareOrdinal(a.Source, b.Source);
    }

    private static bool AfterVisitCursor(CommunityVisitItem item, long lastTick, string lastId, string lastSource)
    {
        int cmp = item.Tick.CompareTo(lastTick);
        if (cmp != 0) return cmp > 0;
        cmp = string.CompareOrdinal(item.EventId, lastId);
        if (cmp != 0) return cmp > 0;
        return string.CompareOrdinal(item.Source, lastSource) > 0;
    }

    private static CommunityVisitSummaryView DeniedVisitSummary(
        CommunityVisitSummaryQuery query, long asOf, string? deniedReason) => new(
        CurrentContractVersion,
        query.World,
        query.CommunityId,
        query.Audience,
        0,
        asOf,
        false,
        false,
        false,
        null,
        null,
        null,
        0,
        false,
        new(0, asOf, 0, 0, 0, 0, 0, 0, 0, 0, true),
        new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, [], [], []),
        [],
        null,
        deniedReason);

    public CommunityVisitSummaryView QueryVisitSummary(
        CommunityVisitSummaryQuery query,
        string sessionWorld,
        long currentTick,
        ChronicleBook? chronicle,
        LifecycleBook? lifecycle,
        ActorIdentities? identities,
        HouseholdEvent[]? householdEvents,
        EncounterView[] encounters,
        long diplomacyFoldedEncounters,
        long diplomacyFoldedThroughTick,
        KnownThrough? through,
        Func<string, bool>? isProtectedEvidence = null,
        Func<string, string, long, bool>? canViewerSeeProtectedEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        long asOf = query.AsOfTick ?? currentTick;
        if (asOf < 0) throw new ArgumentException("asOfTick must be nonnegative.", nameof(query));
        int limit = NormalizeLimit(query.Limit);
        if (query.MinSalience is < 1 or > 100)
            throw new ArgumentException("minSalience must be between 1 and 100.", nameof(query));

        if (!CheckAudienceAndAuthorization(sessionWorld, query.World, query.CommunityId, query.Audience,
            query.ViewerId, currentTick, lifecycle, out string? deniedReason))
        {
            return DeniedVisitSummary(query, asOf, deniedReason);
        }

        VisitCursorToken? decoded = query.Cursor == null
            ? null
            : DecodeVisitCursor(query.Cursor, query.World, query.CommunityId, query.Audience,
                query.ViewerId, query.MinSalience, asOf);
        bool resetToBeginning = decoded == null || (decoded.IsPageCursor && decoded.PageIsInitialVisit);

        var sources = CollectScopedSources(
            query.CommunityId, asOf, chronicle, lifecycle, householdEvents, encounters);

        CommunityFoldedFloor? commFloor = foldedByCommunity.GetValueOrDefault(query.CommunityId);
        int commFloorCount = commFloor?.FoldedCount ?? 0;
        long commFloorTick = commFloor?.FoldedThroughTick ?? -1;
        int curCommTotalEver = checked(commFloorCount + sources.CommFacts.Count);
        int curChronCount = sources.ChronEntries.Count;
        int curLcCount = sources.LcEvents.Count;
        int curHhCount = sources.HhEvents.Count;
        long curDipTotalEver = checked(diplomacyFoldedEncounters + sources.DipEncounters.Count);

        // 1. Detect rewind / branch divergence, permission loss+regrant, and truncated retention.
        bool rewound = false;
        bool truncatedSinceAnchor = false;
        bool permissionChanged = false;
        long revokeCutTick = -1;
        int revokeCutCommIdx = int.MaxValue;
        long regrantTick = -1;
        int regrantCommIdx = -1;

        if (decoded != null && !resetToBeginning)
        {
            if (asOf < decoded.AnchorTick ||
                commFloorCount < decoded.CommFoldedSeen ||
                diplomacyFoldedEncounters < decoded.DipFoldedSeen ||
                curCommTotalEver < decoded.CommTotalEver ||
                curChronCount < decoded.ChronCount ||
                curLcCount < decoded.LcCount ||
                curHhCount < decoded.HhCount ||
                curDipTotalEver < decoded.DipTotalEver)
            {
                rewound = true;
            }
            else if (commFloorCount > decoded.CommFoldedSeen || diplomacyFoldedEncounters > decoded.DipFoldedSeen)
            {
                truncatedSinceAnchor = true;
            }
            else
            {
                int anchorKeptComm = decoded.CommTotalEver - commFloorCount;
                int dipAnchorTickCount = decoded.AnchorDipTickHashes?.Length ?? 0;
                int anchorKeptDipBefore = checked((int)(decoded.DipTotalEver - diplomacyFoldedEncounters)) - dipAnchorTickCount;
                string actualFp = ComputePrefixFingerprint(
                    sources, decoded.AnchorTick, anchorKeptComm, decoded.ChronCount,
                    decoded.LcCount, decoded.HhCount, anchorKeptDipBefore);
                bool dipMismatch = anchorKeptDipBefore < 0 ||
                    sources.DipEncounters.Count(x => x.Enc.Tick < decoded.AnchorTick) != anchorKeptDipBefore;
                if (!dipMismatch && decoded.AnchorDipTickHashes != null)
                {
                    var curDipAtAnchor = sources.DipEncounters
                        .Where(x => x.Enc.Tick == decoded.AnchorTick)
                        .Select(x => DipTickEntryHash(x.Enc))
                        .ToHashSet(StringComparer.Ordinal);
                    dipMismatch = !decoded.AnchorDipTickHashes.All(curDipAtAnchor.Contains);
                }
                bool backdatedTail =
                    sources.CommFacts.Any(x => x.CommIdx >= anchorKeptComm && x.Fact.Tick < decoded.AnchorTick) ||
                    sources.ChronEntries.Any(x => x.ChronIdx >= decoded.ChronCount && x.Entry.Tick < decoded.AnchorTick) ||
                    sources.LcEvents.Any(x => x.LcIdx >= decoded.LcCount && x.Ev.Tick < decoded.AnchorTick) ||
                    sources.HhEvents.Any(x => x.HhIdx >= decoded.HhCount && x.Ev.Tick < decoded.AnchorTick) ||
                    dipMismatch;
                if (backdatedTail || !string.Equals(actualFp, decoded.PrefixFingerprint, StringComparison.Ordinal))
                    rewound = true;
            }

            if (!rewound && query.Audience != "world" && query.ViewerId != null)
            {
                var permEvents = new List<(long Tick, int Layer, int Seq, bool IsLc, CommunityFact? Cf, LifecycleEvent? Lc, string? PrevSite, string? NextSite, int CommIdx, bool AfterAnchor)>();
                var lastEntryLayerByTick = new Dictionary<long, int>();

                if (lifecycle != null)
                {
                    var lcIdxByEventId = new Dictionary<string, int>(sources.LcEvents.Count, StringComparer.Ordinal);
                    foreach (var (sEv, _, _, sIdx, _) in sources.LcEvents)
                        lcIdxByEventId[sEv.EventId] = sIdx;

                    var lcAll = lifecycle.EventsSnapshot();
                    string? viewerSite = null;
                    long curLayerTick = -1;
                    int baseLayer = 0;
                    for (int i = 0; i < lcAll.Length; i++)
                    {
                        var ev = lcAll[i];
                        if (ev.Tick > asOf) break;
                        bool inCommScope = lcIdxByEventId.TryGetValue(ev.EventId, out int myScopedIdx);
                        if (ev.ActorId != query.ViewerId) continue;

                        string? prev = viewerSite;
                        string? next = ev.HomeSite ?? prev;
                        viewerSite = next;
                        if (ev.Tick != curLayerTick)
                        {
                            curLayerTick = ev.Tick;
                            baseLayer = 0;
                        }
                        bool relocOut = LifecycleTransitionChangesCommunity(ev, prev, next, query.CommunityId);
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
                            if (next == query.CommunityId)
                                lastEntryLayerByTick[ev.Tick] = layer;
                        }
                        bool afterAnchor = ev.Tick > decoded.AnchorTick ||
                            (ev.Tick == decoded.AnchorTick && inCommScope && myScopedIdx >= decoded.LcCount);
                        permEvents.Add((ev.Tick, layer, i, true, null, ev, prev, next, -1, afterAnchor));
                    }
                }

                int permStructIdx = 0;
                foreach (var (f, idx) in sources.CommFacts)
                {
                    if (f.ActorId != query.ViewerId) continue;
                    if (f.Kind is not ("setAccess" or "joinCommunity" or "leaveCommunity" or "death")) continue;
                    if (f.Kind != "setAccess" && IsRetractedAt(f.EventId, asOf)) continue;
                    int myStructIdx = permStructIdx++;
                    int layer = f.Kind == "death"
                        ? int.MaxValue - 2
                        : lastEntryLayerByTick.GetValueOrDefault(f.Tick, 0) + 1;
                    bool afterAnchor = f.Tick > decoded.AnchorTick ||
                        (f.Tick == decoded.AnchorTick && myStructIdx >= decoded.AnchorPermStructuralCount);
                    permEvents.Add((f.Tick, layer, idx, false, f, null, null, null, idx, afterAnchor));
                }

                permEvents.Sort(static (a, b) =>
                {
                    int cmp = a.Tick.CompareTo(b.Tick);
                    if (cmp != 0) return cmp;
                    cmp = a.Layer.CompareTo(b.Layer);
                    if (cmp != 0) return cmp;
                    if (a.IsLc != b.IsLc) return a.IsLc ? -1 : 1;
                    return a.Seq.CompareTo(b.Seq);
                });

                bool? overrideState = null;
                bool implicitMember = query.Audience == "public";
                bool EffAuth() => query.Audience == "public" ? overrideState != false : (overrideState ?? implicitMember);

                foreach (var item in permEvents)
                {
                    bool prevEff = EffAuth();
                    if (!item.IsLc)
                    {
                        var cf = item.Cf!;
                        if (cf.Kind == "setAccess") overrideState = cf.Authorized;
                        else if (query.Audience == "authorized")
                        {
                            implicitMember = cf.Kind == "joinCommunity";
                        }
                    }
                    else if (query.Audience == "authorized")
                    {
                        var lc = item.Lc!;
                        bool inTarget = item.NextSite == query.CommunityId;
                        switch (lc.Kind)
                        {
                            case "seed":
                            case "birth":
                                if (inTarget) implicitMember = true;
                                else if (implicitMember && lc.HomeSite != null) implicitMember = false;
                                break;
                            case "arrive":
                                if (inTarget) implicitMember = true;
                                else if (implicitMember && lc.HomeSite != null) implicitMember = false;
                                break;
                            case "stage":
                            case "assignGuardian":
                            case "handoffCare":
                                if (item.PrevSite != item.NextSite)
                                    implicitMember = inTarget;
                                else if (implicitMember && !inTarget && lc.HomeSite != null)
                                    implicitMember = false;
                                break;
                            case "migrate":
                            case "death":
                                implicitMember = false;
                                break;
                        }
                    }
                    bool newEff = EffAuth();
                    if (!item.AfterAnchor) continue;
                    if (prevEff && !newEff)
                    {
                        if (!permissionChanged)
                        {
                            permissionChanged = true;
                            revokeCutTick = item.Tick;
                            revokeCutCommIdx = item.CommIdx;
                        }
                        regrantTick = -1;
                        regrantCommIdx = -1;
                    }
                    else if (!prevEff && newEff && permissionChanged)
                    {
                        regrantTick = item.Tick;
                        regrantCommIdx = item.CommIdx;
                    }
                }
            }
        }
        else if (commFloorCount > 0 || diplomacyFoldedEncounters > 0)
        {
            truncatedSinceAnchor = true;
        }

        string? gapReason = null;
        long? retainedFromTick = null;
        long? rewoundFromTick = null;
        if (decoded?.IsPageCursor == true && decoded.PageGapReason != null)
        {
            gapReason = decoded.PageGapReason;
            retainedFromTick = decoded.PageRetainedFromTick;
            rewoundFromTick = decoded.PageRewoundFromTick;
        }
        else if (rewound)
        {
            gapReason = "rewound_or_diverged";
            rewoundFromTick = decoded!.AnchorTick;
        }
        else if (permissionChanged)
        {
            gapReason = "permission_changed";
        }
        else if (truncatedSinceAnchor)
        {
            gapReason = "truncated_retention";
            long? retTick = commFloorCount > 0 ? commFloorTick : null;
            if (diplomacyFoldedEncounters > 0 && diplomacyFoldedThroughTick >= 0)
                retTick = retTick == null ? diplomacyFoldedThroughTick : Math.Max(retTick.Value, diplomacyFoldedThroughTick);
            retainedFromTick = retTick;
        }
        bool historyGap = gapReason != null;

        // 2. Establish anchor boundaries & pre-visit cutoff helpers.
        bool incremental = !resetToBeginning && !rewound;
        bool exactSeqAtAnchor = incremental &&
            commFloorCount == decoded!.CommFoldedSeen &&
            diplomacyFoldedEncounters == decoded.DipFoldedSeen;
        int anchorCommKept = exactSeqAtAnchor ? decoded!.CommTotalEver - commFloorCount : -1;
        HashSet<string>? anchorWitnessedSet = decoded?.AnchorWitnessedIds == null
            ? null
            : new HashSet<string>(decoded.AnchorWitnessedIds, StringComparer.Ordinal);
        HashSet<string>? anchorTickSet = decoded?.AnchorTickEventIds == null
            ? null
            : new HashSet<string>(decoded.AnchorTickEventIds, StringComparer.Ordinal);
        HashSet<string>? anchorDipTickHashSet = decoded?.AnchorDipTickHashes == null
            ? null
            : new HashSet<string>(decoded.AnchorDipTickHashes, StringComparer.Ordinal);

        bool IsBeforeOrAtPermCut(long tick, int? commIdxIfComm)
        {
            if (!permissionChanged || regrantTick < 0) return false;
            if (tick < regrantTick) return true;
            if (tick > regrantTick) return false;
            return commIdxIfComm != null && commIdxIfComm.Value < regrantCommIdx;
        }

        bool InRevokedWindow(long tick, int commIdx) =>
            permissionChanged &&
            revokeCutTick >= 0 &&
            (tick > revokeCutTick || (tick == revokeCutTick && (revokeCutCommIdx < 0 || commIdx >= revokeCutCommIdx))) &&
            (regrantTick < 0 || tick < regrantTick || (tick == regrantTick && commIdx < regrantCommIdx));

        bool IsItemInWindow(
            string eventId,
            long tick,
            string visibility,
            string source,
            int streamSeq,
            int? commIdxIfComm,
            string? dipTickHash = null)
        {
            if (permissionChanged)
            {
                if (regrantTick < 0) return false;
                if (tick < regrantTick) return false;
                if (tick == regrantTick && commIdxIfComm != null && commIdxIfComm.Value < regrantCommIdx)
                    return false;
                if (tick == revokeCutTick && commIdxIfComm != null && commIdxIfComm.Value < revokeCutCommIdx)
                    return false;
                return true;
            }
            if (!incremental)
                return true;

            if (tick > decoded!.AnchorTick)
                return true;

            if (tick == decoded.AnchorTick)
            {
                if (source == "diplomacy")
                {
                    if (anchorDipTickHashSet == null || dipTickHash == null || !anchorDipTickHashSet.Contains(dipTickHash))
                        return true;
                }
                else if (exactSeqAtAnchor)
                {
                    int limitSeq = source switch
                    {
                        "community" => anchorCommKept,
                        "chronicle" => decoded.ChronCount,
                        "lifecycle" => decoded.LcCount,
                        "household" => decoded.HhCount,
                        _ => int.MaxValue
                    };
                    if (streamSeq >= limitSeq) return true;
                }
                else if (anchorTickSet == null || !anchorTickSet.Contains(eventId))
                {
                    return true;
                }
            }

            if (visibility == "witnessed" &&
                query.Audience == "authorized" &&
                (anchorWitnessedSet == null || !anchorWitnessedSet.Contains(eventId)))
            {
                return true;
            }

            return false;
        }

        // 3. Reconcile PopulationNet across baseline -> asOf before scanning visit candidates.
        long effectiveBaselineTick = resetToBeginning || rewound
            ? 0
            : permissionChanged && regrantTick >= 0
                ? regrantTick
                : decoded!.AnchorTick;
        if (decoded?.IsPageCursor == true && decoded.PageBaselineTick != null)
            effectiveBaselineTick = decoded.PageBaselineTick.Value;

        var lcIdxById = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (ev, _, _, idx, _) in sources.LcEvents)
            lcIdxById[ev.EventId] = idx;
        var cfIdxById = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (f, idx) in sources.CommFacts)
            cfIdxById[f.EventId] = idx;

        var popTimeline = CollectCommunityTimeline(
            query.CommunityId,
            query.Audience,
            query.ViewerId,
            asOf,
            lifecycle,
            through,
            static f => f.Kind is "joinCommunity" or "leaveCommunity" or "death",
            static _ => true);

        var popSeen = new HashSet<string>(StringComparer.Ordinal);
        var activePop = new HashSet<string>(StringComparer.Ordinal);
        var activeEpisodeJoin = new Dictionary<string, (string Visibility, string Basis)>(StringComparer.Ordinal);
        var activeCrossSiteLcMeta = new Dictionary<string, (string Visibility, string Basis)>(StringComparer.Ordinal);
        int basePop = 0;
        int seeds = 0, births = 0, arrivals = 0, deaths = 0, departures = 0;

        bool IsTimelineBaseline(long tick, string source, int streamSeq, string eventId)
        {
            if (resetToBeginning || rewound) return false;
            if (permissionChanged)
            {
                if (regrantTick < 0) return true;
                if (tick < regrantTick) return true;
                if (tick > regrantTick) return false;
                return source == "community" && streamSeq < regrantCommIdx;
            }
            if (tick < decoded!.AnchorTick) return true;
            if (tick > decoded.AnchorTick) return false;
            if (streamSeq >= 0 && exactSeqAtAnchor)
            {
                int lim = source == "community" ? anchorCommKept : decoded.LcCount;
                return streamSeq < lim;
            }
            return anchorTickSet != null && anchorTickSet.Contains(eventId);
        }

        foreach (var entry in popTimeline)
        {
            string eventId = entry.Fact?.EventId ?? entry.Lc!.EventId;
            string? vis = entry.Fact is { } f
                ? ResolveVisibilityBasis(query.Audience, query.ViewerId, f.Visibility, f.Witnesses!, f.EvidenceIds!, asOf, through)
                : (query.Audience == "world" ? "world" : "public");
            if (vis == null) continue;
            if (!popSeen.Add(eventId)) continue;

            string src = entry.Fact != null ? "community" : "lifecycle";
            int streamIdx = entry.Fact != null
                ? cfIdxById[entry.Fact.EventId]
                : lcIdxById.GetValueOrDefault(entry.Lc!.EventId, -1);
            bool inBaseline = IsTimelineBaseline(entry.Tick, src, streamIdx, eventId);

            if (entry.Fact is { } cf)
            {
                if (cf.Kind == "joinCommunity" && activePop.Add(cf.ActorId!))
                {
                    activeEpisodeJoin[cf.ActorId!] = (cf.Visibility, vis);
                    if (inBaseline) basePop++;
                    else if (cf.Outcome == "birth") births++;
                    else if (cf.Outcome == "seed") seeds++;
                    else arrivals++;
                }
                else if (cf.Kind == "leaveCommunity" && activePop.Remove(cf.ActorId!))
                {
                    activeEpisodeJoin.Remove(cf.ActorId!);
                    if (inBaseline) basePop--;
                    else departures++;
                }
                else if (cf.Kind == "death" && activePop.Remove(cf.ActorId!))
                {
                    activeEpisodeJoin.Remove(cf.ActorId!);
                    if (inBaseline) basePop--;
                    else deaths++;
                }
            }
            else if (entry.Lc is { } lc)
            {
                switch (lc.Kind)
                {
                    case "seed":
                        if (entry.NextSite == query.CommunityId && activePop.Add(lc.ActorId))
                        {
                            activeEpisodeJoin.Remove(lc.ActorId);
                            if (inBaseline) basePop++;
                            else seeds++;
                        }
                        else if (entry.NextSite != query.CommunityId && lc.HomeSite != null && activePop.Remove(lc.ActorId))
                        {
                            if (activeEpisodeJoin.Remove(lc.ActorId, out var epMeta))
                                activeCrossSiteLcMeta[lc.EventId] = epMeta;
                            if (inBaseline) basePop--;
                            else departures++;
                        }
                        break;
                    case "birth":
                        if (entry.NextSite == query.CommunityId && activePop.Add(lc.ActorId))
                        {
                            activeEpisodeJoin.Remove(lc.ActorId);
                            if (inBaseline) basePop++;
                            else births++;
                        }
                        else if (entry.NextSite != query.CommunityId && lc.HomeSite != null && activePop.Remove(lc.ActorId))
                        {
                            if (activeEpisodeJoin.Remove(lc.ActorId, out var epMeta))
                                activeCrossSiteLcMeta[lc.EventId] = epMeta;
                            if (inBaseline) basePop--;
                            else departures++;
                        }
                        break;
                    case "arrive":
                        if (entry.NextSite == query.CommunityId && activePop.Add(lc.ActorId))
                        {
                            activeEpisodeJoin.Remove(lc.ActorId);
                            if (inBaseline) basePop++;
                            else arrivals++;
                        }
                        else if ((entry.PrevSite == query.CommunityId || lc.HomeSite != null) && activePop.Remove(lc.ActorId))
                        {
                            if (activeEpisodeJoin.Remove(lc.ActorId, out var epMeta))
                                activeCrossSiteLcMeta[lc.EventId] = epMeta;
                            if (inBaseline) basePop--;
                            else departures++;
                        }
                        break;
                    case "stage":
                    case "assignGuardian":
                    case "handoffCare":
                        if (entry.NextSite == query.CommunityId && entry.PrevSite != entry.NextSite)
                        {
                            if (activePop.Add(lc.ActorId))
                            {
                                activeEpisodeJoin.Remove(lc.ActorId);
                                if (inBaseline) basePop++;
                                else arrivals++;
                            }
                        }
                        else if (entry.NextSite != query.CommunityId &&
                                 (entry.PrevSite == query.CommunityId || lc.HomeSite != null) &&
                                 activePop.Remove(lc.ActorId))
                        {
                            if (activeEpisodeJoin.Remove(lc.ActorId, out var epMeta))
                                activeCrossSiteLcMeta[lc.EventId] = epMeta;
                            if (inBaseline) basePop--;
                            else departures++;
                        }
                        break;
                    case "migrate":
                        if (activePop.Remove(lc.ActorId))
                        {
                            if (activeEpisodeJoin.Remove(lc.ActorId, out var epMeta))
                                activeCrossSiteLcMeta[lc.EventId] = epMeta;
                            if (inBaseline) basePop--;
                            else departures++;
                        }
                        break;
                    case "death":
                        if (activePop.Remove(lc.ActorId))
                        {
                            if (activeEpisodeJoin.Remove(lc.ActorId, out var epMeta))
                                activeCrossSiteLcMeta[lc.EventId] = epMeta;
                            if (inBaseline) basePop--;
                            else deaths++;
                        }
                        break;
                }
            }
        }
        int closingPop = activePop.Count;
        bool popReconciled = basePop + seeds + births + arrivals - deaths - departures == closingPop;

        // 4. Gather candidates from all 5 sources with visibility checked BEFORE deduplication.
        List<VisitCandidate> candidates = [];
        HashSet<string> seenCandidateIds = new(StringComparer.Ordinal);
        List<string> curWitnessedIds = [];
        List<string> curTickEventIds = [];

        foreach (var (f, idx) in sources.CommFacts)
        {
            if (f.Kind is "setAccess" or "retract") continue;
            string? basis = ResolveVisibilityBasis(
                query.Audience, query.ViewerId, f.Visibility, f.Witnesses!, f.EvidenceIds!, asOf, through);
            if (basis == null) continue;
            if (f.Tick == asOf && !IsRetractedAt(f.EventId, asOf)) curTickEventIds.Add(f.EventId);
            if (f.Visibility == "witnessed" && !IsRetractedAt(f.EventId, asOf)) curWitnessedIds.Add(f.EventId);
            if (IsRetractedAt(f.EventId, asOf)) continue;
            if (!seenCandidateIds.Add(f.EventId)) continue;

            string[] actors = new[] { f.ActorId, f.RelatedActorId }
                .Where(a => a != null).Select(a => a!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            bool inWindow = IsItemInWindow(f.EventId, f.Tick, f.Visibility, "community", idx, idx);
            candidates.Add(new(
                f.EventId, f.Tick, "community", ClassifyCommunityFactCategory(f), f.Kind, f.Salience,
                f.Summary ?? DefaultSummary(f), f.Visibility, basis, actors,
                VisibleEvidenceIds(query.CommunityId, query.Audience, query.ViewerId, f.EvidenceIds!, asOf, through, isProtectedEvidence, canViewerSeeProtectedEvidence),
                f.TargetId, f.Outcome, idx, inWindow, f, null, null, null));
        }

        foreach (var (ce, idx) in sources.ChronEntries)
        {
            string? basis = query.Audience == "world"
                ? "world"
                : ce.Visibility == "public"
                    ? "public"
                    : query.Audience == "authorized" && query.ViewerId != null
                        ? ResolveVisibilityBasis(query.Audience, query.ViewerId, "witnessed", ce.Witnesses!,
                            ce.EvidenceIds!.Append(ce.EntryId).ToArray(), asOf, through)
                        : null;
            if (basis == null) continue;
            if (ce.Tick == asOf) curTickEventIds.Add(ce.EntryId);
            if (ce.Visibility != "public") curWitnessedIds.Add(ce.EntryId);
            if (!seenCandidateIds.Add(ce.EntryId)) continue;

            bool inWindow = IsItemInWindow(ce.EntryId, ce.Tick, ce.Visibility == "public" ? "public" : "witnessed",
                "chronicle", idx, null);
            candidates.Add(new(
                ce.EntryId, ce.Tick, "chronicle", "significant", ce.Kind, ce.Salience,
                ce.Summary, ce.Visibility, basis, [.. ce.Actors!],
                VisibleEvidenceIds(query.CommunityId, query.Audience, query.ViewerId, ce.EvidenceIds!, asOf, through, isProtectedEvidence, canViewerSeeProtectedEvidence),
                null, null, idx, inWindow, null, null, null, null));
        }

        string defaultLcBasis = query.Audience == "world" ? "world" : "public";
        foreach (var (ev, prevSite, nextSite, idx, isCrossSite) in sources.LcEvents)
        {
            bool witnessedOnlyCrossSite = false;
            string? crossSiteBasis = null;
            if (isCrossSite)
            {
                if (!activeCrossSiteLcMeta.TryGetValue(ev.EventId, out var epMeta)) continue;
                witnessedOnlyCrossSite = epMeta.Visibility != "public";
                crossSiteBasis = epMeta.Basis;
            }
            if (ev.Tick == asOf) curTickEventIds.Add(ev.EventId);
            if (witnessedOnlyCrossSite) curWitnessedIds.Add(ev.EventId);
            if (!seenCandidateIds.Add(ev.EventId)) continue;
            string itemVis = witnessedOnlyCrossSite ? "witnessed" : "public";
            string basis = crossSiteBasis ?? defaultLcBasis;
            string[] actors = new[] { ev.ActorId, ev.GuardianId }
                .Where(a => a != null).Select(a => a!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            string cat = ClassifyLifecycleCategory(ev, prevSite, nextSite, isCrossSite);
            string kind = "lifecycle." + ev.Kind;
            string summary = ev.Reason ?? $"Lifecycle {ev.Kind} for {ev.ActorId}.";
            bool inWindow = IsItemInWindow(ev.EventId, ev.Tick, itemVis, "lifecycle", idx, null);
            candidates.Add(new(
                ev.EventId, ev.Tick, "lifecycle", cat, kind, 60, summary, itemVis, basis,
                actors, [], null, ev.Stage ?? ev.Kind, idx, inWindow, null, null, null, null));
        }

        foreach (var (ev, prevSite, nextSite, idx) in sources.HhEvents)
        {
            if (ev.Tick == asOf) curTickEventIds.Add(ev.EventId);
            if (!seenCandidateIds.Add(ev.EventId)) continue;
            string basis = query.Audience == "world" ? "world" : "public";
            string[] actors = new[] { ev.ActorId, ev.DependentId, ev.CaregiverId }
                .Where(a => a != null).Select(a => a!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            string cat = ev.Kind == "relocate" ? "move" : "household";
            string kind = "household." + ev.Kind;
            bool inWindow = IsItemInWindow(ev.EventId, ev.Tick, "public", "household", idx, null);
            candidates.Add(new(
                ev.EventId, ev.Tick, "household", cat, kind, 40, $"Household {ev.HouseholdId} {ev.Kind}.",
                "public", basis, actors, [], ev.HouseholdId, ev.Kind, idx, inWindow, null, ev, prevSite, nextSite));
        }

        foreach (var (enc, idx) in sources.DipEncounters)
        {
            string vis = enc.WitnessActorIds.Length > 0 ? "witnessed" : "public";
            string[] wit = enc.WitnessActorIds.Order(StringComparer.Ordinal).ToArray();
            string? basis = ResolveVisibilityBasis(query.Audience, query.ViewerId, vis, wit, [enc.EncounterId], asOf, through);
            if (basis == null) continue;
            if (enc.Tick == asOf) curTickEventIds.Add(enc.EncounterId);
            if (vis == "witnessed") curWitnessedIds.Add(enc.EncounterId);
            if (!seenCandidateIds.Add(enc.EncounterId)) continue;

            string[] actors = enc.Sides
                .SelectMany(side => side.ParticipantActorIds)
                .Concat(wit)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
            string summary = enc.Reason ?? $"Defense encounter {enc.Category}: {enc.Outcome}.";
            bool inWindow = IsItemInWindow(enc.EncounterId, enc.Tick, vis, "diplomacy", idx, null, DipTickEntryHash(enc));
            candidates.Add(new(
                enc.EncounterId, enc.Tick, "diplomacy", "defense", "diplomacy." + enc.Category, 75,
                summary, vis, basis, actors, [], enc.SiteId, enc.Outcome, idx, inWindow, null, null, null, null));
        }

        // 5. Compute RetractedEventIds visible at anchor and newly retracted in visit window.
        List<string> retractedInWindow = [];
        List<string> curRetractedIds = [];
        foreach (var (r, rIdx) in sources.CommFacts)
        {
            if (r.Kind != "retract") continue;
            if (!byId.TryGetValue(r.RetractsEventId!, out var target) || target.CommunityId != query.CommunityId)
                continue;
            string? visTarget = ResolveVisibilityBasis(
                query.Audience, query.ViewerId, target.Visibility, target.Witnesses!, target.EvidenceIds!, asOf, through);
            if (visTarget == null) continue;
            curRetractedIds.Add(target.EventId);
            if (!incremental) continue;

            bool retractAfterAnchor = r.Tick > decoded!.AnchorTick ||
                (r.Tick == decoded.AnchorTick && (!exactSeqAtAnchor || rIdx >= anchorCommKept));
            if (!retractAfterAnchor) continue;
            if (IsBeforeOrAtPermCut(r.Tick, rIdx)) continue;

            // Only emit retraction notice for targets that existed and were visible to this reader at the anchor.
            bool targetBeforeAnchor = target.Tick < decoded.AnchorTick ||
                (target.Tick == decoded.AnchorTick &&
                 (exactSeqAtAnchor
                     ? cfIdxById.TryGetValue(target.EventId, out int targetCommIdx) && targetCommIdx < anchorCommKept
                     : anchorTickSet != null && anchorTickSet.Contains(target.EventId)));
            if (!targetBeforeAnchor) continue;
            if (target.Visibility != "public" &&
                (anchorWitnessedSet == null || !anchorWitnessedSet.Contains(target.EventId)))
                continue;
            if (decoded.AnchorRetractedIds != null && decoded.AnchorRetractedIds.Contains(target.EventId, StringComparer.Ordinal))
                continue;
            retractedInWindow.Add(target.EventId);
        }
        retractedInWindow.Sort(StringComparer.Ordinal);

        // 6. Build visit items, category counts, OccupationDeltas, and HouseholdDeltas.
        var lastVisibleOcc = new Dictionary<string, string>(StringComparer.Ordinal);
        List<VisitOccupationDeltaView> occDeltas = [];
        foreach (var (f, idx) in sources.CommFacts)
        {
            if (IsRetractedAt(f.EventId, asOf)) continue;
            if (InRevokedWindow(f.Tick, idx)) continue;
            if (ResolveVisibilityBasis(query.Audience, query.ViewerId, f.Visibility, f.Witnesses!, f.EvidenceIds!, asOf, through) == null)
                continue;
            string? newOcc = f.Kind == "setOccupation"
                ? f.Occupation
                : f.Kind is "joinCommunity" or "death"
                    ? f.Occupation
                    : null;
            if (newOcc == null || f.ActorId == null) continue;
            string? prevOcc = lastVisibleOcc.GetValueOrDefault(f.ActorId);
            lastVisibleOcc[f.ActorId] = newOcc;

            if (f.Kind is "setOccupation" or "joinCommunity" &&
                IsItemInWindow(f.EventId, f.Tick, f.Visibility, "community", idx, idx) &&
                (query.MinSalience == null || f.Salience >= query.MinSalience.Value))
            {
                occDeltas.Add(new(f.ActorId, ActorDisplayName(f.ActorId, identities), prevOcc, newOcc, f.Tick, f.EventId));
            }
        }

        // Group HouseholdDeltas for in-window household items.
        var hhActiveMembers = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var hhDissolveRemoved = new HashSet<string>(StringComparer.Ordinal);
        if (householdEvents != null)
        {
            foreach (var he in householdEvents)
            {
                if (he.Tick > asOf) break;
                switch (he.Kind)
                {
                    case "form":
                        if (he.ActorId != null)
                            hhActiveMembers[he.HouseholdId] = new HashSet<string>(StringComparer.Ordinal) { he.ActorId };
                        break;
                    case "join":
                        if (he.ActorId != null && hhActiveMembers.TryGetValue(he.HouseholdId, out var jm))
                            jm.Add(he.ActorId);
                        break;
                    case "leave":
                        if (he.ActorId != null && hhActiveMembers.TryGetValue(he.HouseholdId, out var lm))
                            lm.Remove(he.ActorId);
                        break;
                    case "dissolve":
                        if (he.ActorId != null &&
                            hhActiveMembers.TryGetValue(he.HouseholdId, out var dm) &&
                            dm.Count == 1 &&
                            dm.Remove(he.ActorId))
                        {
                            hhDissolveRemoved.Add(he.EventId);
                        }
                        break;
                }
            }
        }
        var hhGroups = new Dictionary<string, List<(HouseholdEvent Ev, string? PrevSite, string? NextSite)>>(StringComparer.Ordinal);
        foreach (var c in candidates)
        {
            if (!c.InWindow || c.HhEvent is not { } he) continue;
            if (query.MinSalience != null && c.Salience < query.MinSalience.Value) continue;
            if (!hhGroups.TryGetValue(he.HouseholdId, out var list))
                hhGroups[he.HouseholdId] = list = [];
            list.Add((he, c.HhPrevSite, c.HhNextSite));
        }
        List<VisitHouseholdDeltaView> hhDeltas = [];
        foreach (var (hhId, evList) in hhGroups.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var joined = new HashSet<string>(StringComparer.Ordinal);
            var left = new HashSet<string>(StringComparer.Ordinal);
            bool anyForm = false, anyDissolve = false, anyReloc = false, anyMember = false;
            string relocAction = "relocated_in";
            long maxHhTick = 0;
            List<string> evIds = [];
            foreach (var (he, prevSite, nextSite) in evList)
            {
                if (he.Tick > maxHhTick) maxHhTick = he.Tick;
                evIds.Add(he.EventId);
                switch (he.Kind)
                {
                    case "form":
                        anyForm = true;
                        if (he.ActorId != null) { if (!left.Remove(he.ActorId)) joined.Add(he.ActorId); }
                        break;
                    case "join":
                        anyMember = true;
                        if (he.ActorId != null) { if (!left.Remove(he.ActorId)) joined.Add(he.ActorId); }
                        break;
                    case "leave":
                        anyMember = true;
                        if (he.ActorId != null) { if (!joined.Remove(he.ActorId)) left.Add(he.ActorId); }
                        break;
                    case "dissolve":
                        anyDissolve = true;
                        if (he.ActorId != null && hhDissolveRemoved.Contains(he.EventId)) { if (!joined.Remove(he.ActorId)) left.Add(he.ActorId); }
                        break;
                    case "relocate":
                        anyReloc = true;
                        relocAction = nextSite == query.CommunityId ? "relocated_in" : "relocated_out";
                        break;
                }
            }
            string action = anyDissolve ? "dissolved"
                : anyForm ? "formed"
                : anyReloc ? relocAction
                : anyMember ? "membership_changed"
                : "care_changed";
            hhDeltas.Add(new(
                hhId,
                action,
                joined.Order(StringComparer.Ordinal).ToArray(),
                left.Order(StringComparer.Ordinal).ToArray(),
                joined.Count - left.Count,
                maxHhTick,
                evIds.ToArray()));
        }

        List<CommunityVisitItem> visitItems = [];
        int sigCount = 0, moveCount = 0, birthCount = 0, deathCount = 0,
            partCount = 0, adoptCount = 0, guardCount = 0, workCount = 0,
            buildCount = 0, defCount = 0;

        foreach (var c in candidates)
        {
            if (!c.InWindow) continue;
            if (query.MinSalience != null && c.Salience < query.MinSalience.Value) continue;
            switch (c.Category)
            {
                case "move": moveCount++; break;
                case "birth": birthCount++; break;
                case "death": deathCount++; break;
                case "partnership": partCount++; break;
                case "adoption": adoptCount++; break;
                case "guardian": guardCount++; break;
                case "work": workCount++; break;
                case "building": buildCount++; break;
                case "household": break;
                case "occupation": break;
                case "defense": defCount++; break;
                default: sigCount++; break;
            }
            visitItems.Add(new(
                c.EventId, c.Tick, c.Source, c.Category, c.Kind, c.Salience,
                c.Summary, c.Visibility, c.Basis, c.Actors, c.EvidenceIds, c.TargetId, c.Outcome));
        }
        int hhCount = hhDeltas.Count;
        int occCount = occDeltas.Count;
        visitItems.Sort(CompareVisitItems);

        // 7. Page items and emit next cursor (page continuation vs finalized visit anchor).
        IEnumerable<CommunityVisitItem> sliceSource = decoded?.IsPageCursor == true && decoded.PageLastTick != null
            ? visitItems.Where(i => AfterVisitCursor(i, decoded.PageLastTick.Value, decoded.PageLastId!, decoded.PageLastSource!))
            : visitItems;
        var taken = sliceSource.Take(limit + 1).ToArray();
        bool hasMore = taken.Length > limit;
        if (hasMore) taken = taken[..limit];

        bool unchanged = decoded != null &&
            !decoded.IsPageCursor &&
            !historyGap &&
            visitItems.Count == 0 &&
            retractedInWindow.Count == 0 &&
            hhDeltas.Count == 0 &&
            occDeltas.Count == 0 &&
            seeds == 0 &&
            births == 0 &&
            arrivals == 0 &&
            deaths == 0 &&
            departures == 0;

        string? nextCursor;
        if (hasMore)
        {
            var last = taken[^1];
            bool initPage = decoded == null || (decoded.IsPageCursor && decoded.PageIsInitialVisit);
            nextCursor = EncodeVisitCursor(new(
                CurrentContractVersion,
                "visitSummary",
                query.World,
                query.CommunityId,
                query.Audience,
                initPage ? 0 : decoded!.AnchorTick,
                initPage ? 0 : decoded!.CommTotalEver,
                initPage ? 0 : decoded!.CommFoldedSeen,
                initPage ? 0 : decoded!.ChronCount,
                initPage ? 0 : decoded!.LcCount,
                initPage ? 0 : decoded!.HhCount,
                initPage ? 0 : decoded!.DipTotalEver,
                initPage ? 0 : decoded!.DipFoldedSeen,
                initPage ? "" : decoded!.PrefixFingerprint,
                true,
                initPage,
                query.ViewerId,
                query.MinSalience,
                initPage ? null : decoded!.AnchorWitnessedIds,
                initPage ? null : decoded!.AnchorTickEventIds,
                initPage ? null : decoded!.AnchorRetractedIds,
                effectiveBaselineTick,
                asOf,
                last.Tick,
                last.EventId,
                last.Source,
                gapReason,
                retainedFromTick,
                rewoundFromTick,
                initPage ? 0 : decoded!.AnchorPermStructuralCount,
                initPage ? null : decoded!.AnchorDipTickHashes));
        }
        else
        {
            curWitnessedIds.Sort(StringComparer.Ordinal);
            curTickEventIds.Sort(StringComparer.Ordinal);
            curRetractedIds.Sort(StringComparer.Ordinal);
            int curPermStructuralCount = query.ViewerId == null
                ? 0
                : sources.CommFacts.Count(x =>
                    x.Fact.ActorId == query.ViewerId &&
                    x.Fact.Kind is ("setAccess" or "joinCommunity" or "leaveCommunity" or "death") &&
                    (x.Fact.Kind == "setAccess" || !IsRetractedAt(x.Fact.EventId, asOf)));
            int curDipBeforeCount = sources.DipEncounters.Count(x => x.Enc.Tick < asOf);
            string[] curDipAnchorHashes = sources.DipEncounters
                .Where(x => x.Enc.Tick == asOf)
                .Select(x => DipTickEntryHash(x.Enc))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
            nextCursor = EncodeVisitCursor(new(
                CurrentContractVersion,
                "visitSummary",
                query.World,
                query.CommunityId,
                query.Audience,
                asOf,
                curCommTotalEver,
                commFloorCount,
                curChronCount,
                curLcCount,
                curHhCount,
                curDipTotalEver,
                diplomacyFoldedEncounters,
                ComputePrefixFingerprint(
                    sources, asOf, sources.CommFacts.Count, curChronCount, curLcCount, curHhCount, curDipBeforeCount),
                false,
                false,
                query.ViewerId,
                query.MinSalience,
                curWitnessedIds.Count == 0 ? null : curWitnessedIds.Distinct(StringComparer.Ordinal).ToArray(),
                curTickEventIds.Distinct(StringComparer.Ordinal).ToArray(),
                curRetractedIds.Count == 0 ? null : curRetractedIds.Distinct(StringComparer.Ordinal).ToArray(),
                AnchorPermStructuralCount: curPermStructuralCount,
                AnchorDipTickHashes: curDipAnchorHashes.Length == 0 ? null : curDipAnchorHashes));
        }

        return new(
            CurrentContractVersion,
            query.World,
            query.CommunityId,
            query.Audience,
            effectiveBaselineTick,
            asOf,
            true,
            unchanged,
            historyGap,
            gapReason,
            retainedFromTick,
            rewoundFromTick,
            visitItems.Count,
            hasMore,
            new(effectiveBaselineTick, asOf, basePop, seeds, births, arrivals, deaths, departures, closingPop, closingPop - basePop, popReconciled),
            new(sigCount, moveCount, birthCount, deathCount, partCount, adoptCount, guardCount, workCount, buildCount,
                hhCount, occCount, defCount, hhDeltas.ToArray(), occDeltas.ToArray(), retractedInWindow.ToArray()),
            taken,
            nextCursor,
            null);
    }
}
