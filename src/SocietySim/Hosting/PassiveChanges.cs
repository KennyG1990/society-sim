namespace SocietySim.Hosting;

public sealed record PassiveTransition(
    string Id,
    string Input,
    string Output,
    bool Terminal = false,
    long? MinElapsed = null);

public sealed record PassiveChangeReport(
    string OrderId,
    string ObservationId,
    string Source,
    long Tick,
    string SiteId,
    long DepositRevision,
    string SubjectId,
    int Quantity,
    string PriorCondition,
    string ObservedCondition,
    long? ExpiresAt = null,
    string? ObserverId = null,
    long? Survey = null);

public sealed partial class EngineSession
{
    public bool ReportPassiveChange(PassiveChangeReport input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        if (!Decisions.HasPassiveObservation(input.ObservationId))
        {
            if (input.ObserverId != null && NetworkInTransit(input.ObserverId))
                throw new ArgumentException("In-transit participant cannot report local passive changes.");
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Passive change predates existing settlement network history.");
        }
        return RecordApplied(Decisions.ReportPassiveChange(input, identities!), input.Tick, "behavior", "reportPassiveChange",
            actorId: input.ObserverId, siteId: input.SiteId, subjectId: input.SubjectId, referenceId: input.ObservationId);
    }
}

internal sealed partial class Behavior
{
    private readonly List<PassiveChangeReport> passiveHistory = [];
    private readonly Dictionary<string, PassiveChangeReport> passiveById = new(StringComparer.Ordinal);
    private readonly Dictionary<(string OrderId, long DepositRevision), List<PassiveChangeReport>> passiveByDeposit = [];

    internal bool HasPassiveObservation(string id) => passiveById.ContainsKey(id);

    private bool HasPassiveChangeForDeposit(string orderId, long depositRevision) =>
        passiveByDeposit.TryGetValue((orderId, depositRevision), out var list) && list.Count > 0;

    private bool HasAnyPassiveHistory(string orderId) =>
        passiveHistory.Any(r => r.OrderId == orderId);

    private List<PassiveChangeReport> OrderPassiveHistory(string orderId, long maxDepositRevision) =>
        passiveByDeposit
            .Where(kv => kv.Key.OrderId == orderId && kv.Key.DepositRevision <= maxDepositRevision)
            .OrderBy(kv => kv.Key.DepositRevision)
            .SelectMany(kv => kv.Value)
            .ToList();

    private static bool IsContiguousPassiveChain(List<PassiveChangeReport> items, int startIndex)
    {
        for (int i = startIndex + 1; i < items.Count; i++)
            if (items[i].PriorCondition != items[i - 1].ObservedCondition)
                return false;
        return true;
    }

    private List<PassiveChangeReport>? DepositPassiveChain(string orderId, long depositRevision) =>
        passiveByDeposit.GetValueOrDefault((orderId, depositRevision));

    private static bool CanReachViaPassive(Procedure proc, string start, HashSet<string> targetConditions)
    {
        if (targetConditions.Contains(start)) return true;
        if (proc.PassiveTransitions is not { Length: > 0 } edges) return false;
        var visited = new HashSet<string>(StringComparer.Ordinal) { start };
        var queue = new Queue<string>();
        queue.Enqueue(start);
        while (queue.TryDequeue(out var cur))
        {
            foreach (var edge in edges)
            {
                if (edge.Terminal || edge.Input != cur) continue;
                if (targetConditions.Contains(edge.Output)) return true;
                if (visited.Add(edge.Output)) queue.Enqueue(edge.Output);
            }
        }
        return false;
    }

