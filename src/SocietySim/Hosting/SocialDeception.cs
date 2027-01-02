namespace SocietySim.Hosting;

public sealed record Disposition(int Honesty = 100, int SelfInterest = 50, int Loyalty = 50, int Caution = 50)
{
    internal bool Valid => Honesty is >= 0 and <= 100 && SelfInterest is >= 0 and <= 100 &&
        Loyalty is >= 0 and <= 100 && Caution is >= 0 and <= 100;
}

public sealed record DeceptionRecord(string EventId, string Speaker, string Recipient, string Subject,
    string Predicate, string ClaimedValue, string Classification, string Motive,
    string? ContradictedOrigin, string? KnownValue, long Tick, bool Exposed, long Until)
{
    public string? Text { get; init; }
}

public sealed record VeracityQuery(string EventId);

public sealed record VeracityReport(string EventId, string Origin, string Speaker, string Recipient,
    string Classification, string? Motive, string? ContradictedOrigin, string? KnownValue,
    string ClaimedValue, bool Exposed, int SpeakerHonesty);

internal sealed partial class Social
{
    private readonly Dictionary<string, Disposition> personalities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DeceptionRecord> deceptionsByEvent = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> deceptionsByOrigin = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> exposedByEvent = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> liesBySpeaker = new(StringComparer.Ordinal);
    private readonly HashSet<(string Victim, string Origin)> exposedLies = [];
    private readonly Dictionary<(string Victim, string Liar), int> caughtCounts = [];
    private readonly HashSet<(string Victim, string Speaker, string Origin)> directCorrections = [];
    private readonly Dictionary<string, int> recordedHonesty = new(StringComparer.Ordinal);

    internal Disposition PersonalityOf(string actor) => personalities.GetValueOrDefault(actor) ?? new Disposition();

    internal bool HasActiveLie(string speaker, string recipient, string subject, string predicate, long tick) =>
        liesBySpeaker.TryGetValue(speaker, out var ids) && ids.Any(id =>
        {
            var d = deceptionsByEvent[id];
            return d.Recipient == recipient && d.Subject == subject && d.Predicate == predicate &&
                tick < d.Until && !d.Exposed;
        });

    private bool CanDeceive(string speaker, string recipient, string subject, string predicate, string value,
        long tick, out string motive, out string refusal)
    {
        motive = "";
        refusal = "";
        var p = PersonalityOf(speaker);
        if (p.Honesty >= 70)
        {
            refusal = "Actor personality forbids deliberate deception.";
            return false;
        }
        // Only what has happened counts here, not how much time they spend together.
        var rel = Faded(Edge(speaker, recipient), tick);
        bool hasRival = rel.Rivalry != null;
        bool distrust = rel.Trust < 40 || rel.Affinity < 0;
        bool conceal = firsthand.TryGetValue((speaker, subject, predicate, false), out var fh) &&
            fh.Private && fh.Until > tick && !Withdrawn(speaker, fh.Origin) && fh.Value != value;
        string? situ = hasRival ? "rivalry" : conceal ? "concealment" : distrust ? "distrust" : null;
        if (p.Honesty >= 35)
        {
            if (situ == null || (p.SelfInterest < p.Honesty && p.Loyalty > 40))
            {
                refusal = "Actor has no motive to deceive this listener.";
                return false;
            }
            motive = situ;
        }
        else
        {
            motive = situ ?? "habitual";
        }
        if (p.Caution >= 70)
        {
            if (caughtCounts.GetValueOrDefault((recipient, speaker)) > 0)
            {
                refusal = "Cautious actor avoids a listener who already exposed them.";
                return false;
            }
            if (inbox.TryGetValue(recipient, out var rBox) && rBox.Values.Any(r =>
                r.Retracts == null && ToldBy(speaker, r) && r.Subject == subject &&
                r.Predicate == predicate && r.Value != value &&
                r.Received <= tick && tick < r.Until && !retracted.Contains((speaker, r.Origin)) &&
                !rBox.Values.Any(w => w.Retracts == r.Origin && w.Received <= tick)))
            {
                refusal = "Cautious actor avoids self-contradiction to the same listener.";
                return false;
            }
        }
        return true;
    }

