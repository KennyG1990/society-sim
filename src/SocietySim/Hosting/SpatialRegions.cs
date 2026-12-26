using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record AffiliationWeight(string AffiliationId, int Weight);

public sealed record RegionDefRequest(
    string EventId,
    long Tick,
    string RegionId,
    int Weight = 100,
    int MaxInfluence = 100,
    int CaptureThreshold = 80,
    int HoldThreshold = 50,
    int ContestThreshold = 30,
    int DecayPerTick = 2,
    int SpilloverBps = 0,
    bool GateOperations = false,
    bool GateFacilities = false,
    bool GateTransit = false,
    bool AllowNeutralAccess = true,
    bool AllowContestedAccess = false,
    string[]? AllowedAffiliations = null,
    string[]? SiteIds = null,
    string? InitialControllerId = null,
    int? InitialInfluence = null,
    string[]? Tags = null);

public sealed record RegionEdgeRequest(
    string EventId,
    long Tick,
    string EdgeId,
    string FromRegionId,
    string ToRegionId,
    int Cost = 1,
    bool Open = true,
    bool Bidirectional = false,
    int? SpilloverBps = null,
    string? BlockadeReason = null,
    string[]? Tags = null);

public sealed record RegionEdgeUpdateRequest(
    string EventId,
    long Tick,
    string EdgeId,
    bool? Open = null,
    int? Cost = null,
    int? SpilloverBps = null,
    bool ClearSpilloverOverride = false,
    string? BlockadeReason = null,
    bool ClearBlockadeReason = false);

public sealed record RegionPolicyRequest(
    string EventId,
    long Tick,
    string RegionId,
    int? Weight = null,
    int? MaxInfluence = null,
    int? CaptureThreshold = null,
    int? HoldThreshold = null,
    int? ContestThreshold = null,
    int? DecayPerTick = null,
    int? SpilloverBps = null,
    bool? GateOperations = null,
    bool? GateFacilities = null,
    bool? GateTransit = null,
    bool? AllowNeutralAccess = null,
    bool? AllowContestedAccess = null,
    string[]? AllowedAffiliations = null,
    bool ClearAllowedAffiliations = false);

public sealed record RegionSiteBindRequest(
    string EventId,
    long Tick,
    string RegionId,
    string SiteId,
    string Action = "bind");

public sealed record RegionPresenceRequest(
    string EventId,
    long Tick,
    string RegionId,
    string AffiliationId,
    int Weight,
    string? Source = null,
    string? Reason = null);

public sealed record RegionAdvanceRequest(
    string EventId,
    long Tick);

public sealed record RegionAccessQuery(
    string ActionKind = "operation",
    string? ActorId = null,
    string? AffiliationId = null,
    string? RegionId = null,
    string? SiteId = null);

public sealed record RegionRouteQuery(
    string FromRegionId,
    string ToRegionId,
    string? ActorId = null,
    string? AffiliationId = null,
    bool RespectGating = false);

public sealed record RegionStatusQuery(
    string? RegionId = null,
    string? SiteId = null,
    string? AffiliationId = null,
    string? State = null,
    bool IncludeHistory = false);

public sealed record RegionTransitionView(
    long Sequence,
    long Tick,
    string RegionId,
    string PreviousState,
    string NewState,
    string Trigger,
    string? PreviousControllerId = null,
    string? NewControllerId = null);

public sealed record RegionAdvanceResult(
    bool Applied,
    long Tick,
    RegionTransitionView[] Transitions);

public sealed record RegionView(
    string RegionId,
    int Weight,
    string State,
    long LastStateChangeTick,
    int MaxInfluence,
    int CaptureThreshold,
    int HoldThreshold,
    int ContestThreshold,
    int DecayPerTick,
    int SpilloverBps,
    bool GateOperations,
    bool GateFacilities,
    bool GateTransit,
    bool AllowNeutralAccess,
    bool AllowContestedAccess,
    string[] AllowedAffiliations,
    string[] SiteIds,
    string[] Tags,
    AffiliationWeight[] Presence,
    AffiliationWeight[] Influences,
    AffiliationWeight[] IncomingSpillover,
    string? ControllerId = null,
    string? LastControllerId = null);

public sealed record RegionEdgeView(
    string EdgeId,
    string FromRegionId,
    string ToRegionId,
    int Cost,
    bool Open,
    bool Bidirectional,
    long UpdatedTick,
    string[] Tags,
    int? SpilloverBps = null,
    string? BlockadeReason = null);

public sealed record RegionAccessView(
    bool Allowed,
    string Reason,
    bool Gated,
    string? RegionId = null,
    string? State = null,
    string? ControllerId = null,
    string? MatchedAffiliationId = null);

public sealed record RegionRouteView(
    bool Reachable,
    long TotalCost,
    string[] RegionIds,
    string[] EdgeIds,
    string? BlockedReason = null);

public sealed record RegionStatusView(
    long Tick,
    long TransitionSequence,
    RegionView[] Regions,
    RegionEdgeView[] Edges,
    RegionTransitionView[]? RecentTransitions = null);

internal sealed record RegionSavedState(
    string RegionId,
    int Weight,
    string State,
    long LastStateChangeTick,
    int MaxInfluence,
    int CaptureThreshold,
    int HoldThreshold,
    int ContestThreshold,
    int DecayPerTick,
    int SpilloverBps,
    bool GateOperations,
    bool GateFacilities,
    bool GateTransit,
    bool AllowNeutralAccess,
    bool AllowContestedAccess,
    string[] AllowedAffiliations,
    string[] SiteIds,
    string[] Tags,
    AffiliationWeight[] Presence,
    AffiliationWeight[] Influences,
    string? ControllerId = null,
    string? LastControllerId = null);

internal sealed record RegionEventRecord(
    string EventId,
    long Tick,
    string Kind,
    string RequestHash,
    RegionAdvanceResult? AdvanceResult = null);

internal sealed record RegionsImage(
    long Tick,
    long TransitionSequence,
    RegionSavedState[] Regions,
    RegionEdgeView[] Edges,
    RegionTransitionView[] RecentTransitions,
    RegionEventRecord[] Events,
    string Digest);

internal sealed class RegionsBook
{
    internal const long MaxTick = 1_000_000_000_000L;
    internal const int MaxRegions = 512;
    internal const int MaxEdges = 2_048;
    internal const int MaxSitesPerRegion = 128;
    internal const int MaxTagsPerRegion = 32;
    internal const int MaxTagsPerEdge = 16;
    internal const int MaxAllowedAffiliations = 64;
    internal const int MaxDistinctAffiliations = 256;
    private static readonly Limit RegionLimit = new("regions", MaxRegions);
    private static readonly Limit EdgeLimit = new("regionEdges", MaxEdges);
    private static readonly Limit RegionSiteLimit = new("regionSites", MaxSitesPerRegion, "region");
    private static readonly Limit RegionAffiliationLimit = new("regionAffiliations", MaxDistinctAffiliations);
    internal LimitUse[] Limits() =>
    [
        RegionLimit.Use(regions.Count), EdgeLimit.Use(edges.Count),
        RegionSiteLimit.Fullest(regions.Select(r => (r.Key, r.Value.SiteIds.Count))), RegionAffiliationLimit.Use(CountDistinctActiveAffiliations())
    ];
    internal const int MaxPresenceWeight = 1_000_000;
    internal const int MaxInfluenceCap = 1_000_000;
    internal const int MaxWeight = 10_000;
    internal const int MaxCost = 10_000;
    internal const int MaxSpilloverBps = 20_000;
    internal const int MaxTransitionHistory = 1_024;
    internal const int MaxEvents = 65_536;
    private const int CycleDetectionThreshold = 256;

    private static readonly JsonSerializerOptions DigestJson = new(JsonSerializerDefaults.Web);

    private sealed class RegionRuntime
    {
        public required string RegionId;
        public int Weight;
        public required string State;
        public string? ControllerId;
        public string? LastControllerId;
        public long LastStateChangeTick;
        public int MaxInfluence;
        public int CaptureThreshold;
        public int HoldThreshold;
        public int ContestThreshold;
        public int DecayPerTick;
        public int SpilloverBps;
        public bool GateOperations;
        public bool GateFacilities;
        public bool GateTransit;
        public bool AllowNeutralAccess;
        public bool AllowContestedAccess;
        public required string[] AllowedAffiliations;
        public required SortedSet<string> SiteIds;
        public required string[] Tags;
        public required Dictionary<string, int> Presence;
        public required Dictionary<string, int> Influences;
    }