    internal bool ReportPassiveChange(PassiveChangeReport input, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(input);
        ModuleCatalog.CheckId(input.OrderId, "order");
        ModuleCatalog.CheckId(input.ObservationId, "observation");
        ModuleCatalog.CheckId(input.Source, "source");
        ModuleCatalog.CheckId(input.SiteId, "site");
        ModuleCatalog.CheckId(input.SubjectId, "subject");
        ModuleCatalog.CheckId(input.PriorCondition, "priorCondition");
        ModuleCatalog.CheckId(input.ObservedCondition, "observedCondition");
        if (input.ObserverId != null) ModuleCatalog.CheckId(input.ObserverId, "observer");

        if (passiveById.TryGetValue(input.ObservationId, out var prior))
        {
            if (prior == input) return false;
            throw new ArgumentException("Conflicting passive observation ID.");
        }

        if (!batches.TryGetValue(input.OrderId, out var b))
            throw new KeyNotFoundException($"Unknown order '{input.OrderId}'.");
        if (b.Returned != null || b.Last?.Kind == "delivered" || b.Deposit is not { } d)
            throw new ArgumentException("Passive change requires active stationary custody.");

        Require(b.DepositRevision == d.Revision && input.DepositRevision == d.Revision,
            "Stale deposit generation.");
        Require(input.Source == d.Source, "Unauthorized passive change source.");
        Require(input.Tick == tick && input.Tick >= d.Tick,
            "Passive change tick must match current clock and follow deposit.");
        Require(input.SiteId == d.SiteId && input.SubjectId == d.SubjectId && input.Quantity == d.Quantity,
            "Mismatched deposited subject, site, or quantity.");
        Require(input.PriorCondition == b.Condition && input.ObservedCondition != input.PriorCondition,
            "Mismatched prior condition or noop passive transition.");
        Require(b.Unclaimed == true || minds[b.Holder].Step?.Work?.OrderId != b.Order.OrderId,
            "Resolve the pending collection before recording a passive change.");
        Require(b.ConditionTerminal != true && (b.ConditionExpiresAt is not long curExp || tick < curExp),
            "Cannot record passive change on an expired or unrecoverable batch.");

        if (input.ObserverId is string obs)
        {
            var obsId = ids.Resolve(new(ActorId: obs));
            bool hasMind = minds.TryGetValue(obs, out var om);
            Require(obsId != null && ActorDeparted?.Invoke(obs) != true &&
                (!hasMind || (om!.RetiredAt == null && om.Place == d.SiteId)),
                "Unknown, retired, departed, or absent observer.");
            bool isHolder = b.Unclaimed != true && obs == b.Holder;
            Require(isHolder || ids.Allows(obs, "witness"), "Unauthorized observer.");
            if (input.Survey is long obsSurvey)
            {
                Require(reports.TryGetValue((obs, d.SiteId), out var of) &&
                    of.Access && of.Source == d.Source && of.Revision == obsSurvey &&
                    tick - of.Tick < World.Retention,
                    "Stale or unauthorized observer facility survey.");
            }
            else if (isHolder)
            {
                Require(reports.TryGetValue((obs, d.SiteId), out var hf) &&
                    hf.Access && hf.Source == d.Source && tick - hf.Tick < World.Retention,
                    "Observer lacks fresh site access.");
            }
        }
        else if (input.Survey is long holderSurvey)
        {
            Require(b.Unclaimed != true &&
                reports.TryGetValue((b.Holder, d.SiteId), out var hf) &&
                hf.Access && hf.Source == d.Source && hf.Revision == holderSurvey &&
                tick - hf.Tick < World.Retention,
                "Stale or unauthorized facility survey.");
        }

        var proc = procedures[(b.Order.ProcedureId, b.Order.Version)];
        var trans = proc.PassiveTransitions?.FirstOrDefault(t =>
            t.Input == input.PriorCondition && t.Output == input.ObservedCondition);
        if (trans == null)
            throw new ArgumentException("Disallowed passive condition transition.");
        if (trans.MinElapsed is long minElapsed)
        {
            long sinceTick = passiveByDeposit.TryGetValue((input.OrderId, d.Revision), out var chain) && chain.Count > 0
                ? chain[^1].Tick
                : d.Tick;
            Require(input.Tick - sinceTick >= minElapsed,
                "Passive transition occurred before minimum elapsed time.");
        }
        Require(input.ExpiresAt == null || (input.ExpiresAt.Value >= d.Tick && input.ExpiresAt.Value <= MaxTick),
            "Invalid passive expiry.");
        Require(passiveHistory.Count < 8192, "Passive observation history limit reached.");
        var existingChain = passiveByDeposit.GetValueOrDefault((input.OrderId, d.Revision));
        Require((existingChain?.Count ?? 0) < 64, "Per-deposit passive transition limit reached.");

        passiveHistory.Add(input);
        passiveById.Add(input.ObservationId, input);
        if (existingChain == null) passiveByDeposit.Add((input.OrderId, d.Revision), existingChain = []);
        existingChain.Add(input);

        bool? nextTerminal = trans.Terminal ? true : null;
        batches[input.OrderId] = b with
        {
            Condition = input.ObservedCondition,
            ConditionExpiresAt = input.ExpiresAt,
            ConditionTerminal = nextTerminal,
            LastPassiveChange = input,
            OperationProgress = null
        };

        if (b.Unclaimed != true)
        {
            WakeHolder(b.Holder);
            var hm = minds[b.Holder];
            if (hm.HelpConcerns != null)
            {
                var relieved = CheckRelief(hm, ids);
                if (!ReferenceEquals(relieved, hm)) minds[b.Holder] = relieved;
            }
        }
        else if (b.ShortageTicketId is string tid && shortages.TryGetValue(tid, out var st) &&
            st.Status == "open" && nextTerminal != true && (input.ExpiresAt is not long pe || tick < pe))
        {
            WakeEligibleShortageWorkers(st);
        }
        return true;
    }