    private void ApplyPersonality(SocialEvent e)
    {
        Check(e.Personality != null && e.Personality.Valid && e.Other == null && e.Subject == null &&
            e.Predicate == null && e.Value == null && e.Reference == null && e.Until == null && !e.Private,
            "personality needs values from 0 to 100, and nothing else.");
        personalities[e.ActorId] = e.Personality!;
    }

    private void ApplyLie(SocialEvent e)
    {
        string a = e.ActorId, b = e.Other ?? "", key = e.Subject ?? "";
        Check(b.Length > 0 && key.Length > 0 && e.Predicate != null && e.Value != null && e.Personality == null, "a lie needs other, subject, predicate and value.");
        if (!CanDeceive(a, b, key, e.Predicate!, e.Value!, e.Tick, out string motive, out string refusal))
            throw new ArgumentException(refusal);
        firsthand.TryGetValue((a, key, e.Predicate!, false), out var fh);
        var own = fh != null && fh.Observed <= e.Tick && fh.Until > e.Tick && !Withdrawn(a, fh.Origin) ? fh : null;
        var bel = own == null ? Beliefs(a, e.Tick, effective: false, subject: key).FirstOrDefault(x => x.Predicate == e.Predicate) : null;
        SocialReport? refRow = null;
        if (e.Reference != null)
        {
            Check(inbox.TryGetValue(a, out var aBox) && aBox.TryGetValue(e.Reference, out refRow) &&
                refRow.Retracts == null && !contests.ContainsKey(refRow.Origin) &&
                refRow.Subject == key && refRow.Predicate == e.Predicate && refRow.Until > e.Tick &&
                !Withdrawn(a, refRow.Origin) && refRow.Value != e.Value,
                "reference has to be a report the actor has about the same subject and predicate, with another value, that still counts.");
        }
        string classification;
        string? contradictedOrigin;
        string? knownValue;
        var p = PersonalityOf(a);
        if (own != null)
        {
            if (own.Value == e.Value)
                throw new ArgumentException("Claim matches speaker's current firsthand knowledge; use tell for sincere reports.");
            if (refRow != null) Check(refRow.Value == own.Value, "reference doesn't say what the actor has seen.");
            classification = "deliberateLie";
            contradictedOrigin = e.Reference ?? own.Origin;
            knownValue = own.Value;
        }
        else if (bel != null)
        {
            if (bel.Value == e.Value)
                throw new ArgumentException("Claim matches speaker's current belief; use tell for sincere reports.");
            if (refRow != null) Check(refRow.Value == bel.Value, "reference doesn't say what the actor believes.");
            var latestMatch = Active(a, e.Tick, key).Where(r => !contests.ContainsKey(r.Origin) &&
                r.Predicate == e.Predicate && r.Value == bel.Value)
                .OrderByDescending(r => r.Observed).ThenBy(r => r.Origin, StringComparer.Ordinal).First();
            classification = "deliberateLie";
            contradictedOrigin = e.Reference ?? latestMatch.Origin;
            knownValue = bel.Value;
        }
        else
        {
            if (p.Honesty >= 35)
                throw new ArgumentException("Situational actor cannot fabricate claims without a basis.");
            Check(e.Reference == null, "a made-up claim takes no reference.");
            classification = "fabrication";
            contradictedOrigin = null;
            knownValue = null;
        }
        Check(!inbox.TryGetValue(b, out var bBox) || !bBox.ContainsKey(e.EventId), "other already has a report with this ID.");
        long until = e.Until ?? long.MaxValue;
        Receive(b, new(e.EventId, a, key, e.Predicate!, e.Value!, e.Tick, e.Tick, "reported",
            e.EventId, null, a, 1, e.Confidence, e.Private, until, null)
        {
            Text = e.Text
        });
        Change(b, a, 0, 1, e);
        recordedHonesty[e.EventId] = p.Honesty;
        MakeUp(e.EventId, new(e.EventId, a, b, key, e.Predicate!, e.Value!, classification, motive,
            contradictedOrigin, knownValue, e.Tick, false, until)
        {
            Text = e.Text
        });
        if (!liesBySpeaker.TryGetValue(a, out var list)) liesBySpeaker[a] = list = [];
        list.Add(e.EventId);
    }

