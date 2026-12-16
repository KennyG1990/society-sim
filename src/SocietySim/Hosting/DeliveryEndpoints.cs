namespace SocietySim.Hosting;

public sealed record DeliveryEndpoint(string SiteId, int Preference = 0, OperationCapacity? Capacity = null);

public sealed record OrderEndpointsUpdate(
    string OrderId,
    string Authority,
    long Revision,
    long Tick,
    DeliveryEndpoint[] Endpoints,
    long? Deadline = null)
{
    public bool Equals(OrderEndpointsUpdate? other) =>
        other is not null &&
        OrderId == other.OrderId &&
        Authority == other.Authority &&
        Revision == other.Revision &&
        Tick == other.Tick &&
        Deadline == other.Deadline &&
        (Endpoints == null ? other.Endpoints == null : other.Endpoints != null && Endpoints.SequenceEqual(other.Endpoints));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(OrderId, StringComparer.Ordinal);
        hash.Add(Authority, StringComparer.Ordinal);
        hash.Add(Revision);
        hash.Add(Tick);
        hash.Add(Deadline);
        if (Endpoints != null) foreach (var ep in Endpoints) hash.Add(ep);
        return hash.ToHashCode();
    }
}

public sealed partial class EngineSession
{
    public bool UpdateOrderEndpoints(OrderEndpointsUpdate input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (!Decisions.IsEndpointUpdateReplay(input))
        {
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Endpoint update predates existing settlement network history.");
            if (behavior != null && behavior.Now < NetworkTick)
                throw new ArgumentException("Behavior clock precedes existing settlement network history.");
        }
        return RecordApplied(Decisions.UpdateOrderEndpoints(input), input.Tick, "behavior", "updateOrderEndpoints",
            referenceId: input.OrderId);
    }
}