    private void LoadPassiveChanges(PassiveChangeReport[]? saved)
    {
        if (saved == null) return;
        Require(saved.Length <= 8192, "Too many saved passive change records.");
        foreach (var r in saved)
        {
            ArgumentNullException.ThrowIfNull(r);
            ModuleCatalog.CheckId(r.OrderId, "order");
            ModuleCatalog.CheckId(r.ObservationId, "observation");
            ModuleCatalog.CheckId(r.Source, "source");
            ModuleCatalog.CheckId(r.SiteId, "site");
            ModuleCatalog.CheckId(r.SubjectId, "subject");
            ModuleCatalog.CheckId(r.PriorCondition, "priorCondition");
            ModuleCatalog.CheckId(r.ObservedCondition, "observedCondition");
            if (r.ObserverId != null) ModuleCatalog.CheckId(r.ObserverId, "observer");
            Require(r.Tick >= 0 && r.Tick <= tick && r.DepositRevision > 0 &&
                r.Quantity is > 0 and <= 10000 &&
                r.PriorCondition != r.ObservedCondition &&
                (r.ExpiresAt == null || (r.ExpiresAt.Value >= 0 && r.ExpiresAt.Value <= MaxTick)) &&
                (r.Survey == null || r.Survey > 0) &&
                sites.ContainsKey(r.SiteId) &&
                passiveById.TryAdd(r.ObservationId, r),
                "Invalid or duplicate saved passive change.");
            passiveHistory.Add(r);
            var key = (r.OrderId, r.DepositRevision);
            if (!passiveByDeposit.TryGetValue(key, out var list))
                passiveByDeposit.Add(key, list = []);
            Require(list.Count < 64, "Excess saved passive transitions per deposit.");
            list.Add(r);
        }
    }

    private void ValidateBatchConditionHistory(BatchState b)
    {
        var o = b.Order;
        Require(b.ConditionTerminal is null or true &&
            b.ConditionExpiresAt is null or (>= 0 and <= MaxTick),
            "Invalid saved condition metadata.");
        long maxDepRev = b.DepositRevision ?? 0;
        var allPassive = maxDepRev > 0 ? OrderPassiveHistory(o.OrderId, maxDepRev) : [];
        var curChain = b.Deposit is { } curDep ? DepositPassiveChain(o.OrderId, curDep.Revision) : null;
        if (b.Last == null)
        {
            Require(b.Proof == null && b.Completed == 0, "Unexpected saved order proof.");
            bool validPassiveMatch = allPassive.Count > 0 &&
                allPassive[0].PriorCondition == o.Condition &&
                allPassive[^1].ObservedCondition == b.Condition &&
                IsContiguousPassiveChain(allPassive, 0) &&
                (curChain is { Count: > 0 } ? b.LastPassiveChange == curChain[^1]
                    : b.LastPassiveChange == null || b.LastPassiveChange == allPassive[^1]);
            if (b.Condition != o.Condition || allPassive.Count > 0)
                Require(validPassiveMatch, "Invalid saved passive order condition.");
            else
                Require(b.Condition == o.Condition, "Invalid saved order condition.");
        }
        else
        {
            if (b.Proof is not { } proof)
                throw new InvalidDataException("Missing saved order proof.");
            Require(b.Last.Tick <= tick && b.Last.Step?.Work?.OrderId == o.OrderId &&
                proof.SubjectId == o.SubjectId &&
                proof.Quantity == o.Quantity && b.Last.SiteId == proof.SiteId &&
                (b.Last.Kind != "delivered" ||
                    b.Condition == o.Final && proof.Condition == b.Condition &&
                    FindEndpoint(ActiveEndpoints(b), b.Last.SiteId) != null && proof.Failure == null),
                "Invalid saved order receipt.");
            if (proof.Condition != b.Condition)
            {
                bool validSuffix = false;
                if (allPassive.Count > 0 &&
                    (curChain is { Count: > 0 } ? b.LastPassiveChange == curChain[^1]
                        : b.LastPassiveChange == null || b.LastPassiveChange == allPassive[^1]))
                {
                    for (int k = allPassive.Count - 1; k >= 0; k--)
                    {
                        if (allPassive[k].Tick < b.Last.Tick) break;
                        if (allPassive[k].PriorCondition == proof.Condition &&
                            allPassive[^1].ObservedCondition == b.Condition &&
                            IsContiguousPassiveChain(allPassive, k))
                        {
                            validSuffix = true;
                            break;
                        }
                    }
                }
                Require(validSuffix, "Invalid saved passive order receipt condition.");
            }
        }
    }