    private void ApplyExpose(SocialEvent e)
    {
        string a = e.ActorId, b = e.Other ?? "", reference = e.Reference ?? "";
        Check(b.Length > 0 && reference.Length > 0 && e.Personality == null && e.Predicate == null && e.Value == null && e.Until == null && !e.Private,
            "expose needs other and reference, and takes no predicate, value, until or private.");
        SocialReport? received = null;
        Check(inbox.TryGetValue(a, out var aBox) && aBox.TryGetValue(reference, out received), "the actor hasn't heard that report.");
        Check(received!.AnnouncementSite == null && received.Retracts == null, "an announcement or a withdrawal can't be exposed.");
        Check(received.Speaker == b || received.Observer == b, "the report doesn't come from other.");
        Check(!exposedLies.Contains((a, reference)), "the actor has already exposed that one.");
        bool ValidProof(SocialReport proof) =>
            !contests.ContainsKey(proof.Origin) &&
            !Withdrawn(a, proof.Origin) && e.Tick < proof.Until && proof.Received <= e.Tick &&
            proof.Retracts == null && proof.Subject == received.Subject &&
            proof.Predicate == received.Predicate && proof.Value != received.Value &&
            (proof.Hops == 0 || (proof.AnnouncementSite == null && proof.Observer == b && proof.Observed <= received.Observed) ||
             (proof.Speaker == b && proof.Origin != received.Origin));
        if (e.Subject != null)
        {
            if (!aBox!.TryGetValue(e.Subject, out var proof) || !ValidProof(proof))
                throw new ArgumentException("Exposing deception requires contradicting evidence held by the accuser.");
        }
        else if (!Active(a, e.Tick).Any(ValidProof))
        {
            throw new ArgumentException("Exposing deception requires contradicting evidence held by the accuser.");
        }
        if (DeceptionOf(received) is not { } lie || lie.Speaker != b)
            throw new ArgumentException("Report was not an intentional deception by this speaker.");
        deceptionsByEvent[lie.EventId] = lie with { Exposed = true };
        exposedByEvent[e.EventId] = lie.EventId;
        exposedLies.Add((a, reference));
        int count = caughtCounts.GetValueOrDefault((a, b)) + 1;
        caughtCounts[(a, b)] = count;
        int trustDelta = directCorrections.Remove((a, b, received.Origin)) ? -22 : -30;
        if (received.Speaker == b) corrected.Add((a, received.Origin));
        Change(a, b, trustDelta, -25, e);
        edges[a][b] = Edge(a, b) with { CaughtLies = count };
    }

    // Nobody knows what others have told them (#548). Only somebody who heard it from this speaker, or who was there at the same time, surely knows better.
    private bool KnowsTheyKnow(string speaker, string recipient, SocialReport own) =>
        inbox.TryGetValue(recipient, out var box) && box.TryGetValue(own.Origin, out var told) && ToldBy(speaker, told) ||
        own.Occurrence != null && occurrenceReports.TryGetValue((recipient, own.Occurrence), out var seen) && seen.Any(r => r.Hops == 0 && r.Observed == own.Observed);

    // An archived page also names who wrote it, but the writer doesn't know who reads it.
    private static bool ToldBy(string speaker, SocialReport report) => report.Speaker == speaker && report.Channel != "archive";