internal sealed partial class Behavior
{
    private DeliveryEndpoint[] NormalizeDeliveryEndpoints(DeliveryEndpoint[] endpoints, bool allowRetired = false)
    {
        Require(endpoints != null && endpoints.Length is >= 1 and <= 32,
            "Delivery endpoints list must contain between 1 and 32 entries.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new DeliveryEndpoint[endpoints!.Length];
        for (int i = 0; i < endpoints.Length; i++)
        {
            var ep = endpoints[i];
            ArgumentNullException.ThrowIfNull(ep);
            ModuleCatalog.CheckId(ep.SiteId, "endpointSite");
            Require(sites.ContainsKey(ep.SiteId) && (allowRetired || !retiredSites.Contains(ep.SiteId)),
                "Unknown or retired delivery endpoint.");
            Require(ep.Preference is >= -10000 and <= 10000 && seen.Add(ep.SiteId),
                "Invalid or duplicate delivery endpoint.");
            if (ep.Capacity is { } capReq)
            {
                ModuleCatalog.CheckId(capReq.CapacityId, "capacity");
                Require(capReq.Slots is >= 1 and <= 10000, "Invalid endpoint capacity.");
            }
            normalized[i] = ep with { };
        }
        return normalized;
    }

    private static DeliveryEndpoint[]? CopyEndpoints(DeliveryEndpoint[]? endpoints)
    {
        if (endpoints == null) return null;
        var copy = new DeliveryEndpoint[endpoints.Length];
        for (int i = 0; i < endpoints.Length; i++) copy[i] = endpoints[i] with { };
        return copy;
    }

    private static WorkOrder CopyOrder(WorkOrder o) =>
        o.Endpoints == null ? o : o with { Endpoints = CopyEndpoints(o.Endpoints) };

    private static ShortageOrder CopyShortageOrder(ShortageOrder o) =>
        o.Endpoints == null ? o : o with { Endpoints = CopyEndpoints(o.Endpoints) };

    internal bool IsEndpointUpdateReplay(OrderEndpointsUpdate input) =>
        !string.IsNullOrWhiteSpace(input.OrderId) &&
        ((batches.TryGetValue(input.OrderId, out var b) && b.LastEndpointUpdate == input) ||
         (shortagesByOrderId.TryGetValue(input.OrderId, out var tid) &&
          shortages.TryGetValue(tid, out var st) && st.LastEndpointUpdate == input));

    private static long EffectiveDeadline(BatchState b) => b.EndpointDeadline ?? b.Order.Deadline;

    private static long EffectiveShortageDeadline(ShortageTicketState st) => st.EndpointDeadline ?? st.Order.Deadline;

    private static long? EffectiveEndpointRevision(BatchState b) =>
        b.EndpointRevision ?? (b.Order.Endpoints != null ? 0L : null);

    private static long? EffectiveShortageEndpointRevision(ShortageTicketState st) =>
        st.EndpointRevision ?? (st.Order.Endpoints != null ? 0L : null);

    private static DeliveryEndpoint[] ActiveEndpoints(BatchState b) =>
        b.Endpoints ?? b.Order.Endpoints ?? [new DeliveryEndpoint(b.Order.Destination)];

    private static DeliveryEndpoint[] ActiveShortageEndpoints(ShortageTicketState st) =>
        st.Endpoints ?? st.Order.Endpoints ?? [new DeliveryEndpoint(st.Order.Destination)];

    private static DeliveryEndpoint? FindEndpoint(DeliveryEndpoint[] endpoints, string siteId)
    {
        for (int i = 0; i < endpoints.Length; i++)
            if (endpoints[i].SiteId == siteId) return endpoints[i];
        return null;
    }

    private bool AllEndpointsRetired(DeliveryEndpoint[] endpoints)
    {
        for (int i = 0; i < endpoints.Length; i++)
            if (!retiredSites.Contains(endpoints[i].SiteId)) return false;
        return true;
    }

    private string PreferredEndpointSite(DeliveryEndpoint[] endpoints, string fallback)
    {
        if (!retiredSites.Contains(fallback) && FindEndpoint(endpoints, fallback) != null)
            return fallback;
        for (int i = 0; i < endpoints.Length; i++)
            if (!retiredSites.Contains(endpoints[i].SiteId)) return endpoints[i].SiteId;
        return endpoints[0].SiteId;
    }

    private bool CanDeliverToEndpoint(BatchState b, string siteId) =>
        !retiredSites.Contains(siteId) &&
        FindEndpoint(ActiveEndpoints(b), siteId) != null;

    private void ValidateBatchEndpoints(BatchState b)
    {
        if (b.Order.Endpoints == null)
        {
            Require(b.EndpointRevision == null && b.Endpoints == null && b.EndpointDeadline == null &&
                b.LastEndpointUpdate == null, "Unexpected endpoint override on exact-destination order.");
            return;
        }
        if (b.EndpointRevision == null)
        {
            Require(b.Endpoints == null && b.EndpointDeadline == null && b.LastEndpointUpdate == null,
                "Invalid initial flexible order endpoints state.");
            return;
        }
        Require(b.EndpointRevision.Value > 0 && b.Endpoints != null && b.LastEndpointUpdate is { } upd &&
            upd.OrderId == b.Order.OrderId && upd.Authority == b.Order.Authority &&
            upd.Revision == b.EndpointRevision.Value && upd.Tick >= 0 && upd.Tick <= tick &&
            b.Endpoints.SequenceEqual(upd.Endpoints) &&
            (b.EndpointDeadline == null
                ? upd.Deadline == null
                : b.EndpointDeadline.Value is > 0 and <= MaxTick &&
                  (b.EndpointRevision.Value == 1
                      ? upd.Deadline == b.EndpointDeadline
                      : upd.Deadline == null || upd.Deadline.Value == b.EndpointDeadline.Value)),
            "Invalid saved order endpoint state.");
        NormalizeDeliveryEndpoints(b.Endpoints!, allowRetired: true);
    }

    private void ValidateShortageEndpoints(ShortageTicketState st)
    {
        if (st.Order.Endpoints == null)
        {
            Require(st.EndpointRevision == null && st.Endpoints == null && st.EndpointDeadline == null &&
                st.LastEndpointUpdate == null, "Unexpected endpoint override on exact-destination shortage.");
            return;
        }
        if (st.EndpointRevision == null)
        {
            Require(st.Endpoints == null && st.EndpointDeadline == null && st.LastEndpointUpdate == null,
                "Invalid initial flexible shortage endpoints state.");
            return;
        }
        Require(st.EndpointRevision.Value > 0 && st.Endpoints != null && st.LastEndpointUpdate is { } upd &&
            upd.OrderId == st.Order.OrderId && upd.Authority == st.Order.Authority &&
            upd.Revision == st.EndpointRevision.Value && upd.Tick >= 0 && upd.Tick <= tick &&
            st.Endpoints.SequenceEqual(upd.Endpoints) &&
            (st.EndpointDeadline == null
                ? upd.Deadline == null
                : st.EndpointDeadline.Value is > 0 and <= MaxTick &&
                  (st.EndpointRevision.Value == 1
                      ? upd.Deadline == st.EndpointDeadline
                      : upd.Deadline == null || upd.Deadline.Value == st.EndpointDeadline.Value)),
            "Invalid saved shortage endpoint state.");
        NormalizeDeliveryEndpoints(st.Endpoints!, allowRetired: true);
    }

    private static bool MatchesShortageEndpoints(BatchState b, ShortageTicketState st) =>
        b.EndpointRevision == st.EndpointRevision &&
        b.EndpointDeadline == st.EndpointDeadline &&
        b.LastEndpointUpdate == st.LastEndpointUpdate &&
        (b.Endpoints == null ? st.Endpoints == null : st.Endpoints != null && b.Endpoints.SequenceEqual(st.Endpoints));

    internal bool UpdateOrderEndpoints(OrderEndpointsUpdate input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.OrderId, "orderId");
        ModuleCatalog.CheckId(input.Authority, "authority");
        if (input.Deadline is long d)
            Require(d is > 0 and <= MaxTick, "Invalid updated order deadline.");

        if (batches.TryGetValue(input.OrderId, out var b))
        {
            if (b.LastEndpointUpdate == input) return false;
            Require(input.Tick == tick, "Endpoint update tick must match the behavior clock.");
            if (input.Deadline is long dd)
                Require(dd > tick, "Updated deadline must remain in the future.");
            Require(b.Order.Endpoints != null, "Exact-destination order does not accept endpoint updates.");
            Require(b.Returned == null && b.Last?.Kind != "delivered",
                "Cannot update endpoints on a finished or returned order.");
            if (b.ShortageTicketId is string linkedTid && shortages.TryGetValue(linkedTid, out var linkedSt))
            {
                Require(linkedSt.Status is "waiting" or "open" or "claimed",
                    "Cannot update endpoints on a finished, cancelled, expired, or returned shortage order.");
            }
            long currentRev = b.EndpointRevision ?? 0;
            Require(input.Authority == b.Order.Authority && input.Revision > 0 && input.Revision - 1 == currentRev,
                "Unauthorized, stale, or out-of-order endpoint update.");
            var normalized = NormalizeDeliveryEndpoints(input.Endpoints, allowRetired: false);
            var copy = new OrderEndpointsUpdate(input.OrderId, input.Authority, input.Revision, input.Tick,
                normalized, input.Deadline);
            long? nextDeadline = input.Deadline ?? b.EndpointDeadline;
            long effDeadline = nextDeadline ?? b.Order.Deadline;
            Require(effDeadline > tick, "Updated deadline must remain in the future.");

            batches[input.OrderId] = b with
            {
                EndpointRevision = input.Revision,
                Endpoints = CopyEndpoints(normalized),
                EndpointDeadline = nextDeadline,
                LastEndpointUpdate = copy
            };

            if (b.ShortageTicketId is string tid)
            {
                var st = shortages[tid];
                long? clampedClaimExp = st.ClaimExpiresAt is long ce ? Math.Min(ce, effDeadline) : null;
                var updatedSt = st with
                {
                    EndpointRevision = input.Revision,
                    Endpoints = CopyEndpoints(normalized),
                    EndpointDeadline = nextDeadline,
                    LastEndpointUpdate = copy,
                    ClaimExpiresAt = clampedClaimExp
                };
                shortages[tid] = updatedSt;
                if (b.Unclaimed == true && updatedSt.Status == "open")
                    WakeEligibleShortageWorkers(updatedSt);
            }

            if (b.Unclaimed != true)
                WakeHolder(b.Holder);
            return true;
        }

        if (shortagesByOrderId.TryGetValue(input.OrderId, out var ticketId) &&
            shortages.TryGetValue(ticketId, out var stOnly))
        {
            if (stOnly.LastEndpointUpdate == input) return false;
            Require(input.Tick == tick, "Endpoint update tick must match the behavior clock.");
            if (input.Deadline is long dd)
                Require(dd > tick, "Updated deadline must remain in the future.");
            Require(stOnly.Order.Endpoints != null, "Exact-destination shortage order does not accept endpoint updates.");
            Require(stOnly.Status is "waiting" or "open",
                "Cannot update endpoints on a finished, cancelled, or expired shortage order.");
            long currentRev = stOnly.EndpointRevision ?? 0;
            Require(input.Authority == stOnly.Order.Authority && input.Revision > 0 && input.Revision - 1 == currentRev,
                "Unauthorized, stale, or out-of-order endpoint update.");
            var normalized = NormalizeDeliveryEndpoints(input.Endpoints, allowRetired: false);
            var copy = new OrderEndpointsUpdate(input.OrderId, input.Authority, input.Revision, input.Tick,
                normalized, input.Deadline);
            long? nextDeadline = input.Deadline ?? stOnly.EndpointDeadline;
            long effDeadline = nextDeadline ?? stOnly.Order.Deadline;
            Require(effDeadline > tick, "Updated deadline must remain in the future.");
            var updated = stOnly with
            {
                EndpointRevision = input.Revision,
                Endpoints = CopyEndpoints(normalized),
                EndpointDeadline = nextDeadline,
                LastEndpointUpdate = copy
            };
            shortages[ticketId] = updated;
            if (updated.Status == "open")
                WakeEligibleShortageWorkers(updated);
            return true;
        }

        throw new KeyNotFoundException($"Unknown order '{input.OrderId}'.");
    }
}
