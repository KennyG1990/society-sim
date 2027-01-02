using System.Numerics;

namespace SocietySim.Hosting;

public sealed record LinkedDuty(
    string DutyId,
    string ActionId,
    int Version,
    string TargetId,
    long Start,
    long End,
    int Period = 0,
    int Importance = 50,
    int Urgency = 0,
    int EstimatedCost = 0,
    bool Interruptible = false,
    string? Family = null)
{
    public string? WindowPolicy { get; init; }
}

public sealed record LinkedRight(
    string RightId,
    string EntitlementId,
    long Start,
    long End,
    bool Exclusive = false,
    string ActionId = "",
    int Version = 0,
    string TargetId = "",
    string? SiteId = null,
    int? MaxUses = null,
    string? Family = null);

public sealed record WithdrawalPolicy(
    bool ActorCanWithdraw = true,
    bool CounterpartyCanWithdraw = true,
    bool AuthorityCanWithdraw = true,
    int NoticeTicks = 0,
    bool TerminateOnEntitlementLoss = false);

public sealed record EntitlementReport(
    string World,
    string EntitlementId,
    string Authority,
    long Revision,
    long Tick,
    long Until,
    bool Available,
    bool Exclusive = false,
    string? SiteId = null,
    string? TargetId = null,
    string[]? EligibleActors = null,
    string? RequiredTag = null,
    string? Reason = null);

public sealed record AgreementWithdrawal(
    string World,
    string ProposalId,
    long Revision,
    string ActorId,
    string Authority,
    string RequestedBy,
    long Tick,
    string Reason);

public sealed record RightStatusView(
    string RightId,
    string EntitlementId,
    bool Exclusive,
    long Start,
    long End,
    int Uses,
    int? MaxUses,
    bool Live);

public sealed record EntitlementQuery(
    string? EntitlementId = null,
    string? Authority = null,
    string? HolderActorId = null);

public sealed record ExclusiveClaimView(
    string ProposalId,
    long Revision,
    string ActorId,
    string RightId,
    long Start,
    long End);

public sealed record EntitlementStateView(
    EntitlementReport Report,
    bool Live,
    ExclusiveClaimView[] ActiveClaims);

public sealed record EntitlementStatusView(long Tick, EntitlementStateView[] Entitlements);

internal sealed record RightUsage(string RightId, int Uses);

public sealed partial class EngineSession
{
    public bool ReportEntitlement(EntitlementReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        CheckForkMutation(report.Tick);
        return RecordApplied(
            Decisions.ReportEntitlement(report, identities!),
            report.Tick,
            "behavior",
            "reportEntitlement",
            subjectId: report.EntitlementId,
            referenceId: report.Authority);
    }

    public bool WithdrawAgreement(AgreementWithdrawal request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        return RecordApplied(
            Decisions.WithdrawAgreement(request, identities!),
            request.Tick,
            "behavior",
            "withdrawAgreement",
            actorId: request.ActorId,
            subjectId: request.RequestedBy,
            referenceId: request.ProposalId);
    }

    public EntitlementStatusView EntitlementStatus(EntitlementQuery? query = null) =>
        Decisions.EntitlementStatus(query);
}

internal sealed partial class Behavior
{
    private const int MaxEntitlements = 4096;
    private readonly Dictionary<string, EntitlementReport> entitlements = new(StringComparer.Ordinal);
    internal Func<string, ActorIdentity?>? ResolveIdentity { get; set; }

    internal static bool IsLinkedTerm(OfferTerm t) =>
        t.Duties != null || t.Rights != null || t.ValidUntil != null || t.Withdrawal != null;

    internal static bool HasLinkedTerms(Proposal p) => p.Terms.Any(IsLinkedTerm);

    internal static string LinkedGoalKey(Proposal p, string dutyId) =>
        "agreement-" + Hash(new { p.ProposalId, p.Revision, dutyId });

    internal static Commitment LinkedDutyGoal(Proposal p, OfferTerm term, LinkedDuty duty) =>
        new(p.ActorId, LinkedGoalKey(p, duty.DutyId), p.Authority, 1, duty.ActionId, duty.Start, duty.End,
            duty.Importance, duty.TargetId, duty.Period, duty.Urgency, duty.EstimatedCost, duty.Interruptible, true, p.ProposalId)
        {
            Family = duty.Family,
            Until = term.ValidUntil,
            ReleaseOnFulfillment = duty.WindowPolicy == "releaseOnFulfillment" ? true : null
        };

    internal static OfferTerm CopyOfferTerm(OfferTerm t) => t with
    {
        Duties = t.Duties?.ToArray(),
        Rights = t.Rights?.ToArray()
    };

    internal static Proposal CopyProposal(Proposal p) => p with
    {
        Terms = p.Terms.Select(CopyOfferTerm).ToArray()
    };

    internal static EntitlementReport CopyEntitlementReport(EntitlementReport r) => r with
    {
        EligibleActors = r.EligibleActors?.ToArray()
    };

    internal static bool EntitlementReportsEqual(EntitlementReport a, EntitlementReport b) =>
        a.World == b.World &&
        a.EntitlementId == b.EntitlementId &&
        a.Authority == b.Authority &&
        a.Revision == b.Revision &&
        a.Tick == b.Tick &&
        a.Until == b.Until &&
        a.Available == b.Available &&
        a.Exclusive == b.Exclusive &&
        a.SiteId == b.SiteId &&
        a.TargetId == b.TargetId &&
        a.RequiredTag == b.RequiredTag &&
        a.Reason == b.Reason &&
        (a.EligibleActors == null
            ? b.EligibleActors == null
            : b.EligibleActors != null && a.EligibleActors.SequenceEqual(b.EligibleActors, StringComparer.Ordinal));

    private OfferTerm? SelectedTerm(Agreement a) =>
        a.Receipt is { Approved: true } r ? a.Terms.Terms.FirstOrDefault(t => t.TermId == r.TermId) : null;

    private long AgreementEffectiveEnd(Agreement a)
    {
        if (SelectedTerm(a) is not { } term) return 0;
        if (!IsLinkedTerm(term)) return term.End;
        long end = term.ValidUntil!.Value;
        if (a.WithdrawnEffectiveAt is long we) end = Math.Min(end, we);
        if (a.TerminatedAt is long te) end = Math.Min(end, te);
        return end;
    }

    private bool IsAgreementTerminatedAt(Agreement a, long atTick, bool inclusiveFinish = false)
    {
        if (a.Withdrawn) return true;
        if (a.TerminatedAt is long te && atTick >= te) return true;
        if (a.WithdrawnEffectiveAt is long we)
        {
            bool immediate = a.Withdrawal != null && we == a.Withdrawal.Tick;
            if (inclusiveFinish && !immediate ? atTick > we : atTick >= we) return true;
        }
        return false;
    }

    private long GoalHorizonEnd(Commitment c)
    {
        if (c.ProposalId == null) return c.Period == 0 ? c.End : MaxTick;
        if (agreements.TryGetValue(c.ProposalId, out var a) && SelectedTerm(a) is { } term)
        {
            if (!IsLinkedTerm(term))
                return a.ReleasedAt is long rel ? Math.Min(c.End, rel) : c.End;
            long eff = AgreementEffectiveEnd(a);
            long baseEnd = c.Period == 0 ? Math.Min(c.End, eff) : eff;
            if (c.ReleaseOnFulfillment == true && a.DutyReleases?.FirstOrDefault(dr => dr.GoalId == c.GoalId) is { } dr)
                return Math.Min(baseEnd, dr.ReleasedAt);
            return baseEnd;
        }
        return c.Until is long u ? (c.Period == 0 ? Math.Min(c.End, u) : u) : c.End;
    }