    private bool TryAutonomousLie(string speaker, string recipient, long tick, ActorIdentities ids, out string? subject)
    {
        subject = null;
        if (PersonalityOf(speaker).Honesty >= 70) return false;
        var candidates = firsthand.Where(kv => kv.Key.Actor == speaker && kv.Key.Predicate == "availability" && !kv.Key.Contest)
            .Select(kv => kv.Value)
            .Where(r => r.Value == "available" && r.Until > tick && !Withdrawn(speaker, r.Origin))
            .OrderBy(r => r.Subject, StringComparer.Ordinal);
        foreach (var local in candidates)
        {
            string lieId = Fingerprint(recipient, "lie/" + local.Origin);
            if (events.ContainsKey(lieId) || HasActiveLie(speaker, recipient, local.Subject, "availability", tick)) continue;
            if (inbox.TryGetValue(recipient, out var rBox) && rBox.ContainsKey(lieId) || KnowsTheyKnow(speaker, recipient, local))
                continue;
            if (!CanDeceive(speaker, recipient, local.Subject, "availability", "empty", tick, out _, out _))
                continue;
            if (Apply(new(lieId, tick, speaker, "lie", recipient, Subject: local.Subject, Predicate: "availability",
                Value: "empty", Reference: local.Origin, Until: local.Until, Confidence: local.Confidence), ids, null))
            {
                subject = local.Subject;
                return true;
            }
            return false;
        }
        return false;
    }

    public VeracityReport Veracity(VeracityQuery q)
    {
        ArgumentNullException.ThrowIfNull(q);
        ModuleCatalog.CheckId(q.EventId, "eventId");
        if (!events.TryGetValue(q.EventId, out var ev))
            throw new ArgumentException("Unknown social event.");
        int honesty = recordedHonesty.GetValueOrDefault(ev.EventId, PersonalityOf(ev.ActorId).Honesty);
        if (ev.Kind == "lie")
        {
            var d = deceptionsByEvent[ev.EventId];
            return new(d.EventId, d.EventId, d.Speaker, d.Recipient, d.Classification, d.Motive,
                d.ContradictedOrigin, d.KnownValue, d.ClaimedValue, d.Exposed, honesty);
        }
        if (ev.Kind == "tell")
            return CheckForwardedVeracity(ev, ReportToldBy(ev)!, ev.Other!, honesty);
        if (ev.Kind == "courier")
        {
            string origin = ev.Reference ?? ev.EventId;
            if (ev.FalseClaim == true && deceptionsByEvent.TryGetValue(ev.EventId, out var cd))
            {
                return new(ev.EventId, origin, cd.Speaker, cd.Recipient, cd.Classification, cd.Motive,
                    cd.ContradictedOrigin, cd.KnownValue, cd.ClaimedValue, cd.Exposed, honesty);
            }
            return CheckForwardedVeracity(ev, origin, ev.Other!, honesty);
        }
        throw new ArgumentException("Veracity inspection requires a tell, lie, or courier event.");
    }

    // Everything that anybody saw, by what it was about and who saw it, in the order in which it was recorded.
    private readonly Dictionary<(string Subject, string Predicate), Dictionary<string, List<SocialEvent>>> sightings = [];

    private void MakeUp(string origin, DeceptionRecord claim)
    {
        deceptionsByEvent[claim.EventId] = claim;
        if (!deceptionsByOrigin.TryGetValue(origin, out var ids)) deceptionsByOrigin.Add(origin, ids = []);
        ids.Add(claim.EventId);
    }

    private DeceptionRecord? MadeUp(string origin, Func<DeceptionRecord, bool> which)
    {
        if (!deceptionsByOrigin.TryGetValue(origin, out var ids)) return null;
        for (int i = ids.Count - 1; i >= 0; i--)
        {
            var d = deceptionsByEvent[ids[i]];
            if (which(d)) return d;
        }
        return null;
    }

    private SocialReport SourceReport(SocialReport report)
    {
        var cur = report;
        while (cur.Hops > 0 && cur.Speaker != null &&
               events.TryGetValue(cur.Receipt, out var ev) &&
               (ev.Kind is "tell" or "instruction" || ev.Kind == "courier" && ev.FalseClaim != true) &&
               inbox.TryGetValue(cur.Speaker, out var box) && box.TryGetValue(cur.Origin, out var prev) &&
               prev.Retracts == null &&
               eventIndex[prev.Receipt] < eventIndex[cur.Receipt] &&
               (ev.Kind is "tell" or "instruction"
                   ? prev.Receipt == cur.Parent
                   : prev.Observer == cur.Observer && prev.Subject == cur.Subject && prev.Predicate == cur.Predicate && prev.Value == cur.Value))
        {
            cur = prev;
        }
        return cur;
    }

