using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record SupplyNodeRequest(
    string EventId,
    long Tick,
    string NodeId,
    string Kind,
    string SupplyKind,
    int CapacityPerTick,
    string? AffiliationId = null,
    string? SiteId = null,
    string? RegionId = null,
    bool Enabled = true,
    string[]? Tags = null);

public sealed record SupplyEdgeRequest(
    string EventId,
    long Tick,
    string EdgeId,
    string FromNodeId,
    string ToNodeId,
    string SupplyKind,
    int CapacityPerTick,
    int Cost = 1,
    bool Open = true,
    bool Bidirectional = false,
    int CongestionBps = 0,
    bool Interdicted = false,
    string? InterdictionReason = null,
    string[]? Tags = null);

public sealed record SupplyEdgeUpdateRequest(
    string EventId,
    long Tick,
    string EdgeId,
    bool? Open = null,
    int? CapacityPerTick = null,
    int? Cost = null,
    int? CongestionBps = null,
    bool? Interdicted = null,
    string? InterdictionReason = null,
    bool ClearInterdictionReason = false);

public sealed record SupplyConsumerRequest(
    string EventId,
    long Tick,
    string ConsumerId,
    string NodeId,
    string SupplyKind,
    int BaseConsumptionPerTick,
    int BufferCapacity,
    int? InitialBuffer = null,
    int? TargetBuffer = null,
    int? RefillRatePerTick = null,
    int StrainThreshold = 0,
    int Priority = 100,
    int AttritionPerShortfallUnit = 1,
    int MaxReadinessPenalty = 10_000,
    int ReadinessRecoveryPerTick = 0,
    string? ActorId = null,
    string? GroupId = null,
    string? AffiliationId = null,
    string? SiteId = null,
    bool Active = true);

public sealed record SupplyRegimeRequest(
    string EventId,
    long Tick,
    string RegimeId,
    string Scope,
    string? ScopeId = null,
    string? SupplyKind = null,
    int ConsumptionMultiplierBps = 10_000,
    int TargetBufferMultiplierBps = 10_000,
    int AttritionMultiplierBps = 10_000,
    long? UntilTick = null,
    bool Active = true,
    string? Reason = null);

public sealed record SupplyReplenishRequest(
    string EventId,
    long Tick,
    string ConsumerId,
    int Delta,
    string? Source = null,
    string? Reason = null);

public sealed record SupplyAdvanceRequest(
    string EventId,
    long Tick);

public sealed record SupplyTransitionView(
    long Sequence,
    long Tick,
    string ConsumerId,
    string SupplyKind,
    string PreviousStatus,
    string NewStatus,
    string Trigger,
    int Buffer,
    int ReadinessPenalty,
    string? SiteId = null,
    string? ActorId = null,
    string? AffiliationId = null);

public sealed record SupplyAdvanceResult(
    bool Applied,
    long Tick,
    SupplyTransitionView[] Transitions,
    bool TransitionsPruned = false);

public sealed record SupplyFlowQuery(
    string? SupplyKind = null,
    string? AffiliationId = null,
    string? ConsumerId = null,
    string? NodeId = null,
    string? EdgeId = null);

public sealed record SupplyNodeFlowView(
    string NodeId,
    string Kind,
    string SupplyKind,
    bool Enabled,
    int CapacityPerTick,
    int EffectiveCapacityPerTick,
    int FlowUsed,
    bool Bottlenecked,
    string? AffiliationId = null,
    string? SiteId = null,
    string? RegionId = null);

public sealed record SupplyEdgeFlowView(
    string EdgeId,
    string FromNodeId,
    string ToNodeId,
    string SupplyKind,
    bool Open,
    bool Interdicted,
    int CongestionBps,
    int EffectiveCapacityPerTick,
    int ForwardFlowUsed,
    int ReverseFlowUsed,
    bool Bottlenecked,
    string? InterdictionReason = null);

public sealed record SupplyConsumerFlowView(
    string ConsumerId,
    string NodeId,
    string SupplyKind,
    int EffectiveConsumptionPerTick,
    int EffectiveTargetBuffer,
    int SteadyDelivered,
    int RefillDelivered,
    int TotalDelivered,
    int UnmetSteadyDemand,
    string ProjectedStatus,
    string? AffiliationId = null,
    string? SiteId = null);

public sealed record SupplyFlowView(
    long Tick,
    SupplyNodeFlowView[] Nodes,
    SupplyEdgeFlowView[] Edges,
    SupplyConsumerFlowView[] Consumers);

public sealed record SupplyStatusQuery(
    string? NodeId = null,
    string? EdgeId = null,
    string? ConsumerId = null,
    string? SupplyKind = null,
    string? AffiliationId = null,
    string? SiteId = null,
    string? Status = null,
    bool IncludeInactive = false,
    bool IncludeHistory = false);

public sealed record SupplyNodeView(
    string NodeId,
    string Kind,
    string SupplyKind,
    int CapacityPerTick,
    bool Enabled,
    long UpdatedTick,
    string[] Tags,
    string? AffiliationId = null,
    string? SiteId = null,
    string? RegionId = null);

public sealed record SupplyEdgeView(
    string EdgeId,
    string FromNodeId,
    string ToNodeId,
    string SupplyKind,
    int CapacityPerTick,
    int Cost,
    bool Open,
    bool Bidirectional,
    int CongestionBps,
    bool Interdicted,
    long UpdatedTick,
    string[] Tags,
    string? InterdictionReason = null);

public sealed record SupplyConsumerView(
    string ConsumerId,
    string NodeId,
    string SupplyKind,
    int BaseConsumptionPerTick,
    int EffectiveConsumptionPerTick,
    int BufferCapacity,
    int TargetBuffer,
    int EffectiveTargetBuffer,
    int CurrentBuffer,
    int RefillRatePerTick,
    int StrainThreshold,
    int Priority,
    int AttritionPerShortfallUnit,
    int MaxReadinessPenalty,
    int ReadinessRecoveryPerTick,
    int ReadinessPenalty,
    long CumulativeFlowDelivered,
    long CumulativeShortfall,
    long ConsecutiveShortfallTicks,
    string Status,
    bool Active,
    long LastEvaluatedTick,
    long UpdatedTick,
    string? ActorId = null,
    string? GroupId = null,
    string? AffiliationId = null,
    string? SiteId = null);

public sealed record SupplyRegimeView(
    string RegimeId,
    string Scope,
    int ConsumptionMultiplierBps,
    int TargetBufferMultiplierBps,
    int AttritionMultiplierBps,
    bool Active,
    long UpdatedTick,
    string? ScopeId = null,
    string? SupplyKind = null,
    long? UntilTick = null,
    string? Reason = null);

public sealed record SupplyStatusView(
    long Tick,
    long TransitionSequence,
    SupplyNodeView[] Nodes,
    SupplyEdgeView[] Edges,
    SupplyConsumerView[] Consumers,
    SupplyRegimeView[] Regimes,
    SupplyTransitionView[] RecentTransitions);

internal sealed record SupplyConsumerSaved(
    string ConsumerId,
    string NodeId,
    string SupplyKind,
    int BaseConsumptionPerTick,
    int BufferCapacity,
    int TargetBuffer,
    int CurrentBuffer,
    int RefillRatePerTick,
    int StrainThreshold,
    int Priority,
    int AttritionPerShortfallUnit,
    int MaxReadinessPenalty,
    int ReadinessRecoveryPerTick,
    int ReadinessPenalty,
    long CumulativeFlowDelivered,
    long CumulativeShortfall,
    long ConsecutiveShortfallTicks,
    string Status,
    bool Active,
    long LastEvaluatedTick,
    long UpdatedTick,
    string? ActorId = null,
    string? GroupId = null,
    string? AffiliationId = null,
    string? SiteId = null);

internal sealed record SupplyEventRecord(
    string EventId,
    long Tick,
    string Kind,
    string RequestHash,
    SupplyAdvanceResult? AdvanceResult = null);

internal sealed record SupplyImage(
    long Tick,
    long TransitionSequence,
    SupplyNodeView[] Nodes,
    SupplyEdgeView[] Edges,
    SupplyConsumerSaved[] Consumers,
    SupplyRegimeView[] Regimes,
    SupplyTransitionView[] RecentTransitions,
    SupplyEventRecord[] Events,
    long FoldedEvents,
    long FoldedConsumers,
    long FoldedRegimes,
    string Digest,
    long? FoldedNodes = null,
    long? FoldedEdges = null);

internal sealed class SupplyBook
{
    internal const long MaxTick = 1_000_000_000_000L;
    internal const int MaxNodes = 1_024;
    internal const int MaxEdges = 4_096;
    internal const int MaxConsumers = 4_096;
    internal const int MaxRegimes = 256;
    private static readonly Limit NodeLimit = new("supplyNodes", MaxNodes);
    private static readonly Limit EdgeLimit = new("supplyEdges", MaxEdges);
    private static readonly Limit ConsumerLimit = new("supplyConsumers", MaxConsumers);
    private static readonly Limit RegimeLimit = new("supplyRegimes", MaxRegimes);
    internal LimitUse[] Limits() =>
    [
        NodeLimit.Use(nodes.Count - EvictableDisabledNodesBefore(Tick).Count), EdgeLimit.Use(edges.Values.Count(e => e.Open || e.UpdatedTick >= Tick)),
        ConsumerLimit.Use(consumers.Values.Count(c => c.Active || c.UpdatedTick >= Tick)),
        RegimeLimit.Use(regimes.Values.Count(r => !IsEvictableRegimeBefore(r, Tick)))
    ];
    internal const int MaxTransitionHistory = 1_024;
    internal const int MaxCachedAdvanceTransitions = 4_096;
    internal const int MaxEvents = 65_536;
    internal const int MaxTags = 16;
    internal const int MaxTagLength = 64;
    internal const int MaxReasonLength = 256;
    internal const int MaxBuffer = 1_000_000_000;
    internal const int MaxRate = 1_000_000;
    internal const int MaxCost = 10_000;
    internal const int MaxMultiplierBps = 100_000;
    internal const int MaxReadinessPenaltyCap = 100_000;
    internal const long MaxFolded = 1_000_000_000L;

    private static readonly JsonSerializerOptions DigestJson = new(JsonSerializerDefaults.Web);

    private static readonly IComparer<(long Tick, string Id)> TickIdOrder =
        Comparer<(long Tick, string Id)>.Create(static (a, b) =>
        {
            int c = a.Tick.CompareTo(b.Tick);
            return c != 0 ? c : StringComparer.Ordinal.Compare(a.Id, b.Id);
        });

    private sealed class ConsumerRuntime
    {
        public required string ConsumerId;
        public required string NodeId;
        public required string SupplyKind;
        public int BaseConsumptionPerTick;
        public int BufferCapacity;
        public int TargetBuffer;
        public int CurrentBuffer;
        public int RefillRatePerTick;
        public int StrainThreshold;
        public int Priority;
        public int AttritionPerShortfallUnit;
        public int MaxReadinessPenalty;
        public int ReadinessRecoveryPerTick;
        public int ReadinessPenalty;
        public long CumulativeFlowDelivered;
        public long CumulativeShortfall;
        public long ConsecutiveShortfallTicks;
        public required string Status;
        public bool Active;
        public long LastEvaluatedTick;
        public long UpdatedTick;
        public string? ActorId;
        public string? GroupId;
        public string? AffiliationId;
        public string? SiteId;
    }

    private sealed class EdgeLane(string edgeId, string toNodeId, int cost, int edgeIndex, bool isReverse)
    {
        public readonly string EdgeId = edgeId;
        public readonly string ToNodeId = toNodeId;
        public readonly int Cost = cost;
        public readonly int EdgeIndex = edgeIndex;
        public readonly bool IsReverse = isReverse;
    }

