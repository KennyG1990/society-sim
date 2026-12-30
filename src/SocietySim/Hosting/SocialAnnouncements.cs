namespace SocietySim.Hosting;

public sealed record SocialAnnouncementRequest(
    string AnnouncementId,
    long Tick,
    string SiteId,
    string? Subject = null,
    string? Predicate = null,
    string? Value = null,
    long LearnUntil = 0,
    long? Until = null,
    int Confidence = 80,
    string[]? PresentActors = null)
{
    public string? Text { get; init; }
    public string? Occurrence { get; init; }
    public string? Retracts { get; init; }
}

public sealed record SocialAnnouncementResult(
    bool Applied,
    string AnnouncementId,
    int Delivered,
    string[] Recipients);

public sealed record LearnAnnouncementsRequest(
    string ActorId,
    string SiteId,
    long Tick);

public sealed record LearnAnnouncementsResult(
    int Delivered,
    string[] AnnouncementIds);

internal sealed record SocialAnnouncementRecord(
    string AnnouncementId,
    long Tick,
    string SiteId,
    string Subject,
    string Predicate,
    string Value,
    long LearnUntil,
    long? Until = null,
    int Confidence = 80,
    string? Text = null,
    string? Occurrence = null,
    string? Retracts = null)
{
    public string[]? PresentActors { get; init; }
}

internal sealed partial class Social
{
    internal const int MaxAnnouncements = 4_096;

    private sealed record AnnouncementMeta(
        string SiteId,
        string Subject,
        string Predicate,
        string Value,
        long Tick,
        long? Until,
        int Confidence,
        string? Text,
        string? Occurrence,
        string? Retracts)
    {
        internal bool HasDeliveries;
        internal long MaxDeliveryTick = -1;
    }