    private DeceptionRecord? DeceptionOf(SocialReport report, int? maxEventIndex = null)
    {
        if (report.Retracts != null || report.AnnouncementSite != null) return null;
        var root = SourceReport(report);
        if (root.Hops == 0 || root.AnnouncementSite != null) return null;
        return deceptionsByEvent.TryGetValue(root.Receipt, out var d) &&
            (maxEventIndex == null || eventIndex[d.EventId] <= maxEventIndex.Value) &&
            d.Speaker == root.Observer &&
            d.Subject == root.Subject && d.Predicate == root.Predicate && d.ClaimedValue == root.Value
            ? d : null;
    }

    // What somebody saw last before that event.
    private SocialEvent? LastBefore(List<SocialEvent> own, int at)
    {
        int from = 0, to = own.Count;
        while (from < to)
        {
            int middle = (from + to) / 2;
            if (eventIndex[own[middle].EventId] < at) from = middle + 1; else to = middle;
        }
        return from == 0 ? null : own[from - 1];
    }

    // When somebody heard for the first time that an announcement was taken back, and since when it was.
    private readonly Dictionary<string, (int EventIndex, long Since)> heardTakenBack = new(StringComparer.Ordinal);

    // Whether it was right when they said it, or when the letter arrived. What happens later doesn't change that (#561).
    private VeracityReport CheckForwardedVeracity(SocialEvent ev, string origin, string recipient, int honesty)
    {
        SocialReport? rep = ev.Kind == "tell" && ev.Entry is not { Via: null } && inbox.TryGetValue(ev.ActorId, out var sBox) && sBox.TryGetValue(origin, out var told)
            ? told
            : inbox.TryGetValue(recipient, out var rBox) ? rBox.GetValueOrDefault(origin) : null;
        SocialEvent? origEv = events.GetValueOrDefault(origin);
        string subject = rep?.Subject ?? origEv?.Subject ?? "";
        string predicate = rep?.Predicate ?? origEv?.Predicate ?? "";
        string claimed = rep?.Value ?? origEv?.Value ?? "";
        int at = eventIndex[ev.EventId];
        if (rep == null ? ev.Retracts != null || origEv?.Kind == "withdraw" : rep.Retracts != null)
            return new(ev.EventId, origin, ev.ActorId, recipient, "sincere", null, null, null, claimed, false, honesty);
        string? contradictedOrigin = null;
        string? knownTruth = null;
        bool isFalse = false;
        if (rep != null && DeceptionOf(rep, at) is { } lie)
        {
            isFalse = true;
            contradictedOrigin = lie.ContradictedOrigin;
            knownTruth = lie.KnownValue;
        }
        bool Withdrawn(string id) => withdrawnAt.TryGetValue(id, out var when) && when.EventIndex < at;
        if (ev.TakenBack == true || Withdrawn(origin) ||
            ToldAnnouncement(ev) != null && heardTakenBack.TryGetValue(origin, out var back) && (back.EventIndex < at || back.Since < ev.Tick)) isFalse = true;
        // What everybody saw of it last, up to then.
        long originTick = ev.OriginTick ?? rep?.Observed ?? origEv?.Tick ?? 0;
        var recent = (sightings.GetValueOrDefault((subject, predicate))?.Values ?? Enumerable.Empty<List<SocialEvent>>()).Select(own => LastBefore(own, at)).OfType<SocialEvent>().Where(e => !Withdrawn(e.EventId) && !(e.Until <= ev.Tick)).ToArray();
        if (recent.Length > 0)
        {
            long maxObserved = recent.Max(e => e.Tick);
            if (maxObserved >= originTick && !recent.Any(e => e.Tick == maxObserved && e.Value == claimed))
            {
                var truth = recent.Where(e => e.Tick == maxObserved).MinBy(e => e.EventId, StringComparer.Ordinal)!;
                isFalse = true;
                contradictedOrigin ??= truth.EventId;
                knownTruth ??= truth.Value;
            }
        }
        return new(ev.EventId, origin, ev.ActorId, recipient, isFalse ? "honestError" : "sincere",
            null, contradictedOrigin, knownTruth, claimed, false, honesty);
    }

