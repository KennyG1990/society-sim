namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    private AgreementImage? CaptureAgreements()
    {
        if (agreements.Count == 0 && entitlements.Count == 0) return null;
        var rows = agreements.Values.OrderBy(a => a.Terms.ProposalId, StringComparer.Ordinal).ToArray();
        if (entitlements.Count == 0 && !rows.Any(a => HasLinkedTerms(a.Terms)))
        {
            var duties = rows.Where(a => a.Receipt?.Approved == true).Select(a =>
                minds[a.Terms.ActorId].Goals?.FirstOrDefault(g => g.Rule.ProposalId == a.Terms.ProposalId));
            return new(rows, Hash(new { world, rows, duties }));
        }
        var entRows = entitlements.Values.OrderBy(e => e.EntitlementId, StringComparer.Ordinal).ToArray();
        var linkedDuties = rows.Where(a => a.Receipt?.Approved == true).Select(a =>
            minds[a.Terms.ActorId].Goals?.Where(g => g.Rule.ProposalId == a.Terms.ProposalId)
                .OrderBy(g => g.Rule.GoalId, StringComparer.Ordinal).ToArray() ?? []);
        return new(rows, Hash(new { world, rows, duties = linkedDuties, entitlements = entRows }))
        {
            Entitlements = entRows.Length == 0 ? null : entRows
        };
    }

    private bool HasUpdatedActionVersion(Proposal p)
    {
        foreach (var t in p.Terms)
        {
            if (!IsLinkedTerm(t))
            {
                if (actions[t.ActionId].Version != t.Version) return true;
                continue;
            }
            if (t.Duties?.Any(d => actions[d.ActionId].Version != d.Version) == true ||
                t.Rights?.Any(r => actions[r.ActionId].Version != r.Version) == true)
                return true;
        }
        return false;
    }

    private void RestoreAgreements(AgreementImage? image)
    {
        Require(image == null || (image.Entries != null && image.Entries.Length <= MaxAgreements &&
            (image.Entries.Length > 0 || image.Entitlements is { Length: > 0 })), "Invalid agreement count.");
        if (image?.Entitlements is { } savedEnts)
        {
            Require(savedEnts.Length <= MaxEntitlements, "Too many saved entitlements.");
            foreach (var e in savedEnts)
            {
                ArgumentNullException.ThrowIfNull(e);
                Require(e.World == world, "Invalid saved entitlement world.");
                ModuleCatalog.CheckId(e.EntitlementId, "entitlementId");
                ModuleCatalog.CheckId(e.Authority, "authority");
                if (e.SiteId != null)
                {
                    ModuleCatalog.CheckId(e.SiteId, "siteId");
                    Require(sites.ContainsKey(e.SiteId), "Unknown saved entitlement site.");
                }
                if (e.TargetId != null)
                {
                    ModuleCatalog.CheckId(e.TargetId, "targetId");
                    Require(targets.ContainsKey(e.TargetId), "Unknown saved entitlement target.");
                    if (e.SiteId != null)
                        Require(sites[e.SiteId].Targets.Contains(e.TargetId), "Saved entitlement target site mismatch.");
                }
                if (e.RequiredTag != null) ModuleCatalog.CheckId(e.RequiredTag, "requiredTag");
                if (e.Reason != null)
                    Require(!string.IsNullOrWhiteSpace(e.Reason) && e.Reason.Length <= 256, "Invalid saved entitlement reason.");
                if (e.EligibleActors != null)
                {
                    Require(e.EligibleActors.Length is > 0 and <= 64, "Invalid saved eligible actor count.");
                    foreach (var aid in e.EligibleActors) ModuleCatalog.CheckId(aid, "actorId");
                    Require(e.EligibleActors.Distinct(StringComparer.Ordinal).Count() == e.EligibleActors.Length &&
                        e.EligibleActors.SequenceEqual(e.EligibleActors.Order(StringComparer.Ordinal), StringComparer.Ordinal),
                        "Invalid saved eligible actor ordering.");
                }
                Require(e.Revision > 0 && e.Tick >= 0 && e.Tick <= tick && e.Until > e.Tick && e.Until <= MaxTick &&
                    entitlements.TryAdd(e.EntitlementId, e), "Invalid or duplicate saved entitlement.");
            }
        }

        foreach (var a in image?.Entries ?? [])
        {
            var p = a.Terms;
            CheckProposal(p, true);
            Require(a.Definitions is { Length: 64 } && (HasUpdatedActionVersion(p) ||
                a.Definitions == TermDefinitions(p)), "Changed exchange definitions.");
            Require(agreements.TryAdd(p.ProposalId, a), "Duplicate proposal.");
            if (a.Response is { } d)
            {
                var term = p.Terms.FirstOrDefault(t => t.TermId == d.TermId);
                var expected = d.Decision switch
                {
                    "accept" when term != null && term.TermId == p.Terms[0].TermId => Decide(p, d.Tick, "accept", "suitable", d.TermId),
                    "counter" when term != null && term.TermId != p.Terms[0].TermId => Decide(p, d.Tick, "counter", "alternative", d.TermId),
                    "defer" => Decide(p, d.Tick, "defer", "unavailable"),
                    "decline" => Decide(p, d.Tick, "decline", "unsuitable"),
                    _ => throw new ArgumentException("Unknown decision.")
                };
                Require(d == expected && d.Tick >= 0 && d.Tick <= tick && d.Tick < p.Expires, "Invalid proposal response.");
            }
            if (a.Receipt is not { } r)
            {
                Require(a.Withdrawal == null && a.WithdrawnEffectiveAt == null && a.TerminatedAt == null &&
                    a.RightUses == null && a.ReleasedAt == null && a.DutyReleases == null,
                    "Unexpected linked resolution metadata without receipt.");
                continue;
            }
            Require(!a.Withdrawn && a.Response is { Token: not null } response && response.Token == r.Token &&
                r.TermId == response.TermId && r.ActorId == p.ActorId && r.Revision == p.Revision &&
                r.ProposalId == p.ProposalId && r.Authority == p.Authority, "Invalid agreement receipt.");
            var selected = p.Terms.Single(t => t.TermId == r.TermId);
            if (!IsLinkedTerm(selected))
            {
                Require(a.Withdrawal == null && a.WithdrawnEffectiveAt == null && a.TerminatedAt == null &&
                    a.RightUses == null && a.DutyReleases == null,
                    "Unexpected linked metadata on legacy agreement.");
                if (!r.Approved)
                {
                    Require(a.ReleasedAt == null, "Unexpected release metadata on vetoed agreement.");
                    continue;
                }
                if (a.ReleasedAt is long relAt)
                {
                    Require(selected.WindowPolicy == "releaseOnFulfillment" &&
                        relAt >= Math.Max(selected.Start, a.Response!.Tick) && relAt <= tick && relAt <= selected.End,
                        "Invalid saved agreement release timestamp.");
                    if (minds[p.ActorId].Goals?.FirstOrDefault(g => g.Rule.GoalId == GoalKey(p) && g.Rule.ProposalId == p.ProposalId) is { } eg)
                        Require(eg.Rule == Duty(p, selected) && eg.Fulfilled == selected.Start && eg.FulfilledAt == relAt,
                            "Inconsistent released agreement goal state.");
                }
                else if (selected.End > tick)
                {
                    Require(actions[selected.ActionId].Version == selected.Version &&
                        minds[p.ActorId].Goals?.Any(g => g.Rule == Duty(p, selected) && g.FulfilledAt == null) == true,
                        "Missing authorized duty.");
                }
                continue;
            }
            Require(a.ReleasedAt == null, "Unexpected legacy release timestamp on linked agreement.");
            if (!r.Approved)
            {
                Require(a.Withdrawal == null && a.WithdrawnEffectiveAt == null && a.TerminatedAt == null &&
                    a.RightUses == null && a.DutyReleases == null,
                    "Unexpected linked resolution metadata on vetoed agreement.");
                continue;
            }
            if (a.Withdrawal is { } w)
            {
                var policy = selected.Withdrawal ?? new WithdrawalPolicy();
                Require(a.WithdrawnEffectiveAt is long we &&
                    w.World == world && w.ProposalId == p.ProposalId && w.Revision == p.Revision &&
                    w.ActorId == p.ActorId && w.Authority == p.Authority &&
                    ModuleCatalog.ValidId(w.RequestedBy) &&
                    !string.IsNullOrWhiteSpace(w.Reason) && w.Reason.Length <= 256 &&
                    w.Tick >= a.Response!.Tick && w.Tick <= tick && w.Tick < selected.ValidUntil!.Value &&
                    ((w.RequestedBy == p.ActorId && policy.ActorCanWithdraw) ||
                     (w.RequestedBy == p.Other && policy.CounterpartyCanWithdraw) ||
                     (w.RequestedBy == p.Authority && policy.AuthorityCanWithdraw)) &&
                    we == Math.Min(selected.ValidUntil!.Value, w.Tick + policy.NoticeTicks),
                    "Invalid saved agreement withdrawal.");
            }
            else Require(a.WithdrawnEffectiveAt == null, "Missing saved agreement withdrawal.");

            if (a.TerminatedAt is long te)
                Require(selected.Withdrawal?.TerminateOnEntitlementLoss == true &&
                    te >= a.Response!.Tick && te <= tick && te < selected.ValidUntil!.Value,
                    "Invalid saved agreement termination.");

            if (a.RightUses is { } uses)
            {
                Require(uses.Length > 0 && selected.Rights != null &&
                    uses.Select(u => u.RightId).Distinct(StringComparer.Ordinal).Count() == uses.Length &&
                    uses.Select(u => u.RightId).SequenceEqual(uses.Select(u => u.RightId).Order(StringComparer.Ordinal), StringComparer.Ordinal),
                    "Invalid saved right usage table.");
                foreach (var u in uses)
                {
                    var spec = selected.Rights!.FirstOrDefault(rr => rr.RightId == u.RightId);
                    Require(spec != null && u.Uses > 0 && (spec.MaxUses == null || u.Uses <= spec.MaxUses.Value),
                        "Invalid saved right usage count.");
                }
            }

            long effEnd = AgreementEffectiveEnd(a);
            var releasedLinkedIds = new Dictionary<string, long>(StringComparer.Ordinal);
            if (a.DutyReleases is { } drs)
            {
                Require(drs.Length > 0 && selected.Duties != null &&
                    drs.Select(dr => dr.GoalId).Distinct(StringComparer.Ordinal).Count() == drs.Length &&
                    drs.Select(dr => dr.GoalId).SequenceEqual(drs.Select(dr => dr.GoalId).Order(StringComparer.Ordinal), StringComparer.Ordinal),
                    "Invalid saved linked duty release table.");
                foreach (var dr in drs)
                {
                    ArgumentNullException.ThrowIfNull(dr);
                    var dSpec = selected.Duties!.FirstOrDefault(dd => LinkedGoalKey(p, dd.DutyId) == dr.GoalId);
                    Require(dSpec != null && dSpec.WindowPolicy == "releaseOnFulfillment" && dSpec.Period == 0 &&
                        dr.ReleasedAt >= Math.Max(dSpec.Start, a.Response!.Tick) && dr.ReleasedAt <= tick &&
                        dr.ReleasedAt <= Math.Min(dSpec.End, effEnd),
                        "Invalid saved linked duty release entry.");
                    if (minds[p.ActorId].Goals?.FirstOrDefault(g => g.Rule.GoalId == dr.GoalId && g.Rule.ProposalId == p.ProposalId) is { } eg)
                        Require(eg.Rule == LinkedDutyGoal(p, selected, dSpec!) && eg.Fulfilled == dSpec!.Start && eg.FulfilledAt == dr.ReleasedAt,
                            "Inconsistent saved linked duty release goal.");
                    releasedLinkedIds[dr.GoalId] = dr.ReleasedAt;
                }
            }
            if (!IsAgreementTerminatedAt(a, tick))
            {
                foreach (var dSpec in selected.Duties ?? [])
                {
                    if (releasedLinkedIds.ContainsKey(LinkedGoalKey(p, dSpec.DutyId))) continue;
                    long dutyHorizon = dSpec.Period == 0 ? Math.Min(dSpec.End, effEnd) : effEnd;
                    if (dutyHorizon > tick)
                        Require(actions[dSpec.ActionId].Version == dSpec.Version &&
                            minds[p.ActorId].Goals?.Any(g => g.Rule == LinkedDutyGoal(p, selected, dSpec) && g.FulfilledAt == null) == true,
                            "Missing authorized linked duty.");
                }
                foreach (var rSpec in selected.Rights ?? [])
                {
                    if (Math.Min(rSpec.End, effEnd) > tick)
                        Require(actions[rSpec.ActionId].Version == rSpec.Version, "Changed linked right action version.");
                }
            }
        }

        // Verify exclusive rights never overlap across active approved linked agreements.
        var activeExclusives = new Dictionary<string, List<(string ProposalId, long Start, long End)>>(StringComparer.Ordinal);
        foreach (var a in agreements.Values)
        {
            if (a.Receipt is not { Approved: true } || minds[a.Terms.ActorId].RetiredAt != null) continue;
            if (SelectedTerm(a) is not { } term || !IsLinkedTerm(term) || term.Rights == null) continue;
            long effEnd = AgreementEffectiveEnd(a);
            if (effEnd <= tick || IsAgreementTerminatedAt(a, tick)) continue;
            foreach (var rSpec in term.Rights)
            {
                if (!rSpec.Exclusive) continue;
                long rEnd = Math.Min(rSpec.End, effEnd);
                if (rEnd <= tick) continue;
                if (!activeExclusives.TryGetValue(rSpec.EntitlementId, out var claims))
                    activeExclusives[rSpec.EntitlementId] = claims = [];
                foreach (var c in claims)
                    Require(!(c.Start < rEnd && rSpec.Start < c.End), "Conflicting active exclusive rights in checkpoint.");
                claims.Add((a.Terms.ProposalId, rSpec.Start, rEnd));
            }
        }

        foreach (var m in minds.Values)
        {
            foreach (var goal in m.Goals ?? [])
            {
                var c = goal.Rule;
                Require((c.ProposalId != null) == (actions[c.ActionId].AgreementOnly == true), "Authorization mismatch.");
                if (c.ProposalId is not { } id)
                {
                    Require(goal.FulfilledAt == null, "Unexpected release timestamp on manual commitment.");
                    continue;
                }
                if (!agreements.TryGetValue(id, out var a) || a.Receipt is not { Approved: true } r)
                    throw new ArgumentException("Unbacked agreement.");
                var sel = a.Terms.Terms.Single(t => t.TermId == r.TermId);
                if (!IsLinkedTerm(sel))
                {
                    Require(c == Duty(a.Terms, sel), "Unbacked agreement.");
                    if (c.ReleaseOnFulfillment == true)
                        Require(goal.FulfilledAt == a.ReleasedAt &&
                            (a.ReleasedAt == null ? goal.Fulfilled == null : goal.Fulfilled == c.Start),
                            "Inconsistent agreement release state.");
                    else
                        Require(goal.FulfilledAt == null, "Unexpected release timestamp on exclusive agreement.");
                }
                else
                {
                    Require(sel.Duties != null && sel.Duties.Any(d => c == LinkedDutyGoal(a.Terms, sel, d)), "Unbacked linked agreement duty.");
                    long? rel = a.DutyReleases?.FirstOrDefault(dr => dr.GoalId == c.GoalId)?.ReleasedAt;
                    if (c.ReleaseOnFulfillment == true)
                        Require(goal.FulfilledAt == rel && (rel == null ? goal.Fulfilled == null : goal.Fulfilled == c.Start),
                            "Inconsistent linked agreement duty release state.");
                    else
                        Require(goal.FulfilledAt == null, "Unexpected release timestamp on exclusive linked duty.");
                }
            }
            if (m.Step is { ActionId: not null } s && actions[s.ActionId].AgreementOnly == true && s.RightProposalId != null)
            {
                Require(s.RightId != null && agreements.TryGetValue(s.RightProposalId, out var ra) &&
                    ra.Receipt is { Approved: true } && ra.Terms.ActorId == m.Profile.ActorId &&
                    SelectedTerm(ra) is { } rt && IsLinkedTerm(rt) &&
                    rt.Rights?.FirstOrDefault(rr => rr.RightId == s.RightId) is { } rSpec &&
                    rSpec.ActionId == s.ActionId && rSpec.Version == actions[s.ActionId].Version &&
                    rSpec.TargetId == s.TargetId && (rSpec.SiteId == null || rSpec.SiteId == m.Place),
                    "Invalid pending agreement right step.");
            }
        }
        Require(CaptureAgreements()?.Digest == image?.Digest, "Invalid agreement checkpoint.");
    }
}