    private bool IsAgreementLive(Agreement a, long atTick, ActorIdentity? identity = null, bool checkSiteAccess = true)
    {
        if (SelectedTerm(a) is not { } term) return false;
        long effEnd = AgreementEffectiveEnd(a);
        if (!IsLinkedTerm(term)) return !a.Withdrawn && atTick < effEnd;
        if (IsAgreementTerminatedAt(a, atTick) || atTick >= effEnd) return false;
        if (term.Rights == null || term.Rights.Length == 0) return true;
        foreach (var r in term.Rights)
        {
            if (atTick >= Math.Min(r.End, effEnd)) continue;
            if (!EntitlementLiveForActor(r, a.Terms, a.Terms.ActorId, atTick, identity, checkSiteAccess, inclusiveFinish: false))
                return false;
        }
        return true;
    }

    private bool IsAgreementLiveAtRange(Agreement a, long start, long finish, ActorIdentity? identity = null)
    {
        if (SelectedTerm(a) is not { } term) return false;
        long effEnd = AgreementEffectiveEnd(a);
        if (!IsLinkedTerm(term)) return !a.Withdrawn && start < effEnd && finish <= effEnd;
        if (IsAgreementTerminatedAt(a, start) || start >= effEnd ||
            IsAgreementTerminatedAt(a, finish, inclusiveFinish: true) || finish > effEnd)
            return false;
        if (term.Rights == null || term.Rights.Length == 0) return true;
        foreach (var r in term.Rights)
        {
            long rEff = Math.Min(r.End, effEnd);
            if (start < rEff && !EntitlementLiveForActor(r, a.Terms, a.Terms.ActorId, start, identity, checkSiteAccess: true, inclusiveFinish: false))
                return false;
            if (finish <= rEff && finish > start &&
                !EntitlementLiveForActor(r, a.Terms, a.Terms.ActorId, finish, identity, checkSiteAccess: true, inclusiveFinish: true))
                return false;
        }
        return true;
    }

    private bool IsGoalLiveAt(Commitment c, long atTick, ActorIdentity? identity = null)
    {
        if (!c.Active || atTick >= GoalHorizonEnd(c)) return false;
        if (c.ProposalId == null) return true;
        return agreements.TryGetValue(c.ProposalId, out var a) && IsAgreementLive(a, atTick, identity, checkSiteAccess: true);
    }

    /// <summary>
    /// The first tick from this one on at which the goal counts, or MaxTick. A goal that counts keeps counting until its end. One that lost a right
    /// counts again without anybody reporting anything when that right would have ended, or when the report that a place gives no access gets too old.
    /// </summary>
    private long GoalLiveFrom(Commitment c, long atTick, ActorIdentity? identity)
    {
        if (IsGoalLiveAt(c, atTick, identity)) return atTick;
        long first = MaxTick;
        if (!c.Active || c.ProposalId == null || !agreements.TryGetValue(c.ProposalId, out var a) || SelectedTerm(a)?.Rights is not { } rights) return first;
        void Try(long at)
        {
            if (at > atTick && at < first && IsGoalLiveAt(c, at, identity)) first = at;
        }
        foreach (var r in rights)
        {
            Try(r.End);
            if (SiteOfTarget(r.TargetId) is { } site && reports.TryGetValue((c.ActorId, site), out var report) && !report.Access)
                Try(report.Tick + World.Retention);
        }
        return first;
    }

    private bool IsGoalLiveForCap(Commitment c, long atTick)
    {
        if (c.ProposalId == null) return true;
        if (!c.Active || atTick >= GoalHorizonEnd(c)) return false;
        if (!agreements.TryGetValue(c.ProposalId, out var a)) return false;
        if (SelectedTerm(a) is not { } term || !IsLinkedTerm(term)) return !a.Withdrawn && atTick < GoalHorizonEnd(c);
        return !IsAgreementTerminatedAt(a, atTick);
    }

    private bool EntitlementLiveForActor(LinkedRight r, Proposal p, string actorId, long atTick,
        ActorIdentity? identity, bool checkSiteAccess, bool inclusiveFinish)
    {
        if (!entitlements.TryGetValue(r.EntitlementId, out var ent) || !ent.Available ||
            ent.Authority != p.Authority || ent.Exclusive != r.Exclusive)
            return false;
        if (inclusiveFinish ? atTick > ent.Until : atTick >= ent.Until)
            return false;
        if (!inclusiveFinish && r.End > ent.Until)
            return false;
        if (ent.EligibleActors != null && !ent.EligibleActors.Contains(actorId, StringComparer.Ordinal))
            return false;
        if (ent.RequiredTag != null)
        {
            var resolved = identity ?? ResolveIdentity?.Invoke(actorId);
            if (resolved != null ? !resolved.Tags.Contains(ent.RequiredTag) : ResolveIdentity != null)
                return false;
        }
        if (ent.TargetId != null && ent.TargetId != r.TargetId)
            return false;
        if (detached.Contains(r.TargetId))
            return false;
        string? siteId = SiteOfTarget(r.TargetId);
        if (siteId == null || retiredSites.Contains(siteId))
            return false;
        if (r.SiteId != null && r.SiteId != siteId)
            return false;
        if (ent.SiteId != null && ent.SiteId != siteId)
            return false;
        if (checkSiteAccess &&
            (RegionOperationBlocked?.Invoke(actorId, siteId) == true ||
             (reports.TryGetValue((actorId, siteId), out var fac) &&
              atTick - fac.Tick < World.Retention && !fac.Access)))
            return false;
        return true;
    }

    // Work for a group leaves time for everything else: it's one share in so many ticks, whenever it fits. So it doesn't stand in the way of an agreement, and the other way round.
    private bool CommitmentsOverlap(Commitment a, Commitment b, long fromTick)
    {
        if (a.ProjectId != null || b.ProjectId != null) return false;
        long uA = GoalHorizonEnd(a);
        long uB = GoalHorizonEnd(b);
        return RecurringOverlap(a.Start, a.End, a.Period, uA, b.Start, b.End, b.Period, uB, fromTick);
    }

    internal static bool RecurringOverlap(long sA, long eA, int pA, long uA, long sB, long eB, int pB, long uB, long fromTick)
    {
        if (sA >= eA || sB >= eB || uA <= fromTick || uB <= fromTick) return false;
        var a = SplitPeriodic(sA, eA, pA, uA, fromTick);
        var b = SplitPeriodic(sB, eB, pB, uB, fromTick);
        if (a.FullCount > 0 && b.FullCount > 0 && FullVsFull(a.Start0, a.Dur, pA, a.FullCount, b.Start0, b.Dur, pB, b.FullCount))
            return true;
        ReadOnlySpan<(long Start, long End)> aParts = [(a.Part1Start, a.Part1End), (a.Part2Start, a.Part2End)];
        ReadOnlySpan<(long Start, long End)> bParts = [(b.Part1Start, b.Part1End), (b.Part2Start, b.Part2End)];
        foreach (var pa in aParts)
        {
            if (pa.Start >= pa.End) continue;
            if (b.FullCount > 0 && SingleVsFull(pa.Start, pa.End, b.Start0, b.Dur, pB, b.FullCount))
                return true;
            foreach (var pb in bParts)
                if (pb.Start < pb.End && pa.Start < pb.End && pb.Start < pa.End)
                    return true;
        }
        foreach (var pb in bParts)
            if (pb.Start < pb.End && a.FullCount > 0 && SingleVsFull(pb.Start, pb.End, a.Start0, a.Dur, pA, a.FullCount))
                return true;
        return false;
    }

