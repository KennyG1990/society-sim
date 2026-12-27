using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SocietySim.Hosting;

public sealed record CommandMemberSpec(string ActorId, string? RoleTag = null);

public sealed record CommandGroupRequest(
    string EventId,
    long Tick,
    string GroupId,
    string LeaderId,
    string? ParentGroupId = null,
    string? AffiliationId = null,
    CommandMemberSpec[]? Members = null,
    string[]? SuccessorIds = null,
    string? IssuerId = null,
    string? SiteId = null);

public sealed record CommandGroupManageRequest(
    string EventId,
    long Tick,
    string GroupId,
    string Kind,
    string IssuerId,
    string? TargetActorId = null,
    string? RoleTag = null,
    string? NewParentGroupId = null,
    string[]? SuccessorIds = null,
    string? SiteId = null,
    string? Reason = null);

public sealed record CommandDelegationRequest(
    string EventId,
    long Tick,
    string DelegationId,
    string GroupId,
    string GrantorId,
    string GranteeId,
    long Revision,
    string[] Scopes,
    long? ValidFrom = null,
    long? Until = null,
    bool CanSubdelegate = false,
    bool Active = true,
    string? Reason = null);

public sealed record DirectiveTrigger(
    string Metric,
    int Threshold,
    string Action,
    int Priority = 100,
    string? TargetKey = null,
    string? FallbackSiteId = null);

public sealed record StandingDirectiveRequest(
    string EventId,
    long Tick,
    string DirectiveId,
    string GroupId,
    string IssuerId,
    long Revision,
    string Posture,
    int Priority = 100,
    bool OverrideParent = false,
    bool Active = true,
    string? TargetSiteId = null,
    string? FallbackSiteId = null,
    DirectiveTrigger[]? Triggers = null,
    string? Notes = null);

public sealed record CommandOrderRequest(
    string EventId,
    long Tick,
    string OrderId,
    string GroupId,
    string IssuerId,
    string Kind,
    int Priority = 100,
    long? ExpiresAt = null,
    int? LatencyTicks = null,
    bool RequireAck = false,
    string? TargetSiteId = null,
    string? TargetId = null,
    string? NetworkRouteId = null,
    string? PayloadTag = null);

public sealed record CommandDeliveryRequest(
    string EventId,
    long Tick,
    string? GroupId = null);

public sealed record CommandDeliveryResult(
    bool Applied,
    long Tick,
    string[] DeliveredOrderIds,
    string[] ExpiredOrderIds,
    string[] BlockedOrderIds);

public sealed record CommandOrderResponse(
    string EventId,
    long Tick,
    string OrderId,
    string ActorId,
    string Outcome,
    string? Reason = null);

public sealed record CommandLinkRequest(
    string EventId,
    long Tick,
    string GroupId,
    string Status,
    int ExtraLatencyTicks = 0,
    string? Source = null,
    string? Reason = null);

public sealed record CommandEvalQuery(
    string ActorId,
    long? AsOfTick = null,
    string? GroupId = null);

public sealed record CommandStatusQuery(
    string? GroupId = null,
    string? ActorId = null,
    string? AffiliationId = null,
    bool IncludeDissolved = false,
    bool IncludeHistory = false);

public sealed record CommandGroupView(
    string GroupId,
    string Status,
    int Depth,
    string LinkStatus,
    int ExtraLatencyTicks,
    long CreatedTick,
    long UpdatedTick,
    long LeaderRevision,
    CommandMemberSpec[] Members,
    string[] SuccessorIds,
    string? ParentGroupId = null,
    string? LeaderId = null,
    string? AffiliationId = null,
    string? SiteId = null);

public sealed record CommandDelegationView(
    string DelegationId,
    string GroupId,
    string GrantorId,
    string GranteeId,
    long Revision,
    string[] Scopes,
    bool CanSubdelegate,
    bool Active,
    long IssuedTick,
    string? ParentDelegationId = null,
    long? ValidFrom = null,
    long? Until = null,
    string? Reason = null);

public sealed record CommandDirectiveView(
    string DirectiveId,
    string GroupId,
    string IssuerId,
    long Revision,
    string Posture,
    int Priority,
    bool OverrideParent,
    bool Active,
    long UpdatedTick,
    DirectiveTrigger[] Triggers,
    string? TargetSiteId = null,
    string? FallbackSiteId = null,
    string? Notes = null);

public sealed record CommandOrderView(
    string OrderId,
    string GroupId,
    string IssuerId,
    string Kind,
    int Priority,
    string Status,
    long IssuedTick,
    long DeliverAt,
    bool RequireAck,
    string? IssuerGroupId = null,
    long? DeliveredTick = null,
    long? ExpiresAt = null,
    long? ResolvedTick = null,
    string? TargetSiteId = null,
    string? TargetId = null,
    string? NetworkRouteId = null,
    string? PayloadTag = null,
    string? ResolutionReason = null);

public sealed record CommandSuccessionView(
    long Tick,
    string GroupId,
    string Cause,
    long LeaderRevision,
    bool Fragmented,
    string? PreviousLeaderId = null,
    string? NewLeaderId = null);

public sealed record CommandEvalView(
    string ActorId,
    long AsOfTick,
    string[] ChainGroupIds,
    string EffectivePosture,
    string RecommendedAction,
    string LinkStatus,
    bool LeaderLost,
    CommandOrderView[] ActiveOrders,
    string? GroupId = null,
    string? AffiliationId = null,
    string? ActiveDirectiveId = null,
    string? ActiveDirectiveGroupId = null,
    string? TargetSiteId = null,
    string? FallbackSiteId = null,
    string? TriggerMetric = null,
    int? TriggerThreshold = null,
    int? ObservedValue = null);

public sealed record CommandStatusView(
    long Tick,
    CommandGroupView[] Groups,
    CommandDelegationView[] Delegations,
    CommandDirectiveView[] Directives,
    CommandOrderView[] Orders,
    CommandSuccessionView[]? Successions = null);

internal sealed record CommandEventRecord(
    string EventId,
    long Tick,
    string Kind,
    string RequestHash,
    CommandDeliveryResult? Delivery = null);

internal sealed record CommandImage(
    long Tick,
    CommandGroupView[] Groups,
    CommandDelegationView[] Delegations,
    CommandDirectiveView[] Directives,
    CommandOrderView[] Orders,
    CommandSuccessionView[] Successions,
    CommandEventRecord[] Events,
    string Digest);

internal sealed class CommandBook
{
    internal const long MaxTick = 1_000_000_000_000L;
    internal const int MaxCost = 1_000_000;
    internal const int MaxGroups = 4_096;
    internal const int MaxMembersPerGroup = 1_024;
    internal const int MaxSuccessors = 64;
    internal const int MaxHierarchyDepth = 16;
    internal const int MaxDelegations = 8_192;
    internal const int MaxDirectives = 4_096;
    internal const int MaxTriggersPerDirective = 16;
    internal const int MaxOrders = 16_384;
    internal const int MaxSuccessions = 4_096;
    private static readonly Limit GroupLimit = new("commandGroups", MaxGroups);
    private static readonly Limit MemberLimit = new("commandGroupMembers", MaxMembersPerGroup, "group");
    private static readonly Limit DelegationLimit = new("commandDelegations", MaxDelegations);
    private static readonly Limit DirectiveLimit = new("standingDirectives", MaxDirectives);
    private static readonly Limit CommandOrderLimit = new("commandOrders", MaxOrders);
    internal LimitUse[] Limits()
    {
        var parents = ParentDelegations();
        return
        [
            GroupLimit.Use(groups.Values.Count(g => !(g.Status == "dissolved" && g.UpdatedTick < Tick))),
            MemberLimit.Fullest(groups.Select(g => (g.Key, g.Value.Members.Length))),
            DelegationLimit.Use(delegations.Values.Count(d => !(d.IssuedTick < Tick && DelegationCanGo(d, parents, Tick)))),
            DirectiveLimit.Use(directives.Values.Count(d => d.Active || d.UpdatedTick >= Tick)),
            CommandOrderLimit.Use(orders.Values.Count(o => !(o.ResolvedTick < Tick)))
        ];
    }
    internal const int MaxEvents = 65_536;

    private static readonly HashSet<string> AllowedScopes = new(StringComparer.Ordinal)
    {
        "*", "orders", "directives", "roster", "structure", "delegate"
    };

    private static readonly HashSet<string> AllowedPostures = new(StringComparer.Ordinal)
    {
        "hold", "advance", "fallback", "escort", "preserve", "patrol", "standby"
    };

    private static readonly HashSet<string> AllowedMetrics = new(StringComparer.Ordinal)
    {
        "needBelow", "affectAbove", "moraleBelow", "hazardAbove", "linkLost", "leaderLost"
    };

    private static readonly HashSet<string> AllowedActions = new(StringComparer.Ordinal)
    {
        "hold", "advance", "fallback", "escort", "preserve", "patrol", "standby",
        "autonomous", "escalate", "regroup"
    };

    private static readonly HashSet<string> AllowedAffectKeys = new(StringComparer.Ordinal)
    {
        "stress", "grief", "resentment"
    };

    private static readonly JsonSerializerOptions DigestJson = new(JsonSerializerDefaults.Web);

    private readonly Dictionary<string, CommandGroupView> groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandDelegationView> delegations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandDirectiveView> directives = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandOrderView> orders = new(StringComparer.Ordinal);
    private readonly List<CommandSuccessionView> successions = [];
    private readonly Dictionary<string, CommandEventRecord> eventLog = new(StringComparer.Ordinal);
    private readonly EventAges eventAges = new(), settledOrders = new();

    internal long Tick { get; private set; }

    internal bool HasEvent(string eventId) => eventLog.ContainsKey(eventId);