    private readonly LinkedList<SocialAnnouncementRecord> announcementsOrder = new();
    private readonly Dictionary<string, LinkedListNode<SocialAnnouncementRecord>> announcementsById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<SocialAnnouncementRecord>> announcementsBySite = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Subject, string Predicate, string Value, int ActiveAnnouncements, bool Persistent)> occurrenceClaims = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AnnouncementMeta> announcementMeta = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> retractionByTarget = new(StringComparer.Ordinal);
    private long earliestLearnUntil = long.MaxValue;

    internal bool HasLearnableAnnouncements(string siteId, long atTick)
    {
        if (announcementsBySite.Count == 0 || !announcementsBySite.TryGetValue(siteId, out var list))
            return false;
        for (int i = 0; i < list.Count; i++)
        {
            var ann = list[i];
            if (ann.Tick <= atTick && atTick < ann.LearnUntil && (ann.Until == null || atTick < ann.Until))
                return true;
        }
        return false;
    }

    internal bool HasActiveOccurrence(string actorId, string occurrence, long atTick, HashSet<string>? pendingRetractedOrigins = null)
    {
        if (!occurrenceReports.TryGetValue((actorId, occurrence), out var list))
            return false;
        for (int i = 0; i < list.Count; i++)
        {
            var r = list[i];
            if (r.Received <= atTick && atTick < r.Until &&
                (pendingRetractedOrigins == null || !pendingRetractedOrigins.Contains(r.Origin)) &&
                !IsWithdrawnAt(actorId, r.Origin, atTick))
                return true;
        }
        return false;
    }

    private void CheckOccurrenceClaim(string occurrence, string subject, string predicate, string value, long at)
    {
        if (!occurrenceClaims.TryGetValue(occurrence, out var claim) ||
            claim.Subject == subject && claim.Predicate == predicate && claim.Value == value)
            return;
        // Announcements that have ended by then don't count, also if nothing has happened since that would have removed them.
        if (claim.Persistent || announcementsOrder.Any(a => a.Occurrence == occurrence && a.LearnUntil > at))
            throw new ArgumentException("Occurrence witnesses and announcements must share the same subject, predicate, and value.");
    }

    private void RecordOccurrenceClaim(string? occurrence, string subject, string predicate, string value, long at,
        bool persistent = true, int announcementDelta = 0)
    {
        if (occurrence == null) return;
        CheckOccurrenceClaim(occurrence, subject, predicate, value, at);
        int activeCount = occurrenceClaims.TryGetValue(occurrence, out var cur) ? cur.ActiveAnnouncements : 0;
        bool isPersistent = cur.Persistent || persistent;
        occurrenceClaims[occurrence] = (subject, predicate, value, Math.Max(0, activeCount + announcementDelta), isPersistent);
    }

    internal bool CanBeLearned(string? id, long at) =>
        !string.IsNullOrWhiteSpace(id) && announcementsById.TryGetValue(id, out var node) && at < node.Value.LearnUntil;

    internal bool HasEventOrAnnouncement(string id, long at) =>
        events.ContainsKey(id) || announcementMeta.ContainsKey(id) && !Gone(id, at) || TakenBack(id, at);

    // From the tick when it ends, an announcement that nobody heard is gone, also if nothing has happened since that would have removed it (#488).
    private bool Gone(string id, long at) =>
        announcementsById.TryGetValue(id, out var node) && node.Value.LearnUntil <= at && !announcementMeta[id].HasDeliveries;

    private bool TakenBack(string id, long at) => retractionByTarget.TryGetValue(id, out var by) && !Gone(by, at);

    // The announcement that somebody tells further, in person or in a letter. A letter can have the same ID as an announcement, so what counts is where the report comes from.
    private string? ToldAnnouncement(SocialEvent e) => e.Kind == "courier" ? e.AnnouncementSite == null ? null : e.Reference
        : e.Kind == "tell" && ReportToldBy(e) is { } told && inbox.TryGetValue(e.ActorId, out var known) && known.TryGetValue(told, out var r) && r is { AnnouncementSite: not null, Retracts: null } ? told : null;

    // If nobody ever hears it, there'll be nothing left of it. So whoever tells it now has to remember.
    private bool TakenBackUnheard(string id, long at) => TakenBack(id, at) && !announcementMeta[retractionByTarget[id]].HasDeliveries;

    private static bool SamePresentActors(string[]? saved, string[]? req)
    {
        if (saved == null && req == null) return true;
        if (saved == null || req == null) return false;
        var reqSorted = req.Order(StringComparer.Ordinal).ToArray();
        return saved.Length == reqSorted.Length && saved.AsSpan().SequenceEqual(reqSorted);
    }

    internal bool IsExactAnnouncementReplay(SocialAnnouncementRequest? req) =>
        req != null &&
        !string.IsNullOrWhiteSpace(req.AnnouncementId) &&
        announcementsById.TryGetValue(req.AnnouncementId, out var existingNode) &&
        MatchesAnnouncementReplay(existingNode.Value, req);

    private bool MatchesAnnouncementReplay(SocialAnnouncementRecord existing, SocialAnnouncementRequest req) =>
        SamePresentActors(existing.PresentActors, req.PresentActors) &&
        (req.Retracts == null
            ? existing.Retracts == null &&
              existing.Tick == req.Tick &&
              existing.SiteId == req.SiteId &&
              existing.Subject == req.Subject &&
              existing.Predicate == req.Predicate &&
              existing.Value == req.Value &&
              existing.LearnUntil == req.LearnUntil &&
              existing.Until == req.Until &&
              existing.Confidence == req.Confidence &&
              existing.Text == req.Text &&
              existing.Occurrence == req.Occurrence
            : existing.Retracts == req.Retracts &&
              existing.Tick == req.Tick &&
              existing.SiteId == req.SiteId &&
              existing.LearnUntil == req.LearnUntil &&
              existing.Confidence == req.Confidence &&
              req.Subject == null &&
              req.Predicate == null &&
              req.Value == null &&
              req.Text == null &&
              req.Occurrence == null &&
              req.Until == null);

    private SocialAnnouncementRecord? FindAnnouncementTarget(string targetId, long at)
    {
        if (Gone(targetId, at)) return null;
        if (announcementsById.TryGetValue(targetId, out var node))
            return node.Value;
        if (announcementMeta.TryGetValue(targetId, out var meta))
            return new(targetId, meta.Tick, meta.SiteId, meta.Subject, meta.Predicate, meta.Value,
                meta.Tick + 1, meta.Until, meta.Confidence, meta.Text, meta.Occurrence, meta.Retracts);
        return null;
    }

    private void AddAnnouncementEntry(SocialAnnouncementRecord rec)
    {
        var node = announcementsOrder.AddLast(rec);
        announcementsById[rec.AnnouncementId] = node;
        if (rec.LearnUntil < earliestLearnUntil)
            earliestLearnUntil = rec.LearnUntil;
        if (!announcementsBySite.TryGetValue(rec.SiteId, out var siteList))
            announcementsBySite[rec.SiteId] = siteList = [];
        siteList.Add(rec);
        if (rec.Retracts != null)
        {
            if (retractionByTarget.TryGetValue(rec.Retracts, out var existingRet))
                Check(existingRet == rec.AnnouncementId);
            else
                retractionByTarget[rec.Retracts] = rec.AnnouncementId;
        }
        else if (rec.Occurrence != null)
        {
            RecordOccurrenceClaim(rec.Occurrence, rec.Subject, rec.Predicate, rec.Value, rec.Tick, persistent: false, announcementDelta: 1);
        }
    }

    private void RemoveAnnouncementEntry(SocialAnnouncementRecord rec)
    {
        if (!announcementsById.Remove(rec.AnnouncementId, out var node))
            return;
        announcementsOrder.Remove(node);
        if (announcementsOrder.Count == 0)
            earliestLearnUntil = long.MaxValue;
        if (announcementsBySite.TryGetValue(rec.SiteId, out var siteList))
        {
            for (int i = 0; i < siteList.Count; i++)
            {
                if (siteList[i].AnnouncementId == rec.AnnouncementId)
                {
                    siteList.RemoveAt(i);
                    break;
                }
            }
            if (siteList.Count == 0)
                announcementsBySite.Remove(rec.SiteId);
        }
        if (rec.Retracts == null && rec.Occurrence != null &&
            occurrenceClaims.TryGetValue(rec.Occurrence, out var oc))
        {
            int nextActive = Math.Max(0, oc.ActiveAnnouncements - 1);
            if (nextActive == 0 && !oc.Persistent)
                occurrenceClaims.Remove(rec.Occurrence);
            else
                occurrenceClaims[rec.Occurrence] = oc with { ActiveAnnouncements = nextActive };
        }
        bool hasDeliveries = announcementMeta.TryGetValue(rec.AnnouncementId, out var meta) && meta.HasDeliveries;
        if (!hasDeliveries)
            announcementMeta.Remove(rec.AnnouncementId);
        if (rec.Retracts != null && !hasDeliveries &&
            retractionByTarget.GetValueOrDefault(rec.Retracts) == rec.AnnouncementId)
        {
            retractionByTarget.Remove(rec.Retracts);
        }
    }

    // For everything that happens without an event of its own. A save has no announcements that have ended by its latest tick.
    private void GetsTo(long at)
    {
        Tick = Math.Max(Tick, at);
        PruneAnnouncements(Tick);
    }

    internal void PruneAnnouncements(long currentTick)
    {
        if (announcementsOrder.Count == 0 || currentTick < earliestLearnUntil) return;
        long nextEarliest = long.MaxValue;
        var cur = announcementsOrder.First;
        while (cur != null)
        {
            var next = cur.Next;
            if (cur.Value.LearnUntil <= currentTick)
                RemoveAnnouncementEntry(cur.Value);
            else if (cur.Value.LearnUntil < nextEarliest)
                nextEarliest = cur.Value.LearnUntil;
            cur = next;
        }
        earliestLearnUntil = nextEarliest;
    }

    private bool CanDeliverAnnouncement(string actorId, SocialAnnouncementRecord rec, long deliveryTick, HashSet<string>? pendingRetractedOrigins = null)
    {
        if (departed.Contains(actorId)) return false;
        inbox.TryGetValue(actorId, out var box);
        if (rec.Retracts == null)
        {
            if (TakenBack(rec.AnnouncementId, deliveryTick)) return false;
            return (box == null || !box.ContainsKey(rec.AnnouncementId)) &&
                   !retracted.Contains((actorId, rec.AnnouncementId)) &&
                   (rec.Occurrence == null || !HasActiveOccurrence(actorId, rec.Occurrence, deliveryTick, pendingRetractedOrigins));
        }
        return box != null &&
               box.TryGetValue(rec.Retracts, out var targetRep) &&
               targetRep.Retracts == null &&
               targetRep.AnnouncementSite == rec.SiteId &&
               !box.ContainsKey(rec.AnnouncementId) &&
               !retracted.Contains((actorId, rec.Retracts));
    }

    private SocialEvent BuildAnnouncementDelivery(string actorId, SocialAnnouncementRecord rec, long deliveryTick) =>
        new(
            EventId: Fingerprint(actorId, "announce/" + rec.AnnouncementId),
            Tick: deliveryTick,
            ActorId: actorId,
            Kind: "announceDelivery",
            Subject: rec.Subject,
            Predicate: rec.Predicate,
            Value: rec.Value,
            Reference: rec.AnnouncementId,
            Until: rec.Retracts != null ? null : rec.Until,
            Private: false,
            Confidence: rec.Confidence)
        {
            OriginTick = rec.Tick,
            Channel = "announcement",
            Retracts = rec.Retracts,
            Observer = rec.SiteId,
            Text = rec.Text,
            Occurrence = rec.Retracts == null ? rec.Occurrence : null
        };

    public SocialAnnouncementResult Announce(
        SocialAnnouncementRequest req,
        string[] resolvedRecipients,
        ActorIdentities ids,
        Behavior? world)
    {
        ArgumentNullException.ThrowIfNull(req);
        ModuleCatalog.CheckId(req.AnnouncementId, "announcementId");
        ModuleCatalog.CheckId(req.SiteId, "siteId");
        Check(req.Confidence is >= 1 and <= 100, "confidence goes from 1 to 100.");

        if (IsExactAnnouncementReplay(req)) return new(false, req.AnnouncementId, 0, []);

        if (req.Tick < Tick) Check(false, $"tick {req.Tick} is before the latest one, {Tick}.");
        Check(req.Tick <= 1_000_000_000_000, "the tick is too large.");
        Check(req.LearnUntil > req.Tick, "learnUntil has to be later than tick.");
        Check(req.LearnUntil <= 1_000_000_000_000, "learnUntil can't be later than 1,000,000,000,000.");

        Check(!HasEventOrAnnouncement(req.AnnouncementId, req.Tick), "there already is an event or an announcement with this ID.");

        SocialAnnouncementRecord rec;
        if (req.Retracts == null)
        {
            ModuleCatalog.CheckId(req.Subject, "subject");
            ModuleCatalog.CheckId(req.Predicate, "predicate");
            if (!ModuleCatalog.ValidId(req.Value))
                throw new ArgumentException("Supply a nonblank value of up to 256 characters.", "value");
            Check(req.Until == null || req.Until.Value >= req.LearnUntil, "until can't be earlier than learnUntil.");
            Check(req.Until == null || req.Until.Value <= 1_000_000_000_000, "until can't be later than 1,000,000,000,000. Leave it out for a report without an end.");
            if (req.Text != null) ModuleCatalog.CheckSingleLineText(req.Text, "text", 512);
            if (req.Occurrence != null)
            {
                ModuleCatalog.CheckId(req.Occurrence, "occurrence");
                CheckOccurrenceClaim(req.Occurrence, req.Subject!, req.Predicate!, req.Value!, req.Tick);
            }
            rec = new(req.AnnouncementId, req.Tick, req.SiteId, req.Subject!, req.Predicate!, req.Value!,
                req.LearnUntil, req.Until, req.Confidence, req.Text, req.Occurrence, null)
            {
                PresentActors = req.PresentActors == null ? null : resolvedRecipients
            };
        }
        else
        {
            ModuleCatalog.CheckId(req.Retracts, "retracts");
            Check(req.Subject == null && req.Predicate == null && req.Value == null &&
                  req.Text == null && req.Occurrence == null && req.Until == null, "a retraction names the announcement in retracts, and takes no subject, predicate, value, text, occurrence or until.");
            Check(req.Retracts != req.AnnouncementId, "a retraction needs an ID of its own.");
            var target = FindAnnouncementTarget(req.Retracts, req.Tick);
            Check(target != null && target.Retracts == null && !TakenBack(req.Retracts, req.Tick), "retracts has to name an announcement that is still there and hasn't been taken back. One that ends without anybody hearing it is gone.");
            Check(target!.SiteId == req.SiteId, "that announcement was made at another site.");
            rec = new(req.AnnouncementId, req.Tick, req.SiteId, target!.Subject, target.Predicate, target.Value,
                req.LearnUntil, null, req.Confidence, null, null, req.Retracts)
            {
                PresentActors = req.PresentActors == null ? null : resolvedRecipients
            };
        }

        // Preflight delivery event IDs before any state mutation so Announce stays atomic.
        foreach (string actorId in resolvedRecipients)
        {
            if (CanDeliverAnnouncement(actorId, rec, req.Tick))
            {
                string deliveryId = Fingerprint(actorId, "announce/" + rec.AnnouncementId);
                Check(!HasEventOrAnnouncement(deliveryId, req.Tick) && deliveryId != rec.AnnouncementId, "another event has the ID that the engine needs for this.");
            }
        }

        int surviving = 0;
        SocialAnnouncementRecord? oldestSurviving = null;
        foreach (var entry in announcementsOrder)
        {
            if (entry.LearnUntil <= req.Tick || entry.AnnouncementId == req.Retracts)
                continue;
            oldestSurviving ??= entry;
            surviving++;
        }
        if (surviving >= MaxAnnouncements && oldestSurviving!.Tick >= req.Tick)
            throw new InvalidOperationException("Exceeded active site announcement cap (4096) on the current tick.");

        Tick = Math.Max(Tick, req.Tick);
        PruneAnnouncements(req.Tick);
        if (rec.Retracts != null && announcementsById.TryGetValue(rec.Retracts, out var targetNode))
            RemoveAnnouncementEntry(targetNode.Value);
        while (announcementsOrder.Count >= MaxAnnouncements)
            RemoveAnnouncementEntry(announcementsOrder.First!.Value);

        AddAnnouncementEntry(rec);
        announcementMeta[rec.AnnouncementId] = new(
            rec.SiteId, rec.Subject, rec.Predicate, rec.Value,
            rec.Tick, rec.Until, rec.Confidence, rec.Text, rec.Occurrence, rec.Retracts);

        var delivered = new List<string>();
        foreach (string actorId in resolvedRecipients)
        {
            if (!CanDeliverAnnouncement(actorId, rec, req.Tick))
                continue;
            var ev = BuildAnnouncementDelivery(actorId, rec, req.Tick);
            if (Apply(ev, ids, world, announcementDelivery: true))
                delivered.Add(actorId);
        }
        return new(true, req.AnnouncementId, delivered.Count, delivered.ToArray());
    }

    public LearnAnnouncementsResult LearnAnnouncements(
        string actorId,
        string siteId,
        long tick,
        ActorIdentities ids,
        Behavior? world,
        bool autoArrival = false)
    {
        ModuleCatalog.CheckId(actorId, "actorId");
        ModuleCatalog.CheckId(siteId, "siteId");
        if (tick < Tick) Check(false, $"tick {tick} is before the latest one, {Tick}.");
        Check(tick <= 1_000_000_000_000, "the tick is too large.");
        Check(ids.Resolve(new(ActorId: actorId)) != null, "actorId isn't bound to anybody.");
        Check(!departed.Contains(actorId), "the actor has exited.");
        if (!announcementsBySite.TryGetValue(siteId, out var siteList) || siteList.Count == 0)
            return new(0, []);

        var snapshot = siteList.ToArray();
        HashSet<string>? seenOccurrences = null;
        HashSet<string>? pendingRetracts = null;
        for (int i = 0; i < snapshot.Length; i++)
        {
            var ann = snapshot[i];
            if (ann.Tick > tick || tick >= ann.LearnUntil) continue;
            if (ann.Until is long until && tick >= until) continue;
            if (!CanDeliverAnnouncement(actorId, ann, tick, pendingRetracts)) continue;
            if (ann.Retracts == null && ann.Occurrence != null &&
                seenOccurrences != null && seenOccurrences.Contains(ann.Occurrence))
                continue;
            string deliveryId = Fingerprint(actorId, "announce/" + ann.AnnouncementId);
            if (HasEventOrAnnouncement(deliveryId, tick))
            {
                if (autoArrival) continue;
                Check(false, "another event has the ID that the engine needs for this.");
            }
            if (ann.Retracts != null)
                (pendingRetracts ??= new(StringComparer.Ordinal)).Add(ann.Retracts);
            else if (ann.Occurrence != null)
                (seenOccurrences ??= new(StringComparer.Ordinal)).Add(ann.Occurrence);
        }

        var deliveredIds = new List<string>();
        // Snapshot list because delivery updates Tick/pruning cleanly inside Apply.
        for (int i = 0; i < snapshot.Length; i++)
        {
            var ann = snapshot[i];
            if (ann.Tick > tick || tick >= ann.LearnUntil) continue;
            if (ann.Until is long until && tick >= until) continue;
            if (!CanDeliverAnnouncement(actorId, ann, tick)) continue;
            var ev = BuildAnnouncementDelivery(actorId, ann, tick);
            if (HasEventOrAnnouncement(ev.EventId, tick))
            {
                if (autoArrival) continue;
                Check(false, "another event has the ID that the engine needs for this.");
            }
            if (Apply(ev, ids, autoArrival ? null : world, announcementDelivery: true))
                deliveredIds.Add(ann.AnnouncementId);
        }
        return new(deliveredIds.Count, deliveredIds.ToArray());
    }

    internal SocialAnnouncementRecord[]? CaptureAnnouncements() =>
        announcementsOrder.Count == 0 ? null : announcementsOrder.ToArray();

    private void RestoreAnnouncements(SocialAnnouncementRecord[]? saved, ActorIdentities ids, long latest)
    {
        if (saved == null) return;
        if (saved.Length == 0 || saved.Length > MaxAnnouncements)
            throw new InvalidDataException("Invalid saved site announcement list.");
        long lastTick = 0;
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ann in saved)
        {
            if (ann == null)
                throw new InvalidDataException("Null site announcement in checkpoint.");
            ModuleCatalog.CheckId(ann.AnnouncementId, "announcementId");
            ModuleCatalog.CheckId(ann.SiteId, "siteId");
            ModuleCatalog.CheckId(ann.Subject, "subject");
            ModuleCatalog.CheckId(ann.Predicate, "predicate");
            if (!ModuleCatalog.ValidId(ann.Value))
                throw new ArgumentException("Supply a nonblank value of up to 256 characters.", "value");
            Check(seenIds.Add(ann.AnnouncementId) && !events.ContainsKey(ann.AnnouncementId) &&
                  !retractionByTarget.ContainsKey(ann.AnnouncementId));
            Check(ann.Tick >= lastTick && ann.Tick <= 1_000_000_000_000);
            Check(ann.LearnUntil > ann.Tick && ann.LearnUntil <= 1_000_000_000_000);
            Check(ann.Confidence is >= 1 and <= 100);
            if (ann.PresentActors != null)
            {
                string? prevActor = null;
                foreach (string actorId in ann.PresentActors)
                {
                    ModuleCatalog.CheckId(actorId, "presentActors");
                    Check(ids.Resolve(new(ActorId: actorId)) != null);
                    if (prevActor != null)
                        Check(string.CompareOrdinal(prevActor, actorId) < 0);
                    prevActor = actorId;
                }
            }
            if (ann.Retracts == null)
            {
                Check(ann.Until == null || (ann.Until.Value >= ann.LearnUntil && ann.Until.Value <= 1_000_000_000_000));
                if (ann.Text != null) ModuleCatalog.CheckSingleLineText(ann.Text, "text", 512);
                if (ann.Occurrence != null)
                {
                    ModuleCatalog.CheckId(ann.Occurrence, "occurrence");
                    CheckOccurrenceClaim(ann.Occurrence, ann.Subject, ann.Predicate, ann.Value, ann.Tick);
                }
            }
            else
            {
                ModuleCatalog.CheckId(ann.Retracts, "retracts");
                Check(ann.Retracts != ann.AnnouncementId && !events.ContainsKey(ann.Retracts) &&
                      ann.Until == null && ann.Text == null && ann.Occurrence == null);
                if (retractionByTarget.TryGetValue(ann.Retracts, out var existingRet))
                    Check(existingRet == ann.AnnouncementId);
                if (announcementMeta.TryGetValue(ann.Retracts, out var targetMeta))
                {
                    Check(targetMeta.Retracts == null &&
                          targetMeta.SiteId == ann.SiteId &&
                          targetMeta.Subject == ann.Subject &&
                          targetMeta.Predicate == ann.Predicate &&
                          targetMeta.Value == ann.Value &&
                          targetMeta.Tick <= ann.Tick &&
                          targetMeta.MaxDeliveryTick <= ann.Tick);
                }
            }
            if (announcementMeta.TryGetValue(ann.AnnouncementId, out var existingMeta))
            {
                Check(existingMeta.SiteId == ann.SiteId &&
                      existingMeta.Subject == ann.Subject &&
                      existingMeta.Predicate == ann.Predicate &&
                      existingMeta.Value == ann.Value &&
                      existingMeta.Tick == ann.Tick &&
                      existingMeta.Until == ann.Until &&
                      existingMeta.Confidence == ann.Confidence &&
                      existingMeta.Text == ann.Text &&
                      existingMeta.Occurrence == ann.Occurrence &&
                      existingMeta.Retracts == ann.Retracts);
            }
            else
            {
                announcementMeta[ann.AnnouncementId] = new(
                    ann.SiteId, ann.Subject, ann.Predicate, ann.Value,
                    ann.Tick, ann.Until, ann.Confidence, ann.Text, ann.Occurrence, ann.Retracts);
            }
            lastTick = ann.Tick;
            AddAnnouncementEntry(ann);
        }
        Tick = Math.Max(Tick, lastTick);
        // Any surviving active announcement must still be learnable at the latest event, and cannot remain retracted.
        latest = Math.Max(latest, lastTick);
        foreach (var ann in saved)
        {
            Check(ann.LearnUntil > latest);
            if (ann.Retracts == null) Check(!retractionByTarget.ContainsKey(ann.AnnouncementId));
        }
        // Time together and standoffs used to leave the ones in that had ended by then.
        PruneAnnouncements(Tick);
        // Saves from before #561 don't have it with what was told yet.
        var unheard = saved.Where(ann => ann.Retracts != null && TakenBackUnheard(ann.Retracts, Tick)).ToDictionary(ann => ann.Retracts!, ann => ann.Tick, StringComparer.Ordinal);
        if (unheard.Count == 0) return;
        foreach (var e in events.Values.Where(e => e.TakenBack == null).ToArray())
            if (ToldAnnouncement(e) is { } told && unheard.TryGetValue(told, out long since) && since < e.Tick) events[e.EventId] = e with { TakenBack = true };
    }
}