    private static (long Start0, long Dur, long FullCount, long Part1Start, long Part1End, long Part2Start, long Part2End) SplitPeriodic(
        long s, long e, int p, long u, long fromTick)
    {
        long dur = e - s;
        if (p == 0)
        {
            long end = Math.Min(e, u);
            long clippedStart = Math.Max(s, fromTick);
            if (clippedStart >= end) return (0, dur, 0, 0, 0, 0, 0);
            if (clippedStart == s && end == e) return (s, dur, 1, 0, 0, 0, 0);
            return (0, dur, 0, clippedStart, end, 0, 0);
        }
        long kMin = fromTick < s + dur ? 0 : (fromTick - s - dur) / p + 1;
        long kMax = u <= s ? -1 : (u - 1 - s) / p;
        if (kMax < kMin) return (0, dur, 0, 0, 0, 0, 0);
        long p1s = 0, p1e = 0, p2s = 0, p2e = 0;
        if (s + kMin * p < fromTick)
        {
            p1s = fromTick;
            p1e = Math.Min(s + kMin * p + dur, u);
            kMin++;
        }
        if (kMax >= kMin && s + kMax * p + dur > u)
        {
            p2s = s + kMax * p;
            p2e = u;
            kMax--;
        }
        long fullCount = kMax >= kMin ? kMax - kMin + 1 : 0;
        return (s + kMin * p, dur, fullCount, p1s, p1e, p2s, p2e);
    }

    private static long FloorDiv(BigInteger a, long b)
    {
        BigInteger rem;
        BigInteger q = BigInteger.DivRem(a, b, out rem);
        if (rem < 0) q -= 1;
        return q > long.MaxValue ? long.MaxValue : q < long.MinValue ? long.MinValue : (long)q;
    }

    private static long CeilDiv(BigInteger a, long b)
    {
        BigInteger rem;
        BigInteger q = BigInteger.DivRem(a, b, out rem);
        if (rem > 0) q += 1;
        return q > long.MaxValue ? long.MaxValue : q < long.MinValue ? long.MinValue : (long)q;
    }

    private static bool SingleVsFull(long l, long r, long s, long d, int p, long count)
    {
        if (l >= r || count <= 0) return false;
        if (p == 0) return l < s + d && s < r;
        long kLow = Math.Max(0L, CeilDiv((BigInteger)l - s - d + 1, p));
        long kHigh = Math.Min(count - 1, FloorDiv((BigInteger)r - s - 1, p));
        return kLow <= kHigh;
    }

    private static bool FullVsFull(long a0, long dA, int pA, long nA, long b0, long dB, int pB, long nB)
    {
        if (nA <= 0 || nB <= 0) return false;
        if (nA == 1 || pA == 0) return SingleVsFull(a0, a0 + dA, b0, dB, pB, nB);
        if (nB == 1 || pB == 0) return SingleVsFull(b0, b0 + dB, a0, dA, pA, nA);

        BigInteger aSpanEnd = (BigInteger)a0 + (BigInteger)(nA - 1) * pA + dA;
        long jLo = Math.Max(0L, CeilDiv((BigInteger)a0 - b0 - dB + 1, pB));
        long jHi = Math.Min(nB - 1, FloorDiv(aSpanEnd - 1 - b0, pB));
        if (jLo > jHi) return false;

        long jIntLo = Math.Max(jLo, CeilDiv((BigInteger)a0 - b0, pB));
        long jIntHi = Math.Min(jHi, FloorDiv(aSpanEnd - dB - b0, pB));

        // Boundary occurrences of B straddling the start or end of A's full span.
        for (long j = jLo; j < Math.Min(jIntLo, jHi + 1); j++)
        {
            long bs = b0 + j * pB;
            if (SingleVsFull(bs, bs + dB, a0, dA, pA, nA)) return true;
        }
        for (long j = Math.Max(jLo, jIntHi + 1); j <= jHi; j++)
        {
            long bs = b0 + j * pB;
            if (SingleVsFull(bs, bs + dB, a0, dA, pA, nA)) return true;
        }
        if (jIntLo > jIntHi) return false;

        // Every j in [jIntLo, jIntHi] satisfies a0 <= b0 + j*pB and b0 + j*pB + dB <= aSpanEnd.
        if (dA + dB - 1 >= pA) return true;

        BigInteger rem0 = ((BigInteger)b0 + (BigInteger)jIntLo * pB - a0) % pA;
        if (rem0 < 0) rem0 += pA;
        long gapOffset = (long)rem0;
        if (gapOffset <= dA - 1 || gapOffset >= pA - dB + 1) return true;

        long step = pB % pA;
        if (step == 0) return false;

        long maxT = jIntHi - jIntLo;
        long l1 = 0, r1 = dA - 1;
        long l2 = pA - dB + 1, r2 = pA - 1;
        BigInteger? hit1 = l1 <= r1 ? FirstCongruenceHit(pA, step, gapOffset, l1, r1) : null;
        if (hit1 != null && hit1.Value <= maxT) return true;
        BigInteger? hit2 = l2 <= r2 ? FirstCongruenceHit(pA, step, gapOffset, l2, r2) : null;
        return hit2 != null && hit2.Value <= maxT;
    }

    private static BigInteger? FirstCongruenceHit(long mod, long step, long rem0, long l, long r)
    {
        if (rem0 >= l && rem0 <= r) return 0;
        long sl = ((l - rem0) % mod + mod) % mod;
        long sr = ((r - rem0) % mod + mod) % mod;
        if (sl <= sr)
            return FirstZeroShift(mod, step, sl, sr);
        BigInteger? h1 = FirstZeroShift(mod, step, 0, sr);
        BigInteger? h2 = FirstZeroShift(mod, step, sl, mod - 1);
        if (h1 == null) return h2;
        if (h2 == null) return h1;
        return h1 < h2 ? h1 : h2;
    }

    // Smallest t >= 0 such that (a * t) % m in [l, r], where 0 <= l <= r < m and 0 < a < m.
    private static BigInteger? FirstZeroShift(BigInteger m, BigInteger a, BigInteger l, BigInteger r)
    {
        if (l == 0) return 0;
        if (a == 0) return null;
        BigInteger c = (l + a - 1) / a;
        if (c * a <= r) return c;
        BigInteger modA = m % a;
        if (modA == 0) return null;
        BigInteger remL = (a - r % a) % a;
        BigInteger remR = (a - l % a) % a;
        BigInteger? k = FirstZeroShift(a, modA, remL, remR);
        if (k == null) return null;
        return (k.Value * m + l + a - 1) / a;
    }