    internal HashSet<string> ActiveParticipantIdsCopy()
    {
        var participants = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in groups.Values)
        {
            if (g.Status == "dissolved") continue;
            if (g.LeaderId != null) participants.Add(g.LeaderId);
            foreach (var m in g.Members) participants.Add(m.ActorId);
            foreach (string s in g.SuccessorIds) participants.Add(s);
        }
        foreach (var d in delegations.Values)
        {
            if (d.Active) participants.Add(d.GranteeId);
        }
        return participants;
    }

    private static void Require([DoesNotReturnIf(false)] bool ok, string message)
    {
        if (!ok) throw new ArgumentException(message);
    }

    private static string RequestHash(object payload) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload, DigestJson)));

    private void EnsureEventCapacity(long tick)
    {
        // A dropped event loses its repeat protection, so its tick must have passed: the clock check then refuses a repeat.
        if (eventLog.Count >= MaxEvents && !eventAges.AnyBefore(tick))
            throw new InvalidOperationException("Command event capacity reached.");
    }

    private void RecordEvent(string eventId, long tick, string kind, string hash, CommandDeliveryResult? delivery = null)
    {
        EnsureEventCapacity(tick);
        if (eventLog.Count >= MaxEvents) eventLog.Remove(eventAges.TakeOldest());
        eventLog.Add(eventId, new(eventId, tick, kind, hash, delivery));
        eventAges.Add(eventId, tick);
        if (tick > Tick) Tick = tick;
    }

    private bool CheckReplay(string eventId, string kind, string hash, out CommandDeliveryResult? priorDelivery)
    {
        priorDelivery = null;
        if (!eventLog.TryGetValue(eventId, out var prev)) return false;
        if (prev.Kind != kind || prev.RequestHash != hash)
            throw new ArgumentException("Conflicting command eventId replay.");
        priorDelivery = prev.Delivery;
        return true;
    }

    private void ValidateClock(long atTick)
    {
        Require(atTick >= 0 && atTick <= MaxTick, "Invalid command tick.");
        Require(atTick >= Tick, "Command clock cannot move backward.");
    }

    private static bool IsLivingActor(string actorId, ActorIdentities ids, Func<string, bool> isDeparted) =>
        ids.Resolve(new(ActorId: actorId)) != null && !isDeparted(actorId);

    private static void RequireLivingActor(string actorId, string paramName, ActorIdentities ids, Func<string, bool> isDeparted)
    {
        ModuleCatalog.CheckId(actorId, paramName);
        Require(IsLivingActor(actorId, ids, isDeparted), $"Actor '{actorId}' is unknown or departed.");
    }

    private static CommandMemberSpec[] NormalizeMembers(
        string groupId,
        string leaderId,
        CommandMemberSpec[]? input,
        ActorIdentities ids,
        Func<string, bool> isDeparted)
    {
        var map = new Dictionary<string, CommandMemberSpec>(StringComparer.Ordinal);
        if (input != null)
        {
            foreach (var spec in input)
            {
                ArgumentNullException.ThrowIfNull(spec);
                RequireLivingActor(spec.ActorId, "memberActorId", ids, isDeparted);
                if (spec.RoleTag != null) ModuleCatalog.CheckId(spec.RoleTag, "roleTag");
                Require(!map.ContainsKey(spec.ActorId), "Duplicate member in command group.");
                map[spec.ActorId] = spec;
            }
        }
        if (!map.ContainsKey(leaderId))
            map[leaderId] = new(leaderId);
        MemberLimit.Require(map.Count - 1, groupId);
        return map.Values.OrderBy(m => m.ActorId, StringComparer.Ordinal).ToArray();
    }

    private static string[] NormalizeSuccessors(
        string? leaderId,
        string[]? input,
        ActorIdentities ids,
        Func<string, bool> isDeparted)
    {
        if (input == null || input.Length == 0) return [];
        Require(input.Length <= MaxSuccessors, "Command group successor limit exceeded.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>(input.Length);
        foreach (string s in input)
        {
            RequireLivingActor(s, "successorId", ids, isDeparted);
            Require(s != leaderId, "Active leader cannot be listed in its own successor chain.");
            Require(seen.Add(s), "Duplicate successor in command group.");
            list.Add(s);
        }
        return [.. list];
    }

    private static string[] NormalizeScopes(string[] scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        Require(scopes.Length > 0 && scopes.Length <= AllowedScopes.Count, "Supply valid delegation scopes.");
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string s in scopes)
        {
            Require(AllowedScopes.Contains(s), $"Unknown command scope '{s}'.");
            Require(set.Add(s), "Duplicate scope in command delegation.");
        }
        return [.. set];
    }

    private static DirectiveTrigger[] NormalizeTriggers(DirectiveTrigger[]? triggers)
    {
        if (triggers == null || triggers.Length == 0) return [];
        Require(triggers.Length <= MaxTriggersPerDirective, "Directive trigger limit exceeded.");
        var list = new List<DirectiveTrigger>(triggers.Length);
        foreach (var t in triggers)
        {
            ArgumentNullException.ThrowIfNull(t);
            Require(AllowedMetrics.Contains(t.Metric), $"Unknown directive metric '{t.Metric}'.");
            Require(AllowedActions.Contains(t.Action), $"Unknown directive action '{t.Action}'.");
            Require(t.Priority is >= 1 and <= 1000, "Trigger priority must be in 1..1000.");
            if (t.FallbackSiteId != null) ModuleCatalog.CheckId(t.FallbackSiteId, "fallbackSiteId");
            switch (t.Metric)
            {
                case "needBelow":
                    ModuleCatalog.CheckId(t.TargetKey, "targetKey");
                    Require(t.Threshold is >= 0 and <= 100, "needBelow threshold must be in 0..100.");
                    break;
                case "affectAbove":
                    Require(t.TargetKey != null && AllowedAffectKeys.Contains(t.TargetKey),
                        "affectAbove targetKey must be 'stress', 'grief', or 'resentment'.");
                    Require(t.Threshold is >= 0 and <= 100, "affectAbove threshold must be in 0..100.");
                    break;
                case "moraleBelow":
                    Require(t.TargetKey == null, "moraleBelow must omit targetKey.");
                    Require(t.Threshold is >= 0 and <= 100, "moraleBelow threshold must be in 0..100.");
                    break;
                case "hazardAbove":
                    if (t.TargetKey != null) ModuleCatalog.CheckId(t.TargetKey, "targetKey");
                    Require(t.Threshold is >= 0 and <= 100, "hazardAbove threshold must be in 0..100.");
                    break;
                case "linkLost":
                case "leaderLost":
                    Require(t.TargetKey == null, $"{t.Metric} must omit targetKey.");
                    Require(t.Threshold == 0, $"{t.Metric} threshold must be 0.");
                    break;
            }
            list.Add(t);
        }
        return [.. list];
    }

    private List<CommandGroupView> ChainRootToLeaf(string groupId)
    {
        var list = new List<CommandGroupView>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        string? cur = groupId;
        while (cur != null)
        {
            if (!visited.Add(cur) || !groups.TryGetValue(cur, out var g))
                throw new ArgumentException("Broken command hierarchy.");
            list.Add(g);
            cur = g.ParentGroupId;
        }
        list.Reverse();
        return list;
    }

    private static bool DelegationCoversScope(CommandDelegationView d, string scope) =>
        d.Scopes.Contains("*", StringComparer.Ordinal) ||
        d.Scopes.Contains(scope, StringComparer.Ordinal);

    private bool IsActiveLeaderInChain(string actorId, string targetGroupId)
    {
        var chain = ChainRootToLeaf(targetGroupId);
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var g = chain[i];
            if (g.Status == "active" && g.LeaderId == actorId)
                return true;
        }
        return false;
    }

    private bool IsDelegationLive(
        CommandDelegationView d,
        long atTick,
        ActorIdentities ids,
        Func<string, bool> isDeparted,
        HashSet<string>? visited = null)
    {
        if (!d.Active || (d.ValidFrom != null && atTick < d.ValidFrom) || (d.Until != null && atTick >= d.Until))
            return false;
        if (!IsLivingActor(d.GranteeId, ids, isDeparted))
            return false;
        if (!groups.TryGetValue(d.GroupId, out var dg) || dg.Status == "dissolved")
            return false;
        if (d.ParentDelegationId == null)
            return true;
        visited ??= new(StringComparer.Ordinal);
        if (!visited.Add(d.DelegationId)) return false;
        if (!delegations.TryGetValue(d.ParentDelegationId, out var parent))
            return false;
        if (parent.GranteeId != d.GrantorId ||
            !parent.CanSubdelegate ||
            !DelegationCoversScope(parent, "delegate") ||
            !d.Scopes.All(s => DelegationCoversScope(parent, s)))
            return false;
        if (parent.GroupId != d.GroupId &&
            !ChainRootToLeaf(d.GroupId).Any(g => g.GroupId == parent.GroupId))
            return false;
        return IsDelegationLive(parent, atTick, ids, isDeparted, visited);
    }

    private (bool Authorized, string? AuthorityGroupId) ResolveAuthority(
        string actorId,
        string targetGroupId,
        string scope,
        long atTick,
        ActorIdentities ids,
        Func<string, bool> isDeparted)
    {
        if (!IsLivingActor(actorId, ids, isDeparted)) return (false, null);
        var chain = ChainRootToLeaf(targetGroupId);
        // Closest active leader along root..target (search leaf->root)
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var g = chain[i];
            if (g.Status == "active" && g.LeaderId == actorId)
                return (true, g.GroupId);
        }
        // Else closest live delegation covering requested scope (leaf->root, DelegationId ordinal)
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var g = chain[i];
            if (g.Status == "dissolved") continue;
            var match = delegations.Values
                .Where(d => d.GroupId == g.GroupId && d.GranteeId == actorId &&
                    (scope != "delegate" || d.CanSubdelegate) &&
                    DelegationCoversScope(d, scope) && IsDelegationLive(d, atTick, ids, isDeparted))
                .OrderBy(d => d.DelegationId, StringComparer.Ordinal)
                .FirstOrDefault();
            if (match != null)
                return (true, g.GroupId);
        }
        return (false, null);
    }

    private bool DelegationChainContains(string startId, string targetId)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? cur = startId;
        while (cur != null && seen.Add(cur))
        {
            if (cur == targetId) return true;
            if (!delegations.TryGetValue(cur, out var d)) break;
            cur = d.ParentDelegationId;
        }
        return false;
    }

    private CommandDelegationView? FindSubdelegationParent(
        string grantorId,
        string targetGroupId,
        long atTick,
        string[] requestedScopes,
        long effFrom,
        long? reqUntil,
        string? excludeDelegationId,
        ActorIdentities ids,
        Func<string, bool> isDeparted)
    {
        var chain = ChainRootToLeaf(targetGroupId);
        var candidates = new List<CommandDelegationView>();
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            string gid = chain[i].GroupId;
            if (groups[gid].Status == "dissolved") continue;
            candidates.AddRange(delegations.Values
                .Where(d => d.GroupId == gid && d.GranteeId == grantorId && d.CanSubdelegate &&
                    DelegationCoversScope(d, "delegate") &&
                    (excludeDelegationId == null || !DelegationChainContains(d.DelegationId, excludeDelegationId)) &&
                    IsDelegationLive(d, atTick, ids, isDeparted))
                .OrderBy(d => d.DelegationId, StringComparer.Ordinal));
        }
        if (candidates.Count == 0) return null;
        foreach (var cand in candidates)
        {
            if (!requestedScopes.All(s => DelegationCoversScope(cand, s))) continue;
            if (cand.ValidFrom is long pf && effFrom < pf) continue;
            if (cand.Until is long pu && (reqUntil == null || reqUntil.Value > pu)) continue;
            return cand;
        }
        return candidates[0];
    }

    private bool CanRevokeDelegation(
        string actorId,
        CommandDelegationView existing,
        long atTick,
        ActorIdentities ids,
        Func<string, bool> isDeparted)
    {
        if (IsActiveLeaderInChain(actorId, existing.GroupId))
            return true;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        string? cur = existing.ParentDelegationId;
        while (cur != null && visited.Add(cur))
        {
            if (!delegations.TryGetValue(cur, out var anc)) break;
            if (anc.GranteeId == actorId && anc.CanSubdelegate &&
                DelegationCoversScope(anc, "delegate") &&
                IsDelegationLive(anc, atTick, ids, isDeparted))
                return true;
            cur = anc.ParentDelegationId;
        }
        var (canDel, _) = ResolveAuthority(actorId, existing.GroupId, "delegate", atTick, ids, isDeparted);
        return canDel;
    }

    private (bool Connected, int ExtraLatency) EvaluatePropagationPath(string? issuerGroupId, string targetGroupId)
    {
        var chain = ChainRootToLeaf(targetGroupId);
        int startIndex = 0;
        if (issuerGroupId == targetGroupId)
        {
            // Local self-command (no parent traversal) is immediate unless root external link is used:
            // if IssuerId is a child-group leader issuing to its own group, startIndex = chain.Count (0 links crossed)
            startIndex = chain.Count;
        }
        else if (issuerGroupId != null)
        {
            int idx = chain.FindIndex(g => g.GroupId == issuerGroupId);
            startIndex = idx >= 0 ? idx + 1 : 0;
        }

        bool connected = true;
        int extra = 0;
        for (int i = startIndex; i < chain.Count; i++)
        {
            var node = chain[i];
            if (node.LinkStatus == "cutOff")
                connected = false;
            else if (node.LinkStatus == "degraded")
                extra = (int)Math.Min(MaxCost, (long)extra + node.ExtraLatencyTicks);
        }
        return (connected, extra);
    }

    private int MaxSubtreeRelativeDepth(string groupId)
    {
        int max = 0;
        foreach (var child in groups.Values)
        {
            if (child.ParentGroupId == groupId)
                max = Math.Max(max, 1 + MaxSubtreeRelativeDepth(child.GroupId));
        }
        return max;
    }

    private void UpdateSubtreeDepths(string rootId)
    {
        foreach (var child in groups.Values.Where(g => g.ParentGroupId == rootId).ToArray())
        {
            int depth = groups[rootId].Depth + 1;
            groups[child.GroupId] = child with { Depth = depth };
            UpdateSubtreeDepths(child.GroupId);
        }
    }

    private List<string> SubtreeGroupIds(string rootGroupId)
    {
        var result = new List<string> { rootGroupId };
        for (int i = 0; i < result.Count; i++)
        {
            string cur = result[i];
            foreach (var child in groups.Values)
            {
                if (child.ParentGroupId == cur && child.Status != "dissolved")
                    result.Add(child.GroupId);
            }
        }
        return result;
    }

    internal bool DefineGroup(CommandGroupRequest request, ActorIdentities ids, Func<string, bool> isDeparted)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.EventId, "eventId");
        ModuleCatalog.CheckId(request.GroupId, "groupId");
        ModuleCatalog.CheckId(request.LeaderId, "leaderId");
        if (request.ParentGroupId != null) ModuleCatalog.CheckId(request.ParentGroupId, "parentGroupId");
        if (request.AffiliationId != null) ModuleCatalog.CheckId(request.AffiliationId, "affiliationId");
        if (request.IssuerId != null) ModuleCatalog.CheckId(request.IssuerId, "issuerId");
        if (request.SiteId != null) ModuleCatalog.CheckId(request.SiteId, "siteId");

        string hash = RequestHash(new
        {
            request.Tick,
            request.GroupId,
            request.LeaderId,
            request.ParentGroupId,
            request.AffiliationId,
            Members = request.Members ?? [],
            Successors = request.SuccessorIds ?? [],
            request.IssuerId,
            request.SiteId
        });
        if (CheckReplay(request.EventId, "defineGroup", hash, out _)) return false;

        ValidateClock(request.Tick);
        EnsureEventCapacity(request.Tick);
        Require(!groups.ContainsKey(request.GroupId), "Command group already exists.");
        var droppedGroup = groups.Count < MaxGroups ? null
            : Oldest(groups.Values, g => (g.UpdatedTick, g.GroupId), g => g.Status == "dissolved", request.Tick);
        if (droppedGroup == null) GroupLimit.Require(groups.Count);
        RequireLivingActor(request.LeaderId, "leaderId", ids, isDeparted);
        string issuer = request.IssuerId ?? request.LeaderId;
        RequireLivingActor(issuer, "issuerId", ids, isDeparted);

        int depth = 0;
        string? affiliation = request.AffiliationId;
        if (request.ParentGroupId != null)
        {
            Require(groups.TryGetValue(request.ParentGroupId, out var parent) && parent.Status == "active",
                "Parent command group must exist and be active.");
            depth = parent.Depth + 1;
            Require(depth < MaxHierarchyDepth, "Command hierarchy depth limit exceeded.");
            var parentChain = ChainRootToLeaf(request.ParentGroupId);
            string? ancAff = parentChain.Select(p => p.AffiliationId).FirstOrDefault(a => a != null);
            if (ancAff != null)
            {
                affiliation ??= ancAff;
                Require(affiliation == ancAff, "Child command group affiliation must match parent.");
            }
            var (ok, _) = ResolveAuthority(issuer, request.ParentGroupId, "structure", request.Tick, ids, isDeparted);
            Require(ok, "Issuer lacks 'structure' authority on parent command group.");
        }

        var members = NormalizeMembers(request.GroupId, request.LeaderId, request.Members, ids, isDeparted);
        var successors = NormalizeSuccessors(request.LeaderId, request.SuccessorIds, ids, isDeparted);

        if (droppedGroup != null) DropGroup(droppedGroup.GroupId);
        groups[request.GroupId] = new(
            request.GroupId,
            "active",
            depth,
            "connected",
            0,
            request.Tick,
            request.Tick,
            1,
            members,
            successors,
            request.ParentGroupId,
            request.LeaderId,
            affiliation,
            request.SiteId);
        RecordEvent(request.EventId, request.Tick, "defineGroup", hash);
        return true;
    }

    // Picks what a full list drops from saved fields only, so a reopened save drops the same entry.
    private static T? Oldest<T>(IEnumerable<T> list, Func<T, (long Tick, string Id)> age, Func<T, bool> ended, long tick)
        where T : class
    {
        T? oldest = null;
        // Starting at this tick keeps everything that ended in it.
        (long Tick, string Id) best = (tick, "");
        foreach (var entry in list)
        {
            var a = age(entry);
            if ((a.Tick < best.Tick || (a.Tick == best.Tick && string.CompareOrdinal(a.Id, best.Id) < 0)) && ended(entry))
                (oldest, best) = (entry, a);
        }
        return oldest;
    }

    // A saved record must find its group, parent group and parent delegation, so everything under a dropped group goes with it.
    private void DropGroup(string groupId)
    {
        var gone = new HashSet<string>(StringComparer.Ordinal) { groupId };
        while (groups.Values.Where(g => g.ParentGroupId != null && gone.Contains(g.ParentGroupId)).Count(g => gone.Add(g.GroupId)) > 0) { }
        foreach (string id in gone) groups.Remove(id);

        // A moved group can still hold a delegation granted under one of these. It lost its power when they ended.
        var lost = delegations.Values.Where(d => gone.Contains(d.GroupId)).Select(d => d.DelegationId).ToHashSet(StringComparer.Ordinal);
        while (delegations.Values.Where(d => d.ParentDelegationId != null && lost.Contains(d.ParentDelegationId)).Count(d => lost.Add(d.DelegationId)) > 0) { }
        foreach (string id in lost) delegations.Remove(id);

        foreach (var d in directives.Values.Where(d => gone.Contains(d.GroupId)).ToArray()) directives.Remove(d.DirectiveId);
        var lostOrders = orders.Values.Where(o => gone.Contains(o.GroupId)).ToArray();
        foreach (var o in lostOrders) orders.Remove(o.OrderId);
        if (lostOrders.Length > 0)
            settledOrders.Reset(orders.Values.Where(o => o.ResolvedTick != null).Select(o => (o.OrderId, o.ResolvedTick!.Value)));
        // Another group may take over a dropped ID. It did not issue these orders.
        foreach (var o in orders.Values.Where(o => o.ResolvedTick == null && o.IssuerGroupId != null && gone.Contains(o.IssuerGroupId)).ToArray())
            orders[o.OrderId] = o with { IssuerGroupId = null };
        successions.RemoveAll(s => gone.Contains(s.GroupId));
    }

    private CommandDelegationView? OldestEndedDelegation(long tick)
    {
        var parents = ParentDelegations();
        // The save has no tick for a revocation, so age counts from the grant.
        return Oldest(delegations.Values, d => (d.IssuedTick, d.DelegationId), d => DelegationCanGo(d, parents, tick), tick);
    }

    private HashSet<string?> ParentDelegations() => delegations.Values.Select(d => d.ParentDelegationId).ToHashSet(StringComparer.Ordinal);

    // Revoked, expired, or granted under one that is. One that others were granted under has to wait for them.
    private bool DelegationCanGo(CommandDelegationView d, HashSet<string?> parents, long tick)
    {
        if (parents.Contains(d.DelegationId)) return false;
        while (d.Active && !(d.Until < tick))
        {
            if (d.ParentDelegationId == null) return false;
            d = delegations[d.ParentDelegationId];
        }
        return true;
    }

    internal CommandSuccessionView? ManageGroup(
        CommandGroupManageRequest request,
        ActorIdentities ids,
        Func<string, bool> isDeparted,
        out bool applied)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.EventId, "eventId");
        ModuleCatalog.CheckId(request.GroupId, "groupId");
        ModuleCatalog.CheckId(request.Kind, "kind");
        ModuleCatalog.CheckId(request.IssuerId, "issuerId");
        if (request.TargetActorId != null) ModuleCatalog.CheckId(request.TargetActorId, "targetActorId");
        if (request.RoleTag != null) ModuleCatalog.CheckId(request.RoleTag, "roleTag");
        if (request.NewParentGroupId != null) ModuleCatalog.CheckId(request.NewParentGroupId, "newParentGroupId");
        if (request.SiteId != null) ModuleCatalog.CheckId(request.SiteId, "siteId");
        if (request.Reason != null) ModuleCatalog.CheckId(request.Reason, "reason");

        string hash = RequestHash(new
        {
            request.Tick,
            request.GroupId,
            request.Kind,
            request.IssuerId,
            request.TargetActorId,
            request.RoleTag,
            request.NewParentGroupId,
            Successors = request.SuccessorIds ?? [],
            request.SiteId,
            request.Reason
        });
        if (CheckReplay(request.EventId, "manageGroup", hash, out _))
        {
            applied = false;
            return null;
        }

        ValidateClock(request.Tick);
        EnsureEventCapacity(request.Tick);
        Require(groups.TryGetValue(request.GroupId, out var g) && g.Status != "dissolved",
            "Target command group does not exist or is dissolved.");
        RequireLivingActor(request.IssuerId, "issuerId", ids, isDeparted);

        CommandSuccessionView? succEvent = null;
        switch (request.Kind)
        {
            case "addMember":
            {
                Require(g.Status == "active", "Cannot add members to a fragmented group; appoint a leader first.");
                var (ok, _) = ResolveAuthority(request.IssuerId, g.GroupId, "roster", request.Tick, ids, isDeparted);
                Require(ok, "Issuer lacks 'roster' authority.");
                Require(request.TargetActorId != null, "TargetActorId required for addMember.");
                RequireLivingActor(request.TargetActorId!, "targetActorId", ids, isDeparted);
                var list = g.Members.Where(m => m.ActorId != request.TargetActorId)
                    .Append(new CommandMemberSpec(request.TargetActorId!, request.RoleTag))
                    .OrderBy(m => m.ActorId, StringComparer.Ordinal)
                    .ToArray();
                MemberLimit.Require(list.Length - 1, g.GroupId);
                groups[g.GroupId] = g with { Members = list, UpdatedTick = request.Tick };
                break;
            }
            case "removeMember":
            {
                var (ok, _) = ResolveAuthority(request.IssuerId, g.GroupId, "roster", request.Tick, ids, isDeparted);
                Require(ok, "Issuer lacks 'roster' authority.");
                Require(request.TargetActorId != null, "TargetActorId required for removeMember.");
                Require(request.TargetActorId != g.LeaderId, "Cannot remove active leader via removeMember; appoint or vacate leader first.");
                Require(g.Members.Any(m => m.ActorId == request.TargetActorId), "Target actor is not a member.");
                var nextMembers = g.Members.Where(m => m.ActorId != request.TargetActorId).ToArray();
                var nextSucc = g.SuccessorIds.Where(s => s != request.TargetActorId).ToArray();
                groups[g.GroupId] = g with { Members = nextMembers, SuccessorIds = nextSucc, UpdatedTick = request.Tick };
                break;
            }
            case "setSuccessors":
            {
                var (ok, _) = ResolveAuthority(request.IssuerId, g.GroupId, "roster", request.Tick, ids, isDeparted);
                Require(ok, "Issuer lacks 'roster' authority.");
                var nextSucc = NormalizeSuccessors(g.LeaderId, request.SuccessorIds, ids, isDeparted);
                groups[g.GroupId] = g with { SuccessorIds = nextSucc, UpdatedTick = request.Tick };
                break;
            }
            case "appointLeader":
            {
                string reqScope = g.Status == "fragmented" ? "structure" : "roster";
                var (ok, _) = ResolveAuthority(request.IssuerId, g.GroupId, reqScope, request.Tick, ids, isDeparted);
                if (!ok && reqScope == "roster")
                    (ok, _) = ResolveAuthority(request.IssuerId, g.GroupId, "structure", request.Tick, ids, isDeparted);
                Require(ok, "Issuer lacks authority to appoint leader.");
                Require(request.TargetActorId != null, "TargetActorId required for appointLeader.");
                RequireLivingActor(request.TargetActorId!, "targetActorId", ids, isDeparted);
                var nextMembers = g.Members.Any(m => m.ActorId == request.TargetActorId)
                    ? g.Members
                    : g.Members.Append(new CommandMemberSpec(request.TargetActorId!, request.RoleTag))
                        .OrderBy(m => m.ActorId, StringComparer.Ordinal).ToArray();
                MemberLimit.Require(nextMembers.Length - 1, g.GroupId);
                var nextSucc = g.SuccessorIds.Where(s => s != request.TargetActorId).ToArray();
                long nextRev = g.LeaderRevision + 1;
                string? prevLeader = g.LeaderId;
                groups[g.GroupId] = g with
                {
                    Status = "active",
                    LeaderId = request.TargetActorId,
                    LeaderRevision = nextRev,
                    Members = nextMembers,
                    SuccessorIds = nextSucc,
                    UpdatedTick = request.Tick
                };
                if (prevLeader != request.TargetActorId)
                {
                    succEvent = new(request.Tick, g.GroupId, "appoint", nextRev, false, prevLeader, request.TargetActorId);
                    AddSuccession(succEvent);
                }
                break;
            }
            case "vacateLeader":
            {
                Require(g.Status == "active" && g.LeaderId != null, "Group has no active leader to vacate.");
                var (ok, _) = ResolveAuthority(request.IssuerId, g.GroupId, "structure", request.Tick, ids, isDeparted);
                if (!ok && request.IssuerId == g.LeaderId) ok = true;
                Require(ok, "Issuer lacks authority to vacate leader.");
                succEvent = TransitionGroupLeadership(g, request.Tick, "vacate", ids, isDeparted);
                break;
            }
            case "reparent":
            {
                var (okOld, _) = ResolveAuthority(request.IssuerId, g.GroupId, "structure", request.Tick, ids, isDeparted);
                Require(okOld, "Issuer lacks 'structure' authority on target group.");
                int newDepth = 0;
                string? ancAff = null;
                var subtree = SubtreeGroupIds(g.GroupId);
                if (request.NewParentGroupId != null)
                {
                    Require(request.NewParentGroupId != g.GroupId, "Cannot reparent a group to itself.");
                    Require(groups.TryGetValue(request.NewParentGroupId, out var newParent) && newParent.Status == "active",
                        "New parent command group must exist and be active.");
                    var parentChain = ChainRootToLeaf(newParent.GroupId);
                    Require(!parentChain.Any(p => p.GroupId == g.GroupId), "Command hierarchy cycle detected on reparent.");
                    ancAff = parentChain.Select(p => p.AffiliationId).FirstOrDefault(a => a != null);
                    if (ancAff != null)
                    {
                        foreach (string sid in subtree)
                        {
                            var sub = groups[sid];
                            Require(sub.AffiliationId == null || sub.AffiliationId == ancAff,
                                "Cannot reparent across different affiliations.");
                        }
                    }
                    var (okNew, _) = ResolveAuthority(request.IssuerId, request.NewParentGroupId, "structure", request.Tick, ids, isDeparted);
                    Require(okNew, "Issuer lacks 'structure' authority on new parent group.");
                    newDepth = newParent.Depth + 1;
                }
                int subtreeH = MaxSubtreeRelativeDepth(g.GroupId);
                Require(newDepth + subtreeH < MaxHierarchyDepth, "Reparent would exceed maximum hierarchy depth.");
                groups[g.GroupId] = g with
                {
                    ParentGroupId = request.NewParentGroupId,
                    Depth = newDepth,
                    AffiliationId = g.AffiliationId ?? ancAff,
                    UpdatedTick = request.Tick
                };
                if (ancAff != null)
                {
                    foreach (string sid in subtree)
                    {
                        if (sid == g.GroupId) continue;
                        var sub = groups[sid];
                        if (sub.AffiliationId == null)
                            groups[sid] = sub with { AffiliationId = ancAff, UpdatedTick = request.Tick };
                    }
                }
                UpdateSubtreeDepths(g.GroupId);
                break;
            }
            case "dissolve":
            {
                var (ok, _) = ResolveAuthority(request.IssuerId, g.GroupId, "structure", request.Tick, ids, isDeparted);
                Require(ok, "Issuer lacks 'structure' authority to dissolve group.");
                Require(!groups.Values.Any(c => c.ParentGroupId == g.GroupId && c.Status != "dissolved"),
                    "Dissolve or reparent active child groups first.");
                groups[g.GroupId] = g with { Status = "dissolved", UpdatedTick = request.Tick };
                foreach (var delKey in delegations.Keys.ToArray())
                {
                    var d = delegations[delKey];
                    if (d.GroupId == g.GroupId && d.Active)
                        delegations[delKey] = d with { Active = false, Reason = request.Reason ?? "groupDissolved" };
                }
                foreach (var dirKey in directives.Keys.ToArray())
                {
                    var dir = directives[dirKey];
                    if (dir.GroupId == g.GroupId && dir.Active)
                        directives[dirKey] = dir with { Active = false, UpdatedTick = request.Tick };
                }
                foreach (var ordKey in orders.Keys.ToArray())
                {
                    var o = orders[ordKey];
                    if (o.GroupId == g.GroupId && o.Status is "inTransit" or "delayed" or "delivered" or "active")
                    {
                        string nextSt = o.Status is "inTransit" or "delayed" ? "undelivered" : "aborted";
                        SettleOrder(o, nextSt, request.Tick, request.Reason ?? "groupDissolved");
                    }
                }
                break;
            }
            case "updateSite":
            {
                var (ok, _) = ResolveAuthority(request.IssuerId, g.GroupId, "roster", request.Tick, ids, isDeparted);
                if (!ok) (ok, _) = ResolveAuthority(request.IssuerId, g.GroupId, "structure", request.Tick, ids, isDeparted);
                Require(ok, "Issuer lacks authority to update group site.");
                groups[g.GroupId] = g with { SiteId = request.SiteId, UpdatedTick = request.Tick };
                break;
            }
            default:
                throw new ArgumentException($"Unknown command group manage kind '{request.Kind}'.");
        }

        RecordEvent(request.EventId, request.Tick, "manageGroup", hash);
        applied = true;
        return succEvent;
    }

    internal bool SetDelegation(CommandDelegationRequest request, ActorIdentities ids, Func<string, bool> isDeparted)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.EventId, "eventId");
        ModuleCatalog.CheckId(request.DelegationId, "delegationId");
        ModuleCatalog.CheckId(request.GroupId, "groupId");
        ModuleCatalog.CheckId(request.GrantorId, "grantorId");
        ModuleCatalog.CheckId(request.GranteeId, "granteeId");
        if (request.Reason != null) ModuleCatalog.CheckId(request.Reason, "reason");
        var normScopes = NormalizeScopes(request.Scopes);

        string hash = RequestHash(new
        {
            request.Tick,
            request.DelegationId,
            request.GroupId,
            request.GrantorId,
            request.GranteeId,
            request.Revision,
            Scopes = normScopes,
            request.ValidFrom,
            request.Until,
            request.CanSubdelegate,
            request.Active,
            request.Reason
        });
        if (CheckReplay(request.EventId, "setDelegation", hash, out _)) return false;

        ValidateClock(request.Tick);
        EnsureEventCapacity(request.Tick);
        Require(request.GrantorId != request.GranteeId, "Grantor and grantee must be distinct actors.");
        Require(request.Revision >= 1, "Delegation revision must start at 1.");
        Require(groups.TryGetValue(request.GroupId, out var g) && g.Status != "dissolved",
            "Target command group does not exist or is dissolved.");

        CommandDelegationView? droppedDelegation = null;
        delegations.TryGetValue(request.DelegationId, out var existing);
        if (existing != null)
        {
            Require(request.Revision == existing.Revision + 1, "Expected next delegation revision.");
            Require(existing.GroupId == request.GroupId && existing.GranteeId == request.GranteeId,
                "Delegation revision cannot change groupId or granteeId.");
        }
        else
        {
            Require(request.Revision == 1, "New command delegation must start at revision 1.");
            if (delegations.Count >= MaxDelegations) droppedDelegation = OldestEndedDelegation(request.Tick);
            if (droppedDelegation == null) DelegationLimit.Require(delegations.Count);
        }

        RequireLivingActor(request.GrantorId, "grantorId", ids, isDeparted);

        if (!request.Active)
        {
            Require(existing != null && existing.Active, "Cannot revoke unknown or already revoked delegation.");
            Require(CanRevokeDelegation(request.GrantorId, existing, request.Tick, ids, isDeparted),
                "Actor lacks authority to revoke command delegation.");
            delegations[request.DelegationId] = existing with
            {
                Revision = request.Revision,
                Active = false,
                Reason = request.Reason
            };
            RecordEvent(request.EventId, request.Tick, "setDelegation", hash);
            return true;
        }

        if (existing != null)
            Require(existing.Active, "Cannot reactivate a revoked command delegation.");
        RequireLivingActor(request.GranteeId, "granteeId", ids, isDeparted);
        long effFrom = request.ValidFrom ?? request.Tick;
        Require(effFrom >= 0 && effFrom <= MaxTick, "Invalid delegation validFrom tick.");
        if (request.Until is long u)
            Require(u > effFrom && u > request.Tick && u <= MaxTick, "Delegation until must exceed validFrom and current tick.");

        bool isLeader = IsActiveLeaderInChain(request.GrantorId, request.GroupId);
        CommandDelegationView? parentDel = null;
        if (!isLeader)
        {
            parentDel = FindSubdelegationParent(
                request.GrantorId, request.GroupId, request.Tick, normScopes, effFrom, request.Until,
                existing?.DelegationId, ids, isDeparted);
            Require(parentDel != null, "Grantor lacks authority or sub-delegation rights on command group.");
            foreach (string s in normScopes)
            {
                Require(parentDel.Scopes.Contains("*", StringComparer.Ordinal) ||
                    parentDel.Scopes.Contains(s, StringComparer.Ordinal),
                    $"Sub-delegation cannot widen scope beyond parent grant ('{s}').");
            }
            if (parentDel.ValidFrom is long pf)
                Require(effFrom >= pf, "Sub-delegation validFrom cannot precede parent grant.");
            if (parentDel.Until is long pu)
            {
                Require(request.Until != null && request.Until <= pu,
                    "Sub-delegation until cannot extend beyond parent grant expiry.");
            }
        }

        if (droppedDelegation != null) delegations.Remove(droppedDelegation.DelegationId);
        delegations[request.DelegationId] = new(
            request.DelegationId,
            request.GroupId,
            request.GrantorId,
            request.GranteeId,
            request.Revision,
            normScopes,
            request.CanSubdelegate,
            true,
            request.Tick,
            parentDel?.DelegationId,
            effFrom,
            request.Until,
            request.Reason);
        RecordEvent(request.EventId, request.Tick, "setDelegation", hash);
        return true;
    }

    internal bool SetDirective(StandingDirectiveRequest request, ActorIdentities ids, Func<string, bool> isDeparted)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.EventId, "eventId");
        ModuleCatalog.CheckId(request.DirectiveId, "directiveId");
        ModuleCatalog.CheckId(request.GroupId, "groupId");
        ModuleCatalog.CheckId(request.IssuerId, "issuerId");
        if (request.TargetSiteId != null) ModuleCatalog.CheckId(request.TargetSiteId, "targetSiteId");
        if (request.FallbackSiteId != null) ModuleCatalog.CheckId(request.FallbackSiteId, "fallbackSiteId");
        if (request.Notes != null && request.Notes.Length > 512)
            throw new ArgumentException("Standing directive notes exceed 512 characters.", nameof(request));
        var normTriggers = NormalizeTriggers(request.Triggers);

        string hash = RequestHash(new
        {
            request.Tick,
            request.DirectiveId,
            request.GroupId,
            request.IssuerId,
            request.Revision,
            request.Posture,
            request.Priority,
            request.OverrideParent,
            request.Active,
            request.TargetSiteId,
            request.FallbackSiteId,
            Triggers = normTriggers,
            request.Notes
        });
        if (CheckReplay(request.EventId, "setDirective", hash, out _)) return false;

        ValidateClock(request.Tick);
        EnsureEventCapacity(request.Tick);
        Require(AllowedPostures.Contains(request.Posture), $"Unknown posture '{request.Posture}'.");
        Require(request.Priority is >= 1 and <= 1000, "Directive priority must be in 1..1000.");
        Require(request.Revision >= 1, "Directive revision must start at 1.");
        Require(groups.TryGetValue(request.GroupId, out var g) && g.Status != "dissolved",
            "Target command group does not exist or is dissolved.");
        var (authOk, _) = ResolveAuthority(request.IssuerId, request.GroupId, "directives", request.Tick, ids, isDeparted);
        Require(authOk, "Issuer lacks 'directives' authority.");

        CommandDirectiveView? droppedDirective = null;
        directives.TryGetValue(request.DirectiveId, out var existing);
        if (existing != null)
        {
            Require(existing.GroupId == request.GroupId, "Directive revision cannot change groupId.");
            Require(request.Revision == existing.Revision + 1, "Expected next directive revision.");
        }
        else
        {
            Require(request.Revision == 1, "New standing directive must start at revision 1.");
            if (directives.Count >= MaxDirectives)
                droppedDirective = Oldest(directives.Values, d => (d.UpdatedTick, d.DirectiveId), d => !d.Active, request.Tick);
            if (droppedDirective == null) DirectiveLimit.Require(directives.Count);
        }

        if (droppedDirective != null) directives.Remove(droppedDirective.DirectiveId);
        directives[request.DirectiveId] = new(
            request.DirectiveId,
            request.GroupId,
            request.IssuerId,
            request.Revision,
            request.Posture,
            request.Priority,
            request.OverrideParent,
            request.Active,
            request.Tick,
            normTriggers,
            request.TargetSiteId,
            request.FallbackSiteId,
            request.Notes);
        RecordEvent(request.EventId, request.Tick, "setDirective", hash);
        return true;
    }

    internal CommandOrderView IssueOrder(
        CommandOrderRequest request,
        ActorIdentities ids,
        Func<string, bool> isDeparted,
        Func<string, (bool Found, bool Open, int LatencyTicks)>? lookupRoute,
        out bool applied)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.EventId, "eventId");
        ModuleCatalog.CheckId(request.OrderId, "orderId");
        ModuleCatalog.CheckId(request.GroupId, "groupId");
        ModuleCatalog.CheckId(request.IssuerId, "issuerId");
        ModuleCatalog.CheckId(request.Kind, "kind");
        if (request.TargetSiteId != null) ModuleCatalog.CheckId(request.TargetSiteId, "targetSiteId");
        if (request.TargetId != null) ModuleCatalog.CheckId(request.TargetId, "targetId");
        if (request.NetworkRouteId != null) ModuleCatalog.CheckId(request.NetworkRouteId, "networkRouteId");
        if (request.PayloadTag != null) ModuleCatalog.CheckId(request.PayloadTag, "payloadTag");

        string hash = RequestHash(request);
        if (CheckReplay(request.EventId, "issueOrder", hash, out _))
        {
            applied = false;
            // A full list may have dropped this order since, and its ID may even belong to a newer one.
            Require(orders.TryGetValue(request.OrderId, out var issued) && issued.IssuedTick == request.Tick,
                "Command order was dropped from full history.");
            return issued;
        }

        ValidateClock(request.Tick);
        EnsureEventCapacity(request.Tick);
        Require(!orders.ContainsKey(request.OrderId), "Command order ID already exists.");
        bool full = orders.Count >= MaxOrders;
        // Only orders settled before this tick count, so a newer order that reuses an ID never shares its issue tick.
        if (full && !settledOrders.AnyBefore(request.Tick)) CommandOrderLimit.Require(orders.Count);
        Require(request.Priority is >= 1 and <= 1000, "Order priority must be in 1..1000.");
        if (request.LatencyTicks is int lt)
            Require(lt is >= 0 and <= MaxCost, "Order latencyTicks out of range.");
        if (request.ExpiresAt is long exp)
            Require(exp > request.Tick && exp <= MaxTick, "Order expiresAt must exceed issue tick.");

        Require(groups.TryGetValue(request.GroupId, out var g) && g.Status != "dissolved",
            "Target command group does not exist or is dissolved.");
        var (authOk, authGroupId) = ResolveAuthority(request.IssuerId, request.GroupId, "orders", request.Tick, ids, isDeparted);
        Require(authOk, "Issuer lacks 'orders' authority.");

        int routeLatency = 0;
        if (request.NetworkRouteId != null)
        {
            Require(lookupRoute != null, "Enable 'network' module to use networkRouteId.");
            var (found, open, rl) = lookupRoute!(request.NetworkRouteId);
            Require(found && open, "Referenced networkRouteId must exist and be open.");
            routeLatency = rl;
        }

        var (connected, pathExtra) = EvaluatePropagationPath(authGroupId, g.GroupId);
        int baseLatency = request.LatencyTicks ?? routeLatency;
        long totalLatency = Math.Min((long)MaxCost, (long)baseLatency + pathExtra);
        long deliverAt = Math.Min(MaxTick, request.Tick + totalLatency);

        string status;
        long? deliveredTick = null;
        if (!connected)
            status = "delayed";
        else if (totalLatency == 0)
        {
            status = request.RequireAck ? "delivered" : "active";
            deliveredTick = request.Tick;
        }
        else
            status = "inTransit";

        var view = new CommandOrderView(
            request.OrderId,
            request.GroupId,
            request.IssuerId,
            request.Kind,
            request.Priority,
            status,
            request.Tick,
            deliverAt,
            request.RequireAck,
            authGroupId,
            deliveredTick,
            request.ExpiresAt,
            null,
            request.TargetSiteId,
            request.TargetId,
            request.NetworkRouteId,
            request.PayloadTag);
        if (full) orders.Remove(settledOrders.TakeOldest());
        orders[request.OrderId] = view;
        RecordEvent(request.EventId, request.Tick, "issueOrder", hash);
        applied = true;
        return view;
    }

    // Listing each order as it settles keeps a running world and a reopened one dropping the same orders.
    private void SettleOrder(CommandOrderView order, string status, long tick, string? reason)
    {
        orders[order.OrderId] = order with { Status = status, ResolvedTick = tick, ResolutionReason = reason };
        settledOrders.Add(order.OrderId, tick);
    }

    private void AddSuccession(CommandSuccessionView change)
    {
        // Saves from before this limit can hold more.
        if (successions.Count >= MaxSuccessions) successions.RemoveRange(0, successions.Count - MaxSuccessions + 1);
        successions.Add(change);
    }

    private static CommandDeliveryResult CloneDelivery(CommandDeliveryResult src, bool applied) =>
        new(applied, src.Tick, [.. src.DeliveredOrderIds], [.. src.ExpiredOrderIds], [.. src.BlockedOrderIds]);

    internal CommandDeliveryResult DeliverOrders(CommandDeliveryRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.EventId, "eventId");
        if (request.GroupId != null) ModuleCatalog.CheckId(request.GroupId, "groupId");

        string hash = RequestHash(request);
        if (CheckReplay(request.EventId, "deliverOrders", hash, out var prevDelivery))
            return CloneDelivery(prevDelivery!, false);

        ValidateClock(request.Tick);
        EnsureEventCapacity(request.Tick);
        if (request.GroupId != null)
            Require(groups.ContainsKey(request.GroupId), "Unknown target groupId.");

        var delivered = new List<string>();
        var expired = new List<string>();
        var blocked = new List<string>();

        foreach (string orderId in orders.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var o = orders[orderId];
            if (request.GroupId != null && o.GroupId != request.GroupId) continue;
            if (o.Status is not ("inTransit" or "delayed" or "delivered" or "active")) continue;

            if (o.ExpiresAt is long exp && request.Tick >= exp)
            {
                string nextSt = o.Status is "inTransit" or "delayed" ? "undelivered" : "expired";
                SettleOrder(o, nextSt, request.Tick, "expired");
                expired.Add(orderId);
                continue;
            }
            if (o.Status is "inTransit" or "delayed")
            {
                var (connected, _) = EvaluatePropagationPath(o.IssuerGroupId, o.GroupId);
                if (!connected)
                {
                    if (o.Status != "delayed")
                        orders[orderId] = o with { Status = "delayed" };
                    if (o.DeliverAt <= request.Tick)
                        blocked.Add(orderId);
                    continue;
                }
                if (o.DeliverAt <= request.Tick)
                {
                    string nextSt = o.RequireAck ? "delivered" : "active";
                    orders[orderId] = o with { Status = nextSt, DeliveredTick = request.Tick };
                    delivered.Add(orderId);
                }
            }
        }

        var result = new CommandDeliveryResult(true, request.Tick, [.. delivered], [.. expired], [.. blocked]);
        RecordEvent(request.EventId, request.Tick, "deliverOrders", hash, result);
        return CloneDelivery(result, true);
    }

    internal bool RespondOrder(CommandOrderResponse request, ActorIdentities ids, Func<string, bool> isDeparted)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.EventId, "eventId");
        ModuleCatalog.CheckId(request.OrderId, "orderId");
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        if (request.Reason != null) ModuleCatalog.CheckId(request.Reason, "reason");

        string hash = RequestHash(request);
        if (CheckReplay(request.EventId, "respondOrder", hash, out _)) return false;

        ValidateClock(request.Tick);
        EnsureEventCapacity(request.Tick);
        RequireLivingActor(request.ActorId, "actorId", ids, isDeparted);
        Require(request.Outcome is "acknowledged" or "completed" or "aborted" or "refused",
            "Outcome must be acknowledged, completed, aborted, or refused.");
        Require(orders.TryGetValue(request.OrderId, out var o), "Unknown command order.");
        Require(groups.TryGetValue(o.GroupId, out var g) && g.Status != "dissolved",
            "Order target group is dissolved.");
        Require(g.Members.Any(m => m.ActorId == request.ActorId) || g.LeaderId == request.ActorId,
            "Actor is not assigned to the order's target command group.");

        if (o.ExpiresAt is long exp && request.Tick >= exp)
            throw new ArgumentException("Command order has expired.");

        if (request.Outcome == "acknowledged")
        {
            Require(o.Status == "delivered", "Order must be in 'delivered' state awaiting acknowledgement.");
            orders[o.OrderId] = o with { Status = "active" };
        }
        else
        {
            Require(o.Status is "delivered" or "active", "Order must be delivered or active before terminal response.");
            SettleOrder(o, request.Outcome, request.Tick, request.Reason);
        }

        RecordEvent(request.EventId, request.Tick, "respondOrder", hash);
        return true;
    }

    internal bool ReportLink(CommandLinkRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ModuleCatalog.CheckId(request.EventId, "eventId");
        ModuleCatalog.CheckId(request.GroupId, "groupId");
        if (request.Source != null) ModuleCatalog.CheckId(request.Source, "source");
        if (request.Reason != null) ModuleCatalog.CheckId(request.Reason, "reason");

        string hash = RequestHash(request);
        if (CheckReplay(request.EventId, "reportLink", hash, out _)) return false;

        ValidateClock(request.Tick);
        EnsureEventCapacity(request.Tick);
        Require(request.Status is "connected" or "degraded" or "cutOff",
            "Link status must be connected, degraded, or cutOff.");
        Require(request.ExtraLatencyTicks is >= 0 and <= MaxCost, "ExtraLatencyTicks out of range.");
        if (request.Status != "degraded")
            Require(request.ExtraLatencyTicks == 0, "Only degraded links specify non-zero extraLatencyTicks.");
        Require(groups.TryGetValue(request.GroupId, out var g) && g.Status != "dissolved",
            "Unknown or dissolved command group.");

        groups[g.GroupId] = g with
        {
            LinkStatus = request.Status,
            ExtraLatencyTicks = request.ExtraLatencyTicks,
            UpdatedTick = request.Tick
        };
        RecordEvent(request.EventId, request.Tick, "reportLink", hash);
        return true;
    }

    internal List<CommandSuccessionView> OnActorLost(
        string actorId,
        long atTick,
        string cause,
        ActorIdentities ids,
        Func<string, bool> isDeparted)
    {
        var events = new List<CommandSuccessionView>();
        Require(atTick >= Tick && atTick <= MaxTick, "Command actor loss tick cannot move backward.");
        Tick = atTick;

        // Revoke any delegations where lost actor is grantee.
        foreach (string delId in delegations.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var d = delegations[delId];
            if (d.Active && d.GranteeId == actorId)
                delegations[delId] = d with { Active = false, Reason = cause };
        }

        // Remove lost actor from non-dissolved member/successor rosters and trigger succession where leading.
        foreach (string gid in groups.Keys.Order(StringComparer.Ordinal).ToArray())
        {
            var g = groups[gid];
            if (g.Status == "dissolved") continue;

            var cleanedMembers = g.Members.Where(m => m.ActorId != actorId).ToArray();
            var cleanedSuccessors = g.SuccessorIds.Where(s => s != actorId).ToArray();
            if (cleanedMembers.Length != g.Members.Length || cleanedSuccessors.Length != g.SuccessorIds.Length)
            {
                g = g with
                {
                    Members = cleanedMembers,
                    SuccessorIds = cleanedSuccessors,
                    UpdatedTick = Math.Max(g.UpdatedTick, atTick)
                };
                groups[gid] = g;
            }

            if (g.Status == "active" && g.LeaderId == actorId)
            {
                events.Add(TransitionGroupLeadership(g, atTick, cause, ids, s => s == actorId || isDeparted(s)));
            }
        }
        return events;
    }

    private CommandSuccessionView TransitionGroupLeadership(
        CommandGroupView g,
        long atTick,
        string cause,
        ActorIdentities ids,
        Func<string, bool> isDeparted)
    {
        string? prevLeader = g.LeaderId;
        string? nextLeader = null;
        foreach (string cand in g.SuccessorIds)
        {
            if (cand != prevLeader && IsLivingActor(cand, ids, isDeparted))
            {
                nextLeader = cand;
                break;
            }
        }

        long nextRev = g.LeaderRevision + 1;
        if (nextLeader != null)
        {
            var nextMembers = (cause == "vacate" ? g.Members : g.Members.Where(m => m.ActorId != prevLeader)).ToList();
            if (!nextMembers.Any(m => m.ActorId == nextLeader))
            {
                MemberLimit.Require(nextMembers.Count, g.GroupId);
                nextMembers.Add(new(nextLeader));
            }
            var orderedMembers = nextMembers.OrderBy(m => m.ActorId, StringComparer.Ordinal).ToArray();
            var nextSucc = g.SuccessorIds.Where(s => s != nextLeader && s != prevLeader).ToArray();
            groups[g.GroupId] = g with
            {
                Status = "active",
                LeaderId = nextLeader,
                LeaderRevision = nextRev,
                Members = orderedMembers,
                SuccessorIds = nextSucc,
                UpdatedTick = Math.Max(g.UpdatedTick, atTick)
            };
            var sv = new CommandSuccessionView(atTick, g.GroupId, cause, nextRev, false, prevLeader, nextLeader);
            AddSuccession(sv);
            return sv;
        }
        else
        {
            var nextMembers = cause == "vacate" ? g.Members : g.Members.Where(m => m.ActorId != prevLeader).ToArray();
            groups[g.GroupId] = g with
            {
                Status = "fragmented",
                LeaderId = null,
                LeaderRevision = nextRev,
                Members = nextMembers,
                UpdatedTick = Math.Max(g.UpdatedTick, atTick)
            };
            var sv = new CommandSuccessionView(atTick, g.GroupId, cause, nextRev, true, prevLeader, null);
            AddSuccession(sv);
            return sv;
        }
    }

    internal CommandEvalView Evaluate(
        CommandEvalQuery query,
        ActorIdentities ids,
        Func<string, bool> isDeparted,
        Func<string, string, long, (bool Found, int Pct)>? readNeedPct,
        Func<string, long, (int Stress, int Grief, int Resentment, int Morale)>? readAffect,
        Func<string, string?, long, int>? readHazardSeverity)
    {
        ArgumentNullException.ThrowIfNull(query);
        ModuleCatalog.CheckId(query.ActorId, "actorId");
        Require(ids.Resolve(new(ActorId: query.ActorId)) != null, "Unknown actorId.");
        long asOf = query.AsOfTick ?? Tick;
        Require(asOf >= Tick && asOf <= MaxTick, "Invalid evaluation tick.");
        if (query.GroupId != null) ModuleCatalog.CheckId(query.GroupId, "groupId");

        CommandGroupView? leaf = null;
        if (query.GroupId != null)
        {
            Require(groups.TryGetValue(query.GroupId, out leaf) && leaf.Status != "dissolved",
                "Target group not found or dissolved.");
            Require(leaf.LeaderId == query.ActorId || leaf.Members.Any(m => m.ActorId == query.ActorId),
                "Actor is not a member of the queried command group.");
        }
        else
        {
            leaf = groups.Values
                .Where(g => g.Status != "dissolved" &&
                    (g.LeaderId == query.ActorId || g.Members.Any(m => m.ActorId == query.ActorId)))
                .OrderByDescending(g => g.Depth)
                .ThenBy(g => g.GroupId, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        if (leaf == null)
        {
            return new(
                query.ActorId,
                asOf,
                [],
                "autonomous",
                "autonomous",
                "connected",
                isDeparted(query.ActorId),
                []);
        }

        var chain = ChainRootToLeaf(leaf.GroupId);
        string[] chainIds = chain.Select(g => g.GroupId).ToArray();
        bool linkCut = chain.Any(g => g.LinkStatus == "cutOff");
        bool linkDegraded = !linkCut && chain.Any(g => g.LinkStatus == "degraded");
        string effLink = linkCut ? "cutOff" : linkDegraded ? "degraded" : "connected";
        bool leaderLost = chain.Any(g => g.Status == "fragmented" || g.LeaderId == null);

        // Select winning standing directive across leaf..root respecting OverrideParent.
        CommandDirectiveView? winner = null;
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            string gid = chain[i].GroupId;
            var groupDirs = directives.Values
                .Where(d => d.GroupId == gid && d.Active)
                .OrderByDescending(d => d.Priority)
                .ThenBy(d => d.DirectiveId, StringComparer.Ordinal)
                .ToArray();
            if (groupDirs.Length > 0 && (winner == null || groupDirs[0].Priority > winner.Priority))
                winner = groupDirs[0];
            if (groupDirs.Any(d => d.OverrideParent))
                break; // Closest OverrideParent ceiling blocks higher ancestor directives.
        }

        string effPosture = winner?.Posture ?? "hold";
        string recAction = effPosture;
        string? targetSite = winner?.TargetSiteId ?? leaf.SiteId;
        string? baseFallbackSite = winner?.FallbackSiteId;
        string? fallbackSite = baseFallbackSite;
        string? triggerMetric = null;
        int? triggerThreshold = null;
        int? observedVal = null;

        if (winner != null && winner.Triggers.Length > 0)
        {
            (int Stress, int Grief, int Resentment, int Morale)? aff = readAffect?.Invoke(query.ActorId, asOf);
            int? bestPri = null;
            for (int i = 0; i < winner.Triggers.Length; i++)
            {
                var tr = winner.Triggers[i];
                bool fired = false;
                int obs = 0;
                switch (tr.Metric)
                {
                    case "needBelow":
                        if (readNeedPct != null)
                        {
                            var (found, pct) = readNeedPct(query.ActorId, tr.TargetKey!, asOf);
                            obs = pct;
                            fired = found && pct < tr.Threshold;
                        }
                        break;
                    case "affectAbove":
                        if (aff is { } a)
                        {
                            obs = tr.TargetKey switch
                            {
                                "stress" => a.Stress,
                                "grief" => a.Grief,
                                "resentment" => a.Resentment,
                                _ => 0
                            };
                            fired = obs > tr.Threshold;
                        }
                        break;
                    case "moraleBelow":
                        if (aff is { } am)
                        {
                            obs = am.Morale;
                            fired = obs < tr.Threshold;
                        }
                        break;
                    case "hazardAbove":
                        if (readHazardSeverity != null)
                        {
                            obs = readHazardSeverity(query.ActorId, tr.TargetKey ?? leaf.SiteId, asOf);
                            fired = obs > tr.Threshold;
                        }
                        break;
                    case "linkLost":
                        obs = linkCut ? 1 : 0;
                        fired = linkCut;
                        break;
                    case "leaderLost":
                        obs = leaderLost ? 1 : 0;
                        fired = leaderLost;
                        break;
                }
                if (fired && (bestPri == null || tr.Priority > bestPri.Value))
                {
                    bestPri = tr.Priority;
                    recAction = tr.Action;
                    fallbackSite = tr.FallbackSiteId ?? baseFallbackSite;
                    triggerMetric = tr.Metric;
                    triggerThreshold = tr.Threshold;
                    observedVal = obs;
                }
            }
        }

        var activeOrders = orders.Values
            .Where(o => chainIds.Contains(o.GroupId, StringComparer.Ordinal) &&
                o.Status is "delivered" or "active" &&
                (o.ExpiresAt == null || asOf < o.ExpiresAt))
            .OrderByDescending(o => o.Priority)
            .ThenBy(o => o.OrderId, StringComparer.Ordinal)
            .ToArray();

        return new(
            query.ActorId,
            asOf,
            chainIds,
            effPosture,
            recAction,
            effLink,
            leaderLost,
            activeOrders,
            leaf.GroupId,
            leaf.AffiliationId,
            winner?.DirectiveId,
            winner?.GroupId,
            targetSite,
            fallbackSite,
            triggerMetric,
            triggerThreshold,
            observedVal);
    }

    internal CommandStatusView Status(CommandStatusQuery? query)
    {
        var q = query ?? new();
        if (q.GroupId != null) ModuleCatalog.CheckId(q.GroupId, "groupId");
        if (q.ActorId != null) ModuleCatalog.CheckId(q.ActorId, "actorId");
        if (q.AffiliationId != null) ModuleCatalog.CheckId(q.AffiliationId, "affiliationId");

        var gViews = groups.Values
            .Where(g => (q.IncludeDissolved || g.Status != "dissolved") &&
                (q.GroupId == null || g.GroupId == q.GroupId) &&
                (q.AffiliationId == null || g.AffiliationId == q.AffiliationId) &&
                (q.ActorId == null || g.LeaderId == q.ActorId || g.Members.Any(m => m.ActorId == q.ActorId)))
            .OrderBy(g => g.GroupId, StringComparer.Ordinal)
            .Select(g => g with { Members = [.. g.Members], SuccessorIds = [.. g.SuccessorIds] })
            .ToArray();

        var allowedGroups = gViews.Select(g => g.GroupId).ToHashSet(StringComparer.Ordinal);

        bool MatchesActorFallbackGroup(string gid) =>
            groups.TryGetValue(gid, out var sg) &&
            (q.IncludeDissolved || sg.Status != "dissolved") &&
            (q.GroupId == null || sg.GroupId == q.GroupId) &&
            (q.AffiliationId == null || sg.AffiliationId == q.AffiliationId);

        var dViews = delegations.Values
            .Where(d => (q.IncludeHistory || d.Active) &&
                (allowedGroups.Contains(d.GroupId) ||
                    (q.ActorId != null && MatchesActorFallbackGroup(d.GroupId) &&
                        (d.GrantorId == q.ActorId || d.GranteeId == q.ActorId))))
            .OrderBy(d => d.DelegationId, StringComparer.Ordinal)
            .Select(d => d with { Scopes = [.. d.Scopes] })
            .ToArray();

        var dirViews = directives.Values
            .Where(d => (q.IncludeHistory || d.Active) &&
                allowedGroups.Contains(d.GroupId))
            .OrderBy(d => d.DirectiveId, StringComparer.Ordinal)
            .Select(d => d with { Triggers = [.. d.Triggers] })
            .ToArray();

        var ordViews = orders.Values
            .Where(o => (q.IncludeHistory || o.Status is "inTransit" or "delayed" or "delivered" or "active") &&
                (allowedGroups.Contains(o.GroupId) ||
                    (q.ActorId != null && MatchesActorFallbackGroup(o.GroupId) && o.IssuerId == q.ActorId)))
            .OrderBy(o => o.OrderId, StringComparer.Ordinal)
            .ToArray();

        CommandSuccessionView[]? succViews = q.IncludeHistory
            ? successions.Where(s =>
                allowedGroups.Contains(s.GroupId) ||
                (q.ActorId != null && MatchesActorFallbackGroup(s.GroupId) &&
                    (s.PreviousLeaderId == q.ActorId || s.NewLeaderId == q.ActorId)))
                .ToArray()
            : null;

        return new(Tick, gViews, dViews, dirViews, ordViews, succViews);
    }

    internal static string ComputeDigest(
        long tick,
        CommandGroupView[] grp,
        CommandDelegationView[] del,
        CommandDirectiveView[] dir,
        CommandOrderView[] ord,
        CommandSuccessionView[] succ,
        CommandEventRecord[] ev) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { tick, grp, del, dir, ord, succ, ev }, DigestJson)));

    internal CommandImage Capture()
    {
        var grp = groups.Values.OrderBy(g => g.GroupId, StringComparer.Ordinal)
            .Select(g => g with { Members = [.. g.Members], SuccessorIds = [.. g.SuccessorIds] }).ToArray();
        var del = delegations.Values.OrderBy(d => d.DelegationId, StringComparer.Ordinal)
            .Select(d => d with { Scopes = [.. d.Scopes] }).ToArray();
        var dir = directives.Values.OrderBy(d => d.DirectiveId, StringComparer.Ordinal)
            .Select(d => d with { Triggers = [.. d.Triggers] }).ToArray();
        var ord = orders.Values.OrderBy(o => o.OrderId, StringComparer.Ordinal).ToArray();
        var succ = successions.ToArray();
        var ev = eventLog.Values.OrderBy(e => e.EventId, StringComparer.Ordinal)
            .Select(e => e.Delivery == null ? e : e with { Delivery = CloneDelivery(e.Delivery, e.Delivery.Applied) })
            .ToArray();
        string digest = ComputeDigest(Tick, grp, del, dir, ord, succ, ev);
        return new(Tick, grp, del, dir, ord, succ, ev, digest);
    }

    internal static CommandBook Restore(CommandImage image, ActorIdentities ids, Func<string, bool> isDeparted)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Tick is < 0 or > MaxTick ||
            image.Groups == null || image.Delegations == null || image.Directives == null ||
            image.Orders == null || image.Successions == null || image.Events == null ||
            image.Groups.Length > MaxGroups || image.Delegations.Length > MaxDelegations ||
            image.Directives.Length > MaxDirectives || image.Orders.Length > MaxOrders ||
            image.Events.Length > MaxEvents)
            throw new InvalidDataException("Invalid command checkpoint header or counts.");

        string expected = ComputeDigest(image.Tick, image.Groups, image.Delegations, image.Directives,
            image.Orders, image.Successions, image.Events);
        if (!string.Equals(image.Digest, expected, StringComparison.Ordinal))
            throw new InvalidDataException("Command checkpoint digest mismatch.");

        var book = new CommandBook { Tick = image.Tick };
        string? prevId = null;
        foreach (var g in image.Groups)
        {
            if (g == null || !ModuleCatalog.ValidId(g.GroupId) ||
                (prevId != null && string.CompareOrdinal(prevId, g.GroupId) >= 0) ||
                (g.ParentGroupId != null && !ModuleCatalog.ValidId(g.ParentGroupId)) ||
                (g.AffiliationId != null && !ModuleCatalog.ValidId(g.AffiliationId)) ||
                (g.SiteId != null && !ModuleCatalog.ValidId(g.SiteId)) ||
                (g.LeaderId != null && !ModuleCatalog.ValidId(g.LeaderId)) ||
                g.Depth is < 0 or >= MaxHierarchyDepth ||
                g.ExtraLatencyTicks is < 0 or > MaxCost ||
                g.LinkStatus is not ("connected" or "degraded" or "cutOff") ||
                (g.LinkStatus != "degraded" && g.ExtraLatencyTicks != 0) ||
                g.Status is not ("active" or "fragmented" or "dissolved") ||
                g.CreatedTick < 0 || g.CreatedTick > g.UpdatedTick || g.UpdatedTick > image.Tick ||
                g.LeaderRevision < 1 ||
                g.Members == null || g.Members.Length > MaxMembersPerGroup ||
                g.SuccessorIds == null || g.SuccessorIds.Length > MaxSuccessors)
                throw new InvalidDataException("Invalid command group record in checkpoint.");
            if (g.Status == "active")
            {
                if (g.LeaderId == null || ids.Resolve(new(ActorId: g.LeaderId)) == null || isDeparted(g.LeaderId) ||
                    !g.Members.Any(m => m.ActorId == g.LeaderId))
                    throw new InvalidDataException("Active command group has missing or departed leader.");
            }
            else if (g.Status == "fragmented" && g.LeaderId != null)
                throw new InvalidDataException("Fragmented command group cannot carry a leaderId.");

            string? prevMem = null;
            foreach (var m in g.Members)
            {
                if (m == null || !ModuleCatalog.ValidId(m.ActorId) ||
                    (m.RoleTag != null && !ModuleCatalog.ValidId(m.RoleTag)) ||
                    (prevMem != null && string.CompareOrdinal(prevMem, m.ActorId) >= 0) ||
                    (g.Status != "dissolved" && (ids.Resolve(new(ActorId: m.ActorId)) == null || isDeparted(m.ActorId))))
                    throw new InvalidDataException("Invalid member in command checkpoint.");
                prevMem = m.ActorId;
            }
            var succSeen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string s in g.SuccessorIds)
            {
                if (!ModuleCatalog.ValidId(s) || !succSeen.Add(s) || s == g.LeaderId ||
                    (g.Status != "dissolved" && (ids.Resolve(new(ActorId: s)) == null || isDeparted(s))))
                    throw new InvalidDataException("Invalid successor in command checkpoint.");
            }
            prevId = g.GroupId;
            book.groups[g.GroupId] = g;
        }

        // Validate DAG acyclicity, parent links, depth, and affiliation consistency.
        foreach (var g in book.groups.Values)
        {
            if (g.ParentGroupId != null)
            {
                if (!book.groups.TryGetValue(g.ParentGroupId, out var p) || g.Depth != p.Depth + 1)
                    throw new InvalidDataException("Invalid command hierarchy parent or depth.");
                if (g.Status != "dissolved" && p.Status == "dissolved")
                    throw new InvalidDataException("Active command group cannot reference dissolved parent.");
                if (g.Status != "dissolved" && p.AffiliationId != null && g.AffiliationId != p.AffiliationId)
                    throw new InvalidDataException("Child group affiliation mismatch.");
            }
            else if (g.Depth != 0)
                throw new InvalidDataException("Root command group must have depth 0.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            string? chainAff = null;
            string? cur = g.GroupId;
            while (cur != null)
            {
                if (!seen.Add(cur) || !book.groups.TryGetValue(cur, out var anc))
                    throw new InvalidDataException("Cycle or broken parent in command hierarchy checkpoint.");
                if (g.Status != "dissolved" && anc.AffiliationId != null)
                {
                    if (chainAff == null) chainAff = anc.AffiliationId;
                    else if (chainAff != anc.AffiliationId)
                        throw new InvalidDataException("Transitive command hierarchy affiliation mismatch.");
                }
                cur = anc.ParentGroupId;
            }
        }

        prevId = null;
        foreach (var d in image.Delegations)
        {
            if (d == null || !ModuleCatalog.ValidId(d.DelegationId) ||
                (prevId != null && string.CompareOrdinal(prevId, d.DelegationId) >= 0) ||
                !ModuleCatalog.ValidId(d.GroupId) || !ModuleCatalog.ValidId(d.GrantorId) || !ModuleCatalog.ValidId(d.GranteeId) ||
                (d.ParentDelegationId != null && !ModuleCatalog.ValidId(d.ParentDelegationId)) ||
                (d.Reason != null && !ModuleCatalog.ValidId(d.Reason)) ||
                !book.groups.ContainsKey(d.GroupId) || d.GrantorId == d.GranteeId ||
                d.Revision < 1 || d.IssuedTick < 0 || d.IssuedTick > image.Tick ||
                d.Scopes == null || d.Scopes.Length == 0 || d.Scopes.Length > AllowedScopes.Count)
                throw new InvalidDataException("Invalid command delegation record in checkpoint.");
            string? prevScope = null;
            foreach (string s in d.Scopes)
            {
                if (!AllowedScopes.Contains(s) || (prevScope != null && string.CompareOrdinal(prevScope, s) >= 0))
                    throw new InvalidDataException("Invalid or unsorted command delegation scopes in checkpoint.");
                prevScope = s;
            }
            if ((d.ValidFrom is long vfCheck && (vfCheck < 0 || vfCheck > MaxTick)) ||
                (d.Until is long uCheck && (uCheck <= 0 || uCheck > MaxTick || (d.ValidFrom is long vf && uCheck <= vf))))
                throw new InvalidDataException("Invalid command delegation window in checkpoint.");
            prevId = d.DelegationId;
            book.delegations[d.DelegationId] = d;
        }
        foreach (var d in book.delegations.Values)
        {
            var seenDel = new HashSet<string>(StringComparer.Ordinal) { d.DelegationId };
            var cur = d;
            while (cur.ParentDelegationId != null)
            {
                if (!seenDel.Add(cur.ParentDelegationId) ||
                    !book.delegations.TryGetValue(cur.ParentDelegationId, out var pDel) ||
                    pDel.GranteeId != cur.GrantorId)
                    throw new InvalidDataException("Broken or cyclic parent delegation link in checkpoint.");
                cur = pDel;
            }
        }

        prevId = null;
        foreach (var dir in image.Directives)
        {
            if (dir == null || !ModuleCatalog.ValidId(dir.DirectiveId) ||
                (prevId != null && string.CompareOrdinal(prevId, dir.DirectiveId) >= 0) ||
                !ModuleCatalog.ValidId(dir.GroupId) || !ModuleCatalog.ValidId(dir.IssuerId) ||
                (dir.TargetSiteId != null && !ModuleCatalog.ValidId(dir.TargetSiteId)) ||
                (dir.FallbackSiteId != null && !ModuleCatalog.ValidId(dir.FallbackSiteId)) ||
                (dir.Notes != null && dir.Notes.Length > 512) ||
                !book.groups.ContainsKey(dir.GroupId) || dir.Revision < 1 ||
                !AllowedPostures.Contains(dir.Posture) || dir.Priority is < 1 or > 1000 ||
                dir.UpdatedTick < 0 || dir.UpdatedTick > image.Tick ||
                dir.Triggers == null || dir.Triggers.Length > MaxTriggersPerDirective)
                throw new InvalidDataException("Invalid standing directive in checkpoint.");
            foreach (var t in dir.Triggers)
            {
                if (t == null || !AllowedMetrics.Contains(t.Metric) ||
                    !AllowedActions.Contains(t.Action) || t.Priority is < 1 or > 1000 ||
                    t.Threshold is < 0 or > 100 ||
                    (t.FallbackSiteId != null && !ModuleCatalog.ValidId(t.FallbackSiteId)))
                    throw new InvalidDataException("Invalid standing directive trigger in checkpoint.");
                bool validMetric = t.Metric switch
                {
                    "needBelow" => ModuleCatalog.ValidId(t.TargetKey),
                    "affectAbove" => t.TargetKey != null && AllowedAffectKeys.Contains(t.TargetKey),
                    "moraleBelow" => t.TargetKey == null,
                    "hazardAbove" => t.TargetKey == null || ModuleCatalog.ValidId(t.TargetKey),
                    "linkLost" or "leaderLost" => t.TargetKey == null && t.Threshold == 0,
                    _ => false
                };
                if (!validMetric)
                    throw new InvalidDataException("Invalid standing directive trigger parameters in checkpoint.");
            }
            prevId = dir.DirectiveId;
            book.directives[dir.DirectiveId] = dir;
        }

        prevId = null;
        foreach (var o in image.Orders)
        {
            if (o == null || !ModuleCatalog.ValidId(o.OrderId) ||
                (prevId != null && string.CompareOrdinal(prevId, o.OrderId) >= 0) ||
                !ModuleCatalog.ValidId(o.GroupId) || !ModuleCatalog.ValidId(o.IssuerId) || !ModuleCatalog.ValidId(o.Kind) ||
                (o.IssuerGroupId != null && !ModuleCatalog.ValidId(o.IssuerGroupId)) ||
                (o.TargetSiteId != null && !ModuleCatalog.ValidId(o.TargetSiteId)) ||
                (o.TargetId != null && !ModuleCatalog.ValidId(o.TargetId)) ||
                (o.NetworkRouteId != null && !ModuleCatalog.ValidId(o.NetworkRouteId)) ||
                (o.PayloadTag != null && !ModuleCatalog.ValidId(o.PayloadTag)) ||
                (o.ResolutionReason != null && !ModuleCatalog.ValidId(o.ResolutionReason)) ||
                !book.groups.ContainsKey(o.GroupId) || o.Priority is < 1 or > 1000 ||
                o.IssuedTick < 0 || o.IssuedTick > image.Tick || o.DeliverAt < o.IssuedTick ||
                (o.ExpiresAt is long exp && (exp <= o.IssuedTick || exp > MaxTick)) ||
                o.Status is not ("inTransit" or "delayed" or "delivered" or "active" or "completed" or "aborted" or "refused" or "undelivered" or "expired"))
                throw new InvalidDataException("Invalid command order in checkpoint.");
            bool isTerminal = o.Status is "completed" or "aborted" or "refused" or "undelivered" or "expired";
            if (isTerminal != (o.ResolvedTick != null))
                throw new InvalidDataException("Inconsistent command order resolvedTick in checkpoint.");
            if (o.DeliveredTick is long dt && (dt < o.DeliverAt || dt > image.Tick || o.Status is "inTransit" or "delayed" or "undelivered"))
                throw new InvalidDataException("Invalid deliveredTick on command order in checkpoint.");
            if (o.ResolvedTick is long rt && (rt < o.IssuedTick || rt > image.Tick))
                throw new InvalidDataException("Invalid resolvedTick on command order in checkpoint.");
            prevId = o.OrderId;
            // Older saves can still name a dropped group here, or a newer group that took its ID. Forget it, as DropGroup does.
            bool issuerGone = !isTerminal && o.IssuerGroupId != null &&
                !(book.groups.TryGetValue(o.IssuerGroupId, out var issuer) && issuer.CreatedTick <= o.IssuedTick);
            book.orders[o.OrderId] = issuerGone ? o with { IssuerGroupId = null } : o;
            if (o.ResolvedTick is long settled) book.settledOrders.Add(o.OrderId, settled);
        }

        foreach (var sv in image.Successions)
        {
            if (sv == null || !book.groups.ContainsKey(sv.GroupId) || sv.Tick < 0 || sv.Tick > image.Tick ||
                sv.LeaderRevision < 1 || !ModuleCatalog.ValidId(sv.Cause) ||
                (sv.PreviousLeaderId != null && !ModuleCatalog.ValidId(sv.PreviousLeaderId)) ||
                (sv.NewLeaderId != null && !ModuleCatalog.ValidId(sv.NewLeaderId)) ||
                sv.Fragmented != (sv.NewLeaderId == null))
                throw new InvalidDataException("Invalid command succession entry in checkpoint.");
            book.successions.Add(sv);
        }

        prevId = null;
        foreach (var ev in image.Events)
        {
            if (ev == null || !ModuleCatalog.ValidId(ev.EventId) ||
                (prevId != null && string.CompareOrdinal(prevId, ev.EventId) >= 0) ||
                ev.Tick < 0 || ev.Tick > image.Tick || string.IsNullOrWhiteSpace(ev.RequestHash) ||
                ev.Kind is not ("defineGroup" or "manageGroup" or "setDelegation" or "setDirective" or "issueOrder" or "deliverOrders" or "respondOrder" or "reportLink") ||
                (ev.Kind == "deliverOrders") != (ev.Delivery != null))
                throw new InvalidDataException("Invalid command event record in checkpoint.");
            prevId = ev.EventId;
            book.eventLog[ev.EventId] = ev;
            book.eventAges.Add(ev.EventId, ev.Tick);
        }

        return book;
    }
}