    private void ValidatePassiveChangesAfterBatches()
    {
        var lastHistByOrder = new Dictionary<string, PassiveChangeReport>(StringComparer.Ordinal);
        foreach (var r in passiveHistory)
        {
            if (lastHistByOrder.TryGetValue(r.OrderId, out var prev))
                Require(r.DepositRevision >= prev.DepositRevision && r.Tick >= prev.Tick,
                    "Out-of-order saved passive history.");
            lastHistByOrder[r.OrderId] = r;
        }

        var prevEndByOrder = new Dictionary<string, (long Tick, bool Terminal)>(StringComparer.Ordinal);
        foreach (var kv in passiveByDeposit.OrderBy(x => x.Key.OrderId, StringComparer.Ordinal).ThenBy(x => x.Key.DepositRevision))
        {
            var (orderId, depRev) = kv.Key;
            var chain = kv.Value;
            if (!batches.TryGetValue(orderId, out var b))
                throw new InvalidDataException("Saved passive change references unknown order.");
            var o = b.Order;
            var proc = procedures[(o.ProcedureId, o.Version)];
            Require(depRev <= (b.DepositRevision ?? 0), "Saved passive change exceeds deposit generation.");
            if (prevEndByOrder.TryGetValue(orderId, out var prevGen))
                Require(!prevGen.Terminal && chain[0].Tick >= prevGen.Tick,
                    "Saved passive change regressed across deposit generations.");
            string originSite = chain[0].SiteId;
            PassiveTransition? prevTrans = null;
            for (int i = 0; i < chain.Count; i++)
            {
                var r = chain[i];
                var trans = proc.PassiveTransitions?.FirstOrDefault(t =>
                    t.Input == r.PriorCondition && t.Output == r.ObservedCondition);
                Require(trans != null &&
                    r.SubjectId == o.SubjectId &&
                    r.Quantity == o.Quantity &&
                    r.Source == (o.Source ?? o.Authority) &&
                    r.SiteId == originSite &&
                    (r.ExpiresAt == null || r.ExpiresAt.Value <= MaxTick),
                    "Saved passive change violates order or procedure.");
                if (i > 0)
                {
                    Require(!prevTrans!.Terminal &&
                        (chain[i - 1].ExpiresAt is not long prevExp || r.Tick < prevExp) &&
                        r.PriorCondition == chain[i - 1].ObservedCondition &&
                        r.Tick >= chain[i - 1].Tick &&
                        (trans!.MinElapsed == null || r.Tick - chain[i - 1].Tick >= trans.MinElapsed.Value),
                        "Discontinuous saved passive transition chain.");
                }
                prevTrans = trans;
            }
            prevEndByOrder[orderId] = (chain[^1].Tick, prevTrans!.Terminal);
        }

        foreach (var b in batches.Values)
        {
            if (b.LastPassiveChange is { } lpc)
            {
                Require(passiveById.TryGetValue(lpc.ObservationId, out var rec) &&
                    rec == lpc && lpc.OrderId == b.Order.OrderId,
                    "Unknown saved last passive change.");
                if (b.Deposit is { } curDep)
                {
                    if (DepositPassiveChain(b.Order.OrderId, curDep.Revision) is { Count: > 0 } curChain)
                        Require(curChain[^1] == lpc, "Mismatched current deposit passive change.");
                    else
                        Require(lpc.DepositRevision < curDep.Revision, "Unexpected saved deposit passive change.");
                }
                var proc = procedures[(b.Order.ProcedureId, b.Order.Version)];
                var trans = proc.PassiveTransitions?.FirstOrDefault(t =>
                    t.Input == lpc.PriorCondition && t.Output == lpc.ObservedCondition);
                Require(trans != null &&
                    b.Condition == lpc.ObservedCondition &&
                    b.ConditionExpiresAt == lpc.ExpiresAt &&
                    b.ConditionTerminal == (trans.Terminal ? true : null),
                    "Mismatched saved passive condition metadata.");
            }
            else
            {
                Require(b.ConditionExpiresAt == null && b.ConditionTerminal == null,
                    "Unexpected condition expiry or terminal flag without passive change.");
            }
        }
    }
}