    private void CheckLinkedTerm(Proposal p, OfferTerm t, bool restoring, HashSet<string> seenTerms)
    {
        if (t.ValidUntil is not long validUntil)
            throw new ArgumentException("Invalid linked term bounds or header.");
        Require(seenTerms.Add(t.TermId) &&
            t.ActionId == "" && t.Version == 0 && t.TargetId == "" && t.Start == 0 && t.End == 0 && t.Family == null &&
            t.WindowPolicy == null &&
            validUntil > 0 && validUntil <= MaxTick && p.Expires <= validUntil &&
            (t.Duties == null || t.Duties.Length <= 8) &&
            (t.Rights == null || t.Rights.Length <= 8) &&
            ((t.Duties?.Length ?? 0) + (t.Rights?.Length ?? 0) > 0) &&
            (t.Withdrawal == null || t.Withdrawal.NoticeTicks is >= 0 and <= 10000),
            "Invalid linked term bounds or header.");

        if (t.Duties != null)
        {
            var seenDuties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in t.Duties)
            {
                ArgumentNullException.ThrowIfNull(d);
                ModuleCatalog.CheckId(d.DutyId, "dutyId");
                if (d.Family != null) ModuleCatalog.CheckId(d.Family, "family");
                Require(seenDuties.Add(d.DutyId) && d.Version > 0 && d.Start >= 0 && d.Start < d.End && d.End <= validUntil &&
                    d.Period is >= 0 and <= MaxCost && (d.Period == 0 || d.End - d.Start <= d.Period) &&
                    d.Importance is >= 1 and <= 100 && d.Urgency is >= 0 and <= 100 &&
                    d.EstimatedCost is >= 0 and <= MaxCost &&
                    (d.WindowPolicy == null || d.WindowPolicy == "exclusiveThroughEnd" ||
                     (d.WindowPolicy == "releaseOnFulfillment" && d.Period == 0)) &&
                    actions.TryGetValue(d.ActionId, out var dRule) && dRule.AgreementOnly == true &&
                    targets.TryGetValue(d.TargetId, out var dTarget) &&
                    (restoring && dRule.Version > d.Version || dRule.Version == d.Version &&
                        !laws.ContainsKey(dRule.ResourceId) && dTarget.Last.ResourceId == dRule.ResourceId &&
                        d.End - d.Start >= dRule.Duration),
                    "Invalid linked duty.");
            }
            for (int i = 0; i < t.Duties.Length; i++)
            {
                var a = t.Duties[i];
                for (int j = i + 1; j < t.Duties.Length; j++)
                {
                    var b = t.Duties[j];
                    Require(!RecurringOverlap(a.Start, a.End, a.Period, validUntil, b.Start, b.End, b.Period, validUntil, 0),
                        "Duties within the same offer term cannot overlap.");
                }
            }
        }

