namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    // Projections and confirmations use the same decay, bounds and per-batch effects.
    private LevelState[]? ApplyNeedEffects(string actorId, LevelState[] before, NeedEffect[]? effects, long at, bool clampUnderflow = false)
    {
        if (effects == null) return before;
        var next = before.ToArray();
        foreach (var effect in effects)
        {
            int i = Array.FindIndex(before, l => l.NeedId == effect.NeedId);
            if (i < 0) return null;
            var updated = ApplyDeltaToLevel(actorId, before[i], at, effect.Delta, clampUnderflow, out _);
            if (updated == null) return null;
            next[i] = updated;
        }
        return next;
    }

    private LevelState[]? OperationLevels(string actorId, LevelState[] before, Operation? op, long at) =>
        ApplyNeedEffects(actorId, before, op?.Effects, at);

    private void CheckWork(Mind m,PendingStep step,BatchState b)
    {
        var w=step.Work!;
        var o=b.Order;
        var effEndpointRev=EffectiveEndpointRevision(b);
        bool validWorkDeadline=o.Endpoints==null
            ? w.EndpointRevision==null && w.EndpointDeadline==null && step.DueTick<=o.Deadline
            : w.EndpointRevision is long wRev && wRev>=0 && wRev<=effEndpointRev!.Value &&
              (wRev<effEndpointRev.Value || w.EndpointDeadline==b.EndpointDeadline) &&
              (w.EndpointDeadline==null || w.EndpointDeadline.Value is >0 and <=MaxTick) &&
              step.DueTick<=(w.EndpointDeadline??o.Deadline);
        Require(b.Unclaimed!=true && HostExecutes(m) && step.ActionId==null && step.Setting==null && step.TargetId==null &&
            step.Destination==m.Place && b.Holder==m.Profile.ActorId && step.Cargo==Cargo(b.Holder) &&
            step.Token==TripToken(m,step) && w.OrderId==o.OrderId && w.SubjectId==o.SubjectId &&
            w.Quantity==o.Quantity && w.Input==b.Condition && w.ProcedureId==o.ProcedureId && w.Version==o.Version &&
            w.Assignment==b.Assignment && w.Started>=0 && w.Started<=tick && validWorkDeadline &&
            b.ConditionTerminal!=true && (b.ConditionExpiresAt is not long ce || (w.Started<ce && step.DueTick<ce)) &&
            w.Identity>0 && reports.TryGetValue((b.Holder,m.Place),out var f) &&
            f.Source==w.Source && w.Source==(o.Source??o.Authority) && w.Survey>0 && w.Survey<=f.Revision,"Invalid work binding.");
        Require((b.Deposit!=null)==(w.Pickup!=null),"Invalid custody.");
        if (w.Pickup is {} pickup)
        {
            Require(w.CheckpointId==null,"Unexpected checkpoint on pickup step.");
            CheckPickup(b,pickup);
            Require(pickup.State=="ready" && pickup.SiteId==m.Place && pickup.Survey==w.Survey &&
                pickup.Tick<=w.Started && b.Pickup!=null && pickup.Revision<=b.Pickup.Revision &&
                step.Purpose=="collect" && w.Operation==null && w.Input==w.Output && w.Tool==null &&
                w.Tools==null && w.Target==null && w.InputReservations==null && w.Units==0 &&
                w.EffectProof==null && step.DueTick==w.Started+1,"Invalid pickup.");
            var liveCap=ActiveClaimForOrder(b.Order.OrderId);
            Require(w.CapacityClaim==null ? liveCap==null : liveCap!=null && liveCap.State=="deposited" &&
                liveCap.DepositRevision==pickup.DepositRevision && w.CapacityClaim==(liveCap with { Revoked=null }),
                "Invalid pickup capacity binding.");
        }
        else if (w.Operation==null)
        {
            var depEp=o.Endpoints==null ? null : FindEndpoint(ActiveEndpoints(b),m.Place);
            bool validPlace=o.Endpoints==null
                ? m.Place==o.Destination
                : (w.EndpointRevision==effEndpointRev ? depEp!=null && !retiredSites.Contains(m.Place) : sites.ContainsKey(m.Place));
            Require(step.Purpose=="deliver" && validPlace && w.Input==o.Final && w.Output==o.Final &&
                w.CheckpointId==null && w.Tool==null && w.Tools==null && w.Target==null &&
                w.InputReservations==null && w.Units==0 && w.EffectProof==null && step.DueTick==w.Started+1,"Invalid delivery.");
            bool expectCap=o.Endpoints!=null &&
                (w.EndpointRevision==effEndpointRev ? depEp?.Capacity!=null : w.CapacityClaim!=null);
            if (expectCap)
            {
                Require(w.CapacityClaim is {} dc && dc.OrderId==o.OrderId && dc.ActorId==b.Holder &&
                    dc.OperationId==null && dc.Assignment==b.Assignment && dc.SiteId==m.Place &&
                    dc.State=="active" && dc.DepositRevision==null && dc.Revoked==null &&
                    capacityClaims.TryGetValue(dc.ClaimId,out var liveCap) && liveCap.State=="active" &&
                    dc==(liveCap with { Revoked=null }) &&
                    capacityReports.TryGetValue((dc.SiteId,dc.CapacityId),out var cap) &&
                    cap.Source==w.Source && dc.CapacityRevision<=cap.Revision &&
                    (w.EndpointRevision<effEndpointRev ||
                     (depEp?.Capacity is {} capReq && CapacityMatches(cap,capReq.CapacityId) &&
                      dc.Slots==RequiredCapacitySlots(capReq,o.Quantity))),
                    "Invalid delivery capacity binding.");
            }
            else
                Require(w.CapacityClaim==null && ActiveClaimForOrder(b.Order.OrderId)==null,
                    "Invalid delivery capacity binding.");
        }
        else
        {
            if (procedures[(w.ProcedureId,w.Version)].Operations.FirstOrDefault(r=>r.Id==w.Operation) is not { } op)
                throw new ArgumentException("Invalid operation.");
            if (w.CheckpointId is string cpId)
            {
                if (b.OperationProgress is not { View.State: "ready" } prog ||
                    prog.View.CheckpointId!=cpId || prog.View.OperationId!=op.Id || op.Resumable!=true)
                    throw new ArgumentException("Invalid or inactive resumed operation checkpoint.");
                Require(step.Purpose=="operate" && op.Tool==w.Tool &&
                    (op.Tools==null ? w.Tools==null : w.Tools!=null && op.Tools.SequenceEqual(w.Tools,StringComparer.Ordinal)) &&
                    w.Input==prog.View.IntermediateCondition && w.Output==op.Output &&
                    w.EffectProof==(prog.View.RemainingEffects==null?null:Hash(prog.View.RemainingEffects)) &&
                    step.DueTick==w.Started+prog.View.RemainingDuration && w.Started>=op.Start &&
                    step.DueTick<=(op.End??MaxTick),"Invalid resumed operation.");
                if (op.Inputs is { } bomInputs)
                {
                    var expected=new List<(string ResourceId,int Units)>();
                    for (int idx=0;idx<bomInputs.Length;idx++)
                    {
                        int rem=prog.View.RemainingInputs![idx].Units;
                        if (rem>0) expected.Add((bomInputs[idx].ResourceId,rem));
                    }
                    if (expected.Count==0)
                    {
                        Require(w.Target==null && w.Units==0 && w.InputReservations==null,
                            "Unexpected reservations for already-consumed resumed bill of materials.");
                    }
                    else
                    {
                        if (w.Target!=null || w.Units!=0 || w.InputReservations is not { } res || res.Length!=expected.Count)
                            throw new ArgumentException("Invalid resumed operation bill of materials.");
                        var seenTargets=new HashSet<string>(StringComparer.Ordinal);
                        for (int i=0;i<expected.Count;i++)
                        {
                            var req=expected[i];
                            var got=res[i];
                            Require(got!=null && seenTargets.Add(got.TargetId) && got.ResourceId==req.ResourceId &&
                                got.Units==req.Units && Map.HasTarget(m.Place,got.TargetId) &&
                                targets.TryGetValue(got.TargetId,out var stock) && stock.Last.ResourceId==got.ResourceId,
                                "Invalid resumed operation bill of materials.");
                        }
                    }
                }
                else
                {
                    Require(w.InputReservations==null && w.Units==prog.View.RemainingUnits &&
                        (prog.View.RemainingUnits==0 ? w.Target==null :
                        w.Target!=null && Map.HasTarget(m.Place,w.Target) &&
                        targets[w.Target].Last.ResourceId==op.Resource),"Invalid resumed operation inputs.");
                }
            }
            else
            {
                Require(b.OperationProgress is not { View.State: "paused" or "ready" },
                    "Resume or abandon active operation progress first.");
                Require(step.Purpose=="operate" && op.Tool==w.Tool &&
                    (op.Tools==null ? w.Tools==null : w.Tools!=null && op.Tools.SequenceEqual(w.Tools,StringComparer.Ordinal)) &&
                    w.Input==op.Input && w.Output==op.Output &&
                    w.EffectProof==(op.Effects==null?null:Hash(op.Effects)) &&
                    step.DueTick==w.Started+op.Duration && w.Started>=op.Start && step.DueTick<=(op.End??MaxTick),"Invalid operation.");
                if (op.Inputs is { } bomInputs)
                {
                    if (w.Target!=null || w.Units!=0 || w.InputReservations is not { } res || res.Length!=bomInputs.Length)
                        throw new ArgumentException("Invalid operation bill of materials.");
                    var seenTargets=new HashSet<string>(StringComparer.Ordinal);
                    for (int i=0;i<bomInputs.Length;i++)
                    {
                        var req=bomInputs[i];
                        var got=res[i];
                        Require(got!=null && seenTargets.Add(got.TargetId) && got.ResourceId==req.ResourceId &&
                            got.Units==req.Units*o.Quantity && Map.HasTarget(m.Place,got.TargetId) &&
                            targets.TryGetValue(got.TargetId,out var stock) && stock.Last.ResourceId==got.ResourceId,
                            "Invalid operation bill of materials.");
                    }
                }
                else
                {
                    Require(w.InputReservations==null && w.Units==op.Units*o.Quantity &&
                        (op.Resource==null ? w.Target==null :
                        w.Target!=null && Map.HasTarget(m.Place,w.Target) &&
                        targets[w.Target].Last.ResourceId==op.Resource),"Invalid operation.");
                }
            }
            if (op.Capacity is {} capReq)
            {
                Require(w.CapacityClaim is {} wc && wc.OrderId==o.OrderId && wc.ActorId==b.Holder &&
                    wc.OperationId==op.Id && wc.Assignment==b.Assignment && wc.SiteId==m.Place &&
                    wc.Slots==RequiredCapacitySlots(capReq,o.Quantity) && wc.State=="active" &&
                    wc.DepositRevision==null && wc.Revoked==null &&
                    capacityClaims.TryGetValue(wc.ClaimId,out var liveCap) && liveCap.State=="active" &&
                    wc==(liveCap with { Revoked=null }) &&
                    capacityReports.TryGetValue((wc.SiteId,wc.CapacityId),out var cap) &&
                    CapacityMatches(cap,capReq.CapacityId) && cap.Source==w.Source &&
                    wc.CapacityRevision<=cap.Revision,
                    "Invalid operation capacity claim.");
            }
            else
                Require(w.CapacityClaim==null,"Unexpected operation capacity claim.");
        }
    }

    private string SettleWork(Mind m,PendingStep step,HostResult receipt,ActorIdentities ids,
        CancellationRecord? cancellation=null)
    {
        var w=step.Work!;
        var b=batches[w.OrderId];
        CheckWork(m,step,b);
        var proof=receipt.Work??throw new ArgumentException("Work requires physical evidence.");
        string who=b.Holder;
        var current=reports[(who,m.Place)];
        bool success=receipt.Success;
        var person=actors[who];
        var levels=person.Levels;
        bool collected=success && w.Pickup!=null;
        bool delivered=success && !collected && w.Operation==null;
        Require(proof.SiteId==m.Place && proof.SubjectId==w.SubjectId && proof.OrderId==w.OrderId &&
            proof.Quantity==w.Quantity && proof.Source==w.Source,"Mismatched receipt.");
        if (success)
        {
            var op=w.Operation==null ? null : procedures[(w.ProcedureId,w.Version)].Operations.First(r=>r.Id==w.Operation);
            var end=op?.End;
            var stepEffects=w.Operation!=null && w.CheckpointId!=null
                ? b.OperationProgress!.View.RemainingEffects : op?.Effects;
            levels=ApplyNeedEffects(who,levels,stepEffects,tick,receipt.ClampNeedUnderflow==true)??throw new ArgumentException("Insufficient reserve on completion.");
            Require(b.ConditionTerminal!=true && (b.ConditionExpiresAt is not long condExp || tick<condExp),
                "Expired or unrecoverable batch cannot succeed. Refuse and return custody.");
            Require(tick<=EffectiveDeadline(b) && tick<=(end??MaxTick) &&
                (!delivered || (w.EndpointRevision==EffectiveEndpointRevision(b) && CanDeliverToEndpoint(b,m.Place))) &&
                proof.Failure==null && proof.Condition==w.Output && current.Revision==w.Survey &&
                current.Access && RegionFacilityBlocked?.Invoke(who, m.Place) != true && (!delivered || current.Accepting) &&
                (!collected || b.Pickup==w.Pickup) &&
                ids.Resolve(new(ActorId:who))!.Revision==w.Identity &&
                (w.Target==null || detachedAt.GetValueOrDefault(w.Target)<=(step.MapRevision??0)) &&
                (w.InputReservations==null || w.InputReservations.All(r=>detachedAt.GetValueOrDefault(r.TargetId)<=(step.MapRevision??0))),
                "Changed permission, input, facility or outcome. Reconcile before proceeding.");
            if (w.Pickup==null && w.CapacityClaim is {} wc)
            {
                var liveCap=capacityClaims[wc.ClaimId];
                var cap=capacityReports[(liveCap.SiteId,liveCap.CapacityId)];
                Require(liveCap.Revoked!=true && CapacityPermitted(cap,who) &&
                    OccupiedSlots(liveCap.SiteId,liveCap.CapacityId)<=cap.Slots,
                    "Changed permission, capacity, facility or outcome. Reconcile before proceeding.");
            }
        }
        else
        {
            Require(proof.Failure is "destinationFull" or "unavailable" or "access" or "changed" or "interrupted" &&
                (proof.Condition==w.Input || (w.CheckpointId==null && w.Pickup==null && proof.Failure=="changed" && proof.Condition!=b.Order.Final &&
                 (b.ConditionExpiresAt is not long exp || tick<exp) &&
                 procedures[(w.ProcedureId,w.Version)].Operations.Any(r=>r.Input==proof.Condition))),
                "Supply a confirmed refusal or changed input condition.");
        }
        string kind=cancellation!=null?"cancelled":collected?"collected":delivered?"delivered":success?"processed":"refused";
        WorkFact? fact=null;
        if (proof.Witness is string witness)
        {
            ids.Require(witness,"witness");
            Require(minds.TryGetValue(witness,out var observer) && observer.RetiredAt==null &&
                observer.Place==m.Place && (witness==who || observer.Step==null),"Witness was not present.");
            fact=new(witness,who,w.OrderId,w.SubjectId,w.Quantity,m.Place,tick,proof.Condition,kind,w.Source);
        }
        if (replenishingTargets.Count > 0)
        {
            if (w.InputReservations is { } repRes)
                foreach (var r in repRes)
                    MaterializeTargetAt(r.TargetId, tick);
            if (w.Target is string repTarget)
                MaterializeTargetAt(repTarget, tick);
        }
        if (w.InputReservations is { } reservations)
        {
            foreach (var r in reservations)
            {
                Require(targets.TryGetValue(r.TargetId,out var stock) && stock.Reserved>=r.Units &&
                    (!success || stock.Units>=r.Units),"Lost reserved input.");
            }
        }
        if (w.Target is string preTarget)
        {
            Require(targets.TryGetValue(preTarget,out var preStock) && preStock.Reserved>=w.Units,"Lost reserved input.");
        }
        if (w.InputReservations is { } resToApply)
        {
            foreach (var r in resToApply)
            {
                var stock=targets[r.TargetId];
                targets[r.TargetId]=stock with { Reserved=stock.Reserved-r.Units,Units=stock.Units-(success?r.Units:0) };
            }
        }
        if (w.Target is string target)
        {
            var stock=targets[target];
            targets[target]=stock with { Reserved=stock.Reserved-w.Units,Units=stock.Units-(success?w.Units:0) };
        }
        if (levels != person.Levels)
        {
            BeforeNeedMutation?.Invoke(who, tick);
            actors[who] = person with { Levels = levels };
        }
        if (b.ShortageTicketId is string tid)
        {
            var st=shortages[tid];
            if (delivered)
                shortages[tid]=st with { Status="delivered",ClaimExpiresAt=null,LastTimeoutActor=null,LastTimeoutTick=null };
            else if (success && w.Operation!=null && st.ClaimExpiresAt!=null)
                shortages[tid]=st with { ClaimExpiresAt=null };
        }
        if (delivered) carrying.Remove(who);
        bool clearPassive=(success && w.Operation!=null) || proof.Condition!=b.Condition;
        batches[w.OrderId]=b with { Condition=proof.Condition,Completed=b.Completed+(success && w.Operation!=null?1:0),
            Deposit=collected?null:b.Deposit,Pickup=collected?null:b.Pickup,
            Last=new(who,tick,kind,m.Place,step),Proof=proof,Fact=fact??b.Fact,Cancellation=cancellation,
            OperationProgress=success && (w.Operation!=null || delivered) ? null : b.OperationProgress,
            ConditionExpiresAt=clearPassive?null:b.ConditionExpiresAt,
            ConditionTerminal=clearPassive?null:b.ConditionTerminal,
            LastPassiveChange=clearPassive?null:b.LastPassiveChange };
        if (w.Pickup==null && w.CapacityClaim is {} doneClaim)
        {
            var liveCap=capacityClaims[doneClaim.ClaimId];
            if (w.Operation!=null && success && liveCap.Scope=="custody")
                capacityClaims[liveCap.ClaimId]=liveCap with { State="held" };
            else
            {
                capacityClaims.Remove(liveCap.ClaimId);
                WakeCapacityWaiters(liveCap.SiteId);
            }
        }
        else if (collected)
        {
            ReleaseOrderCapacityClaim(w.OrderId);
        }
        if (shortages.Count>0 && (w.Target!=null || w.InputReservations!=null)) EvaluateThresholdShortages();
        if (w.Operation!=null && cancellation==null &&
            procedures[(w.ProcedureId,w.Version)].Operations.First(r=>r.Id==w.Operation).Family is string opFam)
            RecordFamilyOutcome(who,opFam,success,tick);
        if (TrackWorkCompletions && success && cancellation == null && (w.Operation != null || delivered))
        {
            var rec = new WorkCompletionRecord(w.OrderId, step.Token, who, w.Quantity, tick, w.Operation);
            if (workCompletions.TryAdd((w.OrderId, step.Token), rec))
                workCompletionOrder.Add(rec);
        }
        return kind;
    }

    internal int? RuntimeRetainSettledOrders { get; set; }

    // The slots that must stay. With the setting off every order does.
    private int OrdersInUse => ReservedBatchSlots - (OrderLimit.On(RuntimeRetainSettledOrders) ? SettledWorkSlots(false).Count : 0);

    private static bool IsFinished(BatchState b) => (b.Returned != null || b.Last?.Kind == "delivered") && b.Unclaimed != true;

    private List<(long SettledAt, string OrderId, string Key, bool IsBatch)> SettledWorkSlots(bool requireShortageSlot)
    {
        HashSet<string>? pinned = null;
        HashSet<string>? activeCarrying = null;
        List<(long SettledAt, string OrderId, string Key, bool IsBatch)> candidates = [];

        void EnsureIndexes()
        {
            if (pinned != null) return;
            pinned = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in minds.Values)
            {
                if (m.Step?.Work?.OrderId is string swid) pinned.Add(swid);
                if (m.LastReceipt?.Work?.OrderId is string lrwid) pinned.Add(lrwid);
                if (m.LastResult?.Step?.Work?.OrderId is string lswid) pinned.Add(lswid);
                if (m.HelpConcerns != null)
                {
                    foreach (var hc in m.HelpConcerns)
                        if (hc.Policy.OrderId is string hcoid) pinned.Add(hcoid);
                }
            }
            foreach (var c in capacityClaims.Values) pinned.Add(c.OrderId);
            // The host can still report a skill gain for work finished in this tick.
            foreach (var wc in workCompletionOrder)
                if (wc.Tick >= tick) pinned.Add(wc.OrderId);
            // Within one tick a reused order ID gets the same claim, so a repeated release would hit the new order.
            foreach (var r in releasedCapacityClaims.Values)
                if (r.ReleasedAt >= tick) pinned.Add(r.Receipt.OrderId);
            foreach (var a in assets.Values)
                if (a.ActiveLoan?.DueOnOrderId is string doid) pinned.Add(doid);
            activeCarrying = new HashSet<string>(carrying.Values, StringComparer.Ordinal);
        }

        foreach (var b in batches.Values)
        {
            string oid = b.Order.OrderId;
            if (b.Deposit != null) continue;
            bool settled;
            long settledAt;
            if (b.ShortageTicketId is string tid)
            {
                if (!shortages.TryGetValue(tid, out var st) ||
                    st.Status is not ("delivered" or "returned" or "cancelled" or "expired"))
                    continue;
                settled = IsFinished(b) ||
                          (b.Unclaimed == true && st.Status is "cancelled" or "expired");
                settledAt = st.Status == "cancelled" && st.LastCancel != null
                    ? st.LastCancel.Tick
                    : (b.ReturnedAt ?? b.Last?.Tick ?? EffectiveDeadline(b));
            }
            else
            {
                if (requireShortageSlot) continue;
                settled = IsFinished(b);
                settledAt = b.ReturnedAt ?? b.Last?.Tick ?? EffectiveDeadline(b);
            }
            if (!settled) continue;
            EnsureIndexes();
            if (activeCarrying!.Contains(oid) || pinned!.Contains(oid)) continue;
            candidates.Add((settledAt, oid, oid, true));
        }

        foreach (var st in shortages.Values)
        {
            string oid = st.Order.OrderId;
            if (batches.ContainsKey(oid) || st.Claimant != null ||
                st.Status is not ("cancelled" or "expired"))
                continue;
            EnsureIndexes();
            if (pinned!.Contains(oid)) continue;
            long settledAt = st.LastCancel?.Tick ?? EffectiveShortageDeadline(st);
            candidates.Add((settledAt, oid, st.Order.TicketId, false));
        }
        return candidates;
    }

    private void PruneSettledWorkSlots(int retain, bool requireShortageSlot)
    {
        var candidates = SettledWorkSlots(requireShortageSlot);
        if (candidates.Count == 0) return;
        int neededForSlot = requireShortageSlot
            ? Math.Max(0, shortages.Count - (MaxOrders - 1))
            : Math.Max(0, Math.Max(ReservedBatchSlots, batches.Count) - (MaxOrders - 1));
        int toRemove = Math.Min(candidates.Count, Math.Max(Math.Max(0, candidates.Count - retain), neededForSlot));
        if (toRemove == 0) return;

        candidates.Sort((a, b) =>
        {
            int c = a.SettledAt.CompareTo(b.SettledAt);
            return c != 0 ? c : string.CompareOrdinal(a.OrderId, b.OrderId);
        });

        HashSet<string>? evictedBatchIds = null;
        for (int i = 0; i < toRemove; i++)
        {
            var (_, _, key, isBatch) = candidates[i];
            if (isBatch)
            {
                var b = batches[key];
                batches.Remove(key);
                subjects.Remove(b.Order.SubjectId);
                if (b.CheckpointHistory is { } cpHist)
                {
                    foreach (string cpId in cpHist)
                        usedOperationCheckpoints.Remove(cpId);
                }
                if (passiveHistory.Count > 0 || releasedCapacityClaims.Count > 0 || workCompletions.Count > 0)
                {
                    evictedBatchIds ??= new HashSet<string>(StringComparer.Ordinal);
                    evictedBatchIds.Add(key);
                }
                if (b.ShortageTicketId is string tid && shortages.Remove(tid, out var st))
                {
                    shortagesByOrderId.Remove(key);
                    shortageOrderIds.Remove(key);
                    subjects.Remove(st.Order.SubjectId);
                }
            }
            else
            {
                var st = shortages[key];
                shortages.Remove(key);
                shortagesByOrderId.Remove(st.Order.OrderId);
                shortageOrderIds.Remove(st.Order.OrderId);
                subjects.Remove(st.Order.SubjectId);
            }
        }

        if (evictedBatchIds != null && passiveHistory.Count > 0)
        {
            for (int i = passiveHistory.Count - 1; i >= 0; i--)
            {
                if (evictedBatchIds.Contains(passiveHistory[i].OrderId))
                {
                    passiveById.Remove(passiveHistory[i].ObservationId);
                    passiveHistory.RemoveAt(i);
                }
            }
            foreach (var k in passiveByDeposit.Keys.Where(k => evictedBatchIds.Contains(k.OrderId)).ToArray())
                passiveByDeposit.Remove(k);
        }
        if (evictedBatchIds != null && releasedCapacityClaims.Count > 0)
            foreach (var r in releasedCapacityClaims.Values.Where(r => evictedBatchIds.Contains(r.Receipt.OrderId)).ToArray())
                releasedCapacityClaims.Remove(r.ClaimId);
        if (evictedBatchIds != null && workCompletions.Count > 0)
            workCompletionOrder.RemoveAll(wc =>
            {
                if (!evictedBatchIds.Contains(wc.OrderId)) return false;
                if (SkillGranted?.Invoke($"{wc.OrderId}/{wc.Token}") != true)
                    return workCompletions.Remove((wc.OrderId, wc.Token));
                keptCompletionOrders.Add(wc.OrderId);
                return false;
            });
    }

    private WorkImage? CaptureWork()
    {
        if (procedures.Count==0 && reports.Count==0 && shortages.Count==0 && capacityReports.Count==0 &&
            passiveHistory.Count==0) return null;
        var image=new WorkImage(procedures.Values.OrderBy(x=>x.Id,StringComparer.Ordinal).ThenBy(x=>x.Version).ToArray(),
            reports.Values.OrderBy(x=>x.ActorId,StringComparer.Ordinal).ThenBy(x=>x.SiteId,StringComparer.Ordinal).ToArray(),
            batches.Values.OrderBy(x=>x.Order.OrderId,StringComparer.Ordinal).ToArray(),"")
        {
            Completions = workCompletionOrder.Count == 0 ? null : workCompletionOrder.ToArray(),
            ShortagePool = shortages.Count == 0 ? null : shortages.Values.OrderBy(x => x.Order.TicketId, StringComparer.Ordinal).ToArray(),
            Capacities = capacityReports.Count == 0 ? null : capacityReports.Values
                .OrderBy(x => x.SiteId, StringComparer.Ordinal)
                .ThenBy(x => x.CapacityId, StringComparer.Ordinal)
                .Select(CopyCapacityReport)
                .ToArray(),
            CapacityClaims = capacityClaims.Count == 0 ? null : capacityClaims.Values
                .OrderBy(x => x.ClaimId, StringComparer.Ordinal)
                .ToArray(),
            ReleasedCapacities = releasedCapacityClaims.Count == 0 ? null : releasedCapacityClaims.Values
                .OrderBy(x => x.ClaimId, StringComparer.Ordinal)
                .ToArray(),
            PassiveChanges = passiveHistory.Count == 0 ? null : passiveHistory.ToArray()
        };
        return image with { Digest=WorkDigest(image) };
    }

    private string WorkDigest(WorkImage image)
    {
        var receipts=minds.Values.Where(m=>m.LastReceipt?.Work!=null || m.LastResult?.Kind is "cancelled" or "checkpointed")
            .OrderBy(m=>m.Profile.ActorId,StringComparer.Ordinal).Select(m=>new { m.LastReceipt,m.LastResult });
        return Hash(new { world,image,receipts });
    }

    private void RestoreWork(WorkImage? saved)
    {
        usedOperationCheckpoints.Clear();
        if (saved!=null)
        {
            var image=saved with { Digest="" };
            Require(saved.Digest==WorkDigest(image) && image.Reports.Length<=8192 &&
                image.Batches.Length<=4096,"Invalid order checkpoint.");
            foreach (var p in image.Procedures) Require(DefineProcedure(p),"Duplicate procedure.");
            foreach (var f in image.Reports)
            {
                CheckReport(f);
                Require(reports.TryAdd((f.ActorId,f.SiteId),f),"Duplicate report.");
            }
            RestoreCapacities(image.Capacities);
            LoadPassiveChanges(image.PassiveChanges);
            RestoreShortages(image.ShortagePool);
            foreach (var b in image.Batches)
            {
                var o=b.Order;
                CheckOrder(o);
                ValidateBatchEndpoints(b);
                CheckDeposit(b,restoring:true);
                CheckCancellation(b);
                ValidateOperationProgress(b);
                if (b.Last?.Step is { } bStep) ValidateStepAttribution(bStep);
                Require(subjects.Add(o.SubjectId) && batches.TryAdd(o.OrderId,b) && b.Completed>=0 &&
                    minds.ContainsKey(b.Holder),"Invalid saved custody.");
                if (b.ShortageTicketId is string tid)
                {
                    if (!shortages.TryGetValue(tid,out var st))
                        throw new ArgumentException("Unknown saved shortage ticket.");
                    Require(MatchesShortageOrder(o,st.Order) && MatchesShortageEndpoints(b,st) &&
                        (b.Transfer==null ? b.Assignment==st.BatchAssignment :
                        b.Transfer.OrderId==o.OrderId && b.Transfer.Recipient==b.Holder && b.Assignment>0 &&
                        b.Transfer.Revision==b.Assignment && b.Transfer.Revision==st.BatchAssignment &&
                        b.Transfer.Authority==o.Authority),"Invalid saved shortage custody.");
                    if (b.Unclaimed==true)
                    {
                        Require(b.Returned==null && b.Last?.Kind!="delivered" &&
                            st.Status is "open" or "expired" or "cancelled" && st.Claimant==null &&
                            (b.PickupSiteId==null || b.Deposit==null && sites.ContainsKey(b.PickupSiteId) &&
                                !retiredSites.Contains(b.PickupSiteId)),
                            "Invalid unclaimed shortage batch.");
                    }
                    else Require(b.Unclaimed==null && b.PickupSiteId==null,"Invalid batch claim flag.");
                }
                else
                {
                    Require(b.Unclaimed==null && b.PickupSiteId==null &&
                        (b.Transfer==null ? b.Holder==o.ActorId && b.Assignment==0 :
                        b.Transfer.OrderId==o.OrderId && b.Transfer.Recipient==b.Holder && b.Assignment>0 &&
                        b.Transfer.Revision==b.Assignment && b.Transfer.Authority==o.Authority),"Invalid saved custody.");
                }
                ValidateBatchConditionHistory(b);
                if (b.Returned is {} back)
                    Require(b.Unclaimed!=true && b.Last?.Kind!="delivered" && back.ActorId==b.Holder && back.OrderId==o.OrderId &&
                        back.Assignment==b.Assignment && back.Authority==o.Authority && back.Condition==b.Condition &&
                        back.DepositRevision==b.DepositRevision &&
                        (b.ReturnedAt==null || (b.ReturnedAt is >=0 and long rAt && rAt<=tick && (b.Last==null || rAt>=b.Last.Tick))) &&
                        (back.ReclaimedBy==null || back.DepositRevision!=null && back.ReclaimedBy==(o.Source??o.Authority)) &&
                        back.Quantity==o.Quantity && back.SubjectId==o.SubjectId && sites.ContainsKey(back.SiteId),"Bad return.");
                else
                {
                    Require(b.ReturnedAt==null,"Unexpected return tick.");
                    if (b.Last?.Kind!="delivered" && b.Unclaimed!=true)
                        Require(HostExecutes(minds[b.Holder]) && minds[b.Holder].RetiredAt==null &&
                            carrying.TryAdd(b.Holder,o.OrderId),"Conflicting custody.");
                }
            }
            ValidateShortagesAfterBatches();
            ValidatePassiveChangesAfterBatches();
            RestoreCapacityClaims(image.CapacityClaims,image.ReleasedCapacities);
            if (image.Completions is { } comps)
            {
                var deliveredCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                var opCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var rec in comps)
                {
                    ArgumentNullException.ThrowIfNull(rec);
                    // A skill receipt is "order/token". Order IDs may hold a slash, tokens never do, so each receipt names one order.
                    Require(ModuleCatalog.ValidId(rec.OrderId) && ModuleCatalog.ValidId(rec.Token) && !rec.Token.Contains('/') &&
                        ModuleCatalog.ValidId(rec.ActorId) && (rec.OperationId == null || ModuleCatalog.ValidId(rec.OperationId)) &&
                        rec.Quantity is > 0 and <= 10000 && rec.Tick >= 0 && rec.Tick <= tick, "Invalid saved completion record.");
                    if (!minds.ContainsKey(rec.ActorId) || batches.TryGetValue(rec.OrderId, out var b) &&
                        rec.Quantity != b.Order.Quantity)
                        throw new InvalidDataException("Invalid saved completion order reference.");
                    if (b == null)
                    {
                        // The session loader refuses the save unless a recorded skill gain relies on this completion.
                        Require(!shortageOrderIds.Contains(rec.OrderId), "Saved completion conflicts with a shortage order.");
                        keptCompletionOrders.Add(rec.OrderId);
                    }
                    else if (rec.OperationId == null)
                    {
                        Require(b.Last?.Kind == "delivered" && rec.ActorId == b.Holder && rec.Tick == b.Last.Tick &&
                            deliveredCounts.GetValueOrDefault(rec.OrderId) == 0, "Invalid saved delivery completion.");
                        deliveredCounts[rec.OrderId] = 1;
                    }
                    else
                    {
                        var proc = procedures[(b.Order.ProcedureId, b.Order.Version)];
                        Require(proc.Operations.Any(op => op.Id == rec.OperationId), "Unknown completed operation.");
                        int count = opCounts.GetValueOrDefault(rec.OrderId) + 1;
                        Require(count <= b.Completed, "Completion count exceeds order completions.");
                        opCounts[rec.OrderId] = count;
                    }
                    Require(workCompletions.TryAdd((rec.OrderId, rec.Token), rec), "Duplicate saved completion record.");
                    workCompletionOrder.Add(rec);
                }
            }
        }
        foreach (var m in minds.Values)
        {
            if (m.LastReceipt?.Work is {} proof)
            {
                var state=batches[proof.OrderId];
                var last=m.LastResult!;
                var work=last.Step!.Work!;
                Require(proof.SiteId==last.SiteId && (!m.LastReceipt.Success || proof.Condition==work.Output) &&
                    proof.Source==work.Source && proof.Quantity==work.Quantity &&
                    (state.Last?.Step?.Token!=last.Step.Token || state.Proof==proof && state.Last==last),
                    "Work proof differs from recorded result.");
            }
            if (m.Step is not {} step) continue;
            if (step.ActionId==null) Require(step.Cargo==Cargo(m.Profile.ActorId),"Mismatched cargo.");
            if (step.Work is not {} pendingWork) continue;
            CheckWork(m,step,batches[pendingWork.OrderId]);
            ReserveWork(pendingWork, restore: true);
        }
    }
}