    private sealed class FlowSnapshot
    {
        public Dictionary<string, (int EffectiveCap, int Used)> Nodes { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, (int EffectiveCap, int ForwardUsed, int ReverseUsed)> Edges { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, (int EffConsumption, int EffTarget, int Steady, int Refill)> Consumers { get; } = new(StringComparer.Ordinal);
    }

    private readonly Dictionary<string, SupplyNodeView> nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SupplyEdgeView> edges = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConsumerRuntime> consumers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SupplyRegimeView> regimes = new(StringComparer.Ordinal);
    private readonly List<SupplyTransitionView> recentTransitions = [];
    private readonly Dictionary<string, SupplyEventRecord> eventLog = new(StringComparer.Ordinal);
    private readonly SortedSet<(long Tick, string Id)> eventsByTick = new(TickIdOrder);
    private readonly SortedSet<(long Tick, string Id)> cachedAdvanceEvents = new(TickIdOrder);
    private int cachedAdvanceTransitionCount;

    private long foldedEvents;
    private long foldedConsumers;
    private long foldedRegimes;
    private long foldedNodes;
    private long foldedEdges;

    internal long Tick { get; private set; }
    internal long TransitionSequence { get; private set; }

    internal bool HasEvent(string? eventId) => eventId != null && eventLog.ContainsKey(eventId);

    private static void Require([DoesNotReturnIf(false)] bool ok, string message)
    {
        if (!ok) throw new ArgumentException(message);
    }

    private static string RequestHash(object payload) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload, DigestJson)));

    private void ValidateClock(long atTick)
    {
        Require(atTick is >= 0 and <= MaxTick, "Invalid supply tick.");
        Require(atTick >= Tick, "Supply clock cannot move backward.");
    }

    private static string[] NormalizeTags(string[]? raw)
    {
        if (raw == null || raw.Length == 0) return [];
        Require(raw.Length <= MaxTags, $"Exceeded maximum {MaxTags} supply tags.");
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string item in raw)
        {
            Require(!string.IsNullOrWhiteSpace(item) && item.Length <= MaxTagLength && ModuleCatalog.ValidId(item),
                "Invalid supply tag.");
            Require(set.Add(item), "Duplicate entry in supply tags.");
        }
        return [.. set];
    }

    private static string? NormalizeText(string? value, int maxLen, string name)
    {
        if (value == null) return null;
        Require(!string.IsNullOrWhiteSpace(value) && value.Length <= maxLen, $"Supply valid {name} up to {maxLen} characters.");
        return value;
    }

    private static void ValidateReason(string? reason, string name)
    {
        if (reason != null)
            Require(!string.IsNullOrWhiteSpace(reason) && reason.Length <= MaxReasonLength, $"Supply {name} up to {MaxReasonLength} characters.");
    }

    private bool CheckReplay(string eventId, string kind, string hash, out SupplyAdvanceResult? priorAdvance)
    {
        priorAdvance = null;
        if (!eventLog.TryGetValue(eventId, out var prev)) return false;
        if (prev.Kind != kind || prev.RequestHash != hash)
            throw new InvalidOperationException("Conflicting supply eventId replay.");
        priorAdvance = prev.AdvanceResult;
        return true;
    }

    private void EnsureEventCapacity(long atTick)
    {
        if (eventLog.Count >= MaxEvents &&
            (foldedEvents >= MaxFolded || eventsByTick.Count == 0 || eventsByTick.Min.Tick >= atTick))
            throw new InvalidOperationException("Supply event capacity reached.");
    }

    private void RecordEvent(string eventId, long tick, string kind, string hash, SupplyAdvanceResult? advance = null)
    {
        if (eventLog.Count >= MaxEvents)
        {
            if (foldedEvents >= MaxFolded || eventsByTick.Count == 0 || eventsByTick.Min.Tick >= tick)
                throw new InvalidOperationException("Supply event capacity reached.");
            var oldest = eventsByTick.Min;
            eventsByTick.Remove(oldest);
            if (eventLog.TryGetValue(oldest.Id, out var oldEv) && oldEv.AdvanceResult is { Transitions.Length: > 0 } oldAr)
            {
                cachedAdvanceEvents.Remove(oldest);
                cachedAdvanceTransitionCount -= oldAr.Transitions.Length;
            }
            eventLog.Remove(oldest.Id);
            foldedEvents++;
        }
        eventLog.Add(eventId, new(eventId, tick, kind, hash, advance));
        eventsByTick.Add((tick, eventId));
        if (advance is { Transitions.Length: > 0 })
        {
            cachedAdvanceEvents.Add((tick, eventId));
            cachedAdvanceTransitionCount += advance.Transitions.Length;
            while (cachedAdvanceTransitionCount > MaxCachedAdvanceTransitions && cachedAdvanceEvents.Count > 1)
            {
                var victimKey = cachedAdvanceEvents.Min;
                cachedAdvanceEvents.Remove(victimKey);
                var victimEv = eventLog[victimKey.Id];
                int victimLen = victimEv.AdvanceResult!.Transitions.Length;
                cachedAdvanceTransitionCount -= victimLen;
                eventLog[victimKey.Id] = victimEv with
                {
                    AdvanceResult = victimEv.AdvanceResult with { Transitions = [], TransitionsPruned = true }
                };
            }
        }
    }

    private static string? EffectiveSite(ConsumerRuntime c, SupplyNodeView node) => c.SiteId ?? node.SiteId;

    private bool RegimeMatches(SupplyRegimeView r, ConsumerRuntime c, SupplyNodeView node, long atTick)
    {
        if (!r.Active || (r.UntilTick is long until && until <= atTick))
            return false;
        if (r.SupplyKind != null && r.SupplyKind != c.SupplyKind)
            return false;
        return r.Scope switch
        {
            "global" => true,
            "affiliation" => c.AffiliationId != null && c.AffiliationId == r.ScopeId,
            "region" => node.RegionId != null && node.RegionId == r.ScopeId,
            "site" => EffectiveSite(c, node) is string sid && sid == r.ScopeId,
            "consumer" => c.ConsumerId == r.ScopeId,
            _ => false
        };
    }

    private (int Consumption, int TargetBuffer, BigInteger AttrNum, BigInteger AttrDen) EffectiveParameters(
        ConsumerRuntime c, SupplyNodeView node, long atTick)
    {
        BigInteger consNum = 1, consDen = 1;
        BigInteger tgtNum = 1, tgtDen = 1;
        BigInteger attrNum = 1, attrDen = 1;
        foreach (var r in regimes.Values)
        {
            if (!RegimeMatches(r, c, node, atTick)) continue;
            if (r.ConsumptionMultiplierBps != 10_000)
            {
                consNum *= r.ConsumptionMultiplierBps;
                consDen *= 10_000;
            }
            if (r.TargetBufferMultiplierBps != 10_000)
            {
                tgtNum *= r.TargetBufferMultiplierBps;
                tgtDen *= 10_000;
            }
            if (r.AttritionMultiplierBps != 10_000)
            {
                attrNum *= r.AttritionMultiplierBps;
                attrDen *= 10_000;
            }
        }
        int effCons = c.BaseConsumptionPerTick == 0
            ? 0
            : consNum == 0
                ? 0
                : (int)BigInteger.Clamp((BigInteger)c.BaseConsumptionPerTick * consNum / consDen, 1, MaxRate);
        int effTarget = c.TargetBuffer == 0 || c.BufferCapacity == 0
            ? 0
            : (int)BigInteger.Clamp((BigInteger)c.TargetBuffer * tgtNum / tgtDen, 0, c.BufferCapacity);
        return (effCons, effTarget, attrNum, attrDen);
    }

    private static int EffectiveAttritionPenalty(
        ConsumerRuntime c, long shortfall, BigInteger attrNum, BigInteger attrDen)
    {
        if (shortfall <= 0 || c.AttritionPerShortfallUnit == 0 || c.MaxReadinessPenalty == 0)
            return 0;
        BigInteger raw = (BigInteger)shortfall * c.AttritionPerShortfallUnit * attrNum / attrDen;
        return (int)BigInteger.Clamp(raw, 0, c.MaxReadinessPenalty);
    }

    private static bool CanTraverseNode(SupplyNodeView node, string? consumerAffiliation) =>
        node.Enabled && (node.AffiliationId == null || (consumerAffiliation != null && node.AffiliationId == consumerAffiliation));

    private static int EffectiveEdgeCapacity(SupplyEdgeView e) =>
        !e.Open || e.Interdicted ? 0 : (int)((long)e.CapacityPerTick * (10_000 - e.CongestionBps) / 10_000);

    private static string ClassifyStatus(
        int effCons, int effTarget, int strainThreshold, int steadyDelivered, int newBuffer, int shortfall = 0)
    {
        if (effCons > 0 && steadyDelivered == 0 && (newBuffer == 0 || shortfall > 0))
            return "cutOff";
        if ((effCons > 0 && steadyDelivered < effCons) ||
            newBuffer < effTarget ||
            (strainThreshold > 0 && newBuffer <= strainThreshold))
            return "strained";
        return "supplied";
    }

    private static bool IsBetterPathKey(
        (long Cost, int Hops, string NodeId) candidate,
        (long Cost, int Hops, string NodeId) incumbent)
    {
        int c = candidate.Cost.CompareTo(incumbent.Cost);
        if (c != 0) return c < 0;
        c = candidate.Hops.CompareTo(incumbent.Hops);
        if (c != 0) return c < 0;
        return StringComparer.Ordinal.Compare(candidate.NodeId, incumbent.NodeId) < 0;
    }

    private FlowSnapshot ComputeFlow(long atTick, string? filterSupplyKind = null)
    {
        var snap = new FlowSnapshot();
        foreach (var n in nodes.Values)
            if (filterSupplyKind == null || n.SupplyKind == filterSupplyKind)
                snap.Nodes[n.NodeId] = (n.Enabled ? n.CapacityPerTick : 0, 0);
        foreach (var e in edges.Values)
            if (filterSupplyKind == null || e.SupplyKind == filterSupplyKind)
                snap.Edges[e.EdgeId] = (EffectiveEdgeCapacity(e), 0, 0);

        var activeByKind = new Dictionary<string, List<ConsumerRuntime>>(StringComparer.Ordinal);
        foreach (var c in consumers.Values)
        {
            if (!c.Active) continue;
            if (filterSupplyKind != null && c.SupplyKind != filterSupplyKind) continue;
            if (!activeByKind.TryGetValue(c.SupplyKind, out var list))
                activeByKind[c.SupplyKind] = list = [];
            list.Add(c);
        }

        foreach (string supplyKind in activeByKind.Keys.Order(StringComparer.Ordinal))
        {
            var kindConsumers = activeByKind[supplyKind];
            kindConsumers.Sort(static (a, b) =>
            {
                int cmp = b.Priority.CompareTo(a.Priority);
                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.ConsumerId, b.ConsumerId);
            });

            var kindNodes = nodes.Values.Where(n => n.SupplyKind == supplyKind)
                .OrderBy(n => n.NodeId, StringComparer.Ordinal).ToArray();
            var nodeIndex = new Dictionary<string, int>(kindNodes.Length, StringComparer.Ordinal);
            var nodeRem = new long[kindNodes.Length];
            var nodeUsed = new long[kindNodes.Length];
            for (int i = 0; i < kindNodes.Length; i++)
            {
                var n = kindNodes[i];
                nodeIndex[n.NodeId] = i;
                long cap = !n.Enabled ? 0L
                    : n.Kind == "source" ? n.CapacityPerTick
                    : n.CapacityPerTick == 0 ? long.MaxValue : n.CapacityPerTick;
                nodeRem[i] = cap;
            }

            var kindEdges = edges.Values.Where(e => e.SupplyKind == supplyKind)
                .OrderBy(e => e.EdgeId, StringComparer.Ordinal).ToArray();
            var adj = new List<EdgeLane>[kindNodes.Length];
            for (int i = 0; i < kindNodes.Length; i++) adj[i] = [];
            var edgeRem = new long[kindEdges.Length];
            var fwdUsed = new long[kindEdges.Length];
            var revUsed = new long[kindEdges.Length];
            for (int ei = 0; ei < kindEdges.Length; ei++)
            {
                var e = kindEdges[ei];
                edgeRem[ei] = EffectiveEdgeCapacity(e);
                var fLane = new EdgeLane(e.EdgeId, e.ToNodeId, e.Cost, ei, false);
                adj[nodeIndex[e.FromNodeId]].Add(fLane);
                if (e.Bidirectional)
                {
                    var rLane = new EdgeLane(e.EdgeId, e.FromNodeId, e.Cost, ei, true);
                    adj[nodeIndex[e.ToNodeId]].Add(rLane);
                }
            }
            for (int i = 0; i < adj.Length; i++)
            {
                adj[i].Sort(static (a, b) =>
                {
                    int c = a.Cost.CompareTo(b.Cost);
                    return c != 0 ? c : StringComparer.Ordinal.Compare(a.EdgeId, b.EdgeId);
                });
            }

            long RouteDemand(string targetNodeId, string? consumerAff, long wanted)
            {
                if (wanted <= 0) return 0;
                if (!nodeIndex.TryGetValue(targetNodeId, out int tIdx)) return 0;
                long pushedTotal = 0;
                var bestDist = new (long Cost, int Hops, string NodeId)[kindNodes.Length];
                var parentNode = new int[kindNodes.Length];
                var parentLane = new EdgeLane?[kindNodes.Length];
                var settled = new bool[kindNodes.Length];

                while (pushedTotal < wanted && nodeRem[tIdx] > 0)
                {
                    var tNode = kindNodes[tIdx];
                    if (!CanTraverseNode(tNode, consumerAff)) break;

                    Array.Fill(settled, false);
                    Array.Fill(parentNode, -1);
                    Array.Fill(parentLane, null);
                    var pq = new PriorityQueue<(int Idx, long Cost, int Hops), (long Cost, int Hops, string NodeId)>(
                        Comparer<(long Cost, int Hops, string NodeId)>.Create(static (a, b) =>
                        {
                            int c = a.Cost.CompareTo(b.Cost);
                            if (c != 0) return c;
                            c = a.Hops.CompareTo(b.Hops);
                            return c != 0 ? c : StringComparer.Ordinal.Compare(a.NodeId, b.NodeId);
                        }));

                    bool anySource = false;
                    for (int i = 0; i < kindNodes.Length; i++)
                    {
                        bestDist[i] = (long.MaxValue, int.MaxValue, kindNodes[i].NodeId);
                        var n = kindNodes[i];
                        if (n.Kind == "source" && nodeRem[i] > 0 && CanTraverseNode(n, consumerAff))
                        {
                            bestDist[i] = (0L, 0, n.NodeId);
                            pq.Enqueue((i, 0L, 0), bestDist[i]);
                            anySource = true;
                        }
                    }
                    if (!anySource) break;

                    while (pq.Count > 0)
                    {
                        var (u, dCost, dHops) = pq.Dequeue();
                        if (settled[u]) continue;
                        settled[u] = true;
                        if (u == tIdx) break;
                        foreach (var lane in adj[u])
                        {
                            if (edgeRem[lane.EdgeIndex] <= 0) continue;
                            int v = nodeIndex[lane.ToNodeId];
                            if (settled[v] || nodeRem[v] <= 0 || !CanTraverseNode(kindNodes[v], consumerAff))
                                continue;
                            (long Cost, int Hops, string NodeId) nextKey = (dCost + lane.Cost, dHops + 1, kindNodes[v].NodeId);
                            if (IsBetterPathKey(nextKey, bestDist[v]) ||
                                (nextKey.Cost == bestDist[v].Cost && nextKey.Hops == bestDist[v].Hops &&
                                 parentLane[v] != null && StringComparer.Ordinal.Compare(lane.EdgeId, parentLane[v]!.EdgeId) < 0))
                            {
                                bestDist[v] = nextKey;
                                parentNode[v] = u;
                                parentLane[v] = lane;
                                pq.Enqueue((v, nextKey.Cost, nextKey.Hops), nextKey);
                            }
                        }
                    }

                    if (!settled[tIdx] || bestDist[tIdx].Cost == long.MaxValue) break;

                    long bottleneck = Math.Min(wanted - pushedTotal, nodeRem[tIdx]);
                    int cur = tIdx;
                    while (parentNode[cur] >= 0)
                    {
                        var lane = parentLane[cur]!;
                        bottleneck = Math.Min(bottleneck, edgeRem[lane.EdgeIndex]);
                        cur = parentNode[cur];
                        bottleneck = Math.Min(bottleneck, nodeRem[cur]);
                    }
                    if (bottleneck <= 0) break;

                    nodeRem[tIdx] -= bottleneck;
                    nodeUsed[tIdx] += bottleneck;
                    cur = tIdx;
                    while (parentNode[cur] >= 0)
                    {
                        var lane = parentLane[cur]!;
                        edgeRem[lane.EdgeIndex] -= bottleneck;
                        if (lane.IsReverse) revUsed[lane.EdgeIndex] += bottleneck;
                        else fwdUsed[lane.EdgeIndex] += bottleneck;
                        cur = parentNode[cur];
                        nodeRem[cur] -= bottleneck;
                        nodeUsed[cur] += bottleneck;
                    }
                    pushedTotal += bottleneck;
                }
                return pushedTotal;
            }

            var paramsMap = new Dictionary<string, (int EffCons, int EffTarget)>(kindConsumers.Count, StringComparer.Ordinal);
            var steadyMap = new Dictionary<string, int>(kindConsumers.Count, StringComparer.Ordinal);
            var refillMap = new Dictionary<string, int>(kindConsumers.Count, StringComparer.Ordinal);

            // Pass 1: allocate steady consumption by Priority DESC, ConsumerId ASC
            foreach (var c in kindConsumers)
            {
                var node = nodes[c.NodeId];
                var (effCons, effTarget, _, _) = EffectiveParameters(c, node, atTick);
                paramsMap[c.ConsumerId] = (effCons, effTarget);
                int gotSteady = (int)RouteDemand(c.NodeId, c.AffiliationId, effCons);
                steadyMap[c.ConsumerId] = gotSteady;
            }

            // Pass 2: allocate buffer refill from remaining capacities by Priority DESC, ConsumerId ASC
            foreach (var c in kindConsumers)
            {
                var (effCons, effTarget) = paramsMap[c.ConsumerId];
                int curBuf = c.CurrentBuffer;
                int steadyGot = steadyMap[c.ConsumerId];
                int refillGot = 0;
                if (steadyGot >= effCons && c.RefillRatePerTick > 0 && curBuf < effTarget)
                {
                    int needRefill = Math.Min(c.RefillRatePerTick, effTarget - curBuf);
                    refillGot = (int)RouteDemand(c.NodeId, c.AffiliationId, needRefill);
                }
                refillMap[c.ConsumerId] = refillGot;
                snap.Consumers[c.ConsumerId] = (effCons, effTarget, steadyGot, refillGot);
            }

            for (int i = 0; i < kindNodes.Length; i++)
            {
                var n = kindNodes[i];
                int effCap = n.Enabled ? n.CapacityPerTick : 0;
                int used = (int)Math.Min(int.MaxValue, nodeUsed[i]);
                snap.Nodes[n.NodeId] = (effCap, used);
            }

            for (int ei = 0; ei < kindEdges.Length; ei++)
            {
                var e = kindEdges[ei];
                snap.Edges[e.EdgeId] = (EffectiveEdgeCapacity(e), (int)fwdUsed[ei], (int)revUsed[ei]);
            }
        }

        return snap;
    }

    private void RecordTransition(
        ConsumerRuntime c,
        long atTick,
        string prevStatus,
        string newStatus,
        string trigger,
        SupplyNodeView node,
        List<SupplyTransitionView> emitted,
        ref bool transitionsTruncated,
        HashSet<string> wakeActors,
        HashSet<string> wakeSites)
    {
        if (prevStatus == newStatus) return;
        var tr = new SupplyTransitionView(
            ++TransitionSequence,
            atTick,
            c.ConsumerId,
            c.SupplyKind,
            prevStatus,
            newStatus,
            trigger,
            c.CurrentBuffer,
            c.ReadinessPenalty,
            EffectiveSite(c, node),
            c.ActorId,
            c.AffiliationId);
        recentTransitions.Add(tr);
        if (recentTransitions.Count > MaxTransitionHistory)
            recentTransitions.RemoveAt(0);
        if (AppendResultTransition(emitted, tr))
            transitionsTruncated = true;
        if (c.ActorId != null) wakeActors.Add(c.ActorId);
        if (EffectiveSite(c, node) is string sid) wakeSites.Add(sid);
    }

    private static bool AppendResultTransition(List<SupplyTransitionView> results, SupplyTransitionView tv)
    {
        bool truncated = false;
        if (results.Count >= MaxTransitionHistory)
        {
            results.RemoveAt(0);
            truncated = true;
        }
        results.Add(tv);
        return truncated;
    }

    private static string ResolveTrigger(
        string newStatus, int steadyDelivered, int effCons)
    {
        if (newStatus == "supplied") return "recovery";
        if (newStatus == "cutOff") return "cutOff";
        if (effCons > 0 && steadyDelivered < effCons) return "shortfall";
        return "reserveLow";
    }

    private List<SupplyTransitionView> AdvanceTo(
        long targetTick,
        HashSet<string> wakeActors,
        HashSet<string> wakeSites,
        out bool transitionsTruncated)
    {
        var transitions = new List<SupplyTransitionView>();
        transitionsTruncated = false;
        if (targetTick <= Tick)
        {
            Tick = targetTick;
            return transitions;
        }

        long t = Tick;
        while (t < targetTick)
        {
            long regimeLimit = targetTick;
            foreach (var r in regimes.Values)
            {
                if (r.Active && r.UntilTick is long until && until > t && until < regimeLimit)
                    regimeLimit = until;
            }

            while (t < regimeLimit)
            {
                var flow = ComputeFlow(t);
                long safeLinear = regimeLimit - t;
                bool anyTransitionOnFirstTick = false;

                var orderedConsumers = consumers.Values
                    .Where(c => c.Active)
                    .OrderBy(c => c.ConsumerId, StringComparer.Ordinal)
                    .ToArray();

                var evalCache = new (ConsumerRuntime Consumer, SupplyNodeView Node, int EffCons, int EffTarget,
                    int Steady, int Refill, BigInteger AttrNum, BigInteger AttrDen)[orderedConsumers.Length];

                for (int i = 0; i < orderedConsumers.Length; i++)
                {
                    var c = orderedConsumers[i];
                    var node = nodes[c.NodeId];
                    var (effCons, effTarget, attrNum, attrDen) = EffectiveParameters(c, node, t);
                    var (_, _, steady, refill) = flow.Consumers[c.ConsumerId];
                    evalCache[i] = (c, node, effCons, effTarget, steady, refill, attrNum, attrDen);

                    int needFromBuffer = Math.Max(0, effCons - steady);
                    if (needFromBuffer == 0)
                    {
                        int nextBuf = c.CurrentBuffer + refill;
                        string nextStatus = ClassifyStatus(effCons, effTarget, c.StrainThreshold, steady, nextBuf);
                        if (nextStatus != c.Status || c.ConsecutiveShortfallTicks > 0)
                            anyTransitionOnFirstTick = true;

                        if (refill > 0)
                        {
                            long maxRefillTicks = (long)(effTarget - c.CurrentBuffer) / refill;
                            if (maxRefillTicks <= 1)
                                anyTransitionOnFirstTick = true;
                            else
                                safeLinear = Math.Min(safeLinear, maxRefillTicks);
                        }
                        if (c.ReadinessPenalty > 0 && c.ReadinessRecoveryPerTick > 0)
                        {
                            if (c.ReadinessPenalty <= c.ReadinessRecoveryPerTick)
                                anyTransitionOnFirstTick = true;
                            else
                                safeLinear = Math.Min(safeLinear, (long)(c.ReadinessPenalty - 1) / c.ReadinessRecoveryPerTick);
                        }
                    }
                    else
                    {
                        int fromBuf = Math.Min(c.CurrentBuffer, needFromBuffer);
                        int shortfall1 = needFromBuffer - fromBuf;
                        int nextBuf1 = c.CurrentBuffer - fromBuf;
                        string nextStatus1 = ClassifyStatus(effCons, effTarget, c.StrainThreshold, steady, nextBuf1, shortfall1);
                        if (nextStatus1 != c.Status)
                            anyTransitionOnFirstTick = true;

                        if (c.CurrentBuffer > 0)
                        {
                            if (c.CurrentBuffer < needFromBuffer)
                            {
                                anyTransitionOnFirstTick = true;
                            }
                            else
                            {
                                long bufSteps = (long)(c.CurrentBuffer - needFromBuffer) / needFromBuffer;
                                safeLinear = Math.Min(safeLinear, bufSteps);
                                if (c.StrainThreshold > 0 && c.CurrentBuffer > c.StrainThreshold)
                                {
                                    long toStrain = ((long)(c.CurrentBuffer - c.StrainThreshold + needFromBuffer - 1)) / needFromBuffer;
                                    if (toStrain <= 1) anyTransitionOnFirstTick = true;
                                    else safeLinear = Math.Min(safeLinear, toStrain - 1);
                                }
                            }
                            if (c.ReadinessPenalty > 0 && c.ReadinessRecoveryPerTick > 0)
                            {
                                if (c.ReadinessPenalty <= c.ReadinessRecoveryPerTick)
                                    anyTransitionOnFirstTick = true;
                                else
                                    safeLinear = Math.Min(safeLinear, (long)(c.ReadinessPenalty - 1) / c.ReadinessRecoveryPerTick);
                            }
                        }
                        else
                        {
                            if (shortfall1 > 0 && c.ConsecutiveShortfallTicks == 0)
                                anyTransitionOnFirstTick = true;
                            int penDelta = EffectiveAttritionPenalty(c, shortfall1, attrNum, attrDen);
                            if (penDelta > 0 && c.ReadinessPenalty < c.MaxReadinessPenalty)
                            {
                                int remPen = c.MaxReadinessPenalty - c.ReadinessPenalty;
                                if (remPen <= penDelta) anyTransitionOnFirstTick = true;
                                else safeLinear = Math.Min(safeLinear, (long)(remPen - 1) / penDelta);
                            }
                        }
                    }
                }

                long jump = anyTransitionOnFirstTick || safeLinear <= 1 ? 1L : safeLinear;
                long nextTick = t + jump;

                for (int i = 0; i < evalCache.Length; i++)
                {
                    var (c, node, effCons, effTarget, steady, refill, attrNum, attrDen) = evalCache[i];
                    int needFromBuffer = Math.Max(0, effCons - steady);
                    int stepShortfall = 0;
                    if (needFromBuffer == 0)
                    {
                        c.CurrentBuffer += (int)(jump * refill);
                        c.CumulativeFlowDelivered += jump * ((long)steady + refill);
                        c.ConsecutiveShortfallTicks = 0;
                        if (c.ReadinessPenalty > 0 && c.ReadinessRecoveryPerTick > 0)
                            c.ReadinessPenalty = (int)Math.Max(0L, c.ReadinessPenalty - jump * c.ReadinessRecoveryPerTick);
                    }
                    else if (c.CurrentBuffer > 0)
                    {
                        // jump is guaranteed 1 if CurrentBuffer < needFromBuffer, or <= (Buffer - need) / need
                        int totalDraw = (int)(jump * needFromBuffer);
                        int fromBuf = Math.Min(c.CurrentBuffer, totalDraw);
                        int shortfall = totalDraw - fromBuf;
                        stepShortfall = shortfall;
                        c.CurrentBuffer -= fromBuf;
                        c.CumulativeFlowDelivered += jump * steady;
                        if (shortfall > 0)
                        {
                            c.CumulativeShortfall += shortfall;
                            c.ConsecutiveShortfallTicks += jump;
                            int penDelta = EffectiveAttritionPenalty(c, shortfall, attrNum, attrDen);
                            c.ReadinessPenalty = Math.Min(c.MaxReadinessPenalty, c.ReadinessPenalty + penDelta);
                        }
                        else
                        {
                            c.ConsecutiveShortfallTicks = 0;
                            if (c.ReadinessPenalty > 0 && c.ReadinessRecoveryPerTick > 0)
                                c.ReadinessPenalty = (int)Math.Max(0L, c.ReadinessPenalty - jump * c.ReadinessRecoveryPerTick);
                        }
                    }
                    else
                    {
                        int shortfallPerTick = needFromBuffer;
                        stepShortfall = shortfallPerTick;
                        c.CumulativeFlowDelivered += jump * steady;
                        c.CumulativeShortfall += jump * shortfallPerTick;
                        c.ConsecutiveShortfallTicks += jump;
                        int penPerTick = EffectiveAttritionPenalty(c, shortfallPerTick, attrNum, attrDen);
                        if (penPerTick > 0 && c.ReadinessPenalty < c.MaxReadinessPenalty)
                        {
                            long inc = jump * penPerTick;
                            c.ReadinessPenalty = (int)Math.Min(c.MaxReadinessPenalty, c.ReadinessPenalty + inc);
                        }
                    }

                    c.LastEvaluatedTick = nextTick;
                    string newStatus = ClassifyStatus(effCons, effTarget, c.StrainThreshold, steady, c.CurrentBuffer, stepShortfall);
                    string prevStatus = c.Status;
                    if (newStatus != prevStatus)
                    {
                        c.Status = newStatus;
                        RecordTransition(c, nextTick, prevStatus, newStatus, ResolveTrigger(newStatus, steady, effCons),
                            node, transitions, ref transitionsTruncated, wakeActors, wakeSites);
                    }
                }

                t = nextTick;
                Tick = nextTick;
            }
        }

        return transitions;
    }

    private static string ProjectConsumerStatus(ConsumerRuntime c, int effCons, int effTarget, int steady, int refill)
    {
        int shortfall = steady < effCons ? Math.Max(0, (effCons - steady) - c.CurrentBuffer) : 0;
        int projectedBuf = steady < effCons
            ? Math.Max(0, c.CurrentBuffer - (effCons - steady))
            : Math.Min(c.BufferCapacity, c.CurrentBuffer + refill);
        return ClassifyStatus(effCons, effTarget, c.StrainThreshold, steady, projectedBuf, shortfall);
    }

    private bool HasMatchingActiveConsumers(string? supplyKind)
    {
        foreach (var c in consumers.Values)
            if (c.Active && (supplyKind == null || c.SupplyKind == supplyKind))
                return true;
        return false;
    }

    private bool HasWakeableConsumers(string? supplyKind)
    {
        foreach (var c in consumers.Values)
        {
            if (!c.Active || (supplyKind != null && c.SupplyKind != supplyKind)) continue;
            if (c.ActorId != null || EffectiveSite(c, nodes[c.NodeId]) != null)
                return true;
        }
        return false;
    }

    private Dictionary<string, string>? CaptureProjectedStatuses(
        bool computeWakeups,
        string? supplyKind,
        bool includeIncomingWakeable = false)
    {
        if (!computeWakeups) return null;
        if (!includeIncomingWakeable && !HasWakeableConsumers(supplyKind)) return null;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!HasMatchingActiveConsumers(supplyKind)) return map;
        var flow = ComputeFlow(Tick, supplyKind);
        foreach (var (cid, tup) in flow.Consumers)
        {
            var c = consumers[cid];
            map[cid] = ProjectConsumerStatus(c, tup.EffConsumption, tup.EffTarget, tup.Steady, tup.Refill);
        }
        return map;
    }

    private void CollectChangedProjectedWakeups(
        Dictionary<string, string>? beforeProjected,
        string? supplyKind,
        HashSet<string> wakeActors,
        HashSet<string> wakeSites,
        Func<ConsumerRuntime, (bool WakeActor, bool WakeSite)>? reassignmentWake = null)
    {
        if (beforeProjected == null || !HasMatchingActiveConsumers(supplyKind)) return;
        var flow = ComputeFlow(Tick, supplyKind);
        foreach (var (cid, tup) in flow.Consumers)
        {
            var c = consumers[cid];
            string after = ProjectConsumerStatus(c, tup.EffConsumption, tup.EffTarget, tup.Steady, tup.Refill);
            bool changed = beforeProjected.TryGetValue(cid, out string? before) ? after != before : after != c.Status;
            if (changed)
            {
                if (c.ActorId != null) wakeActors.Add(c.ActorId);
                if (EffectiveSite(c, nodes[c.NodeId]) is string sid) wakeSites.Add(sid);
            }
            else if (reassignmentWake != null && after != "supplied")
            {
                var (wakeActor, wakeSite) = reassignmentWake(c);
                if (wakeActor && c.ActorId != null) wakeActors.Add(c.ActorId);
                if (wakeSite && EffectiveSite(c, nodes[c.NodeId]) is string sid) wakeSites.Add(sid);
            }
        }
    }

    private bool EdgeVisibleToAffiliation(SupplyEdgeView e, string? affiliationId)
    {
        if (affiliationId == null) return true;
        var from = nodes[e.FromNodeId];
        var to = nodes[e.ToNodeId];
        return (from.AffiliationId == null || from.AffiliationId == affiliationId) &&
               (to.AffiliationId == null || to.AffiliationId == affiliationId);
    }

    private bool RegimeVisibleToAffiliation(SupplyRegimeView r, string? affiliationId)
    {
        if (affiliationId == null) return true;
        return r.Scope switch
        {
            "global" => true,
            "affiliation" => r.ScopeId == affiliationId,
            "consumer" => consumers.TryGetValue(r.ScopeId!, out var c) && c.AffiliationId == affiliationId,
            "site" => nodes.Values.Any(n => n.SiteId == r.ScopeId && (n.AffiliationId == null || n.AffiliationId == affiliationId)) ||
                      consumers.Values.Any(c => c.AffiliationId == affiliationId && EffectiveSite(c, nodes[c.NodeId]) == r.ScopeId),
            "region" => nodes.Values.Any(n => n.RegionId == r.ScopeId && (n.AffiliationId == null || n.AffiliationId == affiliationId)) ||
                        consumers.Values.Any(c => c.AffiliationId == affiliationId && nodes[c.NodeId].RegionId == r.ScopeId),
            _ => false
        };
    }

    private static int CompareUpdatedOrdinal((long UpdatedTick, string Id) a, (long UpdatedTick, string Id) b)
    {
        int c = a.UpdatedTick.CompareTo(b.UpdatedTick);
        return c != 0 ? c : StringComparer.Ordinal.Compare(a.Id, b.Id);
    }

    private static long EffectiveRegimeEndTick(SupplyRegimeView r)
    {
        if (!r.Active && r.UntilTick is long until)
            return Math.Min(r.UpdatedTick, until);
        return r.Active ? r.UntilTick!.Value : r.UpdatedTick;
    }

    private bool HasEvictableInactiveConsumerBefore(long atTick)
    {
        foreach (var c in consumers.Values)
            if (!c.Active && c.UpdatedTick < atTick)
                return true;
        return false;
    }

    private void EvictOldestInactiveConsumerBefore(long atTick)
    {
        ConsumerRuntime? victim = null;
        foreach (var c in consumers.Values)
        {
            if (c.Active || c.UpdatedTick >= atTick) continue;
            if (victim == null || CompareUpdatedOrdinal((c.UpdatedTick, c.ConsumerId), (victim.UpdatedTick, victim.ConsumerId)) < 0)
                victim = c;
        }
        if (victim == null || foldedConsumers >= MaxFolded)
            throw new InvalidOperationException(ConsumerLimit.Reached());
        consumers.Remove(victim.ConsumerId);
        foldedConsumers++;
    }

    private static bool IsEvictableRegimeBefore(SupplyRegimeView r, long atTick)
    {
        if (!r.Active)
            return EffectiveRegimeEndTick(r) < atTick;
        return r.UntilTick is long until && until < atTick;
    }

    private bool HasEvictableRegimeBefore(long atTick)
    {
        foreach (var r in regimes.Values)
            if (IsEvictableRegimeBefore(r, atTick))
                return true;
        return false;
    }

    private void EvictOldestEndedRegimeBefore(long atTick)
    {
        SupplyRegimeView? victim = null;
        foreach (var r in regimes.Values)
        {
            if (!IsEvictableRegimeBefore(r, atTick)) continue;
            if (victim == null ||
                CompareUpdatedOrdinal((EffectiveRegimeEndTick(r), r.RegimeId), (EffectiveRegimeEndTick(victim), victim.RegimeId)) < 0)
                victim = r;
        }
        if (victim == null || foldedRegimes >= MaxFolded)
            throw new InvalidOperationException(RegimeLimit.Reached());
        regimes.Remove(victim.RegimeId);
        foldedRegimes++;
    }

    private bool HasEvictableClosedEdgeBefore(long atTick)
    {
        foreach (var e in edges.Values)
            if (!e.Open && e.UpdatedTick < atTick)
                return true;
        return false;
    }

    private void EvictOldestClosedEdgeBefore(long atTick)
    {
        SupplyEdgeView? victim = null;
        foreach (var e in edges.Values)
        {
            if (e.Open || e.UpdatedTick >= atTick) continue;
            if (victim == null || CompareUpdatedOrdinal((e.UpdatedTick, e.EdgeId), (victim.UpdatedTick, victim.EdgeId)) < 0)
                victim = e;
        }
        if (victim == null || foldedEdges >= MaxFolded)
            throw new InvalidOperationException(EdgeLimit.Reached());
        edges.Remove(victim.EdgeId);
        foldedEdges++;
    }

    private bool TrySelectEvictableDisabledNodeBefore(long atTick, [NotNullWhen(true)] out SupplyNodeView? victim)
    {
        victim = null;
        (long RetiredTick, string NodeId)? best = null;
        foreach (var candidate in EvictableDisabledNodesBefore(atTick))
            if (best == null || CompareUpdatedOrdinal(candidate, best.Value) < 0)
                best = candidate;
        if (best == null) return false;
        victim = nodes[best.Value.NodeId];
        return true;
    }

    private List<(long RetiredTick, string NodeId)> EvictableDisabledNodesBefore(long atTick)
    {
        var evictable = new List<(long RetiredTick, string NodeId)>();
        if (foldedNodes >= MaxFolded) return evictable;
        var candidates = new Dictionary<string, (long RetiredTick, int EdgeCount, int ConsumerCount, bool Blocked)>(StringComparer.Ordinal);
        foreach (var n in nodes.Values)
        {
            if (!n.Enabled && n.UpdatedTick < atTick)
                candidates[n.NodeId] = (n.UpdatedTick, 0, 0, false);
        }
        if (candidates.Count == 0) return evictable;

        foreach (var e in edges.Values)
        {
            bool blockedEdge = e.Open || e.UpdatedTick >= atTick;
            foreach (string endpoint in new[] { e.FromNodeId, e.ToNodeId })
            {
                if (!candidates.TryGetValue(endpoint, out var st)) continue;
                candidates[endpoint] = blockedEdge
                    ? st with { Blocked = true }
                    : st with
                    {
                        EdgeCount = st.EdgeCount + 1,
                        RetiredTick = Math.Max(st.RetiredTick, e.UpdatedTick)
                    };
            }
        }

        foreach (var c in consumers.Values)
        {
            if (!candidates.TryGetValue(c.NodeId, out var st)) continue;
            bool blockedCon = c.Active || c.UpdatedTick >= atTick;
            candidates[c.NodeId] = blockedCon
                ? st with { Blocked = true }
                : st with
                {
                    ConsumerCount = st.ConsumerCount + 1,
                    RetiredTick = Math.Max(st.RetiredTick, c.UpdatedTick)
                };
        }

        foreach (var (nodeId, st) in candidates)
        {
            if (st.Blocked) continue;
            if (foldedEdges > MaxFolded - st.EdgeCount || foldedConsumers > MaxFolded - st.ConsumerCount) continue;
            evictable.Add((st.RetiredTick, nodeId));
        }
        return evictable;
    }

    private bool HasEvictableDisabledNodeBefore(long atTick) =>
        TrySelectEvictableDisabledNodeBefore(atTick, out _);

    private void EvictOldestDisabledNodeBefore(long atTick)
    {
        if (!TrySelectEvictableDisabledNodeBefore(atTick, out var victim))
            throw new InvalidOperationException(NodeLimit.Reached());

        string[] cascadeEdges = edges.Values
            .Where(e => e.FromNodeId == victim.NodeId || e.ToNodeId == victim.NodeId)
            .Select(e => e.EdgeId)
            .ToArray();
        string[] cascadeConsumers = consumers.Values
            .Where(c => c.NodeId == victim.NodeId)
            .Select(c => c.ConsumerId)
            .ToArray();

        foreach (string eid in cascadeEdges)
            if (edges.Remove(eid)) foldedEdges++;
        foreach (string cid in cascadeConsumers)
            if (consumers.Remove(cid)) foldedConsumers++;
        nodes.Remove(victim.NodeId);
        foldedNodes++;
    }

    internal bool DefineNode(
        SupplyNodeRequest req,
        bool computeWakeups,
        out List<SupplyTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.NodeId, "nodeId");
        ModuleCatalog.CheckId(req.SupplyKind, "supplyKind");
        Require(req.Kind is "source" or "relay" or "depot", "Supply node kind must be source, relay, or depot.");
        Require(req.CapacityPerTick is >= 0 and <= MaxRate, $"Supply capacityPerTick must be 0..{MaxRate}.");
        if (req.AffiliationId != null) ModuleCatalog.CheckId(req.AffiliationId, "affiliationId");
        if (req.SiteId != null) ModuleCatalog.CheckId(req.SiteId, "siteId");
        if (req.RegionId != null) ModuleCatalog.CheckId(req.RegionId, "regionId");
        var tags = NormalizeTags(req.Tags);

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(new
        {
            req.Tick, req.NodeId, req.Kind, req.SupplyKind, req.CapacityPerTick,
            req.AffiliationId, req.SiteId, req.RegionId, req.Enabled, tags
        });
        if (CheckReplay(req.EventId, "defineNode", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        bool existingNode = nodes.TryGetValue(req.NodeId, out var existing);
        if (existingNode)
        {
            Require(existing!.SupplyKind == req.SupplyKind, "Cannot change supplyKind of an existing supply node.");
        }
        else if (nodes.Count >= MaxNodes)
        {
            if (!HasEvictableDisabledNodeBefore(req.Tick)) NodeLimit.Require(nodes.Count);
        }

        transitions = AdvanceTo(req.Tick, wakeActors, wakeSites, out _);
        if (!existingNode && nodes.Count >= MaxNodes)
            EvictOldestDisabledNodeBefore(req.Tick);
        string? prevNodeSiteId = nodes.TryGetValue(req.NodeId, out var prevNode) ? prevNode.SiteId : null;
        bool siteChangedOnExisting = prevNode != null && req.SiteId != prevNodeSiteId;
        bool incomingWakeable = req.SiteId != null && consumers.Values.Any(c => c.Active && c.NodeId == req.NodeId);
        var beforeProjected = CaptureProjectedStatuses(computeWakeups, req.SupplyKind, incomingWakeable);
        nodes[req.NodeId] = new(
            req.NodeId, req.Kind, req.SupplyKind, req.CapacityPerTick, req.Enabled,
            req.Tick, tags, req.AffiliationId, req.SiteId, req.RegionId);
        RecordEvent(req.EventId, req.Tick, "defineNode", hash);
        CollectChangedProjectedWakeups(
            beforeProjected,
            req.SupplyKind,
            wakeActors,
            wakeSites,
            siteChangedOnExisting && req.SiteId != null ? c => (false, c.NodeId == req.NodeId && c.SiteId == null) : null);
        return true;
    }

    internal bool DefineEdge(
        SupplyEdgeRequest req,
        bool computeWakeups,
        out List<SupplyTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.EdgeId, "edgeId");
        ModuleCatalog.CheckId(req.FromNodeId, "fromNodeId");
        ModuleCatalog.CheckId(req.ToNodeId, "toNodeId");
        Require(req.FromNodeId != req.ToNodeId, "Supply edge endpoints must differ.");
        ModuleCatalog.CheckId(req.SupplyKind, "supplyKind");
        Require(req.CapacityPerTick is >= 0 and <= MaxRate, $"Supply edge capacityPerTick must be 0..{MaxRate}.");
        Require(req.Cost is >= 1 and <= MaxCost, $"Supply edge cost must be 1..{MaxCost}.");
        Require(req.CongestionBps is >= 0 and <= 10_000, "Supply congestionBps must be 0..10000.");
        ValidateReason(req.InterdictionReason, "interdictionReason");
        Require(req.Interdicted || req.InterdictionReason == null, "Interdiction reason requires interdicted=true.");
        var tags = NormalizeTags(req.Tags);

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(new
        {
            req.Tick, req.EdgeId, req.FromNodeId, req.ToNodeId, req.SupplyKind,
            req.CapacityPerTick, req.Cost, req.Open, req.Bidirectional,
            req.CongestionBps, req.Interdicted, req.InterdictionReason, tags
        });
        if (CheckReplay(req.EventId, "defineEdge", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        if (!nodes.TryGetValue(req.FromNodeId, out var fromNode) || !nodes.TryGetValue(req.ToNodeId, out var toNode))
            throw new ArgumentException("Supply edge endpoints must exist.");
        Require(fromNode.SupplyKind == req.SupplyKind && toNode.SupplyKind == req.SupplyKind,
            "Supply edge supplyKind must match both endpoint nodes.");
        bool existingEdge = edges.TryGetValue(req.EdgeId, out var existing);
        if (existingEdge)
        {
            Require(existing!.SupplyKind == req.SupplyKind &&
                    existing.FromNodeId == req.FromNodeId &&
                    existing.ToNodeId == req.ToNodeId &&
                    existing.Bidirectional == req.Bidirectional,
                "Cannot change supplyKind or topology endpoints of an existing supply edge.");
        }
        else if (edges.Count >= MaxEdges)
        {
            if (!HasEvictableClosedEdgeBefore(req.Tick) || foldedEdges >= MaxFolded) EdgeLimit.Require(edges.Count);
        }

        transitions = AdvanceTo(req.Tick, wakeActors, wakeSites, out _);
        if (!existingEdge && edges.Count >= MaxEdges)
            EvictOldestClosedEdgeBefore(req.Tick);
        var beforeProjected = CaptureProjectedStatuses(computeWakeups, req.SupplyKind);
        edges[req.EdgeId] = new(
            req.EdgeId, req.FromNodeId, req.ToNodeId, req.SupplyKind,
            req.CapacityPerTick, req.Cost, req.Open, req.Bidirectional,
            req.CongestionBps, req.Interdicted, req.Tick, tags, req.InterdictionReason);
        RecordEvent(req.EventId, req.Tick, "defineEdge", hash);
        CollectChangedProjectedWakeups(beforeProjected, req.SupplyKind, wakeActors, wakeSites);
        return true;
    }

    internal bool UpdateEdge(
        SupplyEdgeUpdateRequest req,
        bool computeWakeups,
        out List<SupplyTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.EdgeId, "edgeId");
        Require(!(req.InterdictionReason != null && req.ClearInterdictionReason),
            "Cannot both supply and clear interdictionReason.");
        ValidateReason(req.InterdictionReason, "interdictionReason");
        if (req.CapacityPerTick is int cap) Require(cap is >= 0 and <= MaxRate, $"Supply edge capacityPerTick must be 0..{MaxRate}.");
        if (req.Cost is int cost) Require(cost is >= 1 and <= MaxCost, $"Supply edge cost must be 1..{MaxCost}.");
        if (req.CongestionBps is int cong) Require(cong is >= 0 and <= 10_000, "Supply congestionBps must be 0..10000.");

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "updateEdge", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(edges.TryGetValue(req.EdgeId, out var prev), "Unknown supply edge.");

        bool nextOpen = req.Open ?? prev.Open;
        bool nextInterdicted = req.Interdicted ?? prev.Interdicted;
        Require(nextInterdicted || req.InterdictionReason == null, "Interdiction reason requires interdicted=true.");
        string? nextReason = !nextInterdicted || req.ClearInterdictionReason
            ? null
            : (req.InterdictionReason ?? prev.InterdictionReason);

        transitions = AdvanceTo(req.Tick, wakeActors, wakeSites, out _);
        prev = edges[req.EdgeId];
        var beforeProjected = CaptureProjectedStatuses(computeWakeups, prev.SupplyKind);
        edges[req.EdgeId] = prev with
        {
            Open = nextOpen,
            CapacityPerTick = req.CapacityPerTick ?? prev.CapacityPerTick,
            Cost = req.Cost ?? prev.Cost,
            CongestionBps = req.CongestionBps ?? prev.CongestionBps,
            Interdicted = nextInterdicted,
            UpdatedTick = req.Tick,
            InterdictionReason = nextReason
        };
        RecordEvent(req.EventId, req.Tick, "updateEdge", hash);
        CollectChangedProjectedWakeups(beforeProjected, prev.SupplyKind, wakeActors, wakeSites);
        return true;
    }

    internal bool RegisterConsumer(
        SupplyConsumerRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<SupplyTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.ConsumerId, "consumerId");
        ModuleCatalog.CheckId(req.NodeId, "nodeId");
        ModuleCatalog.CheckId(req.SupplyKind, "supplyKind");
        Require(req.BaseConsumptionPerTick is >= 0 and <= MaxRate, $"BaseConsumptionPerTick must be 0..{MaxRate}.");
        Require(req.BufferCapacity is >= 0 and <= MaxBuffer, $"BufferCapacity must be 0..{MaxBuffer}.");
        int target = req.TargetBuffer ?? req.BufferCapacity;
        int refill = req.RefillRatePerTick ?? req.BufferCapacity;
        Require(target >= 0 && target <= req.BufferCapacity, "TargetBuffer must be in 0..BufferCapacity.");
        Require(refill is >= 0 and <= MaxBuffer, $"RefillRatePerTick must be 0..{MaxBuffer}.");
        Require(req.InitialBuffer == null || (req.InitialBuffer.Value >= 0 && req.InitialBuffer.Value <= req.BufferCapacity),
            "InitialBuffer must be in 0..BufferCapacity.");
        Require(req.StrainThreshold >= 0 && req.StrainThreshold <= req.BufferCapacity,
            "StrainThreshold must be in 0..BufferCapacity.");
        Require(req.Priority is >= -100_000 and <= 100_000, "Priority must be in -100000..100000.");
        Require(req.AttritionPerShortfallUnit is >= 0 and <= 10_000, "AttritionPerShortfallUnit must be 0..10000.");
        Require(req.MaxReadinessPenalty is >= 0 and <= MaxReadinessPenaltyCap, $"MaxReadinessPenalty must be 0..{MaxReadinessPenaltyCap}.");
        Require(req.ReadinessRecoveryPerTick is >= 0 and <= MaxReadinessPenaltyCap, $"ReadinessRecoveryPerTick must be 0..{MaxReadinessPenaltyCap}.");
        if (req.ActorId != null)
        {
            ModuleCatalog.CheckId(req.ActorId, "actorId");
            Require(ids.Known(req.ActorId), "Unknown supply consumer actorId.");
        }
        if (req.GroupId != null) ModuleCatalog.CheckId(req.GroupId, "groupId");
        if (req.AffiliationId != null) ModuleCatalog.CheckId(req.AffiliationId, "affiliationId");
        if (req.SiteId != null) ModuleCatalog.CheckId(req.SiteId, "siteId");

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "registerConsumer", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(nodes.TryGetValue(req.NodeId, out var node), "Unknown supply consumer nodeId.");
        Require(node.SupplyKind == req.SupplyKind, "Supply consumer supplyKind must match its node.");

        bool existingFound = consumers.TryGetValue(req.ConsumerId, out var prev);
        if (existingFound)
        {
            Require(prev!.SupplyKind == req.SupplyKind, "Cannot change supplyKind of an existing supply consumer.");
        }
        else if (consumers.Count >= MaxConsumers)
        {
            if (!HasEvictableInactiveConsumerBefore(req.Tick) || foldedConsumers >= MaxFolded) ConsumerLimit.Require(consumers.Count);
        }

        transitions = AdvanceTo(req.Tick, wakeActors, wakeSites, out _);
        if (!existingFound && consumers.Count >= MaxConsumers)
            EvictOldestInactiveConsumerBefore(req.Tick);
        ConsumerRuntime? existingBefore = existingFound ? consumers[req.ConsumerId] : null;
        string? prevActorId = existingBefore is { Active: true } ? existingBefore.ActorId : null;
        string? prevEffSite = existingBefore is { Active: true } ? EffectiveSite(existingBefore, nodes[existingBefore.NodeId]) : null;
        bool incomingWakeable = req.Active && (req.ActorId != null || (req.SiteId ?? node.SiteId) != null);
        var beforeProjected = CaptureProjectedStatuses(computeWakeups, req.SupplyKind, incomingWakeable);

        if (existingFound)
        {
            prev = consumers[req.ConsumerId];
            int curBuf = req.InitialBuffer ?? Math.Min(prev.CurrentBuffer, req.BufferCapacity);
            int curPen = Math.Min(prev.ReadinessPenalty, req.MaxReadinessPenalty);
            consumers[req.ConsumerId] = new ConsumerRuntime
            {
                ConsumerId = req.ConsumerId,
                NodeId = req.NodeId,
                SupplyKind = req.SupplyKind,
                BaseConsumptionPerTick = req.BaseConsumptionPerTick,
                BufferCapacity = req.BufferCapacity,
                TargetBuffer = target,
                CurrentBuffer = curBuf,
                RefillRatePerTick = refill,
                StrainThreshold = req.StrainThreshold,
                Priority = req.Priority,
                AttritionPerShortfallUnit = req.AttritionPerShortfallUnit,
                MaxReadinessPenalty = req.MaxReadinessPenalty,
                ReadinessRecoveryPerTick = req.ReadinessRecoveryPerTick,
                ReadinessPenalty = curPen,
                CumulativeFlowDelivered = prev.CumulativeFlowDelivered,
                CumulativeShortfall = prev.CumulativeShortfall,
                ConsecutiveShortfallTicks = req.Active ? prev.ConsecutiveShortfallTicks : 0,
                Status = req.Active ? (prev.Active ? prev.Status : "supplied") : "inactive",
                Active = req.Active,
                LastEvaluatedTick = prev.LastEvaluatedTick,
                UpdatedTick = req.Tick,
                ActorId = req.ActorId,
                GroupId = req.GroupId,
                AffiliationId = req.AffiliationId,
                SiteId = req.SiteId
            };
        }
        else
        {
            int initBuf = req.InitialBuffer ?? req.BufferCapacity;
            consumers[req.ConsumerId] = new ConsumerRuntime
            {
                ConsumerId = req.ConsumerId,
                NodeId = req.NodeId,
                SupplyKind = req.SupplyKind,
                BaseConsumptionPerTick = req.BaseConsumptionPerTick,
                BufferCapacity = req.BufferCapacity,
                TargetBuffer = target,
                CurrentBuffer = initBuf,
                RefillRatePerTick = refill,
                StrainThreshold = req.StrainThreshold,
                Priority = req.Priority,
                AttritionPerShortfallUnit = req.AttritionPerShortfallUnit,
                MaxReadinessPenalty = req.MaxReadinessPenalty,
                ReadinessRecoveryPerTick = req.ReadinessRecoveryPerTick,
                ReadinessPenalty = 0,
                CumulativeFlowDelivered = 0,
                CumulativeShortfall = 0,
                ConsecutiveShortfallTicks = 0,
                Status = req.Active ? "supplied" : "inactive",
                Active = req.Active,
                LastEvaluatedTick = req.Tick,
                UpdatedTick = req.Tick,
                ActorId = req.ActorId,
                GroupId = req.GroupId,
                AffiliationId = req.AffiliationId,
                SiteId = req.SiteId
            };
        }

        RecordEvent(req.EventId, req.Tick, "registerConsumer", hash);
        string? nextEffSite = req.Active ? (req.SiteId ?? node.SiteId) : null;
        bool actorReassigned = existingBefore is { Active: true } && req.Active && req.ActorId != null && req.ActorId != prevActorId;
        bool siteReassigned = existingBefore is { Active: true } && req.Active && nextEffSite != null && nextEffSite != prevEffSite;
        CollectChangedProjectedWakeups(
            beforeProjected,
            req.SupplyKind,
            wakeActors,
            wakeSites,
            actorReassigned || siteReassigned
                ? c => c.ConsumerId == req.ConsumerId ? (actorReassigned, siteReassigned) : (false, false)
                : null);
        return true;
    }

    internal bool SetRegime(
        SupplyRegimeRequest req,
        bool computeWakeups,
        out List<SupplyTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.RegimeId, "regimeId");
        Require(req.Scope is "global" or "affiliation" or "region" or "site" or "consumer",
            "Regime scope must be global, affiliation, region, site, or consumer.");
        if (req.Scope == "global")
            Require(req.ScopeId == null, "Global supply regime cannot supply scopeId.");
        else
        {
            Require(req.ScopeId != null, $"Supply regime scope '{req.Scope}' requires scopeId.");
            ModuleCatalog.CheckId(req.ScopeId, "scopeId");
        }
        if (req.SupplyKind != null) ModuleCatalog.CheckId(req.SupplyKind, "supplyKind");
        Require(req.ConsumptionMultiplierBps is >= 0 and <= MaxMultiplierBps, $"ConsumptionMultiplierBps must be 0..{MaxMultiplierBps}.");
        Require(req.TargetBufferMultiplierBps is >= 0 and <= MaxMultiplierBps, $"TargetBufferMultiplierBps must be 0..{MaxMultiplierBps}.");
        Require(req.AttritionMultiplierBps is >= 0 and <= MaxMultiplierBps, $"AttritionMultiplierBps must be 0..{MaxMultiplierBps}.");
        Require(req.UntilTick == null || (req.UntilTick.Value >= req.Tick && req.UntilTick.Value <= MaxTick),
            "Regime untilTick must be null or in tick..MaxTick.");
        ValidateReason(req.Reason, "reason");

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "setRegime", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        bool existingRegime = regimes.ContainsKey(req.RegimeId);
        if (!existingRegime && regimes.Count >= MaxRegimes)
        {
            if (!HasEvictableRegimeBefore(req.Tick) || foldedRegimes >= MaxFolded) RegimeLimit.Require(regimes.Count);
        }

        transitions = AdvanceTo(req.Tick, wakeActors, wakeSites, out _);
        if (!existingRegime && regimes.Count >= MaxRegimes)
            EvictOldestEndedRegimeBefore(req.Tick);

        string? affectedKind = (regimes.TryGetValue(req.RegimeId, out var prevReg) && prevReg.SupplyKind != req.SupplyKind)
            ? null
            : req.SupplyKind;
        var beforeProjected = CaptureProjectedStatuses(computeWakeups, affectedKind);

        regimes[req.RegimeId] = new(
            req.RegimeId, req.Scope,
            req.ConsumptionMultiplierBps, req.TargetBufferMultiplierBps, req.AttritionMultiplierBps,
            req.Active, req.Tick, req.ScopeId, req.SupplyKind, req.UntilTick, req.Reason);
        RecordEvent(req.EventId, req.Tick, "setRegime", hash);
        CollectChangedProjectedWakeups(beforeProjected, affectedKind, wakeActors, wakeSites);
        return true;
    }

    internal bool ReplenishBuffer(
        SupplyReplenishRequest req,
        bool computeWakeups,
        out List<SupplyTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.ConsumerId, "consumerId");
        Require(req.Delta > 0 && req.Delta <= MaxBuffer, $"Supply replenish delta must be 1..{MaxBuffer}.");
        if (req.Source != null) ModuleCatalog.CheckId(req.Source, "source");
        ValidateReason(req.Reason, "reason");

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "replenish", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(consumers.TryGetValue(req.ConsumerId, out var c) && c.Active,
            "Supply replenishment requires an active supply consumer.");

        transitions = AdvanceTo(req.Tick, wakeActors, wakeSites, out _);
        c = consumers[req.ConsumerId];
        var beforeProjected = CaptureProjectedStatuses(computeWakeups, c.SupplyKind);
        c.CurrentBuffer = (int)Math.Min(c.BufferCapacity, (long)c.CurrentBuffer + req.Delta);
        c.UpdatedTick = req.Tick;
        RecordEvent(req.EventId, req.Tick, "replenish", hash);
        CollectChangedProjectedWakeups(beforeProjected, c.SupplyKind, wakeActors, wakeSites);
        return true;
    }

    internal SupplyAdvanceResult Advance(
        SupplyAdvanceRequest req,
        out List<SupplyTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "advance", hash, out var prior))
            return prior! with { Applied = false, Transitions = [.. prior.Transitions] };

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);

        transitions = AdvanceTo(req.Tick, wakeActors, wakeSites, out bool transitionsTruncated);
        var stored = new SupplyAdvanceResult(true, Tick, [.. transitions], TransitionsPruned: transitionsTruncated);
        RecordEvent(req.EventId, req.Tick, "advance", hash, stored);
        return stored with { Transitions = [.. stored.Transitions] };
    }

    internal SupplyFlowView QueryFlow(SupplyFlowQuery? query = null)
    {
        var q = query ?? new SupplyFlowQuery();
        if (q.SupplyKind != null) ModuleCatalog.CheckId(q.SupplyKind, "supplyKind");
        if (q.AffiliationId != null) ModuleCatalog.CheckId(q.AffiliationId, "affiliationId");
        if (q.ConsumerId != null) ModuleCatalog.CheckId(q.ConsumerId, "consumerId");
        if (q.NodeId != null) ModuleCatalog.CheckId(q.NodeId, "nodeId");
        if (q.EdgeId != null) ModuleCatalog.CheckId(q.EdgeId, "edgeId");

        var flow = ComputeFlow(Tick, q.SupplyKind);

        var nodeViews = new List<SupplyNodeFlowView>();
        foreach (var n in nodes.Values.OrderBy(n => n.NodeId, StringComparer.Ordinal))
        {
            if (q.NodeId != null && n.NodeId != q.NodeId) continue;
            if (q.SupplyKind != null && n.SupplyKind != q.SupplyKind) continue;
            if (q.AffiliationId != null && n.AffiliationId != null && n.AffiliationId != q.AffiliationId) continue;
            var (effCap, used) = flow.Nodes[n.NodeId];
            bool bottled = !n.Enabled || (n.Kind == "source" ? used >= effCap : (n.CapacityPerTick > 0 && used >= effCap));
            nodeViews.Add(new(n.NodeId, n.Kind, n.SupplyKind, n.Enabled, n.CapacityPerTick, effCap, used,
                Bottlenecked: bottled, n.AffiliationId, n.SiteId, n.RegionId));
        }

        var edgeViews = new List<SupplyEdgeFlowView>();
        foreach (var e in edges.Values.OrderBy(e => e.EdgeId, StringComparer.Ordinal))
        {
            if (q.EdgeId != null && e.EdgeId != q.EdgeId) continue;
            if (q.NodeId != null && e.FromNodeId != q.NodeId && e.ToNodeId != q.NodeId) continue;
            if (q.SupplyKind != null && e.SupplyKind != q.SupplyKind) continue;
            if (!EdgeVisibleToAffiliation(e, q.AffiliationId)) continue;
            var (effCap, fwd, rev) = flow.Edges[e.EdgeId];
            bool bottled = !e.Open || e.Interdicted || effCap == 0 || (fwd + rev) >= effCap;
            edgeViews.Add(new(e.EdgeId, e.FromNodeId, e.ToNodeId, e.SupplyKind, e.Open, e.Interdicted,
                e.CongestionBps, effCap, fwd, rev, bottled, e.InterdictionReason));
        }

        var consumerViews = new List<SupplyConsumerFlowView>();
        foreach (var c in consumers.Values.Where(x => x.Active).OrderBy(x => x.ConsumerId, StringComparer.Ordinal))
        {
            if (q.ConsumerId != null && c.ConsumerId != q.ConsumerId) continue;
            if (q.NodeId != null && c.NodeId != q.NodeId) continue;
            if (q.SupplyKind != null && c.SupplyKind != q.SupplyKind) continue;
            if (q.AffiliationId != null && c.AffiliationId != q.AffiliationId) continue;
            var node = nodes[c.NodeId];
            var (effCons, effTarget, steady, refill) = flow.Consumers[c.ConsumerId];
            string projected = ProjectConsumerStatus(c, effCons, effTarget, steady, refill);
            consumerViews.Add(new(
                c.ConsumerId, c.NodeId, c.SupplyKind, effCons, effTarget,
                steady, refill, steady + refill, Math.Max(0, effCons - steady),
                projected, c.AffiliationId, EffectiveSite(c, node)));
        }

        return new(Tick, [.. nodeViews], [.. edgeViews], [.. consumerViews]);
    }

    internal SupplyStatusView Status(SupplyStatusQuery? query = null)
    {
        var q = query ?? new SupplyStatusQuery();
        if (q.NodeId != null) ModuleCatalog.CheckId(q.NodeId, "nodeId");
        if (q.EdgeId != null) ModuleCatalog.CheckId(q.EdgeId, "edgeId");
        if (q.ConsumerId != null) ModuleCatalog.CheckId(q.ConsumerId, "consumerId");
        if (q.SupplyKind != null) ModuleCatalog.CheckId(q.SupplyKind, "supplyKind");
        if (q.AffiliationId != null) ModuleCatalog.CheckId(q.AffiliationId, "affiliationId");
        if (q.SiteId != null) ModuleCatalog.CheckId(q.SiteId, "siteId");
        if (q.Status != null) Require(q.Status is "supplied" or "strained" or "cutOff" or "inactive",
            "Status filter must be supplied, strained, cutOff, or inactive.");

        var nodeViews = nodes.Values
            .Where(n => (q.NodeId == null || n.NodeId == q.NodeId) &&
                        (q.SupplyKind == null || n.SupplyKind == q.SupplyKind) &&
                        (q.SiteId == null || n.SiteId == q.SiteId) &&
                        (q.AffiliationId == null || n.AffiliationId == null || n.AffiliationId == q.AffiliationId))
            .OrderBy(n => n.NodeId, StringComparer.Ordinal)
            .Select(n => n with { Tags = [.. n.Tags] })
            .ToArray();

        var edgeViews = edges.Values
            .Where(e => (q.EdgeId == null || e.EdgeId == q.EdgeId) &&
                        (q.SupplyKind == null || e.SupplyKind == q.SupplyKind) &&
                        (q.NodeId == null || e.FromNodeId == q.NodeId || e.ToNodeId == q.NodeId) &&
                        EdgeVisibleToAffiliation(e, q.AffiliationId))
            .OrderBy(e => e.EdgeId, StringComparer.Ordinal)
            .Select(e => e with { Tags = [.. e.Tags] })
            .ToArray();

        var consumerViews = new List<SupplyConsumerView>();
        foreach (var c in consumers.Values.OrderBy(x => x.ConsumerId, StringComparer.Ordinal))
        {
            if (!q.IncludeInactive && !c.Active) continue;
            if (q.ConsumerId != null && c.ConsumerId != q.ConsumerId) continue;
            if (q.NodeId != null && c.NodeId != q.NodeId) continue;
            if (q.SupplyKind != null && c.SupplyKind != q.SupplyKind) continue;
            if (q.AffiliationId != null && c.AffiliationId != q.AffiliationId) continue;
            var node = nodes[c.NodeId];
            string? effSite = EffectiveSite(c, node);
            if (q.SiteId != null && effSite != q.SiteId) continue;
            if (q.Status != null && c.Status != q.Status) continue;
            var (effCons, effTarget, _, _) = EffectiveParameters(c, node, Tick);
            consumerViews.Add(new(
                c.ConsumerId, c.NodeId, c.SupplyKind, c.BaseConsumptionPerTick, effCons,
                c.BufferCapacity, c.TargetBuffer, effTarget, c.CurrentBuffer, c.RefillRatePerTick,
                c.StrainThreshold, c.Priority, c.AttritionPerShortfallUnit, c.MaxReadinessPenalty,
                c.ReadinessRecoveryPerTick, c.ReadinessPenalty, c.CumulativeFlowDelivered,
                c.CumulativeShortfall, c.ConsecutiveShortfallTicks, c.Status, c.Active,
                c.LastEvaluatedTick, c.UpdatedTick, c.ActorId, c.GroupId, c.AffiliationId, c.SiteId));
        }

        var regimeViews = regimes.Values
            .Where(r => (q.IncludeInactive || (r.Active && (r.UntilTick == null || r.UntilTick > Tick))) &&
                        (q.SupplyKind == null || r.SupplyKind == null || r.SupplyKind == q.SupplyKind) &&
                        RegimeVisibleToAffiliation(r, q.AffiliationId))
            .OrderBy(r => r.RegimeId, StringComparer.Ordinal)
            .ToArray();

        var hist = !q.IncludeHistory
            ? []
            : recentTransitions.Where(tr =>
                    (q.ConsumerId == null || tr.ConsumerId == q.ConsumerId) &&
                    (q.SupplyKind == null || tr.SupplyKind == q.SupplyKind) &&
                    (q.AffiliationId == null || tr.AffiliationId == q.AffiliationId) &&
                    (q.SiteId == null || tr.SiteId == q.SiteId))
                .ToArray();

        return new(Tick, TransitionSequence, nodeViews, edgeViews, [.. consumerViews], regimeViews, hist);
    }

    private static string ComputeDigest(
        long tick,
        long transitionSeq,
        SupplyNodeView[] nodeList,
        SupplyEdgeView[] edgeList,
        SupplyConsumerSaved[] consumerList,
        SupplyRegimeView[] regimeList,
        SupplyTransitionView[] recents,
        SupplyEventRecord[] evs,
        long foldedEvents,
        long foldedConsumers,
        long foldedRegimes,
        long? foldedNodes = null,
        long? foldedEdges = null)
    {
        object payload = foldedNodes == null && foldedEdges == null
            ? new { tick, transitionSeq, nodeList, edgeList, consumerList, regimeList, recents, evs, foldedEvents, foldedConsumers, foldedRegimes }
            : new { tick, transitionSeq, nodeList, edgeList, consumerList, regimeList, recents, evs, foldedEvents, foldedConsumers, foldedRegimes, foldedNodes, foldedEdges };
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload, DigestJson)));
    }

    internal static string ComputeImageDigest(SupplyImage image) =>
        ComputeDigest(image.Tick, image.TransitionSequence, image.Nodes, image.Edges,
            image.Consumers, image.Regimes, image.RecentTransitions, image.Events,
            image.FoldedEvents, image.FoldedConsumers, image.FoldedRegimes,
            image.FoldedNodes, image.FoldedEdges);

    internal SupplyImage Capture()
    {
        var nodeList = nodes.Values.OrderBy(n => n.NodeId, StringComparer.Ordinal)
            .Select(n => n with { Tags = [.. n.Tags] }).ToArray();
        var edgeList = edges.Values.OrderBy(e => e.EdgeId, StringComparer.Ordinal)
            .Select(e => e with { Tags = [.. e.Tags] }).ToArray();
        var consumerList = consumers.Values.OrderBy(c => c.ConsumerId, StringComparer.Ordinal)
            .Select(c => new SupplyConsumerSaved(
                c.ConsumerId, c.NodeId, c.SupplyKind, c.BaseConsumptionPerTick,
                c.BufferCapacity, c.TargetBuffer, c.CurrentBuffer, c.RefillRatePerTick,
                c.StrainThreshold, c.Priority, c.AttritionPerShortfallUnit, c.MaxReadinessPenalty,
                c.ReadinessRecoveryPerTick, c.ReadinessPenalty, c.CumulativeFlowDelivered,
                c.CumulativeShortfall, c.ConsecutiveShortfallTicks, c.Status, c.Active,
                c.LastEvaluatedTick, c.UpdatedTick, c.ActorId, c.GroupId, c.AffiliationId, c.SiteId))
            .ToArray();
        var regimeList = regimes.Values.OrderBy(r => r.RegimeId, StringComparer.Ordinal).ToArray();
        var recents = recentTransitions.ToArray();
        var evs = eventLog.Values.OrderBy(e => e.EventId, StringComparer.Ordinal)
            .Select(e => e.AdvanceResult == null ? e
                : e with { AdvanceResult = e.AdvanceResult with { Transitions = [.. e.AdvanceResult.Transitions] } })
            .ToArray();
        long? fNodes = foldedNodes > 0 ? foldedNodes : null;
        long? fEdges = foldedEdges > 0 ? foldedEdges : null;
        string digest = ComputeDigest(Tick, TransitionSequence, nodeList, edgeList, consumerList,
            regimeList, recents, evs, foldedEvents, foldedConsumers, foldedRegimes, fNodes, fEdges);
        return new(Tick, TransitionSequence, nodeList, edgeList, consumerList, regimeList, recents, evs,
            foldedEvents, foldedConsumers, foldedRegimes, digest, fNodes, fEdges);
    }

    internal static SupplyBook Restore(SupplyImage image, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(ids);
        long fNodes = image.FoldedNodes ?? 0;
        long fEdges = image.FoldedEdges ?? 0;
        if (image.Tick is < 0 or > MaxTick ||
            image.TransitionSequence < 0 ||
            image.FoldedEvents is < 0 or > MaxFolded ||
            image.FoldedConsumers is < 0 or > MaxFolded ||
            image.FoldedRegimes is < 0 or > MaxFolded ||
            image.FoldedNodes is < 1 or > MaxFolded ||
            image.FoldedEdges is < 1 or > MaxFolded ||
            image.Nodes == null || image.Edges == null ||
            image.Consumers == null || image.Regimes == null ||
            image.RecentTransitions == null || image.Events == null ||
            image.Nodes.Length > MaxNodes || image.Edges.Length > MaxEdges ||
            image.Consumers.Length > MaxConsumers || image.Regimes.Length > MaxRegimes ||
            image.RecentTransitions.Length > MaxTransitionHistory || image.Events.Length > MaxEvents ||
            (image.FoldedEvents > 0 && image.Events.Length != MaxEvents) ||
            (image.FoldedConsumers > 0 && image.Consumers.Length != MaxConsumers && fNodes == 0) ||
            (image.FoldedRegimes > 0 && image.Regimes.Length != MaxRegimes) ||
            (fNodes > 0 && image.Nodes.Length != MaxNodes) ||
            (fEdges > 0 && image.Edges.Length != MaxEdges && fNodes == 0))
            throw new InvalidDataException("Invalid supply checkpoint header or counts.");

        string expected = ComputeDigest(
            image.Tick, image.TransitionSequence,
            image.Nodes, image.Edges, image.Consumers, image.Regimes,
            image.RecentTransitions, image.Events,
            image.FoldedEvents, image.FoldedConsumers, image.FoldedRegimes,
            image.FoldedNodes, image.FoldedEdges);
        if (!string.Equals(image.Digest, expected, StringComparison.Ordinal))
            throw new InvalidDataException("Supply checkpoint digest mismatch.");

        var book = new SupplyBook
        {
            Tick = image.Tick,
            TransitionSequence = image.TransitionSequence,
            foldedEvents = image.FoldedEvents,
            foldedConsumers = image.FoldedConsumers,
            foldedRegimes = image.FoldedRegimes,
            foldedNodes = fNodes,
            foldedEdges = fEdges
        };

        string? prevId = null;
        foreach (var n in image.Nodes)
        {
            if (n == null || !ModuleCatalog.ValidId(n.NodeId) ||
                (prevId != null && string.CompareOrdinal(prevId, n.NodeId) >= 0) ||
                n.Kind is not ("source" or "relay" or "depot") ||
                !ModuleCatalog.ValidId(n.SupplyKind) ||
                n.CapacityPerTick is < 0 or > MaxRate ||
                n.UpdatedTick < 0 || n.UpdatedTick > image.Tick ||
                (n.AffiliationId != null && !ModuleCatalog.ValidId(n.AffiliationId)) ||
                (n.SiteId != null && !ModuleCatalog.ValidId(n.SiteId)) ||
                (n.RegionId != null && !ModuleCatalog.ValidId(n.RegionId)) ||
                n.Tags == null || n.Tags.Length > MaxTags)
                throw new InvalidDataException("Invalid supply node in checkpoint.");
            ValidateSortedTags(n.Tags);
            prevId = n.NodeId;
            book.nodes[n.NodeId] = n with { Tags = [.. n.Tags] };
        }

        prevId = null;
        foreach (var e in image.Edges)
        {
            if (e == null || !ModuleCatalog.ValidId(e.EdgeId) ||
                (prevId != null && string.CompareOrdinal(prevId, e.EdgeId) >= 0) ||
                !ModuleCatalog.ValidId(e.FromNodeId) || !ModuleCatalog.ValidId(e.ToNodeId) ||
                e.FromNodeId == e.ToNodeId || !ModuleCatalog.ValidId(e.SupplyKind) ||
                !book.nodes.TryGetValue(e.FromNodeId, out var fn) ||
                !book.nodes.TryGetValue(e.ToNodeId, out var tn) ||
                fn.SupplyKind != e.SupplyKind || tn.SupplyKind != e.SupplyKind ||
                e.CapacityPerTick is < 0 or > MaxRate ||
                e.Cost is < 1 or > MaxCost ||
                e.CongestionBps is < 0 or > 10_000 ||
                e.UpdatedTick < 0 || e.UpdatedTick > image.Tick ||
                (!e.Interdicted && e.InterdictionReason != null) ||
                (e.InterdictionReason != null && (string.IsNullOrWhiteSpace(e.InterdictionReason) || e.InterdictionReason.Length > MaxReasonLength)) ||
                e.Tags == null || e.Tags.Length > MaxTags)
                throw new InvalidDataException("Invalid supply edge in checkpoint.");
            ValidateSortedTags(e.Tags);
            prevId = e.EdgeId;
            book.edges[e.EdgeId] = e with { Tags = [.. e.Tags] };
        }

        prevId = null;
        foreach (var c in image.Consumers)
        {
            if (c == null || !ModuleCatalog.ValidId(c.ConsumerId) ||
                (prevId != null && string.CompareOrdinal(prevId, c.ConsumerId) >= 0) ||
                !ModuleCatalog.ValidId(c.NodeId) || !ModuleCatalog.ValidId(c.SupplyKind) ||
                !book.nodes.TryGetValue(c.NodeId, out var cn) || cn.SupplyKind != c.SupplyKind ||
                c.BaseConsumptionPerTick is < 0 or > MaxRate ||
                c.BufferCapacity is < 0 or > MaxBuffer ||
                c.TargetBuffer < 0 || c.TargetBuffer > c.BufferCapacity ||
                c.CurrentBuffer < 0 || c.CurrentBuffer > c.BufferCapacity ||
                c.RefillRatePerTick is < 0 or > MaxBuffer ||
                c.StrainThreshold < 0 || c.StrainThreshold > c.BufferCapacity ||
                c.Priority is < -100_000 or > 100_000 ||
                c.AttritionPerShortfallUnit is < 0 or > 10_000 ||
                c.MaxReadinessPenalty is < 0 or > MaxReadinessPenaltyCap ||
                c.ReadinessRecoveryPerTick is < 0 or > MaxReadinessPenaltyCap ||
                c.ReadinessPenalty < 0 || c.ReadinessPenalty > c.MaxReadinessPenalty ||
                c.CumulativeFlowDelivered < 0 || c.CumulativeShortfall < 0 || c.ConsecutiveShortfallTicks < 0 ||
                c.Status is not ("supplied" or "strained" or "cutOff" or "inactive") ||
                (!c.Active) != (c.Status == "inactive") ||
                c.LastEvaluatedTick < 0 || c.LastEvaluatedTick > image.Tick ||
                c.UpdatedTick < 0 || c.UpdatedTick > image.Tick ||
                (c.ActorId != null && (!ModuleCatalog.ValidId(c.ActorId) || !ids.Known(c.ActorId))) ||
                (c.GroupId != null && !ModuleCatalog.ValidId(c.GroupId)) ||
                (c.AffiliationId != null && !ModuleCatalog.ValidId(c.AffiliationId)) ||
                (c.SiteId != null && !ModuleCatalog.ValidId(c.SiteId)))
                throw new InvalidDataException("Invalid supply consumer in checkpoint.");
            prevId = c.ConsumerId;
            book.consumers[c.ConsumerId] = new ConsumerRuntime
            {
                ConsumerId = c.ConsumerId,
                NodeId = c.NodeId,
                SupplyKind = c.SupplyKind,
                BaseConsumptionPerTick = c.BaseConsumptionPerTick,
                BufferCapacity = c.BufferCapacity,
                TargetBuffer = c.TargetBuffer,
                CurrentBuffer = c.CurrentBuffer,
                RefillRatePerTick = c.RefillRatePerTick,
                StrainThreshold = c.StrainThreshold,
                Priority = c.Priority,
                AttritionPerShortfallUnit = c.AttritionPerShortfallUnit,
                MaxReadinessPenalty = c.MaxReadinessPenalty,
                ReadinessRecoveryPerTick = c.ReadinessRecoveryPerTick,
                ReadinessPenalty = c.ReadinessPenalty,
                CumulativeFlowDelivered = c.CumulativeFlowDelivered,
                CumulativeShortfall = c.CumulativeShortfall,
                ConsecutiveShortfallTicks = c.ConsecutiveShortfallTicks,
                Status = c.Status,
                Active = c.Active,
                LastEvaluatedTick = c.LastEvaluatedTick,
                UpdatedTick = c.UpdatedTick,
                ActorId = c.ActorId,
                GroupId = c.GroupId,
                AffiliationId = c.AffiliationId,
                SiteId = c.SiteId
            };
        }

        prevId = null;
        foreach (var r in image.Regimes)
        {
            if (r == null || !ModuleCatalog.ValidId(r.RegimeId) ||
                (prevId != null && string.CompareOrdinal(prevId, r.RegimeId) >= 0) ||
                r.Scope is not ("global" or "affiliation" or "region" or "site" or "consumer") ||
                (r.Scope == "global" ? r.ScopeId != null : (r.ScopeId == null || !ModuleCatalog.ValidId(r.ScopeId))) ||
                (r.SupplyKind != null && !ModuleCatalog.ValidId(r.SupplyKind)) ||
                r.ConsumptionMultiplierBps is < 0 or > MaxMultiplierBps ||
                r.TargetBufferMultiplierBps is < 0 or > MaxMultiplierBps ||
                r.AttritionMultiplierBps is < 0 or > MaxMultiplierBps ||
                r.UpdatedTick < 0 || r.UpdatedTick > image.Tick ||
                (r.UntilTick is long until && (until < r.UpdatedTick || until > MaxTick)) ||
                (r.Reason != null && (string.IsNullOrWhiteSpace(r.Reason) || r.Reason.Length > MaxReasonLength)))
                throw new InvalidDataException("Invalid supply regime in checkpoint.");
            prevId = r.RegimeId;
            book.regimes[r.RegimeId] = r;
        }

        long expectedRecentCount = Math.Min(image.TransitionSequence, MaxTransitionHistory);
        if (image.RecentTransitions.Length != expectedRecentCount)
            throw new InvalidDataException("Invalid supply recent transition history length in checkpoint.");
        long expectedSeq = image.TransitionSequence - expectedRecentCount + 1;
        long prevTick = 0;
        foreach (var tv in image.RecentTransitions)
        {
            ValidateTransitionView(tv, expectedSeq++, prevTick, image.Tick, image.TransitionSequence, requireExactSeq: true);
            prevTick = tv.Tick;
            book.recentTransitions.Add(tv);
        }

        prevId = null;
        int totalCachedTransitions = 0;
        (long Tick, string Id)? maxCachePrunedKey = null;
        (long Tick, string Id)? minRetainedKey = null;
        foreach (var ev in image.Events)
        {
            if (ev == null || !ModuleCatalog.ValidId(ev.EventId) ||
                (prevId != null && string.CompareOrdinal(prevId, ev.EventId) >= 0) ||
                ev.Tick < 0 || ev.Tick > image.Tick || string.IsNullOrWhiteSpace(ev.RequestHash) ||
                ev.Kind is not ("defineNode" or "defineEdge" or "updateEdge" or "registerConsumer" or "setRegime" or "replenish" or "advance") ||
                (ev.Kind == "advance") != (ev.AdvanceResult != null))
                throw new InvalidDataException("Invalid supply event record in checkpoint.");
            if (ev.AdvanceResult is { } ar)
            {
                if (!ar.Applied || ar.Tick != ev.Tick || ar.Transitions == null || ar.Transitions.Length > MaxTransitionHistory ||
                    (ar.TransitionsPruned && ar.Transitions.Length != 0 && ar.Transitions.Length != MaxTransitionHistory))
                    throw new InvalidDataException("Invalid advance event payload in supply checkpoint.");
                long arPrevSeq = 0;
                long arPrevTick = 0;
                foreach (var tr in ar.Transitions)
                {
                    ValidateTransitionView(tr, arPrevSeq, arPrevTick, ar.Tick, image.TransitionSequence, requireExactSeq: false);
                    arPrevSeq = tr.Sequence;
                    arPrevTick = tr.Tick;
                }
                var evKey = (ev.Tick, ev.EventId);
                if (ar.Transitions.Length > 0)
                {
                    totalCachedTransitions = checked(totalCachedTransitions + ar.Transitions.Length);
                    book.cachedAdvanceEvents.Add(evKey);
                    if (minRetainedKey == null || TickIdOrder.Compare(evKey, minRetainedKey.Value) < 0)
                        minRetainedKey = evKey;
                }
                else if (ar.TransitionsPruned)
                {
                    if (maxCachePrunedKey == null || TickIdOrder.Compare(evKey, maxCachePrunedKey.Value) > 0)
                        maxCachePrunedKey = evKey;
                }
            }
            prevId = ev.EventId;
            book.eventLog[ev.EventId] = ev;
            book.eventsByTick.Add((ev.Tick, ev.EventId));
        }
        if (totalCachedTransitions > MaxCachedAdvanceTransitions ||
            (maxCachePrunedKey != null && minRetainedKey != null && TickIdOrder.Compare(maxCachePrunedKey.Value, minRetainedKey.Value) >= 0))
            throw new InvalidDataException("Supply checkpoint exceeds cached advance transition budget.");
        book.cachedAdvanceTransitionCount = totalCachedTransitions;

        return book;

        static void ValidateTransitionView(
            SupplyTransitionView? tv,
            long expectedOrMinSeq,
            long prevTick,
            long maxTick,
            long maxSeq,
            bool requireExactSeq)
        {
            if (tv == null ||
                (requireExactSeq ? tv.Sequence != expectedOrMinSeq : tv.Sequence <= expectedOrMinSeq) ||
                tv.Sequence > maxSeq ||
                tv.Tick < prevTick || tv.Tick > maxTick ||
                !ModuleCatalog.ValidId(tv.ConsumerId) || !ModuleCatalog.ValidId(tv.SupplyKind) ||
                tv.PreviousStatus is not ("supplied" or "strained" or "cutOff" or "inactive") ||
                tv.NewStatus is not ("supplied" or "strained" or "cutOff" or "inactive") ||
                tv.PreviousStatus == tv.NewStatus ||
                tv.Trigger is not ("recovery" or "cutOff" or "shortfall" or "reserveLow") ||
                tv.Buffer < 0 || tv.Buffer > MaxBuffer ||
                tv.ReadinessPenalty < 0 || tv.ReadinessPenalty > MaxReadinessPenaltyCap ||
                (tv.SiteId != null && !ModuleCatalog.ValidId(tv.SiteId)) ||
                (tv.ActorId != null && !ModuleCatalog.ValidId(tv.ActorId)) ||
                (tv.AffiliationId != null && !ModuleCatalog.ValidId(tv.AffiliationId)))
                throw new InvalidDataException("Invalid supply transition history entry in checkpoint.");
        }

        static void ValidateSortedTags(string[] tags)
        {
            string? prev = null;
            foreach (string t in tags)
            {
                if (string.IsNullOrWhiteSpace(t) || t.Length > MaxTagLength || !ModuleCatalog.ValidId(t) ||
                    (prev != null && string.CompareOrdinal(prev, t) >= 0))
                    throw new InvalidDataException("Invalid or unsorted supply tag in checkpoint.");
                prev = t;
            }
        }
    }
}