        if (t.Rights != null)
        {
            var seenRights = new HashSet<string>(StringComparer.Ordinal);
            var seenEntitlements = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in t.Rights)
            {
                ArgumentNullException.ThrowIfNull(r);
                ModuleCatalog.CheckId(r.RightId, "rightId");
                ModuleCatalog.CheckId(r.EntitlementId, "entitlementId");
                if (r.SiteId != null)
                {
                    ModuleCatalog.CheckId(r.SiteId, "siteId");
                    Require(sites.ContainsKey(r.SiteId), "Unknown linked right site.");
                }
                if (r.Family != null) ModuleCatalog.CheckId(r.Family, "family");
                if (!entitlements.TryGetValue(r.EntitlementId, out var ent))
                    throw new ArgumentException("Invalid linked right or unregistered entitlement.");
                Require(seenRights.Add(r.RightId) && seenEntitlements.Add(r.EntitlementId) &&
                    r.Version > 0 && r.Start >= 0 && r.Start < r.End && r.End <= validUntil &&
                    (r.MaxUses == null || r.MaxUses is > 0 and <= 100_000) &&
                    actions.TryGetValue(r.ActionId, out var rRule) && rRule.AgreementOnly == true &&
                    targets.TryGetValue(r.TargetId, out var rTarget) &&
                    (restoring && rRule.Version > r.Version || rRule.Version == r.Version &&
                        !laws.ContainsKey(rRule.ResourceId) && rTarget.Last.ResourceId == rRule.ResourceId &&
                        r.End - r.Start >= rRule.Duration) &&
                    ent.Authority == p.Authority && ent.Exclusive == r.Exclusive &&
                    (ent.SiteId == null || r.SiteId == null || ent.SiteId == r.SiteId) &&
                    (ent.TargetId == null || ent.TargetId == r.TargetId),
                    "Invalid linked right or unregistered entitlement.");
                if (!restoring)
                {
                    string? targetSite = SiteOfTarget(r.TargetId);
                    Require(targetSite != null && !retiredSites.Contains(targetSite) &&
                        (r.SiteId == null || r.SiteId == targetSite) &&
                        (ent.SiteId == null || ent.SiteId == targetSite),
                        "Linked right target is detached or at an unmatched site.");
                }
            }
        }
    }

    private bool HasExclusiveRightConflict(string entitlementId, long start, long end, string? ignoreProposalId = null)
    {
        foreach (var a in agreements.Values)
        {
            if (a.Terms.ProposalId == ignoreProposalId || a.Receipt is not { Approved: true } ||
                minds[a.Terms.ActorId].RetiredAt != null)
                continue;
            if (SelectedTerm(a) is not { } term || !IsLinkedTerm(term) || term.Rights == null) continue;
            long effEnd = AgreementEffectiveEnd(a);
            if (effEnd <= tick || IsAgreementTerminatedAt(a, tick)) continue;
            foreach (var r in term.Rights)
            {
                if (!r.Exclusive || r.EntitlementId != entitlementId) continue;
                long rEnd = Math.Min(r.End, effEnd);
                if (rEnd > tick && r.Start < end && start < rEnd) return true;
            }
        }
        return false;
    }

    internal bool HasActiveExclusiveAgreement(string actorId)
    {
        foreach (var a in agreements.Values)
        {
            if (a.Terms.ActorId != actorId || a.Receipt is not { Approved: true }) continue;
            if (SelectedTerm(a) is not { } term || !IsLinkedTerm(term) || term.Rights == null) continue;
            long effEnd = AgreementEffectiveEnd(a);
            if (effEnd <= tick || IsAgreementTerminatedAt(a, tick)) continue;
            if (term.Rights.Any(r => r.Exclusive && Math.Min(r.End, effEnd) > tick)) return true;
        }
        return false;
    }

    private int RightUseCount(Agreement a, string rightId) =>
        a.RightUses?.FirstOrDefault(u => u.RightId == rightId)?.Uses ?? 0;

    private bool IsRightUsableAt(Agreement a, LinkedRight r, string actorId, string actionId, int version, string targetId,
        long start, long finish, string siteId, ActorIdentity? identity)
    {
        if (a.Terms.ActorId != actorId || a.Receipt is not { Approved: true }) return false;
        long effEnd = AgreementEffectiveEnd(a);
        if (IsAgreementTerminatedAt(a, start) || IsAgreementTerminatedAt(a, finish, inclusiveFinish: true)) return false;
        if (r.ActionId != actionId || r.Version != version || r.TargetId != targetId) return false;
        if (r.SiteId != null && r.SiteId != siteId) return false;
        if (start < r.Start || finish > Math.Min(r.End, effEnd)) return false;
        if (r.MaxUses is int maxUses && RightUseCount(a, r.RightId) >= maxUses) return false;
        if (!EntitlementLiveForActor(r, a.Terms, actorId, start, identity, checkSiteAccess: true, inclusiveFinish: false))
            return false;
        if (finish > start && !EntitlementLiveForActor(r, a.Terms, actorId, finish, identity, checkSiteAccess: true, inclusiveFinish: true))
            return false;
        return true;
    }

    private bool FindLiveLinkedRight(string actorId, string actionId, int version, string targetId, long start, long finish,
        string siteId, out Agreement foundAgreement, out LinkedRight foundRight, ActorIdentity? identity = null)
    {
        foreach (var a in agreements.Values.OrderBy(x => x.Terms.ProposalId, StringComparer.Ordinal))
        {
            if (a.Terms.ActorId != actorId || a.Receipt is not { Approved: true }) continue;
            if (SelectedTerm(a) is not { } term || !IsLinkedTerm(term) || term.Rights == null) continue;
            foreach (var r in term.Rights)
            {
                if (IsRightUsableAt(a, r, actorId, actionId, version, targetId, start, finish, siteId, identity))
                {
                    foundAgreement = a;
                    foundRight = r;
                    return true;
                }
            }
        }
        foundAgreement = null!;
        foundRight = null!;
        return false;
    }

    // Whether they've been given a right to it that hasn't ended yet and isn't used up. What others have agreed on is of no use to them.
    private bool HasRightTo(string actorId, ActionRule rule) =>
        agreements.Values.Any(a => a.Terms.ActorId == actorId && a.Receipt is { Approved: true } && !IsAgreementTerminatedAt(a, tick) && SelectedTerm(a) is { Rights: { } rights } &&
            rights.Any(r => r.ActionId == rule.ActionId && r.Version == rule.Version && Math.Min(r.End, AgreementEffectiveEnd(a)) > tick && !(RightUseCount(a, r.RightId) >= r.MaxUses)));

    private bool HasLiveLinkedRight(string actorId, string actionId, int version, string targetId, long start, long finish,
        string siteId, ActorIdentity? identity = null) =>
        FindLiveLinkedRight(actorId, actionId, version, targetId, start, finish, siteId, out _, out _, identity);

    private bool IsLinkedRightExecutionValid(string actorId, string proposalId, string rightId, string actionId, int version,
        string targetId, long started, long finished, string siteId, ActorIdentity? identity)
    {
        if (!agreements.TryGetValue(proposalId, out var a) || a.Receipt is not { Approved: true }) return false;
        if (SelectedTerm(a) is not { } term || !IsLinkedTerm(term) || term.Rights == null) return false;
        var r = term.Rights.FirstOrDefault(x => x.RightId == rightId);
        return r != null && IsRightUsableAt(a, r, actorId, actionId, version, targetId, started, finished, siteId, identity);
    }

    private LinkedRight? FindRightSpec(string proposalId, string rightId)
    {
        if (!agreements.TryGetValue(proposalId, out var a)) return null;
        return SelectedTerm(a)?.Rights?.FirstOrDefault(r => r.RightId == rightId);
    }

    private void RecordRightUse(string proposalId, string rightId)
    {
        var a = agreements[proposalId];
        var existing = a.RightUses ?? [];
        var prior = existing.FirstOrDefault(u => u.RightId == rightId);
        int nextUses = checked((prior?.Uses ?? 0) + 1);
        var updated = existing.Where(u => u.RightId != rightId)
            .Append(new RightUsage(rightId, nextUses))
            .OrderBy(u => u.RightId, StringComparer.Ordinal)
            .ToArray();
        agreements[proposalId] = a with { RightUses = updated };
    }

    internal bool HasActiveAgreementAtSite(string actorId, string siteId)
    {
        foreach (var a in agreements.Values)
        {
            if (a.Terms.ActorId != actorId || a.Receipt is not { Approved: true }) continue;
            if (SelectedTerm(a) is not { } term || !IsLinkedTerm(term)) continue;
            long effEnd = AgreementEffectiveEnd(a);
            if (effEnd <= tick || IsAgreementTerminatedAt(a, tick)) continue;
            if (term.Duties != null)
            {
                foreach (var d in term.Duties)
                {
                    long dutyHorizon = GoalHorizonEnd(LinkedDutyGoal(a.Terms, term, d));
                    if (dutyHorizon > tick && SiteOfTarget(d.TargetId) == siteId) return true;
                }
            }
            if (term.Rights != null)
            {
                foreach (var r in term.Rights)
                {
                    if (Math.Min(r.End, effEnd) <= tick) continue;
                    string? rSite = r.SiteId ?? entitlements.GetValueOrDefault(r.EntitlementId)?.SiteId ?? SiteOfTarget(r.TargetId);
                    if (rSite == siteId) return true;
                }
            }
        }
        return false;
    }

    private Dictionary<string, HashSet<string>> AgreementsByEntitlement()
    {
        var namedBy = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var a in agreements.Values)
            foreach (var right in a.Terms.Terms.SelectMany(t => t.Rights ?? []))
            {
                if (!namedBy.TryGetValue(right.EntitlementId, out var ids))
                    namedBy[right.EntitlementId] = ids = new(StringComparer.Ordinal);
                ids.Add(a.Terms.ProposalId);
            }
        return namedBy;
    }

    private const int Unnamed = 0, Named = 1, LastDuties = 2, InUse = 3;

    private int EntitlementRank(EntitlementReport e, HashSet<string>? names)
    {
        if (e.Until >= tick) return InUse;
        if (names == null) return Unnamed;
        int rank = Named;
        foreach (string id in names)
        {
            var a = agreements[id];
            if (AgreementInUse(a, out bool last, names) || AgreementOver(a) >= tick) return InUse;
            if (last) rank = LastDuties;
        }
        return rank;
    }

    private int EntitlementsInUse
    {
        get
        {
            var namedBy = AgreementsByEntitlement();
            return entitlements.Values.Count(e => EntitlementRank(e, namedBy.GetValueOrDefault(e.EntitlementId)) == InUse);
        }
    }

    // Opening a save checks every option of a kept agreement against its entitlements. So one that agreements name can only go
    // together with all of them, and only when no unnamed one can. One that takes an actor's last duties goes after the rest.
    private void DropOldestEntitlement()
    {
        var namedBy = AgreementsByEntitlement();
        EntitlementReport? drop = null;
        int best = InUse;
        foreach (var e in entitlements.Values)
        {
            if (e.Until >= tick) continue;
            bool earlier = drop == null || e.Until < drop.Until ||
                e.Until == drop.Until && string.CompareOrdinal(e.EntitlementId, drop.EntitlementId) < 0;
            namedBy.TryGetValue(e.EntitlementId, out var names);
            if (names != null && (best == Unnamed || best == Named && !earlier)) continue;
            int rank = EntitlementRank(e, names);
            if (rank > best || rank == best && !earlier || rank == InUse) continue;
            drop = e;
            best = rank;
        }
        Require(drop != null, EntitlementLimit.Reached());
        if (best != Unnamed)
            foreach (string id in namedBy[drop!.EntitlementId]) Forget(agreements[id]);
        entitlements.Remove(drop!.EntitlementId);
    }

    internal bool ReportEntitlement(EntitlementReport input, ActorIdentities? ids = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        _ = World;
        Require(input.World == world, "Entitlement world mismatch.");
        ModuleCatalog.CheckId(input.EntitlementId, "entitlementId");
        ModuleCatalog.CheckId(input.Authority, "authority");
        bool isUpdate = entitlements.ContainsKey(input.EntitlementId);
        if (input.SiteId != null)
        {
            ModuleCatalog.CheckId(input.SiteId, "siteId");
            Require(sites.ContainsKey(input.SiteId), "Unknown entitlement site.");
            if (!isUpdate) Require(!retiredSites.Contains(input.SiteId), "Entitlement site is retired.");
        }
        if (input.TargetId != null)
        {
            ModuleCatalog.CheckId(input.TargetId, "targetId");
            Require(targets.ContainsKey(input.TargetId), "Unknown entitlement target.");
            if (input.SiteId != null)
                Require(Map.HasTarget(input.SiteId, input.TargetId), "Entitlement target is not at the declared site.");
            else if (!isUpdate && EnsureTargetSiteCache()?.TryGetValue(input.TargetId, out string? tSite) == true)
                Require(!retiredSites.Contains(tSite), "Entitlement site is retired.");
        }
        if (input.RequiredTag != null) ModuleCatalog.CheckId(input.RequiredTag, "requiredTag");
        if (input.Reason != null)
            Require(!string.IsNullOrWhiteSpace(input.Reason) && input.Reason.Length <= 256, "Invalid entitlement reason.");

        string[]? sortedActors = null;
        if (input.EligibleActors != null)
        {
            Require(input.EligibleActors.Length is > 0 and <= 64, "Supply between 1 and 64 eligible actors.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var aid in input.EligibleActors)
            {
                ModuleCatalog.CheckId(aid, "actorId");
                Require(seen.Add(aid), "Duplicate eligible actor in entitlement.");
            }
            sortedActors = seen.Order(StringComparer.Ordinal).ToArray();
        }
        Require(input.Revision > 0 && input.Until > input.Tick && input.Until <= MaxTick, "Invalid entitlement revision or interval.");

        var normalized = input with { EligibleActors = sortedActors };
        if (entitlements.TryGetValue(normalized.EntitlementId, out var prior) && prior.Revision == normalized.Revision)
        {
            Require(EntitlementReportsEqual(prior, normalized), "Conflicting entitlement revision.");
            return false;
        }
        // A host can't see that an entitlement was dropped, so an unknown one may start at any revision.
        Require(normalized.Tick == tick && (prior == null ||
            normalized.Revision - 1 == prior.Revision &&
            prior.Authority == normalized.Authority && prior.Exclusive == normalized.Exclusive &&
            prior.SiteId == normalized.SiteId && prior.TargetId == normalized.TargetId),
            "Stale tick, invalid revision or mismatched owner metadata.");
        if (prior == null && entitlements.Count >= MaxEntitlements) DropOldestEntitlement();

        entitlements[normalized.EntitlementId] = normalized;

        foreach (var a in agreements.Values.OrderBy(x => x.Terms.ProposalId, StringComparer.Ordinal).ToArray())
        {
            if (a.Receipt is not { Approved: true } || SelectedTerm(a) is not { } sel || !IsLinkedTerm(sel) || sel.Rights == null)
                continue;
            long effEnd = AgreementEffectiveEnd(a);
            if (effEnd <= tick || IsAgreementTerminatedAt(a, tick)) continue;
            bool touched = false;
            bool lost = false;
            var resolved = ids?.Resolve(new(ActorId: a.Terms.ActorId)) ?? ResolveIdentity?.Invoke(a.Terms.ActorId);
            foreach (var r in sel.Rights)
            {
                if (r.EntitlementId != normalized.EntitlementId) continue;
                touched = true;
                bool actorIneligible = normalized.EligibleActors != null &&
                    !normalized.EligibleActors.Contains(a.Terms.ActorId, StringComparer.Ordinal);
                bool tagMissing = normalized.RequiredTag != null &&
                    (resolved != null ? !resolved.Tags.Contains(normalized.RequiredTag) : ids != null || ResolveIdentity != null);
                if (tick < Math.Min(r.End, effEnd) &&
                    (!normalized.Available || r.End > normalized.Until || actorIneligible || tagMissing))
                {
                    lost = true;
                }
            }
            if (!touched) continue;
            if (lost && sel.Withdrawal?.TerminateOnEntitlementLoss == true && a.TerminatedAt == null)
                agreements[a.Terms.ProposalId] = a with { TerminatedAt = tick };
            var m = minds[a.Terms.ActorId];
            if (m.RetiredAt == null)
            {
                var next = m.Help != null || m.HelpConcerns != null ? CheckRelief(m, ids) : m;
                WakeDecision(m, next);
                var updated = minds[a.Terms.ActorId];
                if (!lost && discretionaryActors.Count > 0 && IsRunningDiscretionaryAction(updated) &&
                    HasActiveCommitment(updated, tick, resolved))
                    TryPreemptDiscretionaryStep(updated, "commitment");
            }
        }
        return true;
    }

    internal bool WithdrawAgreement(AgreementWithdrawal input, ActorIdentities ids)
    {
        ArgumentNullException.ThrowIfNull(input);
        Require(input.World == world, "Agreement withdrawal world mismatch.");
        ModuleCatalog.CheckId(input.RequestedBy, "requestedBy");
        Require(!string.IsNullOrWhiteSpace(input.Reason) && input.Reason.Length <= 256, "Invalid withdrawal reason.");
        var a = LookupProposal(new(input.ProposalId, input.Revision, input.ActorId, input.Authority));
        if (a.Withdrawal != null)
        {
            Require(a.Withdrawal == input, "Conflicting agreement withdrawal.");
            return false;
        }
        if (input.Tick != tick || a.Receipt is not { Approved: true } || SelectedTerm(a) is not { } term || !IsLinkedTerm(term))
            throw new ArgumentException("Active authorized linked agreement required at current tick.");
        Require(a.TerminatedAt == null && tick < term.ValidUntil!.Value, "Agreement is already terminated or expired.");

        var policy = term.Withdrawal ?? new WithdrawalPolicy();
        if (input.RequestedBy == a.Terms.ActorId)
        {
            Require(policy.ActorCanWithdraw, "Actor withdrawal is not permitted.");
            Require(NetworkTransit?.Invoke(a.Terms.ActorId) != true && minds[a.Terms.ActorId].RetiredAt == null &&
                ids.Resolve(new(ActorId: a.Terms.ActorId)) != null, "Unavailable party.");
        }
        else if (input.RequestedBy == a.Terms.Other)
        {
            Require(policy.CounterpartyCanWithdraw, "Counterparty withdrawal is not permitted.");
            Require(NetworkTransit?.Invoke(a.Terms.Other) != true &&
                (a.Terms.IdentityRevision is long rev ? External(a.Terms.Other, rev) : minds[a.Terms.Other].RetiredAt == null) &&
                ids.Resolve(new(ActorId: a.Terms.Other)) != null, "Unavailable party.");
        }
        else if (input.RequestedBy == a.Terms.Authority)
        {
            Require(policy.AuthorityCanWithdraw, "Authority withdrawal is not permitted.");
        }
        else
        {
            throw new ArgumentException("Unauthorized withdrawal requester.");
        }

        long effectiveAt = Math.Min(term.ValidUntil!.Value, tick + policy.NoticeTicks);
        agreements[input.ProposalId] = a with { Withdrawal = input, WithdrawnEffectiveAt = effectiveAt };
        var m = minds[a.Terms.ActorId];
        if (m.RetiredAt == null)
        {
            var next = m.Help != null || m.HelpConcerns != null ? CheckRelief(m, ids) : m;
            WakeDecision(m, next);
        }
        return true;
    }

    internal void OnActorIdentityChanged(string actorId, ActorIdentities ids)
    {
        WakeSustainedActor(actorId);
        bool hasRegionGating = RegionOperationBlocked != null || RegionFacilityBlocked != null || RegionTransitBlocked != null;
        bool hasSensorGating = SensorTargetVisible != null || SensorSightingDisproven != null;
        if (agreements.Count == 0 && !hasRegionGating && !hasSensorGating) return;
        if (!minds.TryGetValue(actorId, out _)) return;
        var identity = ids.Resolve(new(ActorId: actorId));
        bool wake = hasRegionGating || hasSensorGating;
        bool anyRestored = false;
        foreach (var a in agreements.Values.OrderBy(x => x.Terms.ProposalId, StringComparer.Ordinal).ToArray())
        {
            if (a.Terms.ActorId != actorId || a.Receipt is not { Approved: true } ||
                SelectedTerm(a) is not { } sel || !IsLinkedTerm(sel) || sel.Rights == null)
                continue;
            long effEnd = AgreementEffectiveEnd(a);
            if (effEnd <= tick || IsAgreementTerminatedAt(a, tick)) continue;
            bool touched = false;
            bool lost = false;
            foreach (var r in sel.Rights)
            {
                if (!entitlements.TryGetValue(r.EntitlementId, out var ent) || ent.RequiredTag == null)
                    continue;
                touched = true;
                if (tick < Math.Min(r.End, effEnd) && identity?.Tags.Contains(ent.RequiredTag) != true)
                    lost = true;
            }
            if (!touched) continue;
            wake = true;
            if (lost && sel.Withdrawal?.TerminateOnEntitlementLoss == true && a.TerminatedAt == null)
                agreements[a.Terms.ProposalId] = a with { TerminatedAt = tick };
            else if (!lost)
                anyRestored = true;
        }
        if (!wake) return;
        var m = minds[actorId];
        if (m.RetiredAt != null) return;
        var next = m.Help != null || m.HelpConcerns != null ? CheckRelief(m, ids) : m;
        WakeDecision(m, next);
        var updated = minds[actorId];
        if (discretionaryActors.Count > 0 && IsRunningDiscretionaryAction(updated))
        {
            if (RegionOperationBlocked?.Invoke(actorId, updated.Place) == true)
                TryPreemptDiscretionaryStep(updated, "policy");
            else if (anyRestored && HasActiveCommitment(updated, tick, identity))
                TryPreemptDiscretionaryStep(updated, "commitment");
        }
    }

    internal EntitlementStatusView EntitlementStatus(EntitlementQuery? query)
    {
        _ = World;
        if (query != null)
        {
            if (query.EntitlementId != null) ModuleCatalog.CheckId(query.EntitlementId, "entitlementId");
            if (query.Authority != null) ModuleCatalog.CheckId(query.Authority, "authority");
            if (query.HolderActorId != null) ModuleCatalog.CheckId(query.HolderActorId, "actorId");
        }
        var claimsByEnt = new Dictionary<string, List<ExclusiveClaimView>>(StringComparer.Ordinal);
        foreach (var a in agreements.Values.OrderBy(x => x.Terms.ProposalId, StringComparer.Ordinal))
        {
            if (a.Receipt is not { Approved: true } || minds[a.Terms.ActorId].RetiredAt != null) continue;
            if (SelectedTerm(a) is not { } term || !IsLinkedTerm(term) || term.Rights == null) continue;
            long effEnd = AgreementEffectiveEnd(a);
            if (effEnd <= tick || IsAgreementTerminatedAt(a, tick)) continue;
            foreach (var r in term.Rights)
            {
                if (!r.Exclusive) continue;
                long rEnd = Math.Min(r.End, effEnd);
                if (rEnd <= tick) continue;
                if (!claimsByEnt.TryGetValue(r.EntitlementId, out var list))
                    claimsByEnt[r.EntitlementId] = list = [];
                list.Add(new(a.Terms.ProposalId, a.Terms.Revision, a.Terms.ActorId, r.RightId, r.Start, rEnd));
            }
        }
        var views = new List<EntitlementStateView>();
        foreach (var ent in entitlements.Values.OrderBy(e => e.EntitlementId, StringComparer.Ordinal))
        {
            if (query?.EntitlementId != null && ent.EntitlementId != query.EntitlementId) continue;
            if (query?.Authority != null && ent.Authority != query.Authority) continue;
            var claims = claimsByEnt.GetValueOrDefault(ent.EntitlementId) ?? [];
            if (query?.HolderActorId != null && !claims.Any(c => c.ActorId == query.HolderActorId)) continue;
            bool live = ent.Available && tick < ent.Until &&
                (ent.TargetId == null || SiteOfTarget(ent.TargetId) != null) &&
                (ent.SiteId == null || !retiredSites.Contains(ent.SiteId));
            views.Add(new(CopyEntitlementReport(ent), live, claims.ToArray()));
        }
        return new(tick, views.ToArray());
    }

    private (bool Feasible, bool Uncertain, long Value) EvaluateLinkedTerm(
        Proposal p, OfferTerm term, Mind m, Participant actor, ActorIdentity identity,
        Dictionary<string, Sighting> known, Option[] options, GoalState[] goals, int trust)
    {
        var duties = term.Duties ?? [];
        var rights = term.Rights ?? [];
        if (MakeRoom(m, goals.Where(g => IsGoalLiveForCap(g.Rule, tick)).ToArray(), duties.Length) == null)
            return (false, true, 0);

        long validUntil = term.ValidUntil!.Value;
        BigInteger bundleValue = 0;

        foreach (var d in duties)
        {
            var rule = AsTheySeeIt(m, actor, actions[d.ActionId]);
            if (rule.Version != d.Version || (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag)))
                return (false, false, 0);

            var option = options.FirstOrDefault(o => o.Rule.ActionId == d.ActionId && o.Target.TargetId == d.TargetId);
            if (option == null) return (false, true, 0);
            if (reports.TryGetValue((p.ActorId, option.Route.Place), out var fac) &&
                tick - fac.Tick < World.Retention && !fac.Access)
                return (false, true, 0);

            var candidate = LinkedDutyGoal(p, term, d);
            if (goals.Any(g => g.Rule.Active && IsGoalLiveForCap(g.Rule, tick) && CommitmentsOverlap(candidate, g.Rule, tick)))
                return (false, true, 0);

            long firstWinStart, firstWinEnd;
            long count;
            int dist = option.Route.Distance;
            if (d.Period == 0)
            {
                firstWinStart = d.Start;
                firstWinEnd = Math.Min(d.End, validUntil);
                long arr = Math.Max(tick, firstWinStart) + dist;
                if (arr + rule.Duration > firstWinEnd) return (false, false, 0);
                count = 1;
            }
            else
            {
                long firstK = FindFirstFeasibleDutyOccurrence(d.Start, d.End, d.Period, validUntil, tick, dist + rule.Duration);
                if (firstK < 0) return (false, false, 0);
                long lastK = FindLastFeasibleDutyOccurrence(d.Start, d.End, d.Period, validUntil, dist + rule.Duration);
                if (lastK < firstK) return (false, false, 0);
                firstWinStart = d.Start + firstK * d.Period;
                firstWinEnd = Math.Min(d.End + firstK * d.Period, validUntil);
                count = lastK - firstK + 1;
            }

            long arrival = Math.Max(tick, firstWinStart) + dist;
            foreach (var eff in rule.Effects)
            {
                var st = actor.Levels.FirstOrDefault(l => l.NeedId == eff.NeedId);
                if (st == null) return (false, false, 0);
                int atStart = Level(st, arrival);
                int atEnd = Level(st, arrival + rule.Duration);
                if (atStart + eff.Delta < 0 || (eff.Delta < 0 && atEnd + eff.Delta < 0))
                    return (false, false, 0);
            }

            long raw = Score(actor, rule, arrival, dist, d.Family);
            long singleDutyValue = (raw > 0 ? Expected(m, option, raw) : raw) - d.EstimatedCost - HomeOfferPenalty(p.ActorId, option.Route.Place, known);
            bundleValue += (BigInteger)singleDutyValue * count;
        }

        foreach (var r in rights)
        {
            var rule = AsTheySeeIt(m, actor, actions[r.ActionId]);
            if (rule.Version != r.Version || (rule.RequiredTag != null && !identity.Tags.Contains(rule.RequiredTag)))
                return (false, false, 0);

            var ent = entitlements[r.EntitlementId];
            if ((ent.EligibleActors != null && !ent.EligibleActors.Contains(p.ActorId, StringComparer.Ordinal)) ||
                (ent.RequiredTag != null && !identity.Tags.Contains(ent.RequiredTag)))
                return (false, false, 0);

            if (!ent.Available || tick >= ent.Until || r.End > ent.Until || detached.Contains(r.TargetId))
                return (false, true, 0);

            string? targetSite = SiteOfTarget(r.TargetId);
            if (targetSite == null || retiredSites.Contains(targetSite) ||
                (r.SiteId != null && r.SiteId != targetSite) ||
                (ent.SiteId != null && ent.SiteId != targetSite))
                return (false, true, 0);

            if (r.Exclusive && HasExclusiveRightConflict(r.EntitlementId, r.Start, r.End, p.ProposalId))
                return (false, true, 0);

            var option = options.FirstOrDefault(o => o.Rule.ActionId == r.ActionId && o.Target.TargetId == r.TargetId &&
                (r.SiteId == null || o.Route.Place == r.SiteId));
            if (option == null) return (false, true, 0);
            if (reports.TryGetValue((p.ActorId, option.Route.Place), out var fac) &&
                tick - fac.Tick < World.Retention && !fac.Access)
                return (false, true, 0);

            long arrival = Math.Max(tick, r.Start) + option.Route.Distance;
            if (arrival + rule.Duration > r.End) return (false, false, 0);

            long rightScore = EstimateLinkedRightValue(actor, m, option, rule, r, arrival);
            bundleValue += rightScore;
        }

        if (bundleValue <= 0) return (false, false, 0);
        BigInteger trustAdjusted = bundleValue * trust / 50 - Math.Max(0, 50 - trust) * 10L;
        if (trustAdjusted <= 0) return (false, false, 0);
        long bounded = trustAdjusted > long.MaxValue / 4 ? long.MaxValue / 4 : (long)trustAdjusted;
        return (true, false, bounded);
    }

    private static long FindFirstFeasibleDutyOccurrence(long s, long e, int p, long validUntil, long fromTick, long neededTicks)
    {
        long dur = e - s;
        if (dur < neededTicks) return -1;
        long k = fromTick <= s ? 0 : (fromTick - s + p - 1) / p;
        // Also check prior occurrence k - 1 if fromTick >= s + (k-1)*p and finishes before validUntil
        if (fromTick > s)
        {
            long prevK = (fromTick - s) / p;
            long prevArr = fromTick;
            long prevWinEnd = Math.Min(s + prevK * p + dur, validUntil);
            if (prevArr + neededTicks <= prevWinEnd) k = prevK;
        }
        long kStart = s + k * p;
        long winEnd = Math.Min(kStart + dur, validUntil);
        return Math.Max(fromTick, kStart) + neededTicks <= winEnd ? k : -1;
    }

    private static long FindLastFeasibleDutyOccurrence(long s, long e, int p, long validUntil, long neededTicks)
    {
        if (validUntil < s + neededTicks) return -1;
        return (validUntil - s - neededTicks) / p;
    }

    private long EstimateLinkedRightValue(Participant actor, Mind m, Option option, ActionRule rule, LinkedRight r, long arrival)
    {
        int maxUses = Math.Min(16, Math.Min(r.MaxUses ?? int.MaxValue, option.Target.Available / rule.Units));
        if (maxUses <= 0) return 0;
        var levels = (LevelState[])actor.Levels.Clone();
        var projActor = actor with { Levels = levels };
        long total = 0;
        long curTick = arrival;
        int uses = 0;
        string? family = r.Family ?? rule.Family;

        for (int iter = 0; iter < 32 && uses < maxUses && curTick + rule.Duration <= r.End; iter++)
        {
            int travel = curTick == arrival ? option.Route.Distance : 0;
            long raw = Score(projActor, rule, curTick, travel, family);
            if (raw > 0)
            {
                total += Expected(m, option, raw);
                uses++;
                long nextTick = curTick + rule.Duration;
                for (int i = 0; i < levels.Length; i++)
                {
                    var eff = rule.Effects.FirstOrDefault(e => e.NeedId == levels[i].NeedId);
                    int cur = Level(levels[i], nextTick);
                    int after = eff == null ? cur : Math.Clamp(cur + eff.Delta, 0, needs[levels[i].NeedId].Capacity);
                    levels[i] = levels[i] with { Level = after, At = nextTick };
                }
                curTick = nextTick;
            }
            else
            {
                long nextCandidate = long.MaxValue;
                foreach (var eff in rule.Effects)
                {
                    if (eff.Delta <= 0) continue;
                    var nr = needs[eff.NeedId];
                    if (nr.Decay <= 0) continue;
                    var ls = levels.First(l => l.NeedId == eff.NeedId);
                    int cur = Level(ls, curTick);
                    int minDeficit = rule.Cost <= 0 ? 1 : (int)Math.Ceiling(Math.Sqrt(rule.Cost / (double)nr.Weight + 1));
                    int targetLevel = Math.Max(0, nr.Capacity - minDeficit);
                    long ticksToWait = cur > targetLevel
                        ? (cur - targetLevel + nr.Decay - 1) / nr.Decay
                        : Math.Max(1L, Math.Max(rule.Duration, (r.End - rule.Duration - curTick) / 8));
                    nextCandidate = Math.Min(nextCandidate, curTick + ticksToWait);
                }
                if (nextCandidate == long.MaxValue || nextCandidate > r.End - rule.Duration) break;
                curTick = nextCandidate;
            }
        }
        return total;
    }

    private void ActivateLinkedTerm(Proposal p, OfferTerm term, ActorIdentities ids)
    {
        var duties = term.Duties ?? [];
        var rights = term.Rights ?? [];
        var m = minds[p.ActorId];
        var identity = ids.Resolve(new(ActorId: p.ActorId))!;
        Require(NetworkTransit?.Invoke(p.ActorId) != true && m.RetiredAt == null, "Unavailable party.");

        var liveGoals = MakeRoom(m, (m.Goals ?? []).Where(g => IsGoalLiveForCap(g.Rule, tick)).ToArray(), duties.Length)
            ?? throw new ArgumentException("Circumstances changed.");

        foreach (var r in rights)
        {
            Require(EntitlementLiveForActor(r, p, p.ActorId, tick, identity, checkSiteAccess: true, inclusiveFinish: false),
                "Linked entitlement is unavailable.");
            if (r.Exclusive)
                Require(!HasExclusiveRightConflict(r.EntitlementId, r.Start, r.End, p.ProposalId),
                    "Conflicting exclusive right claim.");
        }

        var built = new GoalState[duties.Length];
        for (int i = 0; i < duties.Length; i++)
        {
            var c = LinkedDutyGoal(p, term, duties[i]);
            CheckGoal(c, m.Profile.ActorId);
            Require(c.ProposalId != null && actions[c.ActionId].AgreementOnly == true, "An agreement requires authorization.");
            Require(!liveGoals.Any(g => g.Rule.GoalId == c.GoalId), "Duplicate agreement duty.");
            Require(!liveGoals.Any(g => g.Rule.ProposalId != null && CommitmentsOverlap(g.Rule, c, tick)),
                "Conflicting authorized commitment.");
            built[i] = new GoalState(c, null, m.Turns);
        }

        if (built.Length == 0)
        {
            var woken = m.Step == null ? m with { Choice = null } : m;
            WakeDecision(m, woken);
            return;
        }

        var next = liveGoals.Concat(built).OrderBy(g => g.Rule.GoalId, StringComparer.Ordinal).ToArray();
        var kept = m.Directions?.Where(d => next.Any(g => g.Rule.GoalId == d.Report.GoalId &&
            g.Rule.Revision == d.Report.GoalRevision)).ToArray();
        var updated = m with
        {
            Goals = next,
            Choice = m.Step == null ? null : m.Choice,
            Directions = kept is { Length: > 0 } ? kept : null
        };
        if (m.Step == null && DecidesAt(m) > tick)
        {
            Require(queue.Remove(Key(m)), "Missing decision.");
            updated = updated with { Due = tick, Priority = Urgency(m.Profile, tick) };
            queue.Add(Key(updated));
        }
        minds[p.ActorId] = updated;
        if (discretionaryActors.Count > 0 && IsRunningDiscretionaryAction(updated) && HasActiveCommitment(updated, tick, identity))
            TryPreemptDiscretionaryStep(updated, "commitment");
    }
}
