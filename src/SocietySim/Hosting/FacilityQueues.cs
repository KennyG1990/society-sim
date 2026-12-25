using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record QueueResourceAmount(string ResourceKind, int Amount);

public sealed record CapabilityDefRequest(
    string EventId,
    long Tick,
    string CapabilityId,
    string[]? Prerequisites = null,
    string? Category = null,
    bool Active = true,
    string[]? Tags = null);

public sealed record CapabilityGrantRequest(
    string EventId,
    long Tick,
    string GrantId,
    string Scope,
    string? ScopeId,
    string CapabilityId,
    bool Granted = true,
    long? UntilTick = null,
    string? Reason = null);

public sealed record FacilityDefRequest(
    string EventId,
    long Tick,
    string FacilityId,
    string FacilityKind,
    int ConcurrencySlots = 1,
    int MaxQueueDepth = 16,
    int BaseRateBps = 10_000,
    bool Enabled = true,
    bool Paused = false,
    string[]? RequiredCapabilities = null,
    string? AffiliationId = null,
    string? SiteId = null,
    string? RegionId = null,
    string? ActorId = null,
    string[]? Tags = null);

public sealed record FacilityRateRequest(
    string EventId,
    long Tick,
    string ModifierId,
    string Scope,
    string? ScopeId = null,
    string? FacilityKind = null,
    int RateMultiplierBps = 10_000,
    long? UntilTick = null,
    bool Active = true,
    string? Reason = null);

public sealed record QueueRecipeRequest(
    string EventId,
    long Tick,
    string RecipeId,
    string FacilityKind,
    int WorkRequired,
    string[]? RequiredCapabilities = null,
    string? GrantsCapabilityId = null,
    string? GrantsScope = null,
    QueueResourceAmount[]? EscrowCosts = null,
    int CancelRefundBps = 10_000,
    string? OutputKind = null,
    int OutputQuantity = 1,
    bool Active = true,
    string[]? Tags = null);

public sealed record QueueEnqueueRequest(
    string EventId,
    long Tick,
    string ItemId,
    string FacilityId,
    string RecipeId,
    int Quantity = 1,
    int Priority = 100,
    string? OwnerActorId = null,
    string? AffiliationId = null,
    QueueResourceAmount[]? EscrowOverride = null,
    bool RequireCapabilitiesOnEnqueue = true,
    string[]? Tags = null);

public sealed record QueueManageRequest(
    string EventId,
    long Tick,
    string ItemId,
    string Action,
    int? Priority = null,
    int? RefundBpsOverride = null,
    string? Reason = null);

public sealed record QueueAdvanceRequest(
    string EventId,
    long Tick);

public sealed record QueueTransitionView(
    long Sequence,
    long Tick,
    string Kind,
    string? FacilityId = null,
    string? ItemId = null,
    string? RecipeId = null,
    string? CapabilityId = null,
    string? PreviousStatus = null,
    string? NewStatus = null,
    string? Reason = null,
    string? SiteId = null,
    string? ActorId = null,
    string? AffiliationId = null,
    string? FacilityKind = null,
    string? FacilityActorId = null);

public sealed record QueueAdvanceResult(
    bool Applied,
    long Tick,
    QueueTransitionView[] Transitions,
    bool TransitionsPruned = false);

public sealed record CapabilityEvalQuery(
    string? AffiliationId = null,
    string? ActorId = null,
    string? SiteId = null,
    string? FacilityId = null,
    string? CapabilityId = null);

public sealed record CapabilityCheckView(
    string CapabilityId,
    bool Unlocked,
    bool DirectlyGranted,
    string[] MissingPrerequisites);

public sealed record CapabilityEvalView(
    long Tick,
    string[] UnlockedCapabilities,
    CapabilityCheckView[] Checks);

public sealed record QueueStatusQuery(
    string? FacilityId = null,
    string? FacilityKind = null,
    string? ItemId = null,
    string? RecipeId = null,
    string? Status = null,
    string? AffiliationId = null,
    string? SiteId = null,
    string? ActorId = null,
    bool IncludeInactive = false,
    bool IncludeTerminal = false,
    bool IncludeHistory = false);

public sealed record CapabilityView(
    string CapabilityId,
    string[] Prerequisites,
    bool Active,
    long UpdatedTick,
    string[] Tags,
    string? Category = null);

public sealed record CapabilityGrantView(
    string GrantId,
    string Scope,
    string CapabilityId,
    bool Granted,
    long UpdatedTick,
    string? ScopeId = null,
    long? UntilTick = null,
    string? Reason = null);

public sealed record QueueFacilityView(
    string FacilityId,
    string FacilityKind,
    int ConcurrencySlots,
    int MaxQueueDepth,
    int BaseRateBps,
    long EffectiveRateBps,
    bool Enabled,
    bool Paused,
    int ActiveSlots,
    int QueuedCount,
    int SuspendedCount,
    int PausedCount,
    string[] RequiredCapabilities,
    long UpdatedTick,
    string[] Tags,
    string? AffiliationId = null,
    string? SiteId = null,
    string? RegionId = null,
    string? ActorId = null);

public sealed record FacilityRateView(
    string ModifierId,
    string Scope,
    int RateMultiplierBps,
    bool Active,
    long UpdatedTick,
    string? ScopeId = null,
    string? FacilityKind = null,
    long? UntilTick = null,
    string? Reason = null);

public sealed record QueueRecipeView(
    string RecipeId,
    string FacilityKind,
    int WorkRequired,
    string[] RequiredCapabilities,
    QueueResourceAmount[] EscrowCosts,
    int CancelRefundBps,
    int OutputQuantity,
    bool Active,
    long UpdatedTick,
    string[] Tags,
    string? GrantsCapabilityId = null,
    string? GrantsScope = null,
    string? OutputKind = null);

public sealed record QueueEscrowAccountView(
    string ResourceKind,
    long Escrowed,
    long Consumed,
    long Refunded,
    long Forfeited);

public sealed record QueueItemView(
    string ItemId,
    string FacilityId,
    string RecipeId,
    int Quantity,
    int Priority,
    string Status,
    long EnqueuedTick,
    long WorkProgressBps,
    long WorkRequiredBps,
    QueueEscrowAccountView[] Escrow,
    long UpdatedTick,
    string[] Tags,
    long? CompletedTick = null,
    int? RefundBpsApplied = null,
    string? CancelReason = null,
    string? OwnerActorId = null,
    string? AffiliationId = null);

public sealed record QueueStatusView(
    long Tick,
    long TransitionSequence,
    CapabilityView[] Capabilities,
    CapabilityGrantView[] Grants,
    QueueFacilityView[] Facilities,
    FacilityRateView[] RateModifiers,
    QueueRecipeView[] Recipes,
    QueueItemView[] Items,
    QueueTransitionView[] RecentTransitions);

internal sealed record FacilitySaved(
    string FacilityId,
    string FacilityKind,
    int ConcurrencySlots,
    int MaxQueueDepth,
    int BaseRateBps,
    bool Enabled,
    bool Paused,
    string[] RequiredCapabilities,
    long UpdatedTick,
    string[] Tags,
    string? AffiliationId = null,
    string? SiteId = null,
    string? RegionId = null,
    string? ActorId = null);

internal sealed record QueueItemSaved(
    string ItemId,
    string FacilityId,
    string RecipeId,
    int Quantity,
    int Priority,
    string Status,
    long EnqueuedTick,
    long WorkProgressBps,
    long WorkRequiredBps,
    QueueEscrowAccountView[] Escrow,
    long UpdatedTick,
    string[] Tags,
    long? CompletedTick = null,
    int? RefundBpsApplied = null,
    string? CancelReason = null,
    string? OwnerActorId = null,
    string? AffiliationId = null,
    string? FacilityActorId = null);

internal sealed record QueueEventRecord(
    string EventId,
    long Tick,
    string Kind,
    string RequestHash,
    QueueAdvanceResult? AdvanceResult = null);

internal sealed record QueuesImage(
    long Tick,
    long TransitionSequence,
    CapabilityView[] Capabilities,
    CapabilityGrantView[] Grants,
    FacilitySaved[] Facilities,
    FacilityRateView[] RateModifiers,
    QueueRecipeView[] Recipes,
    QueueItemSaved[] Items,
    QueueTransitionView[] RecentTransitions,
    QueueEventRecord[] Events,
    long FoldedEvents,
    long FoldedGrants,
    long FoldedModifiers,
    long FoldedItems,
    long FoldedFacilities,
    long FoldedRecipes,
    string Digest);

internal sealed class QueuesBook
{
    internal const long MaxTick = 1_000_000_000_000L;
    internal const int MaxCapabilities = 512;
    internal const int MaxGrants = 4_096;
    internal const int MaxFacilities = 1_024;
    internal const int MaxRateModifiers = 256;
    internal const int MaxRecipes = 1_024;
    internal const int MaxItems = 8_192;
    private static readonly Limit CapabilityLimit = new("capabilities", MaxCapabilities);
    private static readonly Limit GrantLimit = new("capabilityGrants", MaxGrants);
    private static readonly Limit FacilityLimit = new("facilities", MaxFacilities);
    private static readonly Limit RateLimit = new("facilityRates", MaxRateModifiers);
    private static readonly Limit RecipeLimit = new("queueRecipes", MaxRecipes);
    private static readonly Limit ItemLimit = new("queueItems", MaxItems);
    internal LimitUse[] Limits() =>
    [
        CapabilityLimit.Use(capabilities.Count),
        // Work in the queue that will unlock something has its place already.
        GrantLimit.Use(Math.Max(GrantsNeeded(Tick), grants.Values.Count(g => !IsEvictableGrantBefore(g, Tick)))),
        FacilityLimit.Use(facilities.Count - EvictableFacilitiesBefore(Tick).Count()),
        RateLimit.Use(modifiers.Values.Count(m => !IsEvictableModifierBefore(m, Tick))),
        RecipeLimit.Use(recipes.Count - EvictableRecipesBefore(Tick).Count()),
        ItemLimit.Use(items.Values.Count(i => !(i.IsTerminal && (i.CompletedTick ?? i.UpdatedTick) < Tick)))
    ];
    internal const int MaxTransitionHistory = 1_024;
    internal const int MaxCachedAdvanceTransitions = 4_096;
    internal const int MaxEvents = 65_536;
    internal const long MaxFolded = 1_000_000_000L;
    internal const int MaxConcurrencySlots = 64;
    internal const int MaxQueueDepthCap = 256;
    internal const int MaxWorkRequired = 1_000_000_000;
    internal const int MaxRateBps = 100_000;
    internal const long MaxEffectiveRateBps = 10_000_000L;
    internal const int MaxEscrowEntries = 16;
    internal const int MaxEscrowAmount = 1_000_000_000;
    internal const int MaxPrerequisites = 16;
    internal const int MaxTags = 16;
    internal const int MaxTagLength = 64;
    internal const int MaxTextLength = 256;

    private static readonly JsonSerializerOptions DigestJson = new(JsonSerializerDefaults.Web);

    private static readonly IComparer<(long Tick, string Id)> TickIdOrder =
        Comparer<(long Tick, string Id)>.Create(static (a, b) =>
        {
            int c = a.Tick.CompareTo(b.Tick);
            return c != 0 ? c : StringComparer.Ordinal.Compare(a.Id, b.Id);
        });

    private sealed class ItemRuntime
    {
        public required string ItemId;
        public required string FacilityId;
        public required string RecipeId;
        public int Quantity;
        public int Priority;
        public required string Status;
        public long EnqueuedTick;
        public long WorkProgressBps;
        public long WorkRequiredBps;
        public required QueueEscrowAccountView[] Escrow;
        public long UpdatedTick;
        public required string[] Tags;
        public long? CompletedTick;
        public int? RefundBpsApplied;
        public string? CancelReason;
        public string? OwnerActorId;
        public string? AffiliationId;
        public string? FacilityActorId;

        public bool IsTerminal => Status is "completed" or "cancelled";
        public bool IsNonTerminal => !IsTerminal;
    }

    private readonly Dictionary<string, CapabilityView> capabilities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CapabilityGrantView> grants = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FacilitySaved> facilities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FacilityRateView> modifiers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, QueueRecipeView> recipes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ItemRuntime> items = new(StringComparer.Ordinal);
    private readonly HashSet<string> openItemIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> openItemsByFacility = new(StringComparer.Ordinal);
    private readonly List<QueueTransitionView> recentTransitions = [];
    private readonly Dictionary<string, QueueEventRecord> eventLog = new(StringComparer.Ordinal);
    private readonly SortedSet<(long Tick, string Id)> eventsByTick = new(TickIdOrder);
    private readonly SortedSet<(long Tick, string Id)> cachedAdvanceEvents = new(TickIdOrder);
    private int cachedAdvanceTransitionCount;

    private long foldedEvents;
    private long foldedGrants;
    private long foldedModifiers;
    private long foldedItems;
    private long foldedFacilities;
    private long foldedRecipes;

    internal long Tick { get; private set; }
    internal long TransitionSequence { get; private set; }

    private void TrackOpenItem(ItemRuntime it)
    {
        if (!it.IsNonTerminal) return;
        openItemIds.Add(it.ItemId);
        if (!openItemsByFacility.TryGetValue(it.FacilityId, out var set))
            openItemsByFacility[it.FacilityId] = set = new HashSet<string>(StringComparer.Ordinal);
        set.Add(it.ItemId);
    }

    private void UntrackOpenItem(ItemRuntime it)
    {
        openItemIds.Remove(it.ItemId);
        if (openItemsByFacility.TryGetValue(it.FacilityId, out var set) && set.Remove(it.ItemId) && set.Count == 0)
            openItemsByFacility.Remove(it.FacilityId);
    }

    private void RebuildOpenIndices()
    {
        openItemIds.Clear();
        openItemsByFacility.Clear();
        foreach (var it in items.Values)
            TrackOpenItem(it);
    }

    private bool HasOpenItems(string facilityId) =>
        openItemsByFacility.TryGetValue(facilityId, out var set) && set.Count > 0;

    private string? ItemEffectiveAffiliation(ItemRuntime it) =>
        it.IsTerminal ? it.AffiliationId : (it.AffiliationId ?? facilities[it.FacilityId].AffiliationId);

    private static ItemRuntime CloneOpenItem(ItemRuntime it) => new()
    {
        ItemId = it.ItemId,
        FacilityId = it.FacilityId,
        RecipeId = it.RecipeId,
        Quantity = it.Quantity,
        Priority = it.Priority,
        Status = it.Status,
        EnqueuedTick = it.EnqueuedTick,
        WorkProgressBps = it.WorkProgressBps,
        WorkRequiredBps = it.WorkRequiredBps,
        Escrow = [.. it.Escrow],
        UpdatedTick = it.UpdatedTick,
        Tags = it.Tags,
        CompletedTick = it.CompletedTick,
        RefundBpsApplied = it.RefundBpsApplied,
        CancelReason = it.CancelReason,
        OwnerActorId = it.OwnerActorId,
        AffiliationId = it.AffiliationId,
        FacilityActorId = it.FacilityActorId
    };

    private sealed class RollbackSnapshot
    {
        public required Dictionary<string, CapabilityGrantView> Grants;
        public required long FoldedGrants;
        public required ItemRuntime[] OpenItems;
        public required QueueTransitionView[] RecentTransitions;
        public required long Tick;
        public required long TransitionSequence;
    }

    private RollbackSnapshot CaptureRollback()
    {
        var openClones = new ItemRuntime[openItemIds.Count];
        int idx = 0;
        foreach (string id in openItemIds)
            openClones[idx++] = CloneOpenItem(items[id]);
        return new RollbackSnapshot
        {
            Grants = new Dictionary<string, CapabilityGrantView>(grants, StringComparer.Ordinal),
            FoldedGrants = foldedGrants,
            OpenItems = openClones,
            RecentTransitions = [.. recentTransitions],
            Tick = Tick,
            TransitionSequence = TransitionSequence
        };
    }

    private void RestoreRollback(RollbackSnapshot snap)
    {
        grants.Clear();
        foreach (var kv in snap.Grants) grants[kv.Key] = kv.Value;
        foldedGrants = snap.FoldedGrants;
        openItemIds.Clear();
        openItemsByFacility.Clear();
        foreach (var cloned in snap.OpenItems)
        {
            items[cloned.ItemId] = cloned;
            TrackOpenItem(cloned);
        }
        recentTransitions.Clear();
        recentTransitions.AddRange(snap.RecentTransitions);
        Tick = snap.Tick;
        TransitionSequence = snap.TransitionSequence;
    }

    internal bool HasEvent(string? eventId) => eventId != null && eventLog.ContainsKey(eventId);

    private static void Require([DoesNotReturnIf(false)] bool ok, string message)
    {
        if (!ok) throw new ArgumentException(message);
    }