    private static bool IsSensitiveDirectEvent(SocialEvent ev) =>
        ev.Private || ev.Entry != null || ev.FalseClaim == true ||
        ev.Kind is "lie" or "deception" or "personality";

    internal bool IsSensitiveEvent(string eventId) =>
        IsDeception(eventId) ||
        (events.TryGetValue(eventId, out var ev) &&
         (IsSensitiveDirectEvent(ev) ||
          (ev.Kind == "withdraw" && ev.Reference != null &&
           (IsDeception(ev.Reference) ||
            (events.TryGetValue(ev.Reference, out var refEv) && IsSensitiveDirectEvent(refEv))))));

    internal bool IsEventPrivate(string eventId) =>
        events.TryGetValue(eventId, out var ev) &&
        (ev.Private || ev.FalseClaim == true || ev.Kind is "lie" or "deception" or "personality");

    internal bool KnowsActor(string actorId) =>
        edges.ContainsKey(actorId) ||
        inbox.ContainsKey(actorId) ||
        personalities.ContainsKey(actorId) ||
        liesBySpeaker.ContainsKey(actorId) ||
        departed.Contains(actorId) ||
        members.Values.Any(m => m.ContainsKey(actorId)) ||
        events.Values.Any(e => e.ActorId == actorId || e.Other == actorId || e.Subject == actorId ||
            (e.Kind != "announceDelivery" && e.AnnouncementSite == null && e.Observer == actorId));

    internal DeceptionRecord[] AllDeceptionsForActor(string actorId, long asOfTick) =>
        deceptionsByEvent.Values
            .Where(d => d.Speaker == actorId && d.Tick <= asOfTick)
            .Select(d =>
            {
                bool exposedAsOf = events.Values.Any(ex => ex.Kind == "expose" && ex.Tick <= asOfTick &&
                    exposedByEvent.GetValueOrDefault(ex.EventId) == d.EventId);
                return d with { Exposed = exposedAsOf };
            })
            .OrderBy(d => d.Tick)
            .ThenBy(d => d.EventId, StringComparer.Ordinal)
            .ToArray();

    internal DeceptionRecord[] ExposedDeceptionsForViewer(string actorId, string viewerId, long asOfTick) =>
        deceptionsByEvent.Values
            .Where(d => d.Speaker == actorId && d.Tick <= asOfTick &&
                events.Values.Any(ex => ex.Kind == "expose" && ex.ActorId == viewerId &&
                    ex.Tick <= asOfTick && exposedByEvent.GetValueOrDefault(ex.EventId) == d.EventId))
            .Select(d => d with { Exposed = true })
            .OrderBy(d => d.Tick)
            .ThenBy(d => d.EventId, StringComparer.Ordinal)
            .ToArray();

    private IEnumerable<Evidence> VisibleDeceptions(ContextQuery q, ActorIdentities? identities = null)
    {
        if (q.ListenerId == null || q.ListenerId == q.ActorId || !liesBySpeaker.TryGetValue(q.ActorId, out var ids))
            yield break;
        string? speakerName = identities?.DisplayNameOf(q.ActorId);
        foreach (string lieId in ids)
        {
            var d = deceptionsByEvent[lieId];
            if (d.Recipient == q.ListenerId && d.Tick <= q.AsOfTick && q.AsOfTick < d.Until && !d.Exposed)
                yield return new(Fingerprint(q.ActorId, "deception/" + d.EventId), "intelligence", "deception",
                    q.ActorId, d.Tick, d.Text ?? $"{d.Subject} {d.Predicate} {d.ClaimedValue}", Subject: d.Subject,
                    Kind: d.Classification, OriginId: d.EventId)
                {
                    SourceName = speakerName,
                    Report = q.ReportFields ? new(d.Predicate, d.ClaimedValue, events[d.EventId].Confidence, 0, Text: d.Text) : null
                };
        }
    }
}