    private readonly Dictionary<string, RegionRuntime> regions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegionEdgeView> edges = new(StringComparer.Ordinal);
    private readonly Dictionary<(string From, string To), string> directedEdgeMap = new();
    private readonly Dictionary<string, string> siteToRegion = new(StringComparer.Ordinal);
    private readonly List<RegionTransitionView> recentTransitions = [];
    private readonly Dictionary<string, RegionEventRecord> eventLog = new(StringComparer.Ordinal);
    private readonly EventAges eventAges = new();

    internal long Tick { get; private set; }
    internal long TransitionSequence { get; private set; }

    internal bool HasEvent(string eventId) => eventLog.ContainsKey(eventId);
    internal bool HasRegion(string regionId) => regions.ContainsKey(regionId);
    internal string? RegionOfSite(string siteId) => siteToRegion.TryGetValue(siteId, out var r) ? r : null;
    internal IEnumerable<string> SitesInRegion(string regionId)
    {
        foreach (var (siteId, boundRegion) in siteToRegion)
            if (boundRegion == regionId)
                yield return siteId;
    }

    private static void Require([DoesNotReturnIf(false)] bool ok, string message)
    {
        if (!ok) throw new ArgumentException(message);
    }

    private static string RequestHash(object payload) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload, DigestJson)));

    private void ValidateClock(long atTick)
    {
        Require(atTick is >= 0 and <= MaxTick, "Invalid regions tick.");
        Require(atTick >= Tick, "Regions clock cannot move backward.");
    }

    private void EnsureEventCapacity(long tick)
    {
        // A dropped event loses its repeat protection, so its tick must have passed: the clock check then refuses a repeat.
        if (eventLog.Count >= MaxEvents && !eventAges.AnyBefore(tick))
            throw new InvalidOperationException("Regions event capacity reached.");
    }

    private bool CheckReplay(string eventId, string kind, string hash, out RegionAdvanceResult? priorAdvance)
    {
        priorAdvance = null;
        if (!eventLog.TryGetValue(eventId, out var prev)) return false;
        if (prev.Kind != kind || prev.RequestHash != hash)
            throw new ArgumentException("Conflicting regions eventId replay.");
        priorAdvance = prev.AdvanceResult;
        return true;
    }

    private void RecordEvent(string eventId, long tick, string kind, string hash, RegionAdvanceResult? advance = null)
    {
        EnsureEventCapacity(tick);
        if (eventLog.Count >= MaxEvents) eventLog.Remove(eventAges.TakeOldest());
        eventLog.Add(eventId, new(eventId, tick, kind, hash, advance));
        eventAges.Add(eventId, tick);
    }

    private static string[] NormalizeUniqueIds(string[]? input, int maxCount, string paramName)
    {
        if (input == null || input.Length == 0) return [];
        Require(input.Length <= maxCount, $"Exceeded maximum {paramName} limit.");
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string item in input)
        {
            ModuleCatalog.CheckId(item, paramName);
            Require(set.Add(item), $"Duplicate entry in {paramName}.");
        }
        return [.. set];
    }

    private static void ValidateThresholds(
        int maxInf, int capture, int hold, int contest, int decay, int spilloverBps)
    {
        Require(maxInf is >= 1 and <= MaxInfluenceCap, "Invalid maxInfluence.");
        Require(contest >= 1 && contest <= hold && hold <= capture && capture <= maxInf,
            "Invalid region thresholds: require 1 <= contestThreshold <= holdThreshold <= captureThreshold <= maxInfluence.");
        Require(decay is >= 0 and <= MaxInfluenceCap, "Invalid decayPerTick.");
        Require(spilloverBps is >= 0 and <= MaxSpilloverBps, "Invalid spilloverBps.");
    }

    private int CountDistinctActiveAffiliations(string? candidateAffiliation = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in regions.Values)
        {
            foreach (string a in r.Presence.Keys) seen.Add(a);
            foreach (string a in r.Influences.Keys) seen.Add(a);
            if (r.ControllerId != null) seen.Add(r.ControllerId);
        }
        if (candidateAffiliation != null) seen.Add(candidateAffiliation);
        return seen.Count;
    }

    private static (string State, string? ControllerId) EvaluateRegionState(
        RegionRuntime r, string prevState, string? prevController)
    {
        string? firstAff = null;
        int firstInf = 0;
        int contenderCount = 0;
        foreach (var kv in r.Influences)
        {
            if (kv.Value < r.ContestThreshold) continue;
            contenderCount++;
            if (contenderCount >= 2)
                return ("contested", null);
            firstAff = kv.Key;
            firstInf = kv.Value;
        }
        if (contenderCount == 0 || firstAff == null)
            return ("neutral", null);

        if (firstInf >= r.CaptureThreshold)
            return ("controlled", firstAff);
        if (firstInf < r.HoldThreshold)
            return ("neutral", null);

        if (prevState == "controlled" && prevController == firstAff)
            return ("controlled", firstAff);
        if (prevState == "contested")
            return ("contested", null);
        return ("neutral", null);
    }

    private Dictionary<string, Dictionary<string, long>> ComputeIncomingSpillover()
    {
        var incoming = new Dictionary<string, Dictionary<string, long>>(regions.Count, StringComparer.Ordinal);
        foreach (var e in edges.Values)
        {
            if (!e.Open) continue;
            AddEdgeSpill(e.FromRegionId, e.ToRegionId, e.SpilloverBps, incoming);
            if (e.Bidirectional)
                AddEdgeSpill(e.ToRegionId, e.FromRegionId, e.SpilloverBps, incoming);
        }
        return incoming;
    }

    private void AddEdgeSpill(
        string fromId,
        string toId,
        int? edgeSpillOverride,
        Dictionary<string, Dictionary<string, long>> incoming)
    {
        var src = regions[fromId];
        if (src.State != "controlled" || src.ControllerId == null) return;
        int bps = edgeSpillOverride ?? src.SpilloverBps;
        if (bps <= 0) return;
        long raw = (long)src.Weight * bps / 10_000L;
        if (raw <= 0) return;
        long spill = Math.Min(MaxInfluenceCap, raw);
        if (!incoming.TryGetValue(toId, out var destMap))
        {
            destMap = new Dictionary<string, long>(StringComparer.Ordinal);
            incoming[toId] = destMap;
        }
        destMap[src.ControllerId] = Math.Min(MaxInfluenceCap, destMap.GetValueOrDefault(src.ControllerId) + spill);
    }

    private static void GatherRegionPressure(
        RegionRuntime r,
        Dictionary<string, long>? spillMap,
        Dictionary<string, long> pressureOut,
        HashSet<string> activeAffsOut)
    {
        pressureOut.Clear();
        activeAffsOut.Clear();
        foreach (var kv in r.Presence)
        {
            if (kv.Value <= 0) continue;
            pressureOut[kv.Key] = kv.Value;
            activeAffsOut.Add(kv.Key);
        }
        if (spillMap != null)
        {
            foreach (var kv in spillMap)
            {
                if (kv.Value <= 0) continue;
                pressureOut[kv.Key] = pressureOut.GetValueOrDefault(kv.Key) + kv.Value;
                activeAffsOut.Add(kv.Key);
            }
        }
        foreach (string a in r.Influences.Keys)
            activeAffsOut.Add(a);
    }

    private static long ComputeDeltaForAffiliation(
        RegionRuntime r,
        string aff,
        Dictionary<string, long> pressure)
    {
        long p = pressure.GetValueOrDefault(aff);
        long rival = 0;
        foreach (var kv in pressure)
        {
            if (kv.Key != aff && kv.Value > rival)
                rival = kv.Value;
        }
        if (rival > p)
            return -(rival - p) - (p == 0 ? r.DecayPerTick : 0L);
        if (p > 0)
            return p - (rival / 2);
        return -r.DecayPerTick;
    }

    private static long NextBoundarySteps(RegionRuntime r, int inf, long delta)
    {
        if (delta > 0)
        {
            if (inf >= r.MaxInfluence) return long.MaxValue;
            long target = inf < r.ContestThreshold ? r.ContestThreshold
                : inf < r.HoldThreshold ? r.HoldThreshold
                : inf < r.CaptureThreshold ? r.CaptureThreshold
                : r.MaxInfluence;
            return (target - inf + delta - 1) / delta;
        }
        if (delta < 0)
        {
            if (inf <= 0) return long.MaxValue;
            long d = -delta;
            long target = inf > r.CaptureThreshold - 1 ? r.CaptureThreshold - 1
                : inf > r.HoldThreshold - 1 ? r.HoldThreshold - 1
                : inf > r.ContestThreshold - 1 ? r.ContestThreshold - 1
                : 0L;
            return (inf - target + d - 1) / d;
        }
        return long.MaxValue;
    }

    private string BuildCanonicalDynamicKey(string[] orderedRegionIds)
    {
        var state = new object[orderedRegionIds.Length];
        for (int i = 0; i < orderedRegionIds.Length; i++)
        {
            var r = regions[orderedRegionIds[i]];
            state[i] = new
            {
                r.RegionId,
                r.State,
                r.ControllerId,
                r.LastControllerId,
                Influences = r.Influences
                    .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => new AffiliationWeight(kv.Key, kv.Value))
                    .ToArray()
            };
        }
        return RequestHash(state);
    }

    private void AppendRecentTransition(RegionTransitionView tv)
    {
        if (recentTransitions.Count >= MaxTransitionHistory)
            recentTransitions.RemoveAt(0);
        recentTransitions.Add(tv);
    }

    private void AppendResultTransition(List<RegionTransitionView> results, RegionTransitionView tv)
    {
        if (results.Count >= MaxTransitionHistory)
            results.RemoveAt(0);
        results.Add(tv);
    }

    private List<RegionTransitionView> AdvanceTo(long targetTick, HashSet<string> affectedRegionsOut)
    {
        var transitions = new List<RegionTransitionView>();
        if (targetTick <= Tick) return transitions;
        if (regions.Count == 0)
        {
            Tick = targetTick;
            return transitions;
        }

        string[] orderedIds = regions.Keys.Order(StringComparer.Ordinal).ToArray();
        var pressureBuf = new Dictionary<string, long>(StringComparer.Ordinal);
        var activeAffsBuf = new HashSet<string>(StringComparer.Ordinal);
        var regionDeltas = new Dictionary<string, List<(string Aff, int Inf, long Delta)>>(orderedIds.Length, StringComparer.Ordinal);
        Dictionary<string, (long Tick, long Seq)>? seenStates = null;
        bool cycleSkipped = false;
        int iterations = 0;

        while (Tick < targetTick)
        {
            iterations++;
            if (!cycleSkipped && iterations > CycleDetectionThreshold)
            {
                seenStates ??= new Dictionary<string, (long Tick, long Seq)>(StringComparer.Ordinal);
                string key = BuildCanonicalDynamicKey(orderedIds);
                if (seenStates.TryGetValue(key, out var prior))
                {
                    long period = Tick - prior.Tick;
                    long cycleTrans = TransitionSequence - prior.Seq;
                    long remainingPeriods = period > 0 ? (targetTick - Tick) / period : 0;
                    long keepPeriods = cycleTrans == 0 ? 1 : (MaxTransitionHistory + cycleTrans - 1) / cycleTrans + 1;
                    if (remainingPeriods > keepPeriods)
                    {
                        long skip = remainingPeriods - keepPeriods;
                        Tick += skip * period;
                        TransitionSequence += skip * cycleTrans;
                        seenStates.Clear();
                        cycleSkipped = true;
                        continue;
                    }
                }
                else
                {
                    seenStates[key] = (Tick, TransitionSequence);
                }
            }

            var incoming = ComputeIncomingSpillover();
            regionDeltas.Clear();
            long minK = long.MaxValue;

            foreach (string rid in orderedIds)
            {
                var r = regions[rid];
                incoming.TryGetValue(rid, out var spillMap);
                GatherRegionPressure(r, spillMap, pressureBuf, activeAffsBuf);
                if (activeAffsBuf.Count == 0) continue;

                var list = new List<(string Aff, int Inf, long Delta)>(activeAffsBuf.Count);
                foreach (string aff in activeAffsBuf)
                {
                    int curInf = r.Influences.GetValueOrDefault(aff);
                    long delta = ComputeDeltaForAffiliation(r, aff, pressureBuf);
                    if (delta != 0)
                    {
                        long k = NextBoundarySteps(r, curInf, delta);
                        if (k < minK) minK = k;
                    }
                    list.Add((aff, curInf, delta));
                }
                regionDeltas[rid] = list;
            }

            if (minK == long.MaxValue)
            {
                Tick = targetTick;
                break;
            }

            long step = Math.Min(targetTick - Tick, minK);
            Tick += step;

            foreach (var kv in regionDeltas)
            {
                var r = regions[kv.Key];
                foreach (var item in kv.Value)
                {
                    if (item.Delta == 0) continue;
                    long nextVal = Math.Clamp((long)item.Inf + step * item.Delta, 0L, r.MaxInfluence);
                    if (nextVal <= 0)
                        r.Influences.Remove(item.Aff);
                    else
                        r.Influences[item.Aff] = (int)nextVal;
                }
            }

            foreach (string rid in orderedIds)
            {
                var r = regions[rid];
                var (nextState, nextCtrl) = EvaluateRegionState(r, r.State, r.ControllerId);
                if (nextState != r.State || nextCtrl != r.ControllerId)
                {
                    TransitionSequence++;
                    var tv = new RegionTransitionView(
                        TransitionSequence, Tick, rid, r.State, nextState, "tick", r.ControllerId, nextCtrl);
                    r.State = nextState;
                    r.ControllerId = nextCtrl;
                    if (nextCtrl != null) r.LastControllerId = nextCtrl;
                    r.LastStateChangeTick = Tick;
                    AppendRecentTransition(tv);
                    AppendResultTransition(transitions, tv);
                    affectedRegionsOut.Add(rid);
                }
            }
        }

        return transitions;
    }

    private void CollectSitesForRegions(IEnumerable<string> regionIds, HashSet<string> sitesOut)
    {
        foreach (string rid in regionIds)
        {
            if (regions.TryGetValue(rid, out var r))
            {
                foreach (string s in r.SiteIds)
                    sitesOut.Add(s);
            }
        }
    }

    internal bool DefineRegion(
        RegionDefRequest req,
        out List<RegionTransitionView> transitions,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.RegionId, "regionId");
        transitions = [];
        wakeSites = new HashSet<string>(StringComparer.Ordinal);

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "defineRegion", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        RegionLimit.Require(regions.Count);
        Require(!regions.ContainsKey(req.RegionId), $"Region '{req.RegionId}' already exists.");
        Require(req.Weight is >= 1 and <= MaxWeight, "Region weight must be in 1..10000.");
        ValidateThresholds(req.MaxInfluence, req.CaptureThreshold, req.HoldThreshold, req.ContestThreshold,
            req.DecayPerTick, req.SpilloverBps);

        string[] allowedAffs = NormalizeUniqueIds(req.AllowedAffiliations, MaxAllowedAffiliations, "allowedAffiliations");
        string[] siteIds = NormalizeUniqueIds(req.SiteIds, MaxSitesPerRegion, "siteIds");
        string[] tags = NormalizeUniqueIds(req.Tags, MaxTagsPerRegion, "tags");
        foreach (string sid in siteIds)
            Require(!siteToRegion.ContainsKey(sid), $"Site '{sid}' is already bound to another region.");

        string initState = "neutral";
        string? initCtrl = null;
        var initInfMap = new Dictionary<string, int>(StringComparer.Ordinal);
        if (req.InitialControllerId != null)
        {
            ModuleCatalog.CheckId(req.InitialControllerId, "initialControllerId");
            int initInf = req.InitialInfluence ?? req.CaptureThreshold;
            Require(initInf >= req.CaptureThreshold && initInf <= req.MaxInfluence,
                "Initial influence must be between captureThreshold and maxInfluence.");
            RegionAffiliationLimit.Require(CountDistinctActiveAffiliations(req.InitialControllerId) - 1);
            initState = "controlled";
            initCtrl = req.InitialControllerId;
            initInfMap[req.InitialControllerId] = initInf;
        }
        else
        {
            Require(req.InitialInfluence == null, "InitialInfluence requires InitialControllerId.");
        }

        var affected = new HashSet<string>(StringComparer.Ordinal);
        transitions = AdvanceTo(req.Tick, affected);

        var siteSet = new SortedSet<string>(siteIds, StringComparer.Ordinal);
        var runtime = new RegionRuntime
        {
            RegionId = req.RegionId,
            Weight = req.Weight,
            State = initState,
            ControllerId = initCtrl,
            LastControllerId = initCtrl,
            LastStateChangeTick = req.Tick,
            MaxInfluence = req.MaxInfluence,
            CaptureThreshold = req.CaptureThreshold,
            HoldThreshold = req.HoldThreshold,
            ContestThreshold = req.ContestThreshold,
            DecayPerTick = req.DecayPerTick,
            SpilloverBps = req.SpilloverBps,
            GateOperations = req.GateOperations,
            GateFacilities = req.GateFacilities,
            GateTransit = req.GateTransit,
            AllowNeutralAccess = req.AllowNeutralAccess,
            AllowContestedAccess = req.AllowContestedAccess,
            AllowedAffiliations = allowedAffs,
            SiteIds = siteSet,
            Tags = tags,
            Presence = new Dictionary<string, int>(StringComparer.Ordinal),
            Influences = initInfMap
        };
        regions.Add(req.RegionId, runtime);
        foreach (string sid in siteIds)
            siteToRegion[sid] = req.RegionId;

        if (initCtrl != null)
        {
            TransitionSequence++;
            var tv = new RegionTransitionView(
                TransitionSequence, req.Tick, req.RegionId, "neutral", "controlled", "initial", null, initCtrl);
            AppendRecentTransition(tv);
            AppendResultTransition(transitions, tv);
            affected.Add(req.RegionId);
        }
        else if (req.GateOperations || req.GateFacilities || req.GateTransit)
        {
            affected.Add(req.RegionId);
        }

        RecordEvent(req.EventId, req.Tick, "defineRegion", hash);
        CollectSitesForRegions(affected, wakeSites);
        return true;
    }

    internal bool DefineEdge(
        RegionEdgeRequest req,
        out List<RegionTransitionView> transitions,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.EdgeId, "edgeId");
        ModuleCatalog.CheckId(req.FromRegionId, "fromRegionId");
        ModuleCatalog.CheckId(req.ToRegionId, "toRegionId");
        transitions = [];
        wakeSites = new HashSet<string>(StringComparer.Ordinal);

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "defineEdge", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        EdgeLimit.Require(edges.Count);
        Require(!edges.ContainsKey(req.EdgeId), $"Region edge '{req.EdgeId}' already exists.");
        Require(req.FromRegionId != req.ToRegionId, "Region edge cannot connect a region to itself.");
        Require(regions.ContainsKey(req.FromRegionId) && regions.ContainsKey(req.ToRegionId),
            "Unknown endpoint region on edge.");
        Require(req.Cost is >= 1 and <= MaxCost, "Region edge cost must be in 1..10000.");
        if (req.SpilloverBps is int sbps)
            Require(sbps is >= 0 and <= MaxSpilloverBps, "Invalid edge spilloverBps.");
        if (req.BlockadeReason != null)
        {
            Require(!req.Open, "Open edge cannot specify blockadeReason.");
            ModuleCatalog.CheckId(req.BlockadeReason, "blockadeReason");
        }
        string[] tags = NormalizeUniqueIds(req.Tags, MaxTagsPerEdge, "tags");
        Require(!directedEdgeMap.ContainsKey((req.FromRegionId, req.ToRegionId)),
            $"Directed edge ({req.FromRegionId} -> {req.ToRegionId}) already exists.");
        if (req.Bidirectional)
        {
            Require(!directedEdgeMap.ContainsKey((req.ToRegionId, req.FromRegionId)),
                $"Reverse directed edge ({req.ToRegionId} -> {req.FromRegionId}) already exists.");
        }

        var affected = new HashSet<string>(StringComparer.Ordinal);
        transitions = AdvanceTo(req.Tick, affected);

        var edge = new RegionEdgeView(
            req.EdgeId, req.FromRegionId, req.ToRegionId, req.Cost, req.Open, req.Bidirectional,
            req.Tick, tags, req.SpilloverBps, req.BlockadeReason);
        edges.Add(req.EdgeId, edge);
        directedEdgeMap[(req.FromRegionId, req.ToRegionId)] = req.EdgeId;
        if (req.Bidirectional)
            directedEdgeMap[(req.ToRegionId, req.FromRegionId)] = req.EdgeId;

        affected.Add(req.FromRegionId);
        affected.Add(req.ToRegionId);

        RecordEvent(req.EventId, req.Tick, "defineEdge", hash);
        CollectSitesForRegions(affected, wakeSites);
        return true;
    }

    internal bool UpdateEdge(
        RegionEdgeUpdateRequest req,
        out List<RegionTransitionView> transitions,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.EdgeId, "edgeId");
        transitions = [];
        wakeSites = new HashSet<string>(StringComparer.Ordinal);

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "updateEdge", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(edges.TryGetValue(req.EdgeId, out var prev), $"Unknown region edge '{req.EdgeId}'.");
        Require(!(req.ClearSpilloverOverride && req.SpilloverBps != null),
            "Cannot both set and clear edge spilloverBps.");
        Require(!(req.ClearBlockadeReason && req.BlockadeReason != null),
            "Cannot both set and clear blockadeReason.");

        bool nextOpen = req.Open ?? prev.Open;
        int nextCost = req.Cost ?? prev.Cost;
        Require(nextCost is >= 1 and <= MaxCost, "Region edge cost must be in 1..10000.");

        int? nextSpill = req.ClearSpilloverOverride ? null : (req.SpilloverBps ?? prev.SpilloverBps);
        if (nextSpill is int sbps)
            Require(sbps is >= 0 and <= MaxSpilloverBps, "Invalid edge spilloverBps.");

        string? nextReason;
        if (req.ClearBlockadeReason)
        {
            nextReason = null;
        }
        else if (req.BlockadeReason != null)
        {
            Require(!nextOpen, "Open edge cannot specify blockadeReason.");
            ModuleCatalog.CheckId(req.BlockadeReason, "blockadeReason");
            nextReason = req.BlockadeReason;
        }
        else
        {
            nextReason = nextOpen ? null : prev.BlockadeReason;
        }

        var affected = new HashSet<string>(StringComparer.Ordinal);
        transitions = AdvanceTo(req.Tick, affected);

        var nextEdge = prev with
        {
            Open = nextOpen,
            Cost = nextCost,
            SpilloverBps = nextSpill,
            BlockadeReason = nextReason,
            UpdatedTick = req.Tick
        };
        edges[req.EdgeId] = nextEdge;

        if (prev.Open != nextOpen)
        {
            affected.Add(prev.FromRegionId);
            affected.Add(prev.ToRegionId);
        }

        RecordEvent(req.EventId, req.Tick, "updateEdge", hash);
        CollectSitesForRegions(affected, wakeSites);
        return true;
    }

    internal bool SetPolicy(
        RegionPolicyRequest req,
        out List<RegionTransitionView> transitions,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.RegionId, "regionId");
        transitions = [];
        wakeSites = new HashSet<string>(StringComparer.Ordinal);

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "setPolicy", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(regions.TryGetValue(req.RegionId, out var r), $"Unknown region '{req.RegionId}'.");
        Require(!(req.ClearAllowedAffiliations && req.AllowedAffiliations != null),
            "Cannot both set and clear allowedAffiliations.");

        int nextWeight = req.Weight ?? r.Weight;
        int nextMaxInf = req.MaxInfluence ?? r.MaxInfluence;
        int nextCapture = req.CaptureThreshold ?? r.CaptureThreshold;
        int nextHold = req.HoldThreshold ?? r.HoldThreshold;
        int nextContest = req.ContestThreshold ?? r.ContestThreshold;
        int nextDecay = req.DecayPerTick ?? r.DecayPerTick;
        int nextSpill = req.SpilloverBps ?? r.SpilloverBps;

        Require(nextWeight is >= 1 and <= MaxWeight, "Region weight must be in 1..10000.");
        ValidateThresholds(nextMaxInf, nextCapture, nextHold, nextContest, nextDecay, nextSpill);

        string[] nextAllowed = req.ClearAllowedAffiliations
            ? []
            : req.AllowedAffiliations != null
                ? NormalizeUniqueIds(req.AllowedAffiliations, MaxAllowedAffiliations, "allowedAffiliations")
                : r.AllowedAffiliations;

        bool gatingChanged =
            (req.GateOperations != null && req.GateOperations.Value != r.GateOperations) ||
            (req.GateFacilities != null && req.GateFacilities.Value != r.GateFacilities) ||
            (req.GateTransit != null && req.GateTransit.Value != r.GateTransit) ||
            (req.AllowNeutralAccess != null && req.AllowNeutralAccess.Value != r.AllowNeutralAccess) ||
            (req.AllowContestedAccess != null && req.AllowContestedAccess.Value != r.AllowContestedAccess) ||
            !nextAllowed.SequenceEqual(r.AllowedAffiliations, StringComparer.Ordinal);

        var affected = new HashSet<string>(StringComparer.Ordinal);
        transitions = AdvanceTo(req.Tick, affected);

        r.Weight = nextWeight;
        r.MaxInfluence = nextMaxInf;
        r.CaptureThreshold = nextCapture;
        r.HoldThreshold = nextHold;
        r.ContestThreshold = nextContest;
        r.DecayPerTick = nextDecay;
        r.SpilloverBps = nextSpill;
        if (req.GateOperations is bool go) r.GateOperations = go;
        if (req.GateFacilities is bool gf) r.GateFacilities = gf;
        if (req.GateTransit is bool gt) r.GateTransit = gt;
        if (req.AllowNeutralAccess is bool an) r.AllowNeutralAccess = an;
        if (req.AllowContestedAccess is bool ac) r.AllowContestedAccess = ac;
        r.AllowedAffiliations = nextAllowed;

        foreach (string aff in r.Influences.Keys.ToArray())
        {
            if (r.Influences[aff] > nextMaxInf)
                r.Influences[aff] = nextMaxInf;
        }

        var (nextState, nextCtrl) = EvaluateRegionState(r, r.State, r.ControllerId);
        if (nextState != r.State || nextCtrl != r.ControllerId)
        {
            TransitionSequence++;
            var tv = new RegionTransitionView(
                TransitionSequence, req.Tick, r.RegionId, r.State, nextState, "policy", r.ControllerId, nextCtrl);
            r.State = nextState;
            r.ControllerId = nextCtrl;
            if (nextCtrl != null) r.LastControllerId = nextCtrl;
            r.LastStateChangeTick = req.Tick;
            AppendRecentTransition(tv);
            AppendResultTransition(transitions, tv);
            affected.Add(r.RegionId);
        }

        if (gatingChanged)
            affected.Add(r.RegionId);

        RecordEvent(req.EventId, req.Tick, "setPolicy", hash);
        CollectSitesForRegions(affected, wakeSites);
        return true;
    }

    internal bool BindSite(
        RegionSiteBindRequest req,
        out List<RegionTransitionView> transitions,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.RegionId, "regionId");
        ModuleCatalog.CheckId(req.SiteId, "siteId");
        transitions = [];
        wakeSites = new HashSet<string>(StringComparer.Ordinal);

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "bindSite", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(regions.TryGetValue(req.RegionId, out var r), $"Unknown region '{req.RegionId}'.");
        Require(req.Action is "bind" or "unbind", "Action must be 'bind' or 'unbind'.");

        if (req.Action == "bind")
        {
            Require(!siteToRegion.ContainsKey(req.SiteId), $"Site '{req.SiteId}' is already bound to a region.");
            RegionSiteLimit.Require(r.SiteIds.Count, req.RegionId);
        }
        else
        {
            Require(r.SiteIds.Contains(req.SiteId), $"Site '{req.SiteId}' is not bound to region '{req.RegionId}'.");
        }

        var affected = new HashSet<string>(StringComparer.Ordinal);
        transitions = AdvanceTo(req.Tick, affected);

        if (req.Action == "bind")
        {
            r.SiteIds.Add(req.SiteId);
            siteToRegion[req.SiteId] = req.RegionId;
        }
        else
        {
            r.SiteIds.Remove(req.SiteId);
            siteToRegion.Remove(req.SiteId);
        }

        RecordEvent(req.EventId, req.Tick, "bindSite", hash);
        CollectSitesForRegions(affected, wakeSites);
        wakeSites.Add(req.SiteId);
        return true;
    }

    internal bool ReportPresence(
        RegionPresenceRequest req,
        out List<RegionTransitionView> transitions,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.RegionId, "regionId");
        ModuleCatalog.CheckId(req.AffiliationId, "affiliationId");
        if (req.Source != null) ModuleCatalog.CheckId(req.Source, "source");
        if (req.Reason != null)
            Require(!string.IsNullOrWhiteSpace(req.Reason) && req.Reason.Length <= 256, "Invalid presence reason.");
        transitions = [];
        wakeSites = new HashSet<string>(StringComparer.Ordinal);

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "reportPresence", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(regions.TryGetValue(req.RegionId, out var r), $"Unknown region '{req.RegionId}'.");
        Require(req.Weight is >= 0 and <= MaxPresenceWeight, "Presence weight must be in 0..1000000.");
        if (req.Weight > 0)
        {
            RegionAffiliationLimit.Require(CountDistinctActiveAffiliations(req.AffiliationId) - 1);
        }

        var affected = new HashSet<string>(StringComparer.Ordinal);
        transitions = AdvanceTo(req.Tick, affected);

        if (req.Weight == 0)
            r.Presence.Remove(req.AffiliationId);
        else
            r.Presence[req.AffiliationId] = req.Weight;

        RecordEvent(req.EventId, req.Tick, "reportPresence", hash);
        CollectSitesForRegions(affected, wakeSites);
        return true;
    }

    internal RegionAdvanceResult Advance(
        RegionAdvanceRequest req,
        out List<RegionTransitionView> transitions,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        transitions = [];
        wakeSites = new HashSet<string>(StringComparer.Ordinal);

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "advance", hash, out var prior))
            return prior! with { Applied = false, Transitions = [.. prior.Transitions] };

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);

        var affected = new HashSet<string>(StringComparer.Ordinal);
        transitions = AdvanceTo(req.Tick, affected);

        var stored = new RegionAdvanceResult(true, Tick, [.. transitions]);
        RecordEvent(req.EventId, req.Tick, "advance", hash, stored);
        CollectSitesForRegions(affected, wakeSites);
        return stored with { Transitions = [.. stored.Transitions] };
    }

    private static RegionAccessView EvaluateRegionAccessInternal(
        RegionRuntime r, string actionKind, ReadOnlySpan<string> affs)
    {
        bool gated = actionKind switch
        {
            "operation" => r.GateOperations,
            "facility" => r.GateFacilities,
            "transit" => r.GateTransit,
            _ => throw new ArgumentException($"Unknown region actionKind '{actionKind}'.")
        };

        if (!gated)
            return new(true, "ungated", false, r.RegionId, r.State, r.ControllerId);

        for (int i = 0; i < affs.Length; i++)
        {
            string a = affs[i];
            if (Array.BinarySearch(r.AllowedAffiliations, a, StringComparer.Ordinal) >= 0)
                return new(true, "whitelisted", true, r.RegionId, r.State, r.ControllerId, a);
        }

        if (r.State == "neutral")
        {
            return r.AllowNeutralAccess
                ? new(true, "neutralAllowed", true, r.RegionId, r.State, r.ControllerId)
                : new(false, "deniedNeutral", true, r.RegionId, r.State, r.ControllerId);
        }

        if (r.State == "contested")
        {
            return r.AllowContestedAccess
                ? new(true, "contestedAllowed", true, r.RegionId, r.State, r.ControllerId)
                : new(false, "deniedContested", true, r.RegionId, r.State, r.ControllerId);
        }

        if (r.ControllerId != null)
        {
            for (int i = 0; i < affs.Length; i++)
            {
                if (string.Equals(affs[i], r.ControllerId, StringComparison.Ordinal))
                    return new(true, "controller", true, r.RegionId, r.State, r.ControllerId, r.ControllerId);
            }
        }

        return new(false, "deniedControlled", true, r.RegionId, r.State, r.ControllerId);
    }

    internal RegionAccessView EvaluateAccess(RegionAccessQuery query, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(query);
        Require(query.ActionKind is "operation" or "facility" or "transit",
            "ActionKind must be 'operation', 'facility', or 'transit'.");
        Require((query.ActorId != null) != (query.AffiliationId != null),
            "Supply either actorId or affiliationId.");
        Require(query.RegionId != null || query.SiteId != null,
            "Supply either regionId or siteId.");

        string[] affs;
        if (query.ActorId != null)
        {
            ModuleCatalog.CheckId(query.ActorId, "actorId");
            affs = ids.AffiliationsUnsafe(query.ActorId)
                ?? throw new ArgumentException($"Unknown actor '{query.ActorId}'.");
        }
        else
        {
            ModuleCatalog.CheckId(query.AffiliationId, "affiliationId");
            affs = [query.AffiliationId!];
        }

        RegionRuntime? target = null;
        if (query.RegionId != null)
        {
            ModuleCatalog.CheckId(query.RegionId, "regionId");
            Require(regions.TryGetValue(query.RegionId, out target), $"Unknown region '{query.RegionId}'.");
        }

        if (query.SiteId != null)
        {
            ModuleCatalog.CheckId(query.SiteId, "siteId");
            siteToRegion.TryGetValue(query.SiteId, out var boundId);
            if (target != null)
            {
                Require(boundId == target.RegionId,
                    $"Site '{query.SiteId}' is not bound to region '{target.RegionId}'.");
            }
            else if (boundId == null)
            {
                return new(true, "unboundSite", false);
            }
            else
            {
                target = regions[boundId];
            }
        }

        return EvaluateRegionAccessInternal(target!, query.ActionKind, affs);
    }

    /// <summary>Every affiliation that access to a region can depend on.</summary>
    internal HashSet<string> Names() => regions.Values.SelectMany(r => r.AllowedAffiliations.Append(r.ControllerId)).OfType<string>().ToHashSet(StringComparer.Ordinal);

    internal IReadOnlyCollection<string> BoundSites => siteToRegion.Keys;

    internal bool BlocksActorAtSite(string actorId, string siteId, string actionKind, ActorIdentities ids)
    {
        if (regions.Count == 0 || !siteToRegion.TryGetValue(siteId, out string? regionId))
            return false;
        var r = regions[regionId];
        bool gated = actionKind switch
        {
            "operation" => r.GateOperations,
            "facility" => r.GateFacilities,
            "transit" => r.GateTransit,
            _ => false
        };
        if (!gated) return false;
        var affs = ids.AffiliationsUnsafe(actorId) ?? [];
        return !EvaluateRegionAccessInternal(r, actionKind, affs).Allowed;
    }

    internal bool BlocksActorTransit(string actorId, string fromSiteId, string toSiteId, ActorIdentities ids)
    {
        if (regions.Count == 0) return false;
        siteToRegion.TryGetValue(fromSiteId, out string? fromRegion);
        siteToRegion.TryGetValue(toSiteId, out string? toRegion);
        if (fromRegion != null && toRegion != null && fromRegion != toRegion &&
            directedEdgeMap.TryGetValue((fromRegion, toRegion), out string? edgeId) &&
            !edges[edgeId].Open)
        {
            return true;
        }
        if (toRegion != null)
        {
            var r = regions[toRegion];
            if (r.GateTransit)
            {
                var affs = ids.AffiliationsUnsafe(actorId) ?? [];
                if (!EvaluateRegionAccessInternal(r, "transit", affs).Allowed)
                    return true;
            }
        }
        return false;
    }

    internal RegionRouteView Route(RegionRouteQuery query, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(query);
        ModuleCatalog.CheckId(query.FromRegionId, "fromRegionId");
        ModuleCatalog.CheckId(query.ToRegionId, "toRegionId");
        Require(regions.ContainsKey(query.FromRegionId), $"Unknown region '{query.FromRegionId}'.");
        Require(regions.ContainsKey(query.ToRegionId), $"Unknown region '{query.ToRegionId}'.");
        Require(!(query.ActorId != null && query.AffiliationId != null),
            "Supply at most one of actorId or affiliationId.");

        string[] affs = [];
        if (query.ActorId != null)
        {
            ModuleCatalog.CheckId(query.ActorId, "actorId");
            affs = ids.AffiliationsUnsafe(query.ActorId)
                ?? throw new ArgumentException($"Unknown actor '{query.ActorId}'.");
        }
        else if (query.AffiliationId != null)
        {
            ModuleCatalog.CheckId(query.AffiliationId, "affiliationId");
            affs = [query.AffiliationId];
        }

        if (query.FromRegionId == query.ToRegionId)
        {
            if (query.RespectGating && !EvaluateRegionAccessInternal(regions[query.FromRegionId], "transit", affs).Allowed)
                return new(false, 0, [], [], "deniedTransit");
            return new(true, 0, [query.FromRegionId], []);
        }

        if (TryFindShortestPath(query.FromRegionId, query.ToRegionId, requireOpen: true,
            respectGating: query.RespectGating, affs, out long cost, out var regPath, out var edgePath))
        {
            return new(true, cost, regPath, edgePath);
        }

        if (query.RespectGating && TryFindShortestPath(query.FromRegionId, query.ToRegionId, requireOpen: true,
            respectGating: false, affs, out _, out _, out _))
        {
            return new(false, 0, [], [], "deniedTransit");
        }

        if (TryFindShortestPath(query.FromRegionId, query.ToRegionId, requireOpen: false,
            respectGating: false, affs, out _, out _, out _))
        {
            return new(false, 0, [], [], "blockaded");
        }

        return new(false, 0, [], [], "disconnected");
    }

    private sealed class RouteSearchState
    {
        public required long Cost;
        public required string[] RegionPath;
        public required string[] EdgePath;
    }

    private static int CompareRouteStates(RouteSearchState a, RouteSearchState b)
    {
        int cmp = a.Cost.CompareTo(b.Cost);
        if (cmp != 0) return cmp;
        cmp = a.RegionPath.Length.CompareTo(b.RegionPath.Length);
        if (cmp != 0) return cmp;
        for (int i = 0; i < a.RegionPath.Length; i++)
        {
            cmp = StringComparer.Ordinal.Compare(a.RegionPath[i], b.RegionPath[i]);
            if (cmp != 0) return cmp;
        }
        for (int i = 0; i < a.EdgePath.Length; i++)
        {
            cmp = StringComparer.Ordinal.Compare(a.EdgePath[i], b.EdgePath[i]);
            if (cmp != 0) return cmp;
        }
        return 0;
    }

    private bool TryFindShortestPath(
        string fromId,
        string toId,
        bool requireOpen,
        bool respectGating,
        string[] affs,
        out long totalCost,
        out string[] regionPath,
        out string[] edgePath)
    {
        totalCost = 0;
        regionPath = [];
        edgePath = [];

        var best = new Dictionary<string, RouteSearchState>(StringComparer.Ordinal);
        var settled = new HashSet<string>(StringComparer.Ordinal);
        var startState = new RouteSearchState { Cost = 0, RegionPath = [fromId], EdgePath = [] };
        best[fromId] = startState;

        var pq = new PriorityQueue<(string RegionId, RouteSearchState State), long>();
        pq.Enqueue((fromId, startState), 0);

        while (pq.TryDequeue(out var item, out _))
        {
            if (settled.Contains(item.RegionId)) continue;
            if (!ReferenceEquals(best.GetValueOrDefault(item.RegionId), item.State)) continue;
            settled.Add(item.RegionId);

            if (item.RegionId == toId)
            {
                totalCost = item.State.Cost;
                regionPath = item.State.RegionPath;
                edgePath = item.State.EdgePath;
                return true;
            }

            foreach (var e in edges.Values)
            {
                if (requireOpen && !e.Open) continue;
                string? nextRegion = e.FromRegionId == item.RegionId ? e.ToRegionId
                    : (e.Bidirectional && e.ToRegionId == item.RegionId ? e.FromRegionId : null);
                if (nextRegion == null || settled.Contains(nextRegion)) continue;
                if (respectGating && !EvaluateRegionAccessInternal(regions[nextRegion], "transit", affs).Allowed)
                    continue;

                var cand = new RouteSearchState
                {
                    Cost = checked(item.State.Cost + e.Cost),
                    RegionPath = [.. item.State.RegionPath, nextRegion],
                    EdgePath = [.. item.State.EdgePath, e.EdgeId]
                };

                if (!best.TryGetValue(nextRegion, out var cur) || CompareRouteStates(cand, cur) < 0)
                {
                    best[nextRegion] = cand;
                    pq.Enqueue((nextRegion, cand), cand.Cost);
                }
            }
        }

        return false;
    }

    internal RegionStatusView Status(RegionStatusQuery? query)
    {
        var q = query ?? new RegionStatusQuery();
        if (q.RegionId != null) ModuleCatalog.CheckId(q.RegionId, "regionId");
        if (q.SiteId != null) ModuleCatalog.CheckId(q.SiteId, "siteId");
        if (q.AffiliationId != null) ModuleCatalog.CheckId(q.AffiliationId, "affiliationId");
        if (q.State != null)
            Require(q.State is "neutral" or "contested" or "controlled", "Invalid region state filter.");

        var incoming = ComputeIncomingSpillover();
        var regionViews = new List<RegionView>();

        foreach (var r in regions.Values.OrderBy(x => x.RegionId, StringComparer.Ordinal))
        {
            if (q.RegionId != null && r.RegionId != q.RegionId) continue;
            if (q.SiteId != null && !r.SiteIds.Contains(q.SiteId)) continue;
            if (q.State != null && r.State != q.State) continue;
            incoming.TryGetValue(r.RegionId, out var spillMap);
            if (q.AffiliationId != null &&
                r.ControllerId != q.AffiliationId &&
                !r.Presence.ContainsKey(q.AffiliationId) &&
                !r.Influences.ContainsKey(q.AffiliationId) &&
                !(spillMap != null && spillMap.ContainsKey(q.AffiliationId)))
                continue;

            var pres = r.Presence.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new AffiliationWeight(kv.Key, kv.Value)).ToArray();
            var infs = r.Influences.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new AffiliationWeight(kv.Key, kv.Value)).ToArray();
            var spills = spillMap == null ? [] : spillMap
                .Where(kv => kv.Value > 0)
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new AffiliationWeight(kv.Key, (int)kv.Value)).ToArray();

            regionViews.Add(new RegionView(
                r.RegionId, r.Weight, r.State, r.LastStateChangeTick,
                r.MaxInfluence, r.CaptureThreshold, r.HoldThreshold, r.ContestThreshold,
                r.DecayPerTick, r.SpilloverBps,
                r.GateOperations, r.GateFacilities, r.GateTransit,
                r.AllowNeutralAccess, r.AllowContestedAccess,
                [.. r.AllowedAffiliations], [.. r.SiteIds], [.. r.Tags],
                pres, infs, spills, r.ControllerId, r.LastControllerId));
        }

        var matchedRegions = regionViews.Select(rv => rv.RegionId).ToHashSet(StringComparer.Ordinal);
        bool filterRegions = q.RegionId != null || q.SiteId != null || q.AffiliationId != null || q.State != null;

        var edgeViews = edges.Values
            .Where(e => !filterRegions || matchedRegions.Contains(e.FromRegionId) || matchedRegions.Contains(e.ToRegionId))
            .OrderBy(e => e.EdgeId, StringComparer.Ordinal)
            .Select(e => e with { Tags = [.. e.Tags] })
            .ToArray();

        RegionTransitionView[]? hist = q.IncludeHistory
            ? recentTransitions.Where(t => !filterRegions || matchedRegions.Contains(t.RegionId)).ToArray()
            : null;

        return new(Tick, TransitionSequence, regionViews.ToArray(), edgeViews, hist);
    }

    private static string ComputeDigest(
        long tick,
        long transitionSeq,
        RegionSavedState[] regs,
        RegionEdgeView[] edgeList,
        RegionTransitionView[] recents,
        RegionEventRecord[] evs) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { tick, transitionSeq, regs, edgeList, recents, evs }, DigestJson)));

    internal static string ComputeImageDigest(RegionsImage image) => ComputeDigest(image.Tick, image.TransitionSequence,
        image.Regions, image.Edges, image.RecentTransitions, image.Events);

    internal RegionsImage Capture()
    {
        var regs = regions.Values.OrderBy(r => r.RegionId, StringComparer.Ordinal)
            .Select(r => new RegionSavedState(
                r.RegionId, r.Weight, r.State, r.LastStateChangeTick,
                r.MaxInfluence, r.CaptureThreshold, r.HoldThreshold, r.ContestThreshold,
                r.DecayPerTick, r.SpilloverBps,
                r.GateOperations, r.GateFacilities, r.GateTransit,
                r.AllowNeutralAccess, r.AllowContestedAccess,
                [.. r.AllowedAffiliations], [.. r.SiteIds], [.. r.Tags],
                r.Presence.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => new AffiliationWeight(kv.Key, kv.Value)).ToArray(),
                r.Influences.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => new AffiliationWeight(kv.Key, kv.Value)).ToArray(),
                r.ControllerId, r.LastControllerId))
            .ToArray();
        var edgeList = edges.Values.OrderBy(e => e.EdgeId, StringComparer.Ordinal)
            .Select(e => e with { Tags = [.. e.Tags] }).ToArray();
        var recents = recentTransitions.ToArray();
        var evs = eventLog.Values.OrderBy(e => e.EventId, StringComparer.Ordinal)
            .Select(e => e.AdvanceResult == null ? e
                : e with { AdvanceResult = e.AdvanceResult with { Transitions = [.. e.AdvanceResult.Transitions] } })
            .ToArray();
        string digest = ComputeDigest(Tick, TransitionSequence, regs, edgeList, recents, evs);
        return new(Tick, TransitionSequence, regs, edgeList, recents, evs, digest);
    }

    internal static RegionsBook Restore(RegionsImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Tick is < 0 or > MaxTick ||
            image.TransitionSequence < 0 ||
            image.Regions == null || image.Edges == null ||
            image.RecentTransitions == null || image.Events == null ||
            image.Regions.Length > MaxRegions || image.Edges.Length > MaxEdges ||
            image.RecentTransitions.Length > MaxTransitionHistory || image.Events.Length > MaxEvents)
            throw new InvalidDataException("Invalid regions checkpoint header or counts.");

        if (!string.Equals(image.Digest, ComputeImageDigest(image), StringComparison.Ordinal))
            throw new InvalidDataException("Regions checkpoint digest mismatch.");

        var book = new RegionsBook
        {
            Tick = image.Tick,
            TransitionSequence = image.TransitionSequence
        };

        var activeAffs = new HashSet<string>(StringComparer.Ordinal);
        string? prevId = null;
        foreach (var sr in image.Regions)
        {
            if (sr == null || !ModuleCatalog.ValidId(sr.RegionId) ||
                (prevId != null && string.CompareOrdinal(prevId, sr.RegionId) >= 0) ||
                sr.Weight is < 1 or > MaxWeight ||
                sr.State is not ("neutral" or "contested" or "controlled") ||
                sr.LastStateChangeTick < 0 || sr.LastStateChangeTick > image.Tick ||
                sr.MaxInfluence is < 1 or > MaxInfluenceCap ||
                sr.ContestThreshold < 1 || sr.ContestThreshold > sr.HoldThreshold ||
                sr.HoldThreshold > sr.CaptureThreshold || sr.CaptureThreshold > sr.MaxInfluence ||
                sr.DecayPerTick < 0 || sr.DecayPerTick > MaxInfluenceCap ||
                sr.SpilloverBps < 0 || sr.SpilloverBps > MaxSpilloverBps ||
                sr.AllowedAffiliations == null || sr.AllowedAffiliations.Length > MaxAllowedAffiliations ||
                sr.SiteIds == null || sr.SiteIds.Length > MaxSitesPerRegion ||
                sr.Tags == null || sr.Tags.Length > MaxTagsPerRegion ||
                sr.Presence == null || sr.Influences == null)
                throw new InvalidDataException("Invalid region record in checkpoint.");

            if (sr.State == "controlled")
            {
                if (sr.ControllerId == null || !ModuleCatalog.ValidId(sr.ControllerId) ||
                    sr.LastControllerId != sr.ControllerId)
                    throw new InvalidDataException("Invalid controlled region controllerId in checkpoint.");
                activeAffs.Add(sr.ControllerId);
            }
            else if (sr.ControllerId != null)
            {
                throw new InvalidDataException("Non-controlled region cannot carry controllerId.");
            }
            if (sr.LastControllerId != null && !ModuleCatalog.ValidId(sr.LastControllerId))
                throw new InvalidDataException("Invalid lastControllerId in region checkpoint.");

            ValidateSortedArray(sr.AllowedAffiliations, "allowedAffiliations");
            ValidateSortedArray(sr.SiteIds, "siteIds");
            ValidateSortedArray(sr.Tags, "tags");

            var siteSet = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string sid in sr.SiteIds)
            {
                if (!book.siteToRegion.TryAdd(sid, sr.RegionId))
                    throw new InvalidDataException("Duplicate site across regions in checkpoint.");
                siteSet.Add(sid);
            }

            var presMap = new Dictionary<string, int>(StringComparer.Ordinal);
            string? prevAff = null;
            foreach (var aw in sr.Presence)
            {
                if (aw == null || !ModuleCatalog.ValidId(aw.AffiliationId) ||
                    (prevAff != null && string.CompareOrdinal(prevAff, aw.AffiliationId) >= 0) ||
                    aw.Weight is < 1 or > MaxPresenceWeight)
                    throw new InvalidDataException("Invalid region presence weight in checkpoint.");
                prevAff = aw.AffiliationId;
                presMap[aw.AffiliationId] = aw.Weight;
                activeAffs.Add(aw.AffiliationId);
            }

            var infMap = new Dictionary<string, int>(StringComparer.Ordinal);
            prevAff = null;
            foreach (var aw in sr.Influences)
            {
                if (aw == null || !ModuleCatalog.ValidId(aw.AffiliationId) ||
                    (prevAff != null && string.CompareOrdinal(prevAff, aw.AffiliationId) >= 0) ||
                    aw.Weight < 1 || aw.Weight > sr.MaxInfluence)
                    throw new InvalidDataException("Invalid region influence level in checkpoint.");
                prevAff = aw.AffiliationId;
                infMap[aw.AffiliationId] = aw.Weight;
                activeAffs.Add(aw.AffiliationId);
            }

            var runtime = new RegionRuntime
            {
                RegionId = sr.RegionId,
                Weight = sr.Weight,
                State = sr.State,
                ControllerId = sr.ControllerId,
                LastControllerId = sr.LastControllerId,
                LastStateChangeTick = sr.LastStateChangeTick,
                MaxInfluence = sr.MaxInfluence,
                CaptureThreshold = sr.CaptureThreshold,
                HoldThreshold = sr.HoldThreshold,
                ContestThreshold = sr.ContestThreshold,
                DecayPerTick = sr.DecayPerTick,
                SpilloverBps = sr.SpilloverBps,
                GateOperations = sr.GateOperations,
                GateFacilities = sr.GateFacilities,
                GateTransit = sr.GateTransit,
                AllowNeutralAccess = sr.AllowNeutralAccess,
                AllowContestedAccess = sr.AllowContestedAccess,
                AllowedAffiliations = [.. sr.AllowedAffiliations],
                SiteIds = siteSet,
                Tags = [.. sr.Tags],
                Presence = presMap,
                Influences = infMap
            };

            var (evalState, evalCtrl) = EvaluateRegionState(runtime, sr.State, sr.ControllerId);
            if (evalState != sr.State || evalCtrl != sr.ControllerId)
                throw new InvalidDataException("Region state/controller disagrees with influences and thresholds in checkpoint.");

            prevId = sr.RegionId;
            book.regions[sr.RegionId] = runtime;
        }

        if (activeAffs.Count > MaxDistinctAffiliations)
            throw new InvalidDataException("Exceeded distinct affiliation limit in region checkpoint.");

        prevId = null;
        foreach (var e in image.Edges)
        {
            if (e == null || !ModuleCatalog.ValidId(e.EdgeId) ||
                (prevId != null && string.CompareOrdinal(prevId, e.EdgeId) >= 0) ||
                !ModuleCatalog.ValidId(e.FromRegionId) || !ModuleCatalog.ValidId(e.ToRegionId) ||
                e.FromRegionId == e.ToRegionId ||
                !book.regions.ContainsKey(e.FromRegionId) || !book.regions.ContainsKey(e.ToRegionId) ||
                e.Cost is < 1 or > MaxCost ||
                e.UpdatedTick < 0 || e.UpdatedTick > image.Tick ||
                (e.SpilloverBps is int sbps && sbps is < 0 or > MaxSpilloverBps) ||
                (e.Open && e.BlockadeReason != null) ||
                (e.BlockadeReason != null && !ModuleCatalog.ValidId(e.BlockadeReason)) ||
                e.Tags == null || e.Tags.Length > MaxTagsPerEdge)
                throw new InvalidDataException("Invalid region edge record in checkpoint.");
            ValidateSortedArray(e.Tags, "tags");
            if (!book.directedEdgeMap.TryAdd((e.FromRegionId, e.ToRegionId), e.EdgeId))
                throw new InvalidDataException("Duplicate directed region edge pair in checkpoint.");
            if (e.Bidirectional && !book.directedEdgeMap.TryAdd((e.ToRegionId, e.FromRegionId), e.EdgeId))
                throw new InvalidDataException("Duplicate bidirectional region edge pair in checkpoint.");
            prevId = e.EdgeId;
            book.edges[e.EdgeId] = e;
        }

        long prevSeq = 0;
        long prevTick = 0;
        foreach (var tv in image.RecentTransitions)
        {
            if (tv == null || tv.Sequence <= prevSeq || tv.Sequence > image.TransitionSequence ||
                tv.Tick < prevTick || tv.Tick > image.Tick ||
                !book.regions.ContainsKey(tv.RegionId) ||
                tv.PreviousState is not ("neutral" or "contested" or "controlled") ||
                tv.NewState is not ("neutral" or "contested" or "controlled") ||
                tv.Trigger is not ("initial" or "tick" or "policy") ||
                (tv.PreviousState == tv.NewState && tv.PreviousControllerId == tv.NewControllerId) ||
                (tv.PreviousControllerId != null && !ModuleCatalog.ValidId(tv.PreviousControllerId)) ||
                (tv.NewControllerId != null && !ModuleCatalog.ValidId(tv.NewControllerId)) ||
                (tv.NewState == "controlled") != (tv.NewControllerId != null) ||
                (tv.PreviousState == "controlled") != (tv.PreviousControllerId != null))
                throw new InvalidDataException("Invalid region transition history entry in checkpoint.");
            prevSeq = tv.Sequence;
            prevTick = tv.Tick;
            book.recentTransitions.Add(tv);
        }

        prevId = null;
        foreach (var ev in image.Events)
        {
            if (ev == null || !ModuleCatalog.ValidId(ev.EventId) ||
                (prevId != null && string.CompareOrdinal(prevId, ev.EventId) >= 0) ||
                ev.Tick < 0 || ev.Tick > image.Tick || string.IsNullOrWhiteSpace(ev.RequestHash) ||
                ev.Kind is not ("defineRegion" or "defineEdge" or "updateEdge" or "setPolicy" or "bindSite" or "reportPresence" or "advance") ||
                (ev.Kind == "advance") != (ev.AdvanceResult != null))
                throw new InvalidDataException("Invalid region event record in checkpoint.");
            if (ev.AdvanceResult is { } ar &&
                (ar.Tick != ev.Tick || ar.Transitions == null || ar.Transitions.Length > MaxTransitionHistory))
                throw new InvalidDataException("Invalid advance event payload in region checkpoint.");
            prevId = ev.EventId;
            book.eventLog[ev.EventId] = ev;
            book.eventAges.Add(ev.EventId, ev.Tick);
        }

        return book;

        static void ValidateSortedArray(string[] items, string name)
        {
            string? prev = null;
            foreach (string s in items)
            {
                if (!ModuleCatalog.ValidId(s) || (prev != null && string.CompareOrdinal(prev, s) >= 0))
                    throw new InvalidDataException($"Invalid or unsorted {name} in region checkpoint.");
                prev = s;
            }
        }
    }
}