    private static string RequestHash(object payload) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload, DigestJson)));

    private void ValidateClock(long atTick)
    {
        Require(atTick is >= 0 and <= MaxTick, "Invalid queues tick.");
        Require(atTick >= Tick, "Queues clock cannot move backward.");
    }

    private static string[] NormalizeIdList(string[]? raw, int maxCount, int maxItemLen, string label, Func<string, bool>? exists = null)
    {
        if (raw == null || raw.Length == 0) return [];
        Require(raw.Length <= maxCount, $"Exceeded maximum {maxCount} {label}.");
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string item in raw)
        {
            Require(!string.IsNullOrWhiteSpace(item) && item.Length <= maxItemLen && ModuleCatalog.ValidId(item),
                $"Invalid entry in {label}.");
            if (exists != null)
                Require(exists(item), $"Unknown id '{item}' in {label}.");
            Require(set.Add(item), $"Duplicate entry in {label}.");
        }
        return [.. set];
    }

    private static QueueResourceAmount[] NormalizeEscrowCosts(QueueResourceAmount[]? raw)
    {
        if (raw == null || raw.Length == 0) return [];
        Require(raw.Length <= MaxEscrowEntries, $"Exceeded maximum {MaxEscrowEntries} escrow entries.");
        var byKind = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in raw)
        {
            ArgumentNullException.ThrowIfNull(row);
            ModuleCatalog.CheckId(row.ResourceKind, "resourceKind");
            Require(row.Amount is > 0 and <= MaxEscrowAmount, $"Escrow amount must be 1..{MaxEscrowAmount}.");
            Require(byKind.TryAdd(row.ResourceKind, row.Amount), $"Duplicate escrow resourceKind '{row.ResourceKind}'.");
        }
        return [.. byKind.Select(kv => new QueueResourceAmount(kv.Key, kv.Value))];
    }

    private static QueueEscrowAccountView[] BuildInitialEscrow(QueueRecipeView recipe, int quantity, QueueResourceAmount[]? ov)
    {
        if (ov != null)
        {
            var normOv = NormalizeEscrowCosts(ov);
            return [.. normOv.Select(r => new QueueEscrowAccountView(r.ResourceKind, r.Amount, 0, 0, 0))];
        }
        return [.. recipe.EscrowCosts.Select(r =>
            new QueueEscrowAccountView(r.ResourceKind, checked((long)r.Amount * quantity), 0, 0, 0))];
    }

    private static string? ValidateOptionalText(string? value, string name)
    {
        if (value == null) return null;
        Require(!string.IsNullOrWhiteSpace(value) && value.Length <= MaxTextLength,
            $"Queue {name} must be 1..{MaxTextLength} non-whitespace characters.");
        return value;
    }

    private bool CheckReplay(string eventId, string kind, string hash, out QueueAdvanceResult? priorAdvance)
    {
        priorAdvance = null;
        if (!eventLog.TryGetValue(eventId, out var prev)) return false;
        if (prev.Kind != kind || prev.RequestHash != hash)
            throw new InvalidOperationException("Conflicting queues eventId replay.");
        priorAdvance = prev.AdvanceResult;
        return true;
    }

    private void EnsureEventCapacity(long atTick)
    {
        if (eventLog.Count >= MaxEvents &&
            (foldedEvents >= MaxFolded || eventsByTick.Count == 0 || eventsByTick.Min.Tick >= atTick))
            throw new InvalidOperationException("Queues event capacity reached.");
    }

    private void RecordEvent(string eventId, long tick, string kind, string hash, QueueAdvanceResult? advance = null)
    {
        if (eventLog.Count >= MaxEvents)
        {
            if (foldedEvents >= MaxFolded || eventsByTick.Count == 0 || eventsByTick.Min.Tick >= tick)
                throw new InvalidOperationException("Queues event capacity reached.");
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

    private void EnsureAcyclicCapability(string capabilityId, string[] nextPrereqs)
    {
        // Only edges outgoing from capabilityId change; a cycle exists iff some p in nextPrereqs can reach capabilityId in the existing graph.
        var stack = new Stack<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (string p in nextPrereqs)
        {
            Require(p != capabilityId, $"Capability '{capabilityId}' cannot depend on itself.");
            if (visited.Add(p)) stack.Push(p);
        }
        while (stack.Count > 0)
        {
            string cur = stack.Pop();
            if (cur == capabilityId)
                throw new ArgumentException($"Cyclic capability prerequisite detected involving '{capabilityId}'.");
            if (!capabilities.TryGetValue(cur, out var c)) continue;
            foreach (string dep in c.Prerequisites)
            {
                if (dep == capabilityId)
                    throw new ArgumentException($"Cyclic capability prerequisite detected involving '{capabilityId}'.");
                if (visited.Add(dep)) stack.Push(dep);
            }
        }
    }

    private static bool GrantMatches(CapabilityGrantView g, string? affiliationId, string? actorId, string? siteId, string? facilityId, long atTick)
    {
        if (!g.Granted || (g.UntilTick is long until && until <= atTick)) return false;
        return g.Scope switch
        {
            "global" => true,
            "affiliation" => affiliationId != null && g.ScopeId == affiliationId,
            "actor" => actorId != null && g.ScopeId == actorId,
            "site" => siteId != null && g.ScopeId == siteId,
            "facility" => facilityId != null && g.ScopeId == facilityId,
            _ => false
        };
    }

    private bool IsDirectlyGranted(
        string capabilityId,
        string? affiliationId,
        string? actorId,
        string? siteId,
        string? facilityId,
        long atTick,
        string? viewerAffiliationId = null,
        ActorIdentities? viewerIds = null)
    {
        foreach (var g in grants.Values)
            if (g.CapabilityId == capabilityId &&
                GrantMatches(g, affiliationId, actorId, siteId, facilityId, atTick) &&
                (viewerAffiliationId == null || GrantVisibleToAffiliation(g, viewerAffiliationId, viewerIds!)))
                return true;
        return false;
    }

    private bool IsCapabilityUnlocked(
        string capabilityId,
        string? affiliationId,
        string? actorId,
        string? siteId,
        string? facilityId,
        long atTick,
        Dictionary<string, bool> memo,
        string? viewerAffiliationId = null,
        ActorIdentities? viewerIds = null)
    {
        if (memo.TryGetValue(capabilityId, out bool cached)) return cached;
        if (!capabilities.TryGetValue(capabilityId, out var cap) || !cap.Active)
        {
            memo[capabilityId] = false;
            return false;
        }
        if (!IsDirectlyGranted(capabilityId, affiliationId, actorId, siteId, facilityId, atTick, viewerAffiliationId, viewerIds))
        {
            memo[capabilityId] = false;
            return false;
        }
        foreach (string pre in cap.Prerequisites)
        {
            if (!IsCapabilityUnlocked(pre, affiliationId, actorId, siteId, facilityId, atTick, memo, viewerAffiliationId, viewerIds))
            {
                memo[capabilityId] = false;
                return false;
            }
        }
        memo[capabilityId] = true;
        return true;
    }

    private bool AreAllUnlocked(
        string[] reqs,
        string? affiliationId,
        string? actorId,
        string? siteId,
        string? facilityId,
        long atTick,
        Dictionary<string, bool>? memo = null)
    {
        if (reqs.Length == 0) return true;
        memo ??= new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (string r in reqs)
            if (!IsCapabilityUnlocked(r, affiliationId, actorId, siteId, facilityId, atTick, memo))
                return false;
        return true;
    }

    private bool ModifierMatches(FacilityRateView m, FacilitySaved f, long atTick)
    {
        if (!m.Active || (m.UntilTick is long until && until <= atTick)) return false;
        if (m.FacilityKind != null && m.FacilityKind != f.FacilityKind) return false;
        return m.Scope switch
        {
            "global" => true,
            "affiliation" => f.AffiliationId != null && f.AffiliationId == m.ScopeId,
            "region" => f.RegionId != null && f.RegionId == m.ScopeId,
            "site" => f.SiteId != null && f.SiteId == m.ScopeId,
            "facility" => f.FacilityId == m.ScopeId,
            _ => false
        };
    }

    private long EffectiveFacilityRateBps(FacilitySaved f, long atTick)
    {
        if (!f.Enabled || f.Paused || f.BaseRateBps <= 0) return 0L;
        BigInteger num = f.BaseRateBps;
        BigInteger den = 1;
        foreach (var m in modifiers.Values)
        {
            if (!ModifierMatches(m, f, atTick)) continue;
            if (m.RateMultiplierBps == 0) return 0L;
            if (m.RateMultiplierBps != 10_000)
            {
                num *= m.RateMultiplierBps;
                den *= 10_000;
            }
        }
        return (long)BigInteger.Clamp(num / den, 0, MaxEffectiveRateBps);
    }

    private bool FacilityCapabilitiesUnlocked(FacilitySaved f, long atTick) =>
        AreAllUnlocked(f.RequiredCapabilities, f.AffiliationId, f.ActorId, f.SiteId, f.FacilityId, atTick);

    private bool ItemStartCapabilitiesUnlocked(ItemRuntime item, FacilitySaved f, QueueRecipeView r, long atTick)
    {
        if (!FacilityCapabilitiesUnlocked(f, atTick)) return false;
        if (r.RequiredCapabilities.Length == 0) return true;
        return AreAllUnlocked(
            r.RequiredCapabilities,
            item.AffiliationId ?? f.AffiliationId,
            item.OwnerActorId ?? f.ActorId,
            f.SiteId,
            f.FacilityId,
            atTick);
    }

    private void RecordTransition(
        long atTick,
        string kind,
        string? facilityId,
        string? itemId,
        string? recipeId,
        string? capabilityId,
        string? prevStatus,
        string? newStatus,
        string? reason,
        string? siteId,
        string? actorId,
        string? affiliationId,
        string? facilityKind,
        string? facilityActorId,
        List<QueueTransitionView> emitted,
        HashSet<string> wakeActors,
        HashSet<string> wakeSites)
    {
        var tv = new QueueTransitionView(
            ++TransitionSequence,
            atTick,
            kind,
            facilityId,
            itemId,
            recipeId,
            capabilityId,
            prevStatus,
            newStatus,
            reason,
            siteId,
            actorId,
            affiliationId,
            facilityKind,
            facilityActorId);
        recentTransitions.Add(tv);
        if (recentTransitions.Count > MaxTransitionHistory)
            recentTransitions.RemoveAt(0);
        emitted.Add(tv);
        if (actorId != null) wakeActors.Add(actorId);
        if (siteId != null) wakeSites.Add(siteId);
    }

    private static string FormatRecipeUnlockReason(string recipeId)
    {
        if (recipeId.Length <= MaxTextLength - 7) return $"recipe:{recipeId}";
        string hash = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(recipeId)))[..16];
        int prefixLen = MaxTextLength - 7 - 17;
        if (char.IsHighSurrogate(recipeId[prefixLen - 1])) prefixLen--;
        return $"recipe:{recipeId[..prefixLen]}#{hash}";
    }

    private static string DeterministicUnlockGrantId(string scope, string? scopeId, string capId)
    {
        string sId = scopeId ?? "";
        string raw = $"unlock/{scope}/{sId.Length}:{sId}/{capId}";
        if (raw.Length <= MaxTextLength) return raw;
        return "unlock/h/" + Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)))[..32];
    }

    private string ResolveWritableUnlockGrantId(string baseGrantId, string scope, string? scopeId, string capId)
    {
        if (!grants.TryGetValue(baseGrantId, out var existing) ||
            (existing.Scope == scope && existing.ScopeId == scopeId && existing.CapabilityId == capId))
            return baseGrantId;

        for (int n = 1; ; n++)
        {
            string cand = baseGrantId.Length + 12 <= MaxTextLength
                ? $"{baseGrantId}#{n}"
                : "unlock/h/" + Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{baseGrantId}#{n}")))[..32];
            if (!grants.TryGetValue(cand, out var ex) ||
                (ex.Scope == scope && ex.ScopeId == scopeId && ex.CapabilityId == capId))
                return cand;
        }
    }

    private static bool TryResolveUnlockGrant(
        string itemId,
        QueueRecipeView rec,
        string? itemOwnerActorId,
        string? itemAffiliationId,
        FacilitySaved fac,
        out string grantId,
        out string scope,
        out string? scopeId,
        out string capId)
    {
        if (rec.GrantsCapabilityId is not string gCap)
        {
            grantId = "";
            scope = "";
            scopeId = null;
            capId = "";
            return false;
        }
        string s = rec.GrantsScope ?? ((itemAffiliationId ?? fac.AffiliationId) != null ? "affiliation" : "facility");
        string? sId = s switch
        {
            "global" => null,
            "affiliation" => itemAffiliationId ?? fac.AffiliationId,
            "actor" => itemOwnerActorId ?? fac.ActorId,
            "site" => fac.SiteId,
            "facility" => fac.FacilityId,
            _ => null
        };
        if (s != "global" && sId == null)
        {
            grantId = "";
            scope = "";
            scopeId = null;
            capId = "";
            return false;
        }
        grantId = DeterministicUnlockGrantId(s, sId, gCap);
        scope = s;
        scopeId = sId;
        capId = gCap;
        return true;
    }

    private bool TryResolveUnlockGrant(
        ItemRuntime it,
        FacilitySaved fac,
        out string grantId,
        out string scope,
        out string? scopeId,
        out string capId) =>
        TryResolveUnlockGrant(it.ItemId, recipes[it.RecipeId], it.OwnerActorId, it.AffiliationId, fac,
            out grantId, out scope, out scopeId, out capId);

    private bool HasPermanentGrant(string scope, string? scopeId, string capId)
    {
        foreach (var g in grants.Values)
        {
            if (g.Granted && g.UntilTick == null && g.Scope == scope && g.ScopeId == scopeId && g.CapabilityId == capId)
                return true;
        }
        return false;
    }

    private bool ExceedsGrantBudget(
        long atTick,
        FacilitySaved? overrideFac = null,
        QueueRecipeView? overrideRec = null,
        (string Scope, string? ScopeId, string CapId)? extraUnlock = null)
    {
        int extra = extraUnlock != null ? 1 : 0;
        return grants.Count + openItemIds.Count + extra > MaxGrants && GrantsNeeded(atTick, overrideFac, overrideRec, extraUnlock) > MaxGrants;
    }

    // The grants that stay, and those that the open items will add.
    private long GrantsNeeded(
        long atTick,
        FacilitySaved? overrideFac = null,
        QueueRecipeView? overrideRec = null,
        (string Scope, string? ScopeId, string CapId)? extraUnlock = null)
    {
        var permanent = new HashSet<(string Scope, string? ScopeId, string CapId)>();
        int evictableAtNextTick = 0;
        foreach (var g in grants.Values)
        {
            if (g.Granted && g.UntilTick == null)
                permanent.Add((g.Scope, g.ScopeId, g.CapabilityId));
            else if (!g.Granted || (g.UntilTick is long until && until <= atTick))
                evictableAtNextTick++;
        }
        long remainingFold = Math.Max(0L, MaxFolded - foldedGrants);
        long occupied = grants.Count - Math.Min(remainingFold, evictableAtNextTick);

        var pending = new HashSet<(string Scope, string? ScopeId, string CapId)>();
        foreach (string iid in openItemIds)
        {
            var it = items[iid];
            var fac = (overrideFac != null && it.FacilityId == overrideFac.FacilityId) ? overrideFac : facilities[it.FacilityId];
            var rec = (overrideRec != null && it.RecipeId == overrideRec.RecipeId) ? overrideRec : recipes[it.RecipeId];
            if (TryResolveUnlockGrant(it.ItemId, rec, it.OwnerActorId, it.AffiliationId, fac, out _, out string s, out string? sId, out string c) &&
                !permanent.Contains((s, sId, c)))
            {
                pending.Add((s, sId, c));
            }
        }
        if (extraUnlock is { } eu && !permanent.Contains(eu))
            pending.Add(eu);

        return occupied + pending.Count;
    }

    private bool HasActiveFacilityGrant(string facilityId, long atTick)
    {
        foreach (var g in grants.Values)
            if (g.Scope == "facility" && g.ScopeId == facilityId && g.Granted && (g.UntilTick == null || g.UntilTick > atTick))
                return true;
        return false;
    }

    private bool CanItemPossiblyCompleteBy(ItemRuntime it, FacilitySaved fac, long targetTick)
    {
        if (targetTick <= Tick || it.Status == "paused" || !fac.Enabled || fac.Paused || fac.BaseRateBps <= 0)
            return false;
        BigInteger num = fac.BaseRateBps;
        BigInteger den = 1;
        foreach (var m in modifiers.Values)
        {
            if (!m.Active || (m.UntilTick is long until && until <= Tick)) continue;
            if (m.RateMultiplierBps <= 10_000) continue;
            if (m.FacilityKind != null && m.FacilityKind != fac.FacilityKind) continue;
            bool match = m.Scope switch
            {
                "global" => true,
                "affiliation" => fac.AffiliationId != null && fac.AffiliationId == m.ScopeId,
                "region" => fac.RegionId != null && fac.RegionId == m.ScopeId,
                "site" => fac.SiteId != null && fac.SiteId == m.ScopeId,
                "facility" => fac.FacilityId == m.ScopeId,
                _ => false
            };
            if (match)
            {
                num *= m.RateMultiplierBps;
                den *= 10_000;
            }
        }
        long upperRate = (long)BigInteger.Clamp(num / den, 0, MaxEffectiveRateBps);
        BigInteger maxWork = (BigInteger)(targetTick - Tick) * upperRate;
        return maxWork >= (BigInteger)(it.WorkRequiredBps - it.WorkProgressBps);
    }

    private bool CouldExhaustGrantsDuringAdvance(long targetTick, int extraSlots = 0)
    {
        if (targetTick <= Tick || grants.Count + openItemIds.Count + extraSlots <= MaxGrants) return false;
        int pendingUnlockers = 0;
        foreach (string id in openItemIds)
        {
            var it = items[id];
            if (TryResolveUnlockGrant(it, facilities[it.FacilityId], out string grantId, out string scope, out string? scopeId, out string capId) &&
                !HasPermanentGrant(scope, scopeId, capId) &&
                (!grants.TryGetValue(grantId, out var ex) || ex.Scope != scope || ex.ScopeId != scopeId || ex.CapabilityId != capId))
            {
                pendingUnlockers++;
                if (grants.Count + pendingUnlockers + extraSlots > MaxGrants) return true;
            }
        }
        return grants.Count + extraSlots > MaxGrants;
    }

    private void ReconcileQueues(
        long atTick,
        bool computeWakeups,
        List<QueueTransitionView> emitted,
        HashSet<string> wakeActors,
        HashSet<string> wakeSites)
    {
        if (openItemsByFacility.Count == 0)
        {
            if (!computeWakeups)
            {
                wakeActors.Clear();
                wakeSites.Clear();
            }
            return;
        }
        foreach (string facId in openItemsByFacility.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var fac = facilities[facId];
            bool facCapsOk = FacilityCapabilitiesUnlocked(fac, atTick);
            var facItems = openItemsByFacility[facId]
                .Select(iid => items[iid])
                .OrderByDescending(it => it.Priority)
                .ThenBy(it => it.EnqueuedTick)
                .ThenBy(it => it.ItemId, StringComparer.Ordinal)
                .ToArray();

            int activeRunning = 0;
            foreach (var it in facItems)
            {
                if (it.Status == "running")
                {
                    activeRunning++;
                    continue;
                }
                if (it.Status == "paused") continue;

                var rec = recipes[it.RecipeId];
                bool itemOk = facCapsOk && ItemStartCapabilitiesUnlocked(it, fac, rec, atTick);
                if (it.Status == "queued" && !itemOk)
                {
                    it.Status = "suspended";
                    it.UpdatedTick = atTick;
                    RecordTransition(atTick, "itemSuspended", fac.FacilityId, it.ItemId, it.RecipeId, null,
                        "queued", "suspended", "missingCapability", fac.SiteId,
                        it.OwnerActorId ?? fac.ActorId, it.AffiliationId ?? fac.AffiliationId,
                        fac.FacilityKind, fac.ActorId, emitted, wakeActors, wakeSites);
                }
                else if (it.Status == "suspended" && itemOk)
                {
                    it.Status = "queued";
                    it.UpdatedTick = atTick;
                    RecordTransition(atTick, "itemResumed", fac.FacilityId, it.ItemId, it.RecipeId, null,
                        "suspended", "queued", "capabilityRestored", fac.SiteId,
                        it.OwnerActorId ?? fac.ActorId, it.AffiliationId ?? fac.AffiliationId,
                        fac.FacilityKind, fac.ActorId, emitted, wakeActors, wakeSites);
                }
            }

            if (fac.Enabled && !fac.Paused && facCapsOk && activeRunning < fac.ConcurrencySlots)
            {
                foreach (var it in facItems)
                {
                    if (activeRunning >= fac.ConcurrencySlots) break;
                    if (it.Status != "queued") continue;
                    it.Status = "running";
                    it.UpdatedTick = atTick;
                    activeRunning++;
                    RecordTransition(atTick, "itemStarted", fac.FacilityId, it.ItemId, it.RecipeId, null,
                        "queued", "running", null, fac.SiteId,
                        it.OwnerActorId ?? fac.ActorId, it.AffiliationId ?? fac.AffiliationId,
                        fac.FacilityKind, fac.ActorId, emitted, wakeActors, wakeSites);
                }
            }
        }
        if (!computeWakeups)
        {
            wakeActors.Clear();
            wakeSites.Clear();
        }
    }

    private List<QueueTransitionView> AdvanceTo(
        long targetTick,
        bool computeWakeups,
        HashSet<string> wakeActors,
        HashSet<string> wakeSites)
    {
        var transitions = new List<QueueTransitionView>();
        if (targetTick <= Tick)
        {
            Tick = targetTick;
            return transitions;
        }

        long t = Tick;
        while (t < targetTick)
        {
            ReconcileQueues(t, computeWakeups, transitions, wakeActors, wakeSites);

            long nextDeadline = targetTick;
            foreach (var g in grants.Values)
                if (g.Granted && g.UntilTick is long gu && gu > t && gu < nextDeadline)
                    nextDeadline = gu;
            foreach (var m in modifiers.Values)
                if (m.Active && m.UntilTick is long mu && mu > t && mu < nextDeadline)
                    nextDeadline = mu;

            long dt = nextDeadline - t;
            var effRates = new Dictionary<string, long>(facilities.Count, StringComparer.Ordinal);
            foreach (var f in facilities.Values)
                effRates[f.FacilityId] = EffectiveFacilityRateBps(f, t);

            var running = openItemIds
                .Select(id => items[id])
                .Where(it => it.Status == "running")
                .OrderBy(it => it.FacilityId, StringComparer.Ordinal)
                .ThenBy(it => it.ItemId, StringComparer.Ordinal)
                .ToArray();

            foreach (var it in running)
            {
                long rate = effRates[it.FacilityId];
                if (rate <= 0) continue;
                long rem = it.WorkRequiredBps - it.WorkProgressBps;
                long needed = (rem + rate - 1) / rate;
                if (needed < dt) dt = needed;
            }
            if (dt < 1) dt = 1;
            long nextTick = t + dt;

            bool anyModExpires = false;
            Dictionary<string, (bool FacUnlocked, List<bool> RecipeUnlocks)>? prevUnlocksBeforeExpiry = null;
            List<(string CapabilityId, string Scope, string ScopeId, bool WasUnlocked)>? expiringScopeChecks = null;
            if (computeWakeups)
            {
                foreach (var m in modifiers.Values)
                {
                    if (m.Active && m.UntilTick == nextTick)
                    {
                        anyModExpires = true;
                        break;
                    }
                }
                foreach (var g in grants.Values)
                {
                    if (!g.Granted || g.UntilTick != nextTick) continue;
                    prevUnlocksBeforeExpiry ??= CaptureFacilityUnlockSignatures(t);
                    if (g.Scope is "actor" or "site" && g.ScopeId != null)
                    {
                        bool was = IsCapabilityUnlocked(
                            g.CapabilityId,
                            null,
                            g.Scope == "actor" ? g.ScopeId : null,
                            g.Scope == "site" ? g.ScopeId : null,
                            null,
                            t,
                            new Dictionary<string, bool>(StringComparer.Ordinal));
                        (expiringScopeChecks ??= []).Add((g.CapabilityId, g.Scope, g.ScopeId, was));
                    }
                }
            }

            foreach (var it in running)
            {
                long rate = effRates[it.FacilityId];
                if (rate <= 0) continue;
                BigInteger nextProg = (BigInteger)it.WorkProgressBps + (BigInteger)dt * rate;
                it.WorkProgressBps = nextProg >= it.WorkRequiredBps ? it.WorkRequiredBps : (long)nextProg;
            }

            if (computeWakeups)
            {
                if (anyModExpires)
                {
                    foreach (var f in facilities.Values)
                    {
                        if (EffectiveFacilityRateBps(f, nextTick) != effRates[f.FacilityId])
                            AddFacilityWake(f, wakeActors, wakeSites);
                    }
                }
                if (prevUnlocksBeforeExpiry != null)
                {
                    WakeChangedFacilities(prevUnlocksBeforeExpiry, CaptureFacilityUnlockSignatures(nextTick), wakeActors, wakeSites);
                    if (expiringScopeChecks != null)
                    {
                        foreach (var (capId, scope, scopeId, was) in expiringScopeChecks)
                        {
                            bool nowUnlocked = IsCapabilityUnlocked(
                                capId,
                                null,
                                scope == "actor" ? scopeId : null,
                                scope == "site" ? scopeId : null,
                                null,
                                nextTick,
                                new Dictionary<string, bool>(StringComparer.Ordinal));
                            if (nowUnlocked != was)
                            {
                                if (scope == "actor") wakeActors.Add(scopeId);
                                else wakeSites.Add(scopeId);
                            }
                        }
                    }
                }
            }

            foreach (var it in running)
            {
                if (it.WorkProgressBps < it.WorkRequiredBps) continue;
                var fac = facilities[it.FacilityId];
                var rec = recipes[it.RecipeId];
                bool resolvesUnlock = TryResolveUnlockGrant(it, fac, out string grantId, out string scope, out string? scopeId, out string grantCap);
                bool needsNewGrant = resolvesUnlock && !HasPermanentGrant(scope, scopeId, grantCap);
                if (needsNewGrant)
                {
                    grantId = ResolveWritableUnlockGrantId(grantId, scope, scopeId, grantCap);
                    if (!grants.ContainsKey(grantId) && grants.Count >= MaxGrants)
                    {
                        if (HasEvictableGrantBefore(nextTick) && foldedGrants < MaxFolded)
                            EvictOldestGrantBefore(nextTick);
                        else
                            throw new InvalidOperationException(GrantLimit.Reached());
                    }
                }

                it.Status = "completed";
                it.CompletedTick = nextTick;
                it.UpdatedTick = nextTick;
                it.FacilityActorId = fac.ActorId;
                UntrackOpenItem(it);
                for (int ei = 0; ei < it.Escrow.Length; ei++)
                {
                    var row = it.Escrow[ei];
                    it.Escrow[ei] = row with { Consumed = row.Escrowed, Refunded = 0, Forfeited = 0 };
                }

                RecordTransition(nextTick, "itemCompleted", fac.FacilityId, it.ItemId, it.RecipeId, rec.GrantsCapabilityId,
                    "running", "completed", null, fac.SiteId,
                    it.OwnerActorId ?? fac.ActorId, it.AffiliationId ?? fac.AffiliationId,
                    fac.FacilityKind, fac.ActorId, transitions, wakeActors, wakeSites);

                if (needsNewGrant)
                {
                    var prevUnlocks = computeWakeups ? CaptureFacilityUnlockSignatures(nextTick) : null;
                    grants[grantId] = new(grantId, scope, grantCap, true, nextTick, scopeId, null, FormatRecipeUnlockReason(rec.RecipeId));
                    if (computeWakeups)
                        WakeChangedFacilities(prevUnlocks!, CaptureFacilityUnlockSignatures(nextTick), wakeActors, wakeSites);
                    RecordTransition(nextTick, "capabilityGranted", fac.FacilityId, it.ItemId, it.RecipeId, grantCap,
                        null, "granted", scope, fac.SiteId,
                        it.OwnerActorId ?? fac.ActorId, it.AffiliationId ?? fac.AffiliationId,
                        fac.FacilityKind, fac.ActorId, transitions, wakeActors, wakeSites);
                }
            }

            t = nextTick;
            Tick = nextTick;
        }

        ReconcileQueues(targetTick, computeWakeups, transitions, wakeActors, wakeSites);
        return transitions;
    }

    private static int CompareTickId((long Tick, string Id) a, (long Tick, string Id) b)
    {
        int c = a.Tick.CompareTo(b.Tick);
        return c != 0 ? c : StringComparer.Ordinal.Compare(a.Id, b.Id);
    }

    private static bool IsEvictableGrantBefore(CapabilityGrantView g, long atTick)
    {
        if (!g.Granted)
        {
            long end = g.UntilTick is long u ? Math.Min(g.UpdatedTick, u) : g.UpdatedTick;
            return end < atTick;
        }
        return g.UntilTick is long until && until < atTick;
    }

    private bool HasEvictableGrantBefore(long atTick)
    {
        foreach (var g in grants.Values)
            if (IsEvictableGrantBefore(g, atTick)) return true;
        return false;
    }

    private void EvictOldestGrantBefore(long atTick)
    {
        CapabilityGrantView? victim = null;
        long victimEnd = 0;
        foreach (var g in grants.Values)
        {
            if (!IsEvictableGrantBefore(g, atTick)) continue;
            long end = !g.Granted
                ? (g.UntilTick is long u ? Math.Min(g.UpdatedTick, u) : g.UpdatedTick)
                : g.UntilTick!.Value;
            if (victim == null || CompareTickId((end, g.GrantId), (victimEnd, victim.GrantId)) < 0)
            {
                victim = g;
                victimEnd = end;
            }
        }
        if (victim == null || foldedGrants >= MaxFolded)
            throw new InvalidOperationException(GrantLimit.Reached());
        grants.Remove(victim.GrantId);
        foldedGrants++;
    }

    private static bool IsEvictableModifierBefore(FacilityRateView m, long atTick)
    {
        if (!m.Active)
        {
            long end = m.UntilTick is long u ? Math.Min(m.UpdatedTick, u) : m.UpdatedTick;
            return end < atTick;
        }
        return m.UntilTick is long until && until < atTick;
    }

    private bool HasEvictableModifierBefore(long atTick)
    {
        foreach (var m in modifiers.Values)
            if (IsEvictableModifierBefore(m, atTick)) return true;
        return false;
    }

    private void EvictOldestModifierBefore(long atTick)
    {
        FacilityRateView? victim = null;
        long victimEnd = 0;
        foreach (var m in modifiers.Values)
        {
            if (!IsEvictableModifierBefore(m, atTick)) continue;
            long end = !m.Active
                ? (m.UntilTick is long u ? Math.Min(m.UpdatedTick, u) : m.UpdatedTick)
                : m.UntilTick!.Value;
            if (victim == null || CompareTickId((end, m.ModifierId), (victimEnd, victim.ModifierId)) < 0)
            {
                victim = m;
                victimEnd = end;
            }
        }
        if (victim == null || foldedModifiers >= MaxFolded)
            throw new InvalidOperationException(RateLimit.Reached());
        modifiers.Remove(victim.ModifierId);
        foldedModifiers++;
    }

    private bool HasEvictableTerminalItemBefore(long atTick)
    {
        foreach (var it in items.Values)
            if (it.IsTerminal && (it.CompletedTick ?? it.UpdatedTick) < atTick)
                return true;
        return false;
    }

    private void EvictOldestTerminalItemBefore(long atTick)
    {
        ItemRuntime? victim = null;
        long victimEnd = 0;
        foreach (var it in items.Values)
        {
            if (!it.IsTerminal) continue;
            long end = it.CompletedTick ?? it.UpdatedTick;
            if (end >= atTick) continue;
            if (victim == null || CompareTickId((end, it.ItemId), (victimEnd, victim.ItemId)) < 0)
            {
                victim = it;
                victimEnd = end;
            }
        }
        if (victim == null || foldedItems >= MaxFolded)
            throw new InvalidOperationException(ItemLimit.Reached());
        items.Remove(victim.ItemId);
        foldedItems++;
    }

    private bool TryFindEvictableFacilityBefore(
        long atTick,
        [NotNullWhen(true)] out FacilitySaved? victim)
    {
        victim = null;
        long victimEnd = 0;
        foreach (var (f, end) in EvictableFacilitiesBefore(atTick))
            if (victim == null || CompareTickId((end, f.FacilityId), (victimEnd, victim.FacilityId)) < 0)
                (victim, victimEnd) = (f, end);
        return victim != null;
    }

    private IEnumerable<(FacilitySaved Facility, long End)> EvictableFacilitiesBefore(long atTick)
    {
        var termByFac = new Dictionary<string, (int Count, long MaxEnd)>(StringComparer.Ordinal);
        foreach (var it in items.Values)
        {
            if (it.IsNonTerminal) continue;
            long itEnd = it.CompletedTick ?? it.UpdatedTick;
            if (termByFac.TryGetValue(it.FacilityId, out var cur))
                termByFac[it.FacilityId] = (cur.Count + 1, Math.Max(cur.MaxEnd, itEnd));
            else
                termByFac[it.FacilityId] = (1, itEnd);
        }
        var grantByFac = new Dictionary<string, (int Count, long MaxUpdated)>(StringComparer.Ordinal);
        foreach (var g in grants.Values)
        {
            if (g.Scope != "facility" || g.ScopeId == null) continue;
            if (grantByFac.TryGetValue(g.ScopeId, out var cur))
                grantByFac[g.ScopeId] = (cur.Count + 1, Math.Max(cur.MaxUpdated, g.UpdatedTick));
            else
                grantByFac[g.ScopeId] = (1, g.UpdatedTick);
        }
        var modByFac = new Dictionary<string, (int Count, long MaxUpdated)>(StringComparer.Ordinal);
        foreach (var m in modifiers.Values)
        {
            if (m.Scope != "facility" || m.ScopeId == null) continue;
            if (modByFac.TryGetValue(m.ScopeId, out var cur))
                modByFac[m.ScopeId] = (cur.Count + 1, Math.Max(cur.MaxUpdated, m.UpdatedTick));
            else
                modByFac[m.ScopeId] = (1, m.UpdatedTick);
        }

        if (foldedFacilities >= MaxFolded) yield break;
        foreach (var f in facilities.Values)
        {
            if (f.Enabled || HasOpenItems(f.FacilityId)) continue;
            var ic = termByFac.GetValueOrDefault(f.FacilityId);
            var gc = grantByFac.GetValueOrDefault(f.FacilityId);
            var mc = modByFac.GetValueOrDefault(f.FacilityId);
            long end = Math.Max(f.UpdatedTick, Math.Max(ic.MaxEnd, Math.Max(gc.MaxUpdated, mc.MaxUpdated)));
            if (end >= atTick) continue;
            if (foldedItems + ic.Count > MaxFolded ||
                foldedGrants + gc.Count > MaxFolded ||
                foldedModifiers + mc.Count > MaxFolded)
                continue;
            yield return (f, end);
        }
    }

    private void EvictOldestFacilityBefore(long atTick)
    {
        if (!TryFindEvictableFacilityBefore(atTick, out var victim))
            throw new InvalidOperationException(FacilityLimit.Reached());

        var rmItems = new List<string>();
        foreach (var it in items.Values)
            if (it.FacilityId == victim.FacilityId) rmItems.Add(it.ItemId);
        foreach (string id in rmItems) items.Remove(id);

        var rmGrants = new List<string>();
        foreach (var g in grants.Values)
            if (g.Scope == "facility" && g.ScopeId == victim.FacilityId) rmGrants.Add(g.GrantId);
        foreach (string id in rmGrants) grants.Remove(id);

        var rmMods = new List<string>();
        foreach (var m in modifiers.Values)
            if (m.Scope == "facility" && m.ScopeId == victim.FacilityId) rmMods.Add(m.ModifierId);
        foreach (string id in rmMods) modifiers.Remove(id);

        facilities.Remove(victim.FacilityId);
        openItemsByFacility.Remove(victim.FacilityId);
        foldedFacilities++;
        foldedItems += rmItems.Count;
        foldedGrants += rmGrants.Count;
        foldedModifiers += rmMods.Count;
    }

    private bool TryFindEvictableRecipeBefore(
        long atTick,
        [NotNullWhen(true)] out QueueRecipeView? victim)
    {
        victim = null;
        long victimEnd = 0;
        foreach (var (r, end) in EvictableRecipesBefore(atTick))
            if (victim == null || CompareTickId((end, r.RecipeId), (victimEnd, victim.RecipeId)) < 0)
                (victim, victimEnd) = (r, end);
        return victim != null;
    }

    private IEnumerable<(QueueRecipeView Recipe, long End)> EvictableRecipesBefore(long atTick)
    {
        var openRecipes = new HashSet<string>(StringComparer.Ordinal);
        foreach (string iid in openItemIds)
            openRecipes.Add(items[iid].RecipeId);

        var termByRec = new Dictionary<string, (int Count, long MaxEnd)>(StringComparer.Ordinal);
        foreach (var it in items.Values)
        {
            if (it.IsNonTerminal) continue;
            long itEnd = it.CompletedTick ?? it.UpdatedTick;
            if (termByRec.TryGetValue(it.RecipeId, out var cur))
                termByRec[it.RecipeId] = (cur.Count + 1, Math.Max(cur.MaxEnd, itEnd));
            else
                termByRec[it.RecipeId] = (1, itEnd);
        }

        if (foldedRecipes >= MaxFolded) yield break;
        foreach (var r in recipes.Values)
        {
            if (r.Active || openRecipes.Contains(r.RecipeId)) continue;
            var ic = termByRec.GetValueOrDefault(r.RecipeId);
            long end = Math.Max(r.UpdatedTick, ic.MaxEnd);
            if (end >= atTick || foldedItems + ic.Count > MaxFolded) continue;
            yield return (r, end);
        }
    }

    private void EvictOldestRecipeBefore(long atTick)
    {
        if (!TryFindEvictableRecipeBefore(atTick, out var victim))
            throw new InvalidOperationException(RecipeLimit.Reached());

        var rmItems = new List<string>();
        foreach (var it in items.Values)
            if (it.RecipeId == victim.RecipeId) rmItems.Add(it.ItemId);
        foreach (string id in rmItems) items.Remove(id);

        recipes.Remove(victim.RecipeId);
        foldedRecipes++;
        foldedItems += rmItems.Count;
    }

    internal bool DefineCapability(
        CapabilityDefRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<QueueTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.CapabilityId, "capabilityId");
        var prereqs = NormalizeIdList(req.Prerequisites, MaxPrerequisites, MaxTextLength, "prerequisites", capabilities.ContainsKey);
        string? category = ValidateOptionalText(req.Category, "category");
        var tags = NormalizeIdList(req.Tags, MaxTags, MaxTagLength, "tags");

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(new { req.Tick, req.CapabilityId, prereqs, category, req.Active, tags });
        if (CheckReplay(req.EventId, "defineCapability", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        EnsureAcyclicCapability(req.CapabilityId, prereqs);
        if (!capabilities.ContainsKey(req.CapabilityId) && capabilities.Count >= MaxCapabilities)
            throw new InvalidOperationException(CapabilityLimit.Reached());

        RollbackSnapshot? rollback = CouldExhaustGrantsDuringAdvance(req.Tick) ? CaptureRollback() : null;
        try
        {
            transitions = AdvanceTo(req.Tick, computeWakeups, wakeActors, wakeSites);
        }
        catch
        {
            if (rollback != null) RestoreRollback(rollback);
            throw;
        }
        var prevUnlocks = computeWakeups ? CaptureFacilityUnlockSignatures(req.Tick) : null;
        capabilities[req.CapabilityId] = new(req.CapabilityId, prereqs, req.Active, req.Tick, tags, category);
        RecordEvent(req.EventId, req.Tick, "defineCapability", hash);
        ReconcileQueues(req.Tick, computeWakeups, transitions, wakeActors, wakeSites);
        if (computeWakeups)
        {
            var nextUnlocks = CaptureFacilityUnlockSignatures(req.Tick);
            WakeChangedFacilities(prevUnlocks!, nextUnlocks, wakeActors, wakeSites);
        }
        return true;
    }

    internal bool SetCapabilityGrant(
        CapabilityGrantRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<QueueTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.GrantId, "grantId");
        ModuleCatalog.CheckId(req.CapabilityId, "capabilityId");
        Require(capabilities.ContainsKey(req.CapabilityId), $"Unknown capability '{req.CapabilityId}'.");
        Require(req.Scope is "global" or "affiliation" or "actor" or "site" or "facility",
            "Capability grant scope must be global, affiliation, actor, site, or facility.");
        if (req.Scope == "global")
            Require(req.ScopeId == null, "Global capability grant cannot specify scopeId.");
        else
        {
            Require(req.ScopeId != null, $"Capability grant scope '{req.Scope}' requires scopeId.");
            ModuleCatalog.CheckId(req.ScopeId, "scopeId");
            if (req.Scope == "actor") Require(ids.Known(req.ScopeId), "Unknown actor in capability grant.");
        }
        Require(req.UntilTick == null || (req.UntilTick.Value >= req.Tick && req.UntilTick.Value <= MaxTick),
            "Grant untilTick must be null or in tick..MaxTick.");
        string? reason = ValidateOptionalText(req.Reason, "reason");

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "setCapabilityGrant", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        bool existing = grants.ContainsKey(req.GrantId);
        if (!existing && grants.Count >= MaxGrants && (!HasEvictableGrantBefore(req.Tick) || foldedGrants >= MaxFolded))
            throw new InvalidOperationException(GrantLimit.Reached());

        bool mayCheckBudget = grants.Count + openItemIds.Count + (existing ? 0 : 1) > MaxGrants;
        bool mayThrowAfterAdvance = mayCheckBudget || CouldExhaustGrantsDuringAdvance(req.Tick, existing ? 0 : 1);
        RollbackSnapshot? rollback = mayThrowAfterAdvance ? CaptureRollback() : null;
        Dictionary<string, (bool FacUnlocked, List<bool> RecipeUnlocks)>? prevUnlocks = null;
        bool prevScopeUnlocked = false;
        try
        {
            transitions = AdvanceTo(req.Tick, computeWakeups, wakeActors, wakeSites);
            if (!grants.ContainsKey(req.GrantId) && grants.Count >= MaxGrants)
                EvictOldestGrantBefore(req.Tick);
            if (computeWakeups)
            {
                prevUnlocks = CaptureFacilityUnlockSignatures(req.Tick);
                if (req.Scope == "actor")
                    prevScopeUnlocked = IsCapabilityUnlocked(req.CapabilityId, null, req.ScopeId!, null, null, req.Tick, new Dictionary<string, bool>(StringComparer.Ordinal));
                else if (req.Scope == "site")
                    prevScopeUnlocked = IsCapabilityUnlocked(req.CapabilityId, null, null, req.ScopeId!, null, req.Tick, new Dictionary<string, bool>(StringComparer.Ordinal));
            }
            grants[req.GrantId] = new(req.GrantId, req.Scope, req.CapabilityId, req.Granted, req.Tick, req.ScopeId, req.UntilTick, reason);
            if (ExceedsGrantBudget(req.Tick))
                throw new InvalidOperationException(GrantLimit.Reached());
        }
        catch
        {
            if (rollback != null) RestoreRollback(rollback);
            throw;
        }

        RecordEvent(req.EventId, req.Tick, "setCapabilityGrant", hash);
        ReconcileQueues(req.Tick, computeWakeups, transitions, wakeActors, wakeSites);
        if (computeWakeups)
        {
            var nextUnlocks = CaptureFacilityUnlockSignatures(req.Tick);
            WakeChangedFacilities(prevUnlocks!, nextUnlocks, wakeActors, wakeSites);
            if (req.Scope == "actor")
            {
                bool nowUnlocked = IsCapabilityUnlocked(req.CapabilityId, null, req.ScopeId!, null, null, req.Tick, new Dictionary<string, bool>(StringComparer.Ordinal));
                if (nowUnlocked != prevScopeUnlocked) wakeActors.Add(req.ScopeId!);
            }
            else if (req.Scope == "site")
            {
                bool nowUnlocked = IsCapabilityUnlocked(req.CapabilityId, null, null, req.ScopeId!, null, req.Tick, new Dictionary<string, bool>(StringComparer.Ordinal));
                if (nowUnlocked != prevScopeUnlocked) wakeSites.Add(req.ScopeId!);
            }
        }
        return true;
    }

    internal bool DefineFacility(
        FacilityDefRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<QueueTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.FacilityId, "facilityId");
        ModuleCatalog.CheckId(req.FacilityKind, "facilityKind");
        Require(req.ConcurrencySlots is >= 1 and <= MaxConcurrencySlots, $"ConcurrencySlots must be 1..{MaxConcurrencySlots}.");
        Require(req.MaxQueueDepth is >= 1 and <= MaxQueueDepthCap, $"MaxQueueDepth must be 1..{MaxQueueDepthCap}.");
        Require(req.BaseRateBps is >= 0 and <= MaxRateBps, $"BaseRateBps must be 0..{MaxRateBps}.");
        var reqCaps = NormalizeIdList(req.RequiredCapabilities, MaxPrerequisites, MaxTextLength, "requiredCapabilities", capabilities.ContainsKey);
        if (req.AffiliationId != null) ModuleCatalog.CheckId(req.AffiliationId, "affiliationId");
        if (req.SiteId != null) ModuleCatalog.CheckId(req.SiteId, "siteId");
        if (req.RegionId != null) ModuleCatalog.CheckId(req.RegionId, "regionId");
        if (req.ActorId != null)
        {
            ModuleCatalog.CheckId(req.ActorId, "actorId");
            Require(ids.Known(req.ActorId), "Unknown facility actorId.");
        }
        var tags = NormalizeIdList(req.Tags, MaxTags, MaxTagLength, "tags");

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(new
        {
            req.Tick, req.FacilityId, req.FacilityKind, req.ConcurrencySlots, req.MaxQueueDepth,
            req.BaseRateBps, req.Enabled, req.Paused, reqCaps, req.AffiliationId,
            req.SiteId, req.RegionId, req.ActorId, tags
        });
        if (CheckReplay(req.EventId, "defineFacility", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        if (req.ActorId != null && req.AffiliationId != null && IsActorIncompatibleWithAffiliation(req.ActorId, req.AffiliationId, ids))
            Require(false, "Facility actorId conflicts with facility affiliation.");
        bool existingFac = facilities.TryGetValue(req.FacilityId, out var prev);
        bool affOrOpChanged = existingFac &&
            (prev!.AffiliationId != req.AffiliationId || ((prev.AffiliationId == null || req.AffiliationId == null) && prev.ActorId != req.ActorId));
        var nextFac = new FacilitySaved(
            req.FacilityId, req.FacilityKind, req.ConcurrencySlots, req.MaxQueueDepth, req.BaseRateBps,
            req.Enabled, req.Paused, reqCaps, req.Tick, tags, req.AffiliationId, req.SiteId, req.RegionId, req.ActorId);
        if (existingFac)
        {
            Require(prev!.FacilityKind == req.FacilityKind, "Cannot change facilityKind of an existing facility.");
            if (req.Tick == Tick)
            {
                if (affOrOpChanged)
                {
                    Require(!HasOpenItems(req.FacilityId) && !HasActiveFacilityGrant(req.FacilityId, req.Tick),
                        "Cannot change facility affiliation or neutral operator while open facility items or active facility grants exist.");
                }
                if (openItemsByFacility.TryGetValue(req.FacilityId, out var openAtFac))
                {
                    foreach (string iid in openAtFac)
                    {
                        var it = items[iid];
                        var rec = recipes[it.RecipeId];
                        if (rec.GrantsCapabilityId != null &&
                            !TryResolveUnlockGrant(it.ItemId, rec, it.OwnerActorId, it.AffiliationId, nextFac, out _, out _, out _, out _))
                            Require(false, "Cannot remove facility scope required by an open unlocking queue item.");
                    }
                    if (ExceedsGrantBudget(req.Tick, overrideFac: nextFac))
                        throw new InvalidOperationException(GrantLimit.Reached());
                }
            }
        }
        else if (req.Tick == Tick && facilities.Count >= MaxFacilities &&
                 !TryFindEvictableFacilityBefore(req.Tick, out _))
        {
            throw new InvalidOperationException(FacilityLimit.Reached());
        }

        bool mayThrowAfterAdvance = req.Tick > Tick &&
            (CouldExhaustGrantsDuringAdvance(req.Tick) ||
             affOrOpChanged ||
             (!existingFac && facilities.Count >= MaxFacilities) ||
             (existingFac && openItemsByFacility.ContainsKey(req.FacilityId)));
        RollbackSnapshot? rollback = mayThrowAfterAdvance ? CaptureRollback() : null;
        try
        {
            transitions = AdvanceTo(req.Tick, computeWakeups, wakeActors, wakeSites);
            if (existingFac)
            {
                if (affOrOpChanged)
                {
                    Require(!HasOpenItems(req.FacilityId) && !HasActiveFacilityGrant(req.FacilityId, req.Tick),
                        "Cannot change facility affiliation or neutral operator while open facility items or active facility grants exist.");
                }
                if (openItemsByFacility.TryGetValue(req.FacilityId, out var openAtFac))
                {
                    foreach (string iid in openAtFac)
                    {
                        var it = items[iid];
                        var rec = recipes[it.RecipeId];
                        if (rec.GrantsCapabilityId != null &&
                            !TryResolveUnlockGrant(it.ItemId, rec, it.OwnerActorId, it.AffiliationId, nextFac, out _, out _, out _, out _))
                            Require(false, "Cannot remove facility scope required by an open unlocking queue item.");
                    }
                    if (ExceedsGrantBudget(req.Tick, overrideFac: nextFac))
                        throw new InvalidOperationException(GrantLimit.Reached());
                }
            }
            else if (facilities.Count >= MaxFacilities)
            {
                EvictOldestFacilityBefore(req.Tick);
            }
        }
        catch
        {
            if (rollback != null) RestoreRollback(rollback);
            throw;
        }
        long prevEffRate = computeWakeups && prev != null ? EffectiveFacilityRateBps(prev, req.Tick) : -1;
        bool prevCapsOk = computeWakeups && prev != null && FacilityCapabilitiesUnlocked(prev, req.Tick);
        facilities[req.FacilityId] = nextFac;
        if (openItemsByFacility.TryGetValue(req.FacilityId, out var openIdsForActor))
        {
            foreach (string iid in openIdsForActor)
                items[iid].FacilityActorId = nextFac.ActorId;
        }
        RecordEvent(req.EventId, req.Tick, "defineFacility", hash);
        ReconcileQueues(req.Tick, computeWakeups, transitions, wakeActors, wakeSites);
        if (computeWakeups)
        {
            bool changed = prev == null
                ? (nextFac.Enabled && !nextFac.Paused)
                : (prev.Enabled != nextFac.Enabled ||
                   prev.Paused != nextFac.Paused ||
                   prev.ConcurrencySlots != nextFac.ConcurrencySlots ||
                   prev.MaxQueueDepth != nextFac.MaxQueueDepth ||
                   prev.BaseRateBps != nextFac.BaseRateBps ||
                   prevEffRate != EffectiveFacilityRateBps(nextFac, req.Tick) ||
                   prevCapsOk != FacilityCapabilitiesUnlocked(nextFac, req.Tick) ||
                   prev.ActorId != nextFac.ActorId ||
                   prev.SiteId != nextFac.SiteId ||
                   prev.AffiliationId != nextFac.AffiliationId ||
                   prev.RegionId != nextFac.RegionId ||
                   !prev.RequiredCapabilities.SequenceEqual(nextFac.RequiredCapabilities));
            if (changed)
            {
                if (prev != null) AddFacilityWake(prev, wakeActors, wakeSites);
                AddFacilityWake(nextFac, wakeActors, wakeSites);
            }
        }
        return true;
    }

    internal bool SetFacilityRate(
        FacilityRateRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<QueueTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.ModifierId, "modifierId");
        Require(req.Scope is "global" or "affiliation" or "region" or "site" or "facility",
            "Rate modifier scope must be global, affiliation, region, site, or facility.");
        if (req.Scope == "global")
            Require(req.ScopeId == null, "Global rate modifier cannot supply scopeId.");
        else
        {
            Require(req.ScopeId != null, $"Rate modifier scope '{req.Scope}' requires scopeId.");
            ModuleCatalog.CheckId(req.ScopeId, "scopeId");
        }
        if (req.FacilityKind != null) ModuleCatalog.CheckId(req.FacilityKind, "facilityKind");
        Require(req.RateMultiplierBps is >= 0 and <= MaxRateBps, $"RateMultiplierBps must be 0..{MaxRateBps}.");
        Require(req.UntilTick == null || (req.UntilTick.Value >= req.Tick && req.UntilTick.Value <= MaxTick),
            "Rate modifier untilTick must be null or in tick..MaxTick.");
        string? reason = ValidateOptionalText(req.Reason, "reason");

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "setFacilityRate", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        bool existing = modifiers.TryGetValue(req.ModifierId, out var prevMod);
        if (!existing && modifiers.Count >= MaxRateModifiers && (!HasEvictableModifierBefore(req.Tick) || foldedModifiers >= MaxFolded))
            throw new InvalidOperationException(RateLimit.Reached());

        RollbackSnapshot? rollback = CouldExhaustGrantsDuringAdvance(req.Tick) ? CaptureRollback() : null;
        try
        {
            transitions = AdvanceTo(req.Tick, computeWakeups, wakeActors, wakeSites);
        }
        catch
        {
            if (rollback != null) RestoreRollback(rollback);
            throw;
        }
        if (!existing && modifiers.Count >= MaxRateModifiers)
            EvictOldestModifierBefore(req.Tick);

        Dictionary<string, long>? prevRates = null;
        if (computeWakeups && facilities.Count > 0)
        {
            prevRates = new Dictionary<string, long>(facilities.Count, StringComparer.Ordinal);
            foreach (var f in facilities.Values)
                prevRates[f.FacilityId] = EffectiveFacilityRateBps(f, req.Tick);
        }
        var nextMod = new FacilityRateView(req.ModifierId, req.Scope, req.RateMultiplierBps, req.Active,
            req.Tick, req.ScopeId, req.FacilityKind, req.UntilTick, reason);
        modifiers[req.ModifierId] = nextMod;
        RecordEvent(req.EventId, req.Tick, "setFacilityRate", hash);
        if (computeWakeups && prevRates != null)
        {
            foreach (var f in facilities.Values)
            {
                if (EffectiveFacilityRateBps(f, req.Tick) != prevRates[f.FacilityId])
                    AddFacilityWake(f, wakeActors, wakeSites);
            }
        }
        return true;
    }

    internal bool DefineRecipe(
        QueueRecipeRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<QueueTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.RecipeId, "recipeId");
        ModuleCatalog.CheckId(req.FacilityKind, "facilityKind");
        Require(req.WorkRequired is >= 1 and <= MaxWorkRequired, $"WorkRequired must be 1..{MaxWorkRequired}.");
        var reqCaps = NormalizeIdList(req.RequiredCapabilities, MaxPrerequisites, MaxTextLength, "requiredCapabilities", capabilities.ContainsKey);
        if (req.GrantsCapabilityId != null)
        {
            ModuleCatalog.CheckId(req.GrantsCapabilityId, "grantsCapabilityId");
            Require(capabilities.ContainsKey(req.GrantsCapabilityId), $"Unknown grantsCapabilityId '{req.GrantsCapabilityId}'.");
        }
        if (req.GrantsScope != null)
        {
            Require(req.GrantsCapabilityId != null, "GrantsScope requires grantsCapabilityId.");
            Require(req.GrantsScope is "global" or "affiliation" or "actor" or "site" or "facility",
                "GrantsScope must be global, affiliation, actor, site, or facility.");
        }
        var escrow = NormalizeEscrowCosts(req.EscrowCosts);
        Require(req.CancelRefundBps is >= 0 and <= 10_000, "CancelRefundBps must be 0..10000.");
        string? outputKind = ValidateOptionalText(req.OutputKind, "outputKind");
        Require(req.OutputQuantity is >= 1 and <= MaxEscrowAmount, $"OutputQuantity must be 1..{MaxEscrowAmount}.");
        var tags = NormalizeIdList(req.Tags, MaxTags, MaxTagLength, "tags");

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(new
        {
            req.Tick, req.RecipeId, req.FacilityKind, req.WorkRequired, reqCaps,
            req.GrantsCapabilityId, req.GrantsScope, escrow, req.CancelRefundBps,
            outputKind, req.OutputQuantity, req.Active, tags
        });
        if (CheckReplay(req.EventId, "defineRecipe", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        bool prevExists = recipes.TryGetValue(req.RecipeId, out var prevRecipe);
        var nextRecipe = new QueueRecipeView(
            req.RecipeId, req.FacilityKind, req.WorkRequired, reqCaps, escrow,
            req.CancelRefundBps, req.OutputQuantity, req.Active, req.Tick, tags,
            req.GrantsCapabilityId, req.GrantsScope, outputKind);
        if (prevExists)
        {
            Require(prevRecipe!.FacilityKind == req.FacilityKind, "Cannot change facilityKind of an existing queue recipe.");
            if (req.Tick == Tick && req.GrantsCapabilityId != null)
            {
                foreach (string iid in openItemIds)
                {
                    var it = items[iid];
                    if (it.RecipeId == req.RecipeId &&
                        !TryResolveUnlockGrant(it.ItemId, nextRecipe, it.OwnerActorId, it.AffiliationId, facilities[it.FacilityId], out _, out _, out _, out _))
                        Require(false, "Cannot change recipe unlock scope to one unavailable on an open item's facility.");
                }
                if (ExceedsGrantBudget(req.Tick, overrideRec: nextRecipe))
                    throw new InvalidOperationException(GrantLimit.Reached());
            }
        }
        else if (req.Tick == Tick && recipes.Count >= MaxRecipes &&
                 !TryFindEvictableRecipeBefore(req.Tick, out _))
        {
            throw new InvalidOperationException(RecipeLimit.Reached());
        }

        bool mayThrowAfterAdvance = req.Tick > Tick &&
            (CouldExhaustGrantsDuringAdvance(req.Tick) ||
             (!prevExists && recipes.Count >= MaxRecipes) ||
             (prevExists && req.GrantsCapabilityId != null && openItemIds.Count > 0));
        RollbackSnapshot? rollback = mayThrowAfterAdvance ? CaptureRollback() : null;
        try
        {
            transitions = AdvanceTo(req.Tick, computeWakeups, wakeActors, wakeSites);
            if (prevExists && req.GrantsCapabilityId != null)
            {
                foreach (string iid in openItemIds)
                {
                    var it = items[iid];
                    if (it.RecipeId == req.RecipeId &&
                        !TryResolveUnlockGrant(it.ItemId, nextRecipe, it.OwnerActorId, it.AffiliationId, facilities[it.FacilityId], out _, out _, out _, out _))
                        Require(false, "Cannot change recipe unlock scope to one unavailable on an open item's facility.");
                }
                if (ExceedsGrantBudget(req.Tick, overrideRec: nextRecipe))
                    throw new InvalidOperationException(GrantLimit.Reached());
            }
            else if (!prevExists && recipes.Count >= MaxRecipes)
            {
                EvictOldestRecipeBefore(req.Tick);
            }
        }
        catch
        {
            if (rollback != null) RestoreRollback(rollback);
            throw;
        }
        bool opChanged = !prevExists ||
            prevRecipe!.Active != req.Active ||
            prevRecipe.WorkRequired != req.WorkRequired ||
            prevRecipe.GrantsCapabilityId != req.GrantsCapabilityId ||
            !prevRecipe.RequiredCapabilities.SequenceEqual(reqCaps);
        Dictionary<string, bool>? wasUnlocked = null;
        if (computeWakeups && opChanged && prevExists && prevRecipe!.Active)
        {
            wasUnlocked = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var f in facilities.Values)
            {
                if (f.FacilityKind == req.FacilityKind && f.Enabled && !f.Paused)
                    wasUnlocked[f.FacilityId] = AreAllUnlocked(prevRecipe.RequiredCapabilities, f.AffiliationId, f.ActorId, f.SiteId, f.FacilityId, req.Tick);
            }
        }
        recipes[req.RecipeId] = nextRecipe;
        RecordEvent(req.EventId, req.Tick, "defineRecipe", hash);
        ReconcileQueues(req.Tick, computeWakeups, transitions, wakeActors, wakeSites);
        if (computeWakeups && opChanged)
        {
            foreach (var f in facilities.Values)
            {
                if (f.FacilityKind != req.FacilityKind || !f.Enabled || f.Paused) continue;
                bool beforeOk = wasUnlocked != null && wasUnlocked.GetValueOrDefault(f.FacilityId);
                bool nowOk = req.Active && AreAllUnlocked(reqCaps, f.AffiliationId, f.ActorId, f.SiteId, f.FacilityId, req.Tick);
                if (beforeOk || nowOk)
                    AddFacilityWake(f, wakeActors, wakeSites);
            }
        }
        return true;
    }

    internal bool EnqueueItem(
        QueueEnqueueRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<QueueTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.ItemId, "itemId");
        ModuleCatalog.CheckId(req.FacilityId, "facilityId");
        ModuleCatalog.CheckId(req.RecipeId, "recipeId");
        Require(req.Quantity is >= 1 and <= 10_000, "Queue item quantity must be 1..10000.");
        Require(req.Priority is >= -100_000 and <= 100_000, "Queue item priority must be in -100000..100000.");
        if (req.OwnerActorId != null)
        {
            ModuleCatalog.CheckId(req.OwnerActorId, "ownerActorId");
            Require(ids.Known(req.OwnerActorId), "Unknown queue item ownerActorId.");
        }
        if (req.AffiliationId != null) ModuleCatalog.CheckId(req.AffiliationId, "affiliationId");
        var tags = NormalizeIdList(req.Tags, MaxTags, MaxTagLength, "tags");

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(new
        {
            req.Tick, req.ItemId, req.FacilityId, req.RecipeId, req.Quantity, req.Priority,
            req.OwnerActorId, req.AffiliationId, req.EscrowOverride, req.RequireCapabilitiesOnEnqueue, tags
        });
        if (CheckReplay(req.EventId, "enqueue", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(!items.ContainsKey(req.ItemId), "Duplicate queue itemId.");
        Require(facilities.TryGetValue(req.FacilityId, out var fac) && fac.Enabled, "Enqueue requires an enabled facility.");
        Require(recipes.TryGetValue(req.RecipeId, out var rec) && rec.Active, "Enqueue requires an active recipe.");
        Require(fac.FacilityKind == rec.FacilityKind, "Recipe facilityKind does not match target facility.");
        if (fac.AffiliationId != null && req.AffiliationId != null)
            Require(fac.AffiliationId == req.AffiliationId, "Item affiliation conflicts with facility affiliation.");
        if (req.AffiliationId != null && fac.AffiliationId == null && fac.ActorId != null &&
            !EffectiveActorAffiliations(fac.ActorId, ids).Contains(req.AffiliationId))
            Require(false, "Item affiliation conflicts with facility actor affiliation.");
        string? effAff = req.AffiliationId ?? fac.AffiliationId;
        if (req.OwnerActorId != null && effAff != null &&
            !EffectiveActorAffiliations(req.OwnerActorId, ids).Contains(effAff))
            Require(false, "Item ownerActorId conflicts with effective affiliation.");
        if (effAff == null && fac.ActorId != null && req.OwnerActorId != null)
            Require(AreActorsAffiliationCompatible(fac.ActorId, req.OwnerActorId, ids),
                "Item ownerActorId conflicts with facility actor affiliation.");
        long workUnits = (long)rec.WorkRequired * req.Quantity;
        Require(workUnits <= MaxWorkRequired, $"Total work units (WorkRequired * Quantity) must not exceed {MaxWorkRequired}.");
        var initialEscrow = BuildInitialEscrow(rec, req.Quantity, req.EscrowOverride);

        string? unlockGrantId = null;
        string? unlockScope = null;
        string? unlockScopeId = null;
        string? unlockCap = null;
        if (rec.GrantsCapabilityId != null)
        {
            if (!TryResolveUnlockGrant(req.ItemId, rec, req.OwnerActorId, req.AffiliationId, fac,
                    out unlockGrantId, out unlockScope, out unlockScopeId, out unlockCap))
            {
                throw new ArgumentException(
                    $"Recipe '{rec.RecipeId}' unlock scope '{rec.GrantsScope}' has no target on facility '{fac.FacilityId}'.");
            }
            if (req.Tick == Tick &&
                ExceedsGrantBudget(req.Tick, extraUnlock: (unlockScope!, unlockScopeId, unlockCap!)))
            {
                throw new InvalidOperationException(GrantLimit.Reached());
            }
        }

        if (items.Count >= MaxItems &&
            (foldedItems >= MaxFolded || (req.Tick == Tick && !HasEvictableTerminalItemBefore(req.Tick))))
            throw new InvalidOperationException(ItemLimit.Reached());

        int activeCountBefore = openItemsByFacility.TryGetValue(fac.FacilityId, out var facOpenSet) ? facOpenSet.Count : 0;
        bool willAnyFinish = !fac.Paused && activeCountBefore > 0;
        if (activeCountBefore >= fac.MaxQueueDepth && (!willAnyFinish || req.Tick == Tick))
            throw new InvalidOperationException("Facility queue is full.");

        string? effActor = req.OwnerActorId ?? fac.ActorId;
        bool willAnyGrantCap = false;
        if (req.Tick > Tick)
        {
            foreach (string oid in openItemIds)
            {
                if (recipes[items[oid].RecipeId].GrantsCapabilityId != null)
                {
                    willAnyGrantCap = true;
                    break;
                }
            }
        }
        if (req.RequireCapabilitiesOnEnqueue && !willAnyGrantCap)
        {
            Require(AreAllUnlocked(fac.RequiredCapabilities, fac.AffiliationId, fac.ActorId, fac.SiteId, fac.FacilityId, req.Tick) &&
                    AreAllUnlocked(rec.RequiredCapabilities, effAff, effActor, fac.SiteId, fac.FacilityId, req.Tick),
                "Missing required capabilities to enqueue recipe at facility.");
        }

        int extraGrantSlot = (unlockGrantId != null && !HasPermanentGrant(unlockScope!, unlockScopeId, unlockCap!)) ? 1 : 0;
        bool mayThrowAfterAdvance = req.Tick > Tick &&
            (items.Count >= MaxItems ||
             activeCountBefore >= fac.MaxQueueDepth ||
             (req.RequireCapabilitiesOnEnqueue && willAnyGrantCap) ||
             (unlockGrantId != null && grants.Count + openItemIds.Count + 1 > MaxGrants) ||
             CouldExhaustGrantsDuringAdvance(req.Tick, extraGrantSlot));
        RollbackSnapshot? rollback = mayThrowAfterAdvance ? CaptureRollback() : null;
        try
        {
            transitions = AdvanceTo(req.Tick, computeWakeups, wakeActors, wakeSites);

            int activeCountNow = openItemsByFacility.TryGetValue(fac.FacilityId, out var facOpenNow) ? facOpenNow.Count : 0;
            if (activeCountNow >= fac.MaxQueueDepth)
                throw new InvalidOperationException("Facility queue is full.");
            if (req.RequireCapabilitiesOnEnqueue)
            {
                Require(AreAllUnlocked(fac.RequiredCapabilities, fac.AffiliationId, fac.ActorId, fac.SiteId, fac.FacilityId, req.Tick) &&
                        AreAllUnlocked(rec.RequiredCapabilities, effAff, effActor, fac.SiteId, fac.FacilityId, req.Tick),
                    "Missing required capabilities to enqueue recipe at facility.");
            }
            if (unlockGrantId != null &&
                ExceedsGrantBudget(req.Tick, extraUnlock: (unlockScope!, unlockScopeId, unlockCap!)))
            {
                throw new InvalidOperationException(GrantLimit.Reached());
            }
            if (items.Count >= MaxItems)
                EvictOldestTerminalItemBefore(req.Tick);
        }
        catch
        {
            if (rollback != null) RestoreRollback(rollback);
            throw;
        }

        var newItem = new ItemRuntime
        {
            ItemId = req.ItemId,
            FacilityId = req.FacilityId,
            RecipeId = req.RecipeId,
            Quantity = req.Quantity,
            Priority = req.Priority,
            Status = "queued",
            EnqueuedTick = req.Tick,
            WorkProgressBps = 0,
            WorkRequiredBps = workUnits * 10_000L,
            Escrow = initialEscrow,
            UpdatedTick = req.Tick,
            Tags = tags,
            OwnerActorId = req.OwnerActorId,
            AffiliationId = effAff,
            FacilityActorId = fac.ActorId
        };
        items[req.ItemId] = newItem;
        TrackOpenItem(newItem);
        RecordEvent(req.EventId, req.Tick, "enqueue", hash);
        ReconcileQueues(req.Tick, computeWakeups, transitions, wakeActors, wakeSites);
        return true;
    }

    internal bool ManageItem(
        QueueManageRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<QueueTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        ModuleCatalog.CheckId(req.ItemId, "itemId");
        Require(req.Action is "pause" or "resume" or "cancel" or "reprioritize",
            "Queue manage action must be pause, resume, cancel, or reprioritize.");
        if (req.Action == "reprioritize")
            Require(req.Priority is >= -100_000 and <= 100_000, "Reprioritize requires priority in -100000..100000.");
        if (req.RefundBpsOverride is int rbps)
            Require(rbps is >= 0 and <= 10_000, "RefundBpsOverride must be 0..10000.");
        string? reason = ValidateOptionalText(req.Reason, "reason");

        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);
        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "manage", hash, out _)) return false;

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);
        Require(items.TryGetValue(req.ItemId, out var it), "Unknown queue itemId.");
        Require(it.IsNonTerminal, $"Cannot {req.Action} queue item in terminal status '{it.Status}'.");
        if (req.Action == "pause")
            Require(it.Status is "queued" or "running" or "suspended", $"Cannot pause queue item in status '{it.Status}'.");
        else if (req.Action == "resume")
            Require(it.Status == "paused", "Only a paused queue item can be resumed.");

        bool needRollback = req.Tick > Tick &&
            (CouldExhaustGrantsDuringAdvance(req.Tick) ||
             CanItemPossiblyCompleteBy(it, facilities[it.FacilityId], req.Tick));
        RollbackSnapshot? rollback = needRollback ? CaptureRollback() : null;
        try
        {
            transitions = AdvanceTo(req.Tick, computeWakeups, wakeActors, wakeSites);
            it = items[req.ItemId];
            Require(it.IsNonTerminal, $"Cannot {req.Action} queue item in terminal status '{it.Status}'.");
        }
        catch
        {
            if (rollback != null) RestoreRollback(rollback);
            throw;
        }

        var fac = facilities[it.FacilityId];
        var rec = recipes[it.RecipeId];
        if (req.Action == "pause")
        {
            string prev = it.Status;
            it.Status = "paused";
            it.UpdatedTick = req.Tick;
            RecordTransition(req.Tick, "itemPaused", fac.FacilityId, it.ItemId, it.RecipeId, null,
                prev, "paused", reason, fac.SiteId,
                it.OwnerActorId ?? fac.ActorId, it.AffiliationId ?? fac.AffiliationId,
                fac.FacilityKind, fac.ActorId, transitions, wakeActors, wakeSites);
        }
        else if (req.Action == "resume")
        {
            it.Status = "queued";
            it.UpdatedTick = req.Tick;
            RecordTransition(req.Tick, "itemResumed", fac.FacilityId, it.ItemId, it.RecipeId, null,
                "paused", "queued", reason ?? "resumed", fac.SiteId,
                it.OwnerActorId ?? fac.ActorId, it.AffiliationId ?? fac.AffiliationId,
                fac.FacilityKind, fac.ActorId, transitions, wakeActors, wakeSites);
        }
        else if (req.Action == "cancel")
        {
            string prev = it.Status;
            int refundBps = req.RefundBpsOverride ?? rec.CancelRefundBps;
            for (int ei = 0; ei < it.Escrow.Length; ei++)
            {
                var row = it.Escrow[ei];
                long refunded = (long)((BigInteger)row.Escrowed * refundBps / 10_000);
                long forfeited = row.Escrowed - refunded;
                it.Escrow[ei] = row with { Consumed = 0, Refunded = refunded, Forfeited = forfeited };
            }
            it.Status = "cancelled";
            it.CompletedTick = req.Tick;
            it.UpdatedTick = req.Tick;
            it.FacilityActorId = fac.ActorId;
            it.RefundBpsApplied = refundBps;
            it.CancelReason = reason;
            UntrackOpenItem(it);
            RecordTransition(req.Tick, "itemCancelled", fac.FacilityId, it.ItemId, it.RecipeId, null,
                prev, "cancelled", reason ?? "cancelled", fac.SiteId,
                it.OwnerActorId ?? fac.ActorId, it.AffiliationId ?? fac.AffiliationId,
                fac.FacilityKind, fac.ActorId, transitions, wakeActors, wakeSites);
        }
        else
        {
            it.Priority = req.Priority!.Value;
            it.UpdatedTick = req.Tick;
        }

        RecordEvent(req.EventId, req.Tick, "manage", hash);
        ReconcileQueues(req.Tick, computeWakeups, transitions, wakeActors, wakeSites);
        return true;
    }

    internal QueueAdvanceResult Advance(
        QueueAdvanceRequest req,
        ActorIdentities ids,
        bool computeWakeups,
        out List<QueueTransitionView> transitions,
        out HashSet<string> wakeActors,
        out HashSet<string> wakeSites)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(ids);
        ModuleCatalog.CheckId(req.EventId, "eventId");
        transitions = [];
        wakeActors = new HashSet<string>(StringComparer.Ordinal);
        wakeSites = new HashSet<string>(StringComparer.Ordinal);

        string hash = RequestHash(req);
        if (CheckReplay(req.EventId, "advance", hash, out var prior))
            return prior! with { Applied = false, Transitions = [.. prior.Transitions] };

        ValidateClock(req.Tick);
        EnsureEventCapacity(req.Tick);

        RollbackSnapshot? rollback = CouldExhaustGrantsDuringAdvance(req.Tick) ? CaptureRollback() : null;
        try
        {
            transitions = AdvanceTo(req.Tick, computeWakeups, wakeActors, wakeSites);
        }
        catch
        {
            if (rollback != null) RestoreRollback(rollback);
            throw;
        }
        bool transitionsTruncated = transitions.Count > MaxTransitionHistory;
        QueueTransitionView[] resultTransitions = transitionsTruncated
            ? transitions.GetRange(transitions.Count - MaxTransitionHistory, MaxTransitionHistory).ToArray()
            : [.. transitions];
        var stored = new QueueAdvanceResult(true, Tick, resultTransitions, TransitionsPruned: transitionsTruncated);
        RecordEvent(req.EventId, req.Tick, "advance", hash, stored);
        return stored with { Transitions = [.. stored.Transitions] };
    }

    internal bool HasCapability(string id) => capabilities.ContainsKey(id);

    /// <summary>What a capability needs in any case. Null if it's unknown or switched off.</summary>
    internal string[]? PrerequisitesOf(string id) => capabilities.TryGetValue(id, out var c) && c.Active ? c.Prerequisites : null;

    internal bool HasFacility(string affiliation, string kind) => facilities.Values.Any(f => f.Enabled && f.FacilityKind == kind && f.AffiliationId == affiliation);

    internal CapabilityEvalView EvaluateCapabilities(CapabilityEvalQuery? query, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var q = query ?? new CapabilityEvalQuery();
        if (q.AffiliationId != null) ModuleCatalog.CheckId(q.AffiliationId, "affiliationId");
        if (q.ActorId != null) ModuleCatalog.CheckId(q.ActorId, "actorId");
        if (q.SiteId != null) ModuleCatalog.CheckId(q.SiteId, "siteId");
        if (q.FacilityId != null) ModuleCatalog.CheckId(q.FacilityId, "facilityId");
        if (q.CapabilityId != null) ModuleCatalog.CheckId(q.CapabilityId, "capabilityId");

        string? aff = q.AffiliationId;
        string? actor = q.ActorId;
        string? site = q.SiteId;
        string? facId = q.FacilityId;
        if (facId != null)
        {
            if (facilities.TryGetValue(facId, out var fac))
            {
                if (q.AffiliationId != null)
                {
                    if (!FacilityVisibleToAffiliation(fac, q.AffiliationId, ids))
                        return new(Tick, [], []);
                    if (q.SiteId != null && fac.SiteId != null && fac.SiteId != q.SiteId)
                        return new(Tick, [], []);
                }
                if (aff == null) aff = fac.AffiliationId;
                if (actor == null) actor = fac.ActorId;
                if (site == null) site = fac.SiteId;
            }
            else if (q.AffiliationId != null)
            {
                return new(Tick, [], []);
            }
        }
        if (q.AffiliationId != null)
        {
            if (actor != null && IsActorIncompatibleWithAffiliation(actor, q.AffiliationId, ids))
                return new(Tick, [], []);
            if (q.ActorId != null)
            {
                var qAffs = ids.AffiliationsUnsafe(q.ActorId);
                if ((qAffs == null || qAffs.Length == 0) && !IsActorAssociatedWithAffiliation(q.ActorId, q.AffiliationId))
                    return new(Tick, [], []);
            }
            if (site != null && IsSiteRestrictedFromAffiliation(site, q.AffiliationId, ids))
                return new(Tick, [], []);
        }

        var memo = new Dictionary<string, bool>(StringComparer.Ordinal);
        var unlocked = new List<string>();
        var checks = new List<CapabilityCheckView>();
        foreach (var cap in capabilities.Values.OrderBy(c => c.CapabilityId, StringComparer.Ordinal))
        {
            if (q.CapabilityId != null && cap.CapabilityId != q.CapabilityId) continue;
            bool ok = IsCapabilityUnlocked(cap.CapabilityId, aff, actor, site, facId, Tick, memo, q.AffiliationId, ids);
            if (ok) unlocked.Add(cap.CapabilityId);
            bool dir = IsDirectlyGranted(cap.CapabilityId, aff, actor, site, facId, Tick, q.AffiliationId, ids);
            var missing = cap.Prerequisites
                .Where(p => !IsCapabilityUnlocked(p, aff, actor, site, facId, Tick, memo, q.AffiliationId, ids))
                .ToArray();
            checks.Add(new(cap.CapabilityId, ok, dir, missing));
        }

        return new(Tick, [.. unlocked], [.. checks]);
    }

    private HashSet<string> EffectiveActorAffiliations(string actorId, ActorIdentities ids)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        var explicitAffs = ids.AffiliationsUnsafe(actorId);
        if (explicitAffs != null && explicitAffs.Length > 0)
        {
            foreach (string a in explicitAffs) set.Add(a);
            return set;
        }
        foreach (var f in facilities.Values)
            if (f.ActorId == actorId && f.AffiliationId != null)
                set.Add(f.AffiliationId);
        foreach (var it in items.Values)
        {
            if (it.OwnerActorId != actorId) continue;
            string? aff = ItemEffectiveAffiliation(it);
            if (aff != null) set.Add(aff);
        }
        return set;
    }

    private bool IsActorAssociatedWithAffiliation(string actorId, string affiliationId) =>
        items.Values.Any(it => it.OwnerActorId == actorId && ItemEffectiveAffiliation(it) == affiliationId) ||
        facilities.Values.Any(f => f.ActorId == actorId && f.AffiliationId == affiliationId);

    private bool AreActorsAffiliationCompatible(string actorA, string actorB, ActorIdentities ids)
    {
        if (actorA == actorB) return true;
        var affA = EffectiveActorAffiliations(actorA, ids);
        var affB = EffectiveActorAffiliations(actorB, ids);
        if (affA.Count > 0 && affB.Count > 0) return affA.Overlaps(affB);
        return affA.Count == 0 && affB.Count == 0;
    }

    private bool TransitionVisibleToAffiliation(QueueTransitionView tr, string? affiliationId, ActorIdentities ids)
    {
        if (affiliationId == null) return true;
        if (tr.AffiliationId != null) return tr.AffiliationId == affiliationId;
        if (tr.FacilityActorId != null && IsActorIncompatibleWithAffiliation(tr.FacilityActorId, affiliationId, ids))
            return false;
        if (tr.ActorId != null && IsActorIncompatibleWithAffiliation(tr.ActorId, affiliationId, ids))
            return false;
        return true;
    }

    private bool IsActorIncompatibleWithAffiliation(string actorId, string affiliationId, ActorIdentities ids)
    {
        var eff = EffectiveActorAffiliations(actorId, ids);
        return eff.Count > 0 && !eff.Contains(affiliationId);
    }

    private bool FacilityVisibleToAffiliation(FacilitySaved f, string? affiliationId, ActorIdentities ids)
    {
        if (affiliationId == null) return true;
        if (f.AffiliationId != null) return f.AffiliationId == affiliationId;
        return f.ActorId == null || !IsActorIncompatibleWithAffiliation(f.ActorId, affiliationId, ids);
    }

    private bool IsSiteRestrictedFromAffiliation(string siteId, string affiliationId, ActorIdentities ids)
    {
        bool anyFac = false;
        bool ownVisible = false;
        foreach (var f in facilities.Values)
        {
            if (f.SiteId != siteId) continue;
            anyFac = true;
            if (FacilityVisibleToAffiliation(f, affiliationId, ids))
            {
                ownVisible = true;
                break;
            }
        }
        return anyFac && !ownVisible;
    }

    private bool GrantVisibleToAffiliation(CapabilityGrantView g, string? affiliationId, ActorIdentities ids)
    {
        if (affiliationId == null) return true;
        return g.Scope switch
        {
            "global" => true,
            "affiliation" => g.ScopeId == affiliationId,
            "facility" => facilities.TryGetValue(g.ScopeId!, out var f) && FacilityVisibleToAffiliation(f, affiliationId, ids),
            "site" => facilities.Values.Any(f => f.SiteId == g.ScopeId && FacilityVisibleToAffiliation(f, affiliationId, ids)),
            "actor" => IsActorGrantVisibleToAffiliation(g.ScopeId!, affiliationId, ids),
            _ => false
        };
    }

    private bool IsActorGrantVisibleToAffiliation(string actorId, string affiliationId, ActorIdentities ids)
    {
        var affs = ids.AffiliationsUnsafe(actorId);
        if (affs != null && affs.Length > 0)
            return Array.BinarySearch(affs, affiliationId, StringComparer.Ordinal) >= 0;
        return IsActorAssociatedWithAffiliation(actorId, affiliationId);
    }

    private bool ModifierVisibleToAffiliation(FacilityRateView m, string? affiliationId, ActorIdentities ids)
    {
        if (affiliationId == null) return true;
        return m.Scope switch
        {
            "global" => true,
            "affiliation" => m.ScopeId == affiliationId,
            "facility" => facilities.TryGetValue(m.ScopeId!, out var f) && FacilityVisibleToAffiliation(f, affiliationId, ids),
            "site" => facilities.Values.Any(f => f.SiteId == m.ScopeId && FacilityVisibleToAffiliation(f, affiliationId, ids)),
            "region" => facilities.Values.Any(f => f.RegionId == m.ScopeId && FacilityVisibleToAffiliation(f, affiliationId, ids)),
            _ => false
        };
    }

    internal QueueStatusView Status(QueueStatusQuery? query, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var q = query ?? new QueueStatusQuery();
        if (q.FacilityId != null) ModuleCatalog.CheckId(q.FacilityId, "facilityId");
        if (q.FacilityKind != null) ModuleCatalog.CheckId(q.FacilityKind, "facilityKind");
        if (q.ItemId != null) ModuleCatalog.CheckId(q.ItemId, "itemId");
        if (q.RecipeId != null) ModuleCatalog.CheckId(q.RecipeId, "recipeId");
        if (q.AffiliationId != null) ModuleCatalog.CheckId(q.AffiliationId, "affiliationId");
        if (q.SiteId != null) ModuleCatalog.CheckId(q.SiteId, "siteId");
        if (q.ActorId != null) ModuleCatalog.CheckId(q.ActorId, "actorId");
        if (q.Status != null)
            Require(q.Status is "queued" or "running" or "suspended" or "paused" or "completed" or "cancelled",
                "Queue status filter must be queued, running, suspended, paused, completed, or cancelled.");

        var capViews = capabilities.Values
            .Where(c => q.IncludeInactive || c.Active)
            .OrderBy(c => c.CapabilityId, StringComparer.Ordinal)
            .Select(c => c with { Prerequisites = [.. c.Prerequisites], Tags = [.. c.Tags] })
            .ToArray();

        var grantViews = grants.Values
            .Where(g => (q.IncludeInactive || (g.Granted && (g.UntilTick == null || g.UntilTick > Tick))) &&
                        GrantVisibleToAffiliation(g, q.AffiliationId, ids))
            .OrderBy(g => g.GrantId, StringComparer.Ordinal)
            .ToArray();

        var facViews = new List<QueueFacilityView>();
        foreach (var f in facilities.Values.OrderBy(x => x.FacilityId, StringComparer.Ordinal))
        {
            if (!q.IncludeInactive && !f.Enabled) continue;
            if (q.FacilityId != null && f.FacilityId != q.FacilityId) continue;
            if (q.FacilityKind != null && f.FacilityKind != q.FacilityKind) continue;
            if (q.SiteId != null && f.SiteId != q.SiteId) continue;
            if (q.ActorId != null && f.ActorId != q.ActorId) continue;
            if (q.AffiliationId != null && !FacilityVisibleToAffiliation(f, q.AffiliationId, ids)) continue;
            int activeSlots = 0, queued = 0, suspended = 0, paused = 0;
            if (openItemsByFacility.TryGetValue(f.FacilityId, out var facOpenIds))
            {
                foreach (string iid in facOpenIds)
                {
                    switch (items[iid].Status)
                    {
                        case "running": activeSlots++; break;
                        case "queued": queued++; break;
                        case "suspended": suspended++; break;
                        case "paused": paused++; break;
                    }
                }
            }
            facViews.Add(new(
                f.FacilityId, f.FacilityKind, f.ConcurrencySlots, f.MaxQueueDepth, f.BaseRateBps,
                EffectiveFacilityRateBps(f, Tick), f.Enabled, f.Paused, activeSlots, queued,
                suspended, paused, [.. f.RequiredCapabilities], f.UpdatedTick, [.. f.Tags],
                f.AffiliationId, f.SiteId, f.RegionId, f.ActorId));
        }

        var modViews = modifiers.Values
            .Where(m => (q.IncludeInactive || (m.Active && (m.UntilTick == null || m.UntilTick > Tick))) &&
                        (q.FacilityKind == null || m.FacilityKind == null || m.FacilityKind == q.FacilityKind) &&
                        ModifierVisibleToAffiliation(m, q.AffiliationId, ids))
            .OrderBy(m => m.ModifierId, StringComparer.Ordinal)
            .ToArray();

        var recipeViews = recipes.Values
            .Where(r => (q.IncludeInactive || r.Active) &&
                        (q.RecipeId == null || r.RecipeId == q.RecipeId) &&
                        (q.FacilityKind == null || r.FacilityKind == q.FacilityKind))
            .OrderBy(r => r.RecipeId, StringComparer.Ordinal)
            .Select(r => r with { RequiredCapabilities = [.. r.RequiredCapabilities], EscrowCosts = [.. r.EscrowCosts], Tags = [.. r.Tags] })
            .ToArray();

        var itemViews = new List<QueueItemView>();
        foreach (var it in items.Values.OrderBy(x => x.ItemId, StringComparer.Ordinal))
        {
            if (!q.IncludeTerminal && it.IsTerminal && q.ItemId == null) continue;
            if (q.ItemId != null && it.ItemId != q.ItemId) continue;
            if (q.FacilityId != null && it.FacilityId != q.FacilityId) continue;
            if (q.RecipeId != null && it.RecipeId != q.RecipeId) continue;
            if (q.Status != null && it.Status != q.Status) continue;
            var fac = facilities[it.FacilityId];
            if (q.FacilityKind != null && fac.FacilityKind != q.FacilityKind) continue;
            if (q.SiteId != null && fac.SiteId != q.SiteId) continue;
            string? effActor = it.OwnerActorId ?? (it.IsTerminal ? it.FacilityActorId : fac.ActorId);
            if (q.ActorId != null && effActor != q.ActorId) continue;
            string? effAff = ItemEffectiveAffiliation(it);
            if (q.AffiliationId != null)
            {
                if (effAff != null)
                {
                    if (effAff != q.AffiliationId) continue;
                }
                else if (it.IsTerminal)
                {
                    if ((it.OwnerActorId != null && IsActorIncompatibleWithAffiliation(it.OwnerActorId, q.AffiliationId, ids)) ||
                        (it.FacilityActorId != null && IsActorIncompatibleWithAffiliation(it.FacilityActorId, q.AffiliationId, ids)))
                        continue;
                }
                else if (!FacilityVisibleToAffiliation(fac, q.AffiliationId, ids) ||
                         (it.OwnerActorId != null && IsActorIncompatibleWithAffiliation(it.OwnerActorId, q.AffiliationId, ids)))
                {
                    continue;
                }
            }
            itemViews.Add(new(
                it.ItemId, it.FacilityId, it.RecipeId, it.Quantity, it.Priority, it.Status,
                it.EnqueuedTick, it.WorkProgressBps, it.WorkRequiredBps, [.. it.Escrow],
                it.UpdatedTick, [.. it.Tags], it.CompletedTick, it.RefundBpsApplied, it.CancelReason,
                it.OwnerActorId, it.AffiliationId));
        }

        var hist = !q.IncludeHistory
            ? []
            : recentTransitions.Where(tr =>
                    (q.FacilityId == null || tr.FacilityId == q.FacilityId) &&
                    (q.FacilityKind == null || tr.FacilityKind == q.FacilityKind) &&
                    (q.ItemId == null || tr.ItemId == q.ItemId) &&
                    (q.RecipeId == null || tr.RecipeId == q.RecipeId) &&
                    (q.SiteId == null || tr.SiteId == q.SiteId) &&
                    (q.ActorId == null || tr.ActorId == q.ActorId) &&
                    TransitionVisibleToAffiliation(tr, q.AffiliationId, ids))
                .ToArray();

        return new(Tick, TransitionSequence, capViews, grantViews, [.. facViews], modViews, recipeViews, [.. itemViews], hist);
    }

    private static string ComputeDigest(
        long tick,
        long transitionSeq,
        CapabilityView[] caps,
        CapabilityGrantView[] grs,
        FacilitySaved[] facs,
        FacilityRateView[] mods,
        QueueRecipeView[] recs,
        QueueItemSaved[] its,
        QueueTransitionView[] recents,
        QueueEventRecord[] evs,
        long foldedEvents,
        long foldedGrants,
        long foldedModifiers,
        long foldedItems,
        long foldedFacilities,
        long foldedRecipes) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { tick, transitionSeq, caps, grs, facs, mods, recs, its, recents, evs, foldedEvents, foldedGrants, foldedModifiers, foldedItems, foldedFacilities, foldedRecipes },
            DigestJson)));

    internal static string ComputeImageDigest(QueuesImage img) =>
        ComputeDigest(img.Tick, img.TransitionSequence, img.Capabilities, img.Grants, img.Facilities,
            img.RateModifiers, img.Recipes, img.Items, img.RecentTransitions, img.Events,
            img.FoldedEvents, img.FoldedGrants, img.FoldedModifiers, img.FoldedItems,
            img.FoldedFacilities, img.FoldedRecipes);

    private static void AddFacilityWake(FacilitySaved f, HashSet<string> wakeActors, HashSet<string> wakeSites)
    {
        if (f.ActorId != null) wakeActors.Add(f.ActorId);
        if (f.SiteId != null) wakeSites.Add(f.SiteId);
    }

    private Dictionary<string, (bool FacUnlocked, List<bool> RecipeUnlocks)> CaptureFacilityUnlockSignatures(long atTick)
    {
        var result = new Dictionary<string, (bool, List<bool>)>(facilities.Count, StringComparer.Ordinal);
        if (facilities.Count == 0) return result;
        var orderedRecipes = recipes.Values.Where(r => r.Active).OrderBy(r => r.RecipeId, StringComparer.Ordinal).ToArray();
        foreach (var f in facilities.Values)
        {
            if (!f.Enabled || f.Paused) continue;
            var memo = new Dictionary<string, bool>(StringComparer.Ordinal);
            bool facOk = AreAllUnlocked(f.RequiredCapabilities, f.AffiliationId, f.ActorId, f.SiteId, f.FacilityId, atTick, memo);
            var recList = new List<bool>();
            foreach (var r in orderedRecipes)
            {
                if (r.FacilityKind != f.FacilityKind) continue;
                recList.Add(AreAllUnlocked(r.RequiredCapabilities, f.AffiliationId, f.ActorId, f.SiteId, f.FacilityId, atTick, memo));
            }
            result[f.FacilityId] = (facOk, recList);
        }
        return result;
    }

    private void WakeChangedFacilities(
        Dictionary<string, (bool FacUnlocked, List<bool> RecipeUnlocks)> before,
        Dictionary<string, (bool FacUnlocked, List<bool> RecipeUnlocks)> after,
        HashSet<string> wakeActors,
        HashSet<string> wakeSites)
    {
        foreach (var f in facilities.Values)
        {
            if (!f.Enabled || f.Paused) continue;
            if (!before.TryGetValue(f.FacilityId, out var b) ||
                !after.TryGetValue(f.FacilityId, out var a) ||
                b.FacUnlocked != a.FacUnlocked ||
                b.RecipeUnlocks.Count != a.RecipeUnlocks.Count ||
                !b.RecipeUnlocks.SequenceEqual(a.RecipeUnlocks))
            {
                AddFacilityWake(f, wakeActors, wakeSites);
            }
        }
    }

    private void ResetFrom(QueuesBook other)
    {
        capabilities.Clear();
        foreach (var kv in other.capabilities) capabilities[kv.Key] = kv.Value;
        grants.Clear();
        foreach (var kv in other.grants) grants[kv.Key] = kv.Value;
        facilities.Clear();
        foreach (var kv in other.facilities) facilities[kv.Key] = kv.Value;
        modifiers.Clear();
        foreach (var kv in other.modifiers) modifiers[kv.Key] = kv.Value;
        recipes.Clear();
        foreach (var kv in other.recipes) recipes[kv.Key] = kv.Value;
        items.Clear();
        foreach (var kv in other.items) items[kv.Key] = kv.Value;
        RebuildOpenIndices();
        recentTransitions.Clear();
        recentTransitions.AddRange(other.recentTransitions);
        eventLog.Clear();
        foreach (var kv in other.eventLog) eventLog[kv.Key] = kv.Value;
        eventsByTick.Clear();
        foreach (var k in other.eventsByTick) eventsByTick.Add(k);
        cachedAdvanceEvents.Clear();
        foreach (var k in other.cachedAdvanceEvents) cachedAdvanceEvents.Add(k);
        cachedAdvanceTransitionCount = other.cachedAdvanceTransitionCount;
        foldedEvents = other.foldedEvents;
        foldedGrants = other.foldedGrants;
        foldedModifiers = other.foldedModifiers;
        foldedItems = other.foldedItems;
        foldedFacilities = other.foldedFacilities;
        foldedRecipes = other.foldedRecipes;
        Tick = other.Tick;
        TransitionSequence = other.TransitionSequence;
    }

    internal QueuesImage Capture()
    {
        var caps = capabilities.Values.OrderBy(c => c.CapabilityId, StringComparer.Ordinal)
            .Select(c => c with { Prerequisites = [.. c.Prerequisites], Tags = [.. c.Tags] }).ToArray();
        var grs = grants.Values.OrderBy(g => g.GrantId, StringComparer.Ordinal).ToArray();
        var facs = facilities.Values.OrderBy(f => f.FacilityId, StringComparer.Ordinal)
            .Select(f => f with { RequiredCapabilities = [.. f.RequiredCapabilities], Tags = [.. f.Tags] }).ToArray();
        var mods = modifiers.Values.OrderBy(m => m.ModifierId, StringComparer.Ordinal).ToArray();
        var recs = recipes.Values.OrderBy(r => r.RecipeId, StringComparer.Ordinal)
            .Select(r => r with { RequiredCapabilities = [.. r.RequiredCapabilities], EscrowCosts = [.. r.EscrowCosts], Tags = [.. r.Tags] }).ToArray();
        var its = items.Values.OrderBy(it => it.ItemId, StringComparer.Ordinal)
            .Select(it => new QueueItemSaved(
                it.ItemId, it.FacilityId, it.RecipeId, it.Quantity, it.Priority, it.Status,
                it.EnqueuedTick, it.WorkProgressBps, it.WorkRequiredBps, [.. it.Escrow],
                it.UpdatedTick, [.. it.Tags], it.CompletedTick, it.RefundBpsApplied, it.CancelReason,
                it.OwnerActorId, it.AffiliationId, it.FacilityActorId)).ToArray();
        var recents = recentTransitions.ToArray();
        var evs = eventLog.Values.OrderBy(e => e.EventId, StringComparer.Ordinal)
            .Select(e => e.AdvanceResult == null ? e
                : e with { AdvanceResult = e.AdvanceResult with { Transitions = [.. e.AdvanceResult.Transitions] } })
            .ToArray();
        string digest = ComputeDigest(Tick, TransitionSequence, caps, grs, facs, mods, recs, its, recents, evs,
            foldedEvents, foldedGrants, foldedModifiers, foldedItems, foldedFacilities, foldedRecipes);
        return new(Tick, TransitionSequence, caps, grs, facs, mods, recs, its, recents, evs,
            foldedEvents, foldedGrants, foldedModifiers, foldedItems, foldedFacilities, foldedRecipes, digest);
    }

    internal static QueuesBook Restore(QueuesImage image, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(ids);
        if (image.Tick is < 0 or > MaxTick ||
            image.TransitionSequence < 0 ||
            image.FoldedEvents is < 0 or > MaxFolded ||
            image.FoldedGrants is < 0 or > MaxFolded ||
            image.FoldedModifiers is < 0 or > MaxFolded ||
            image.FoldedItems is < 0 or > MaxFolded ||
            image.FoldedFacilities is < 0 or > MaxFolded ||
            image.FoldedRecipes is < 0 or > MaxFolded ||
            image.Capabilities == null || image.Grants == null || image.Facilities == null ||
            image.RateModifiers == null || image.Recipes == null || image.Items == null ||
            image.RecentTransitions == null || image.Events == null ||
            image.Capabilities.Length > MaxCapabilities || image.Grants.Length > MaxGrants ||
            image.Facilities.Length > MaxFacilities || image.RateModifiers.Length > MaxRateModifiers ||
            image.Recipes.Length > MaxRecipes || image.Items.Length > MaxItems ||
            image.RecentTransitions.Length > MaxTransitionHistory || image.Events.Length > MaxEvents ||
            (image.FoldedEvents > 0 && image.Events.Length != MaxEvents) ||
            (image.FoldedFacilities > 0 && image.Facilities.Length != MaxFacilities) ||
            (image.FoldedRecipes > 0 && image.Recipes.Length != MaxRecipes) ||
            (image.FoldedItems > 0 && image.FoldedFacilities == 0 && image.FoldedRecipes == 0 && image.Items.Length != MaxItems) ||
            (image.FoldedGrants > 0 && image.FoldedFacilities == 0 && image.Grants.Length != MaxGrants) ||
            (image.FoldedModifiers > 0 && image.FoldedFacilities == 0 && image.RateModifiers.Length != MaxRateModifiers))
            throw new InvalidDataException("Invalid queues checkpoint header or counts.");

        string expected = ComputeImageDigest(image);
        if (!string.Equals(image.Digest, expected, StringComparison.Ordinal))
            throw new InvalidDataException("Queues checkpoint digest mismatch.");

        var book = new QueuesBook
        {
            Tick = image.Tick,
            TransitionSequence = image.TransitionSequence,
            foldedEvents = image.FoldedEvents,
            foldedGrants = image.FoldedGrants,
            foldedModifiers = image.FoldedModifiers,
            foldedItems = image.FoldedItems,
            foldedFacilities = image.FoldedFacilities,
            foldedRecipes = image.FoldedRecipes
        };

        string? prevId = null;
        foreach (var c in image.Capabilities)
        {
            if (c == null || !ModuleCatalog.ValidId(c.CapabilityId) ||
                (prevId != null && string.CompareOrdinal(prevId, c.CapabilityId) >= 0) ||
                c.UpdatedTick < 0 || c.UpdatedTick > image.Tick ||
                (c.Category != null && (string.IsNullOrWhiteSpace(c.Category) || c.Category.Length > MaxTextLength)) ||
                c.Prerequisites == null || c.Prerequisites.Length > MaxPrerequisites ||
                c.Tags == null || c.Tags.Length > MaxTags)
                throw new InvalidDataException("Invalid capability in queues checkpoint.");
            ValidateSortedIds(c.Prerequisites, MaxTextLength);
            ValidateSortedIds(c.Tags, MaxTagLength);
            prevId = c.CapabilityId;
            book.capabilities[c.CapabilityId] = c with { Prerequisites = [.. c.Prerequisites], Tags = [.. c.Tags] };
        }

        // Verify capability prerequisite existence and DAG acyclicity via 3-color DFS
        var color = new Dictionary<string, int>(book.capabilities.Count, StringComparer.Ordinal);
        foreach (string capId in book.capabilities.Keys)
        {
            if (color.GetValueOrDefault(capId) != 0) continue;
            var stack = new Stack<(string Id, int Idx)>();
            color[capId] = 1;
            stack.Push((capId, 0));
            while (stack.Count > 0)
            {
                var (cur, idx) = stack.Peek();
                var deps = book.capabilities[cur].Prerequisites;
                if (idx < deps.Length)
                {
                    stack.Pop();
                    stack.Push((cur, idx + 1));
                    string dep = deps[idx];
                    if (!book.capabilities.ContainsKey(dep))
                        throw new InvalidDataException("Unknown capability prerequisite in queues checkpoint.");
                    int c = color.GetValueOrDefault(dep);
                    if (c == 1)
                        throw new InvalidDataException("Cyclic capability prerequisite in queues checkpoint.");
                    if (c == 0)
                    {
                        color[dep] = 1;
                        stack.Push((dep, 0));
                    }
                }
                else
                {
                    color[cur] = 2;
                    stack.Pop();
                }
            }
        }

        prevId = null;
        foreach (var g in image.Grants)
        {
            if (g == null || !ModuleCatalog.ValidId(g.GrantId) ||
                (prevId != null && string.CompareOrdinal(prevId, g.GrantId) >= 0) ||
                !ModuleCatalog.ValidId(g.CapabilityId) || !book.capabilities.ContainsKey(g.CapabilityId) ||
                g.Scope is not ("global" or "affiliation" or "actor" or "site" or "facility") ||
                (g.Scope == "global" ? g.ScopeId != null : (g.ScopeId == null || !ModuleCatalog.ValidId(g.ScopeId))) ||
                (g.Scope == "actor" && !ids.Known(g.ScopeId!)) ||
                g.UpdatedTick < 0 || g.UpdatedTick > image.Tick ||
                (g.UntilTick is long gu && (gu < g.UpdatedTick || gu > MaxTick)) ||
                (g.Reason != null && (string.IsNullOrWhiteSpace(g.Reason) || g.Reason.Length > MaxTextLength)))
                throw new InvalidDataException("Invalid capability grant in queues checkpoint.");
            prevId = g.GrantId;
            book.grants[g.GrantId] = g;
        }

        prevId = null;
        foreach (var f in image.Facilities)
        {
            if (f == null || !ModuleCatalog.ValidId(f.FacilityId) ||
                (prevId != null && string.CompareOrdinal(prevId, f.FacilityId) >= 0) ||
                !ModuleCatalog.ValidId(f.FacilityKind) ||
                f.ConcurrencySlots is < 1 or > MaxConcurrencySlots ||
                f.MaxQueueDepth is < 1 or > MaxQueueDepthCap ||
                f.BaseRateBps is < 0 or > MaxRateBps ||
                f.RequiredCapabilities == null || f.RequiredCapabilities.Length > MaxPrerequisites ||
                f.Tags == null || f.Tags.Length > MaxTags ||
                f.UpdatedTick < 0 || f.UpdatedTick > image.Tick ||
                (f.AffiliationId != null && !ModuleCatalog.ValidId(f.AffiliationId)) ||
                (f.SiteId != null && !ModuleCatalog.ValidId(f.SiteId)) ||
                (f.RegionId != null && !ModuleCatalog.ValidId(f.RegionId)) ||
                (f.ActorId != null && (!ModuleCatalog.ValidId(f.ActorId) || !ids.Known(f.ActorId))))
                throw new InvalidDataException("Invalid facility in queues checkpoint.");
            ValidateSortedIds(f.RequiredCapabilities, MaxTextLength, book.capabilities.ContainsKey);
            ValidateSortedIds(f.Tags, MaxTagLength);
            prevId = f.FacilityId;
            book.facilities[f.FacilityId] = f with { RequiredCapabilities = [.. f.RequiredCapabilities], Tags = [.. f.Tags] };
        }

        prevId = null;
        foreach (var m in image.RateModifiers)
        {
            if (m == null || !ModuleCatalog.ValidId(m.ModifierId) ||
                (prevId != null && string.CompareOrdinal(prevId, m.ModifierId) >= 0) ||
                m.Scope is not ("global" or "affiliation" or "region" or "site" or "facility") ||
                (m.Scope == "global" ? m.ScopeId != null : (m.ScopeId == null || !ModuleCatalog.ValidId(m.ScopeId))) ||
                (m.FacilityKind != null && !ModuleCatalog.ValidId(m.FacilityKind)) ||
                m.RateMultiplierBps is < 0 or > MaxRateBps ||
                m.UpdatedTick < 0 || m.UpdatedTick > image.Tick ||
                (m.UntilTick is long mu && (mu < m.UpdatedTick || mu > MaxTick)) ||
                (m.Reason != null && (string.IsNullOrWhiteSpace(m.Reason) || m.Reason.Length > MaxTextLength)))
                throw new InvalidDataException("Invalid facility rate modifier in queues checkpoint.");
            prevId = m.ModifierId;
            book.modifiers[m.ModifierId] = m;
        }

        prevId = null;
        foreach (var r in image.Recipes)
        {
            if (r == null || !ModuleCatalog.ValidId(r.RecipeId) ||
                (prevId != null && string.CompareOrdinal(prevId, r.RecipeId) >= 0) ||
                !ModuleCatalog.ValidId(r.FacilityKind) ||
                r.WorkRequired is < 1 or > MaxWorkRequired ||
                r.RequiredCapabilities == null || r.RequiredCapabilities.Length > MaxPrerequisites ||
                (r.GrantsCapabilityId != null && (!ModuleCatalog.ValidId(r.GrantsCapabilityId) || !book.capabilities.ContainsKey(r.GrantsCapabilityId))) ||
                (r.GrantsScope != null && (r.GrantsCapabilityId == null || r.GrantsScope is not ("global" or "affiliation" or "actor" or "site" or "facility"))) ||
                r.EscrowCosts == null || r.EscrowCosts.Length > MaxEscrowEntries ||
                r.CancelRefundBps is < 0 or > 10_000 ||
                (r.OutputKind != null && (string.IsNullOrWhiteSpace(r.OutputKind) || r.OutputKind.Length > MaxTextLength)) ||
                r.OutputQuantity is < 1 or > MaxEscrowAmount ||
                r.Tags == null || r.Tags.Length > MaxTags ||
                r.UpdatedTick < 0 || r.UpdatedTick > image.Tick)
                throw new InvalidDataException("Invalid recipe in queues checkpoint.");
            ValidateSortedIds(r.RequiredCapabilities, MaxTextLength, book.capabilities.ContainsKey);
            ValidateSortedIds(r.Tags, MaxTagLength);
            string? prevRes = null;
            foreach (var ec in r.EscrowCosts)
            {
                if (ec == null || !ModuleCatalog.ValidId(ec.ResourceKind) ||
                    (prevRes != null && string.CompareOrdinal(prevRes, ec.ResourceKind) >= 0) ||
                    ec.Amount is < 1 or > MaxEscrowAmount)
                    throw new InvalidDataException("Invalid recipe escrow cost in queues checkpoint.");
                prevRes = ec.ResourceKind;
            }
            prevId = r.RecipeId;
            book.recipes[r.RecipeId] = r with
            {
                RequiredCapabilities = [.. r.RequiredCapabilities],
                EscrowCosts = [.. r.EscrowCosts],
                Tags = [.. r.Tags]
            };
        }

        prevId = null;
        foreach (var it in image.Items)
        {
            if (it == null || !ModuleCatalog.ValidId(it.ItemId) ||
                (prevId != null && string.CompareOrdinal(prevId, it.ItemId) >= 0) ||
                !ModuleCatalog.ValidId(it.FacilityId) || !book.facilities.TryGetValue(it.FacilityId, out var fac) ||
                !ModuleCatalog.ValidId(it.RecipeId) || !book.recipes.TryGetValue(it.RecipeId, out var rec) ||
                fac.FacilityKind != rec.FacilityKind ||
                it.Quantity is < 1 or > 10_000 ||
                it.Priority is < -100_000 or > 100_000 ||
                it.Status is not ("queued" or "running" or "suspended" or "paused" or "completed" or "cancelled") ||
                it.EnqueuedTick < 0 || it.EnqueuedTick > it.UpdatedTick || it.UpdatedTick > image.Tick ||
                it.WorkRequiredBps <= 0 || it.WorkRequiredBps > (long)MaxWorkRequired * 10_000L ||
                it.WorkRequiredBps % ((long)it.Quantity * 10_000L) != 0 ||
                it.WorkProgressBps < 0 || it.WorkProgressBps > it.WorkRequiredBps ||
                (it.Status == "completed" && it.WorkProgressBps != it.WorkRequiredBps) ||
                (it.Status is "queued" or "running" or "suspended" or "paused" && it.WorkProgressBps >= it.WorkRequiredBps) ||
                it.Escrow == null || it.Escrow.Length > MaxEscrowEntries ||
                it.Tags == null || it.Tags.Length > MaxTags ||
                (it.OwnerActorId != null && (!ModuleCatalog.ValidId(it.OwnerActorId) || !ids.Known(it.OwnerActorId))) ||
                (it.AffiliationId != null && !ModuleCatalog.ValidId(it.AffiliationId)) ||
                (it.FacilityActorId != null && (!ModuleCatalog.ValidId(it.FacilityActorId) || !ids.Known(it.FacilityActorId))) ||
                (it.RefundBpsApplied is int rb && rb is < 0 or > 10_000) ||
                (it.CancelReason != null && (string.IsNullOrWhiteSpace(it.CancelReason) || it.CancelReason.Length > MaxTextLength)))
                throw new InvalidDataException("Invalid queue item in queues checkpoint.");

            bool terminal = it.Status is "completed" or "cancelled";
            if ((it.CompletedTick != null) != terminal ||
                (it.CompletedTick is long ct && (ct < it.EnqueuedTick || ct > it.UpdatedTick)) ||
                (it.Status == "cancelled" ? it.RefundBpsApplied == null : it.RefundBpsApplied != null))
                throw new InvalidDataException("Invalid queue item completion metadata in checkpoint.");
            if (!terminal && rec.GrantsCapabilityId != null &&
                !TryResolveUnlockGrant(it.ItemId, rec, it.OwnerActorId, it.AffiliationId, fac, out _, out _, out _, out _))
                throw new InvalidDataException("Invalid unlocking queue item scope target in checkpoint.");

            ValidateSortedIds(it.Tags, MaxTagLength);
            string? prevRes = null;
            foreach (var row in it.Escrow)
            {
                if (row == null || !ModuleCatalog.ValidId(row.ResourceKind) ||
                    (prevRes != null && string.CompareOrdinal(prevRes, row.ResourceKind) >= 0) ||
                    row.Escrowed <= 0 || row.Escrowed > (long)MaxEscrowAmount * 10_000L ||
                    row.Consumed < 0 || row.Refunded < 0 || row.Forfeited < 0)
                    throw new InvalidDataException("Invalid queue escrow row in checkpoint.");
                if (it.Status == "completed")
                {
                    if (row.Consumed != row.Escrowed || row.Refunded != 0 || row.Forfeited != 0)
                        throw new InvalidDataException("Escrow conservation mismatch on completed queue item.");
                }
                else if (it.Status == "cancelled")
                {
                    long expRef = (long)((BigInteger)row.Escrowed * it.RefundBpsApplied!.Value / 10_000);
                    if (row.Consumed != 0 || row.Refunded != expRef || row.Forfeited != row.Escrowed - expRef)
                        throw new InvalidDataException("Escrow conservation mismatch on cancelled queue item.");
                }
                else if (row.Consumed != 0 || row.Refunded != 0 || row.Forfeited != 0)
                {
                    throw new InvalidDataException("Active queue item cannot settle escrow prematurely.");
                }
                prevRes = row.ResourceKind;
            }

            prevId = it.ItemId;
            var restoredItem = new ItemRuntime
            {
                ItemId = it.ItemId,
                FacilityId = it.FacilityId,
                RecipeId = it.RecipeId,
                Quantity = it.Quantity,
                Priority = it.Priority,
                Status = it.Status,
                EnqueuedTick = it.EnqueuedTick,
                WorkProgressBps = it.WorkProgressBps,
                WorkRequiredBps = it.WorkRequiredBps,
                Escrow = [.. it.Escrow],
                UpdatedTick = it.UpdatedTick,
                Tags = [.. it.Tags],
                CompletedTick = it.CompletedTick,
                RefundBpsApplied = it.RefundBpsApplied,
                CancelReason = it.CancelReason,
                OwnerActorId = it.OwnerActorId,
                AffiliationId = it.AffiliationId,
                FacilityActorId = it.FacilityActorId
            };
            book.items[it.ItemId] = restoredItem;
            book.TrackOpenItem(restoredItem);
        }

        if (book.ExceedsGrantBudget(image.Tick))
            throw new InvalidDataException("Queues checkpoint exceeds capability grant capacity.");

        long expectedRecentCount = Math.Min(image.TransitionSequence, MaxTransitionHistory);
        if (image.RecentTransitions.Length != expectedRecentCount)
            throw new InvalidDataException("Invalid queues recent transition history length in checkpoint.");
        long expectedSeq = image.TransitionSequence - expectedRecentCount + 1;
        long prevTick = 0;
        foreach (var tv in image.RecentTransitions)
        {
            ValidateTransitionView(tv, expectedSeq++, prevTick, image.Tick, image.TransitionSequence, requireExactSeq: true, ids);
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
                ev.Kind is not ("defineCapability" or "setCapabilityGrant" or "defineFacility" or "setFacilityRate" or "defineRecipe" or "enqueue" or "manage" or "advance") ||
                (ev.Kind == "advance") != (ev.AdvanceResult != null))
                throw new InvalidDataException("Invalid queues event record in checkpoint.");
            if (ev.AdvanceResult is { } ar)
            {
                if (!ar.Applied || ar.Tick != ev.Tick || ar.Transitions == null || ar.Transitions.Length > MaxTransitionHistory ||
                    (ar.TransitionsPruned && ar.Transitions.Length != 0 && ar.Transitions.Length != MaxTransitionHistory))
                    throw new InvalidDataException("Invalid advance event payload in queues checkpoint.");
                long arPrevSeq = 0;
                long arPrevTick = 0;
                foreach (var tr in ar.Transitions)
                {
                    ValidateTransitionView(tr, arPrevSeq, arPrevTick, ar.Tick, image.TransitionSequence, requireExactSeq: false, ids);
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
            throw new InvalidDataException("Queues checkpoint exceeds cached advance transition budget.");
        book.cachedAdvanceTransitionCount = totalCachedTransitions;

        return book;

        static void ValidateTransitionView(
            QueueTransitionView? tv,
            long expectedOrMinSeq,
            long prevTick,
            long maxTick,
            long maxSeq,
            bool requireExactSeq,
            ActorIdentities ids)
        {
            if (tv == null ||
                (requireExactSeq ? tv.Sequence != expectedOrMinSeq : tv.Sequence <= expectedOrMinSeq) ||
                tv.Sequence > maxSeq ||
                tv.Tick < prevTick || tv.Tick > maxTick ||
                tv.Kind is not ("itemStarted" or "itemPaused" or "itemResumed" or "itemSuspended" or "itemCompleted" or "itemCancelled" or "capabilityGranted") ||
                (tv.FacilityId != null && !ModuleCatalog.ValidId(tv.FacilityId)) ||
                (tv.ItemId != null && !ModuleCatalog.ValidId(tv.ItemId)) ||
                (tv.RecipeId != null && !ModuleCatalog.ValidId(tv.RecipeId)) ||
                (tv.CapabilityId != null && !ModuleCatalog.ValidId(tv.CapabilityId)) ||
                (tv.SiteId != null && !ModuleCatalog.ValidId(tv.SiteId)) ||
                (tv.ActorId != null && !ModuleCatalog.ValidId(tv.ActorId)) ||
                (tv.AffiliationId != null && !ModuleCatalog.ValidId(tv.AffiliationId)) ||
                (tv.FacilityKind != null && !ModuleCatalog.ValidId(tv.FacilityKind)) ||
                (tv.FacilityActorId != null && (!ModuleCatalog.ValidId(tv.FacilityActorId) || !ids.Known(tv.FacilityActorId))))
                throw new InvalidDataException("Invalid queues transition history entry in checkpoint.");
        }

        static void ValidateSortedIds(string[] values, int maxLen, Func<string, bool>? exists = null)
        {
            string? prev = null;
            foreach (string v in values)
            {
                if (string.IsNullOrWhiteSpace(v) || v.Length > maxLen || !ModuleCatalog.ValidId(v) ||
                    (prev != null && string.CompareOrdinal(prev, v) >= 0) ||
                    (exists != null && !exists(v)))
                    throw new InvalidDataException("Invalid or unsorted identifier list in queues checkpoint.");
                prev = v;
            }
        }
    }
}
