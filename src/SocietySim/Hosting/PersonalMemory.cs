using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SocietySim.Hosting;

public sealed record Observation(string EventId, long Tick, string Text, string[] Witnesses,
    string? Site = null, string? Kind = null, string? Subject = null)
{
    public int? Weight { get; init; }
}
public sealed record Recollection(string EventId, long Tick, string Text, string? Site = null, string? Kind = null, string? Subject = null)
{
    public int? Weight { get; init; }
    public int? EffectiveWeight { get; init; }
}
internal sealed record MemoryCompaction(int FoldedCount, long FoldedThroughTick, Dictionary<string, string> FoldedHashes);
internal sealed record MemoryImage(string[] Actors, Observation[] Events, KnowledgeCard[]? Cards = null)
{
    public MemoryCompaction? Compacted { get; init; }
    // Which of the events are outcomes the engine wrote itself. Only a compacted save says so.
    public string[]? OwnOutcomes { get; init; }
    public MemoryPolicy? Policy { get; init; }
    public ActorRoutineSummariesImage[]? RoutineSummaries { get; init; }
}

internal sealed partial class PersonalMemory
{
    private readonly Dictionary<string, List<Recollection>> actors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Observation> events = new(StringComparer.Ordinal);
    private readonly List<Observation> ordered = [];
    private int foldedCount;
    private long foldedThroughTick;
    private readonly Dictionary<string, string> foldedHashes = new(StringComparer.Ordinal);
    // The engine reports the outcome of an intent once. So once such an entry is folded, nothing has to recognize it
    // again, and only the count remembers it (#404). Everything else can be repeated by the host and keeps a fingerprint.
    private readonly HashSet<string> ownOutcomes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> actorObsVersions = new(StringComparer.Ordinal);

    internal int ActorCount => actors.Count;
    internal bool Registered(string actor) => actors.ContainsKey(actor);
    internal int ObservationCount => events.Count;
    internal long ObservationVersion(string actorId) => actorObsVersions.GetValueOrDefault(actorId);
    internal long PublicKnowledgeVersion => knowledge.PublicVersion;
    internal long KnowledgeVersion(string actorId) => knowledge.ActorVersion(actorId);
    private long lastObsTick;
    internal long LastTick => Math.Max(lastObsTick, Math.Max(foldedThroughTick, knowledge.LastTick));
    internal void NoteObservationTick(long tick) { if (tick > lastObsTick) lastObsTick = tick; }

    internal int ActorMemoryCount(string actor, long? asOfTick = null)
    {
        if (!actors.TryGetValue(actor, out var list)) return 0;
        if (asOfTick == null) return list.Count;
        int count = 0;
        foreach (var o in ordered)
            if (o.Tick <= asOfTick.Value && Array.BinarySearch(o.Witnesses, actor, StringComparer.Ordinal) >= 0)
                count++;
        return count;
    }

    internal Recollection[] RecallAsOf(string actor, long asOfTick, int limit, string? orderBy = null)
    {
        if (orderBy is not (null or "recent" or "weight"))
            throw new ArgumentException("Select memory order 'recent' or 'weight'.");
        if (limit <= 0 || !actors.ContainsKey(actor)) return [];
        var matches = new List<Recollection>();
        foreach (var o in ordered)
            if (o.Tick <= asOfTick && Array.BinarySearch(o.Witnesses, actor, StringComparer.Ordinal) >= 0)
                matches.Add(AttachEffectiveWeight(new(o.EventId, o.Tick, o.Text, o.Site, o.Kind, o.Subject) { Weight = o.Weight }, asOfTick));
        if (orderBy == "weight") return SortRecallByWeight(matches, asOfTick, limit);
        if (matches.Count > limit) matches.RemoveRange(0, matches.Count - limit);
        return [.. matches];
    }
    internal int FoldedCount => foldedCount;
    internal bool HasObservation(string id) => events.ContainsKey(id) || foldedHashes.ContainsKey(id);
    internal bool WitnessedAtOrBefore(string actor, string eventId, long asOfTick) =>
        events.TryGetValue(eventId, out var e) && e.Tick <= asOfTick &&
        Array.BinarySearch(e.Witnesses, actor, StringComparer.Ordinal) >= 0;
    internal bool TryGetWitnessedAtOrBefore(string actor, string eventId, long asOfTick, out Observation? observation)
    {
        if (events.TryGetValue(eventId, out var e) && e.Tick <= asOfTick &&
            Array.BinarySearch(e.Witnesses, actor, StringComparer.Ordinal) >= 0)
        {
            observation = e;
            return true;
        }
        observation = null;
        return false;
    }
    internal bool HasLesson(string id) => knowledge.HasRecord(id);
    internal bool HasTurnCard(string id) => knowledge.HasTurnCard(id);
    internal bool IsCanonCard(string id) => knowledge.IsCanon(id);

    private static string Fingerprint(Observation o)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void AppendField(string? value)
        {
            if (value == null)
            {
                hasher.AppendData([0xff, 0xff, 0xff, 0xff]);
                return;
            }
            byte[] utf8 = Encoding.UTF8.GetBytes(value);
            Span<byte> len = stackalloc byte[4];
            BitConverter.TryWriteBytes(len, utf8.Length);
            hasher.AppendData(len);
            hasher.AppendData(utf8);
        }
        AppendField(o.Tick.ToString(CultureInfo.InvariantCulture));
        AppendField(o.Text);
        AppendField(o.Site);
        AppendField(o.Kind);
        AppendField(o.Subject);
        Span<byte> wCount = stackalloc byte[4];
        BitConverter.TryWriteBytes(wCount, o.Witnesses.Length);
        hasher.AppendData(wCount);
        foreach (string w in o.Witnesses) AppendField(w);
        if (o.Weight is int wgt)
        {
            AppendField("w");
            AppendField(wgt.ToString(CultureInfo.InvariantCulture));
        }
        return Convert.ToHexStringLower(hasher.GetHashAndReset())[..32];
    }

    public bool Register(string actor)
    {
        ModuleCatalog.CheckId(actor, nameof(actor));
        return actors.TryAdd(actor, []);
    }

    internal bool ValidateObserve(
        Observation observation,
        HashSet<string>? extraRegistered,
        Dictionary<string, Observation>? pendingObs,
        out Observation stored)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ModuleCatalog.CheckId(observation.EventId, nameof(observation.EventId));
        if (observation.Site != null) ModuleCatalog.CheckId(observation.Site, "site");
        if (observation.Kind != null) ModuleCatalog.CheckId(observation.Kind, "kind");
        if (observation.Subject != null) ModuleCatalog.CheckId(observation.Subject, "subject");
        if (observation.Tick < 0 || string.IsNullOrWhiteSpace(observation.Text) || observation.Text.Length > 4096 ||
            observation.Witnesses == null)
            throw new ArgumentException("Supply a nonnegative host tick, a short account and an explicit witness list.");
        if (observation.Weight is < 0 or > MaxWeight)
            throw new ArgumentException($"Observation weight must be between 0 and {MaxWeight}.");
        var witnesses = observation.Witnesses.ToArray();
        Array.Sort(witnesses, StringComparer.Ordinal);
        for (int i = 0; i < witnesses.Length; i++)
        {
            if (!ModuleCatalog.ValidId(witnesses[i]) ||
                (!actors.ContainsKey(witnesses[i]) && (extraRegistered == null || !extraRegistered.Contains(witnesses[i]))))
                throw new ArgumentException("Register every witness before reporting the event.");
            if (i > 0 && witnesses[i] == witnesses[i - 1]) throw new ArgumentException("Duplicate witness.");
        }
        stored = observation with { Witnesses = witnesses };
        if (foldedHashes.TryGetValue(stored.EventId, out string? foldedHash))
        {
            if (foldedHash != Fingerprint(stored))
                throw new InvalidOperationException("Event ID already identifies a different observation.");
            return false;
        }
        Observation? prior = null;
        if (pendingObs != null && pendingObs.TryGetValue(stored.EventId, out var po)) prior = po;
        else events.TryGetValue(stored.EventId, out prior);
        if (prior != null)
        {
            if (prior.Tick != stored.Tick || prior.Text != stored.Text || prior.Site != stored.Site ||
                prior.Kind != stored.Kind || prior.Subject != stored.Subject || prior.Weight != stored.Weight ||
                !prior.Witnesses.SequenceEqual(witnesses))
                throw new InvalidOperationException("Event ID already identifies a different observation.");
            return false;
        }
        return true;
    }

    public bool Observe(Observation observation)
    {
        if (!ValidateObserve(observation, null, null, out var stored)) return false;
        var witnesses = stored.Witnesses;
        events.Add(stored.EventId, stored);
        ordered.Add(stored);
        var memory = new Recollection(stored.EventId, stored.Tick, stored.Text, stored.Site, stored.Kind, stored.Subject)
        {
            Weight = stored.Weight
        };
        foreach (var witness in witnesses)
        {
            actors[witness].Add(memory);
            actorObsVersions[witness] = actorObsVersions.GetValueOrDefault(witness) + 1;
        }
        return true;
    }

    /// <param name="once">The engine never repeats this receipt.</param>
    public void ObservePersonalOutcome(string receipt, long tick, string text, string actor, string? site, string good, string kind = "meal", bool once = false)
    {
        // The host can supply arbitrary event IDs, including one that resembles an engine receipt.
        string id = receipt;
        for (int suffix = 1; HasObservation(id); suffix++)
            id = FormattableString.Invariant($"{receipt}/{suffix}");
        Register(actor);
        Observe(new(id, tick, text, [actor], site, kind, good));
        if (once) ownOutcomes.Add(id);
    }

    internal StepCause[] RecentStepCauses(string actorId, long atTick, int maxCount = 2)
    {
        if (maxCount <= 0 || !actors.TryGetValue(actorId, out var entries) || entries.Count == 0)
            return [];
        var result = new List<StepCause>(Math.Min(maxCount, entries.Count));
        int scanned = 0;
        for (int i = entries.Count - 1; i >= 0 && scanned < 8 && result.Count < maxCount; i--)
        {
            scanned++;
            var r = entries[i];
            if (r.Tick > atTick) continue;
            if (r.Subject == null && r.Site == null) continue;
            if (r.EventId.StartsWith("behavior/", StringComparison.Ordinal)) continue;
            result.Add(new("observation", r.EventId, SubjectId: r.Subject, SiteId: r.Site, Tick: r.Tick));
        }
        return [.. result];
    }

    public Recollection[] Recall(string actor, int limit, string? subject = null, string? kind = null, string? orderBy = null, long? asOfTick = null, long nowTick = 0)
    {
        ModuleCatalog.CheckId(actor, nameof(actor));
        if (limit is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(limit));
        if (subject != null) ModuleCatalog.CheckId(subject, nameof(subject));
        if (kind != null) ModuleCatalog.CheckId(kind, nameof(kind));
        if (orderBy is not (null or "recent" or "weight"))
            throw new ArgumentException("Select memory order 'recent' or 'weight'.");
        if (asOfTick is < 0)
            throw new ArgumentException("Supply a nonnegative asOfTick.");
        if (!actors.TryGetValue(actor, out var entries)) throw new ArgumentException("Unknown actor.");
        long refTick = asOfTick ?? nowTick;
        if (orderBy == "weight")
        {
            var pool = new List<Recollection>(entries.Count);
            foreach (var e in entries)
            {
                if ((subject == null || e.Subject == subject) &&
                    (kind == null || e.Kind == kind) &&
                    (asOfTick == null || e.Tick <= asOfTick.Value))
                    pool.Add(e);
            }
            return SortRecallByWeight(pool, refTick, limit);
        }
        if (subject == null && kind == null && asOfTick == null && memoryPolicy == null)
            return entries.GetRange(Math.Max(0, entries.Count - limit), Math.Min(limit, entries.Count)).ToArray();
        var matched = new List<Recollection>(Math.Min(limit, entries.Count));
        for (int i = entries.Count - 1; i >= 0 && matched.Count < limit; i--)
        {
            var e = entries[i];
            if ((subject == null || e.Subject == subject) &&
                (kind == null || e.Kind == kind) &&
                (asOfTick == null || e.Tick <= asOfTick.Value))
                matched.Add(AttachEffectiveWeight(e, refTick));
        }
        matched.Reverse();
        return [.. matched];
    }

    private readonly ContextKnowledge knowledge = new();
    internal Social? Social { get; set; }
    internal AffectBook? Affect { get; set; }
    internal Func<string, string, long, bool>? AffectListenerCanSee { get; set; }
    internal SensorsBook? Sensors { get; set; }
    internal ActorIdentities? Identities { get; set; }
    public bool Learn(KnowledgeCard card) => knowledge.Add(card, actors.ContainsKey);
    public bool Teach(Teaching lesson) => knowledge.Teach(lesson, actors.ContainsKey);
    public ContextRef[] LinksFor(Evidence evidence) => evidence.SnapshotRevision == null ? knowledge.LinksFor(evidence) : [];

    public IEnumerable<Evidence> Visible(ContextQuery query)
    {
        if (!actors.TryGetValue(query.ActorId, out var witnessed) ||
            (query.ListenerId != null && !actors.ContainsKey(query.ListenerId))) throw new ArgumentException("Unknown actor or listener.");
        foreach (var e in witnessed)
            if (e.Tick <= query.AsOfTick)
                yield return new(e.EventId, "memory", "witnessed", e.EventId, e.Tick, e.Text, e.Site, e.Kind, e.Subject);
        if (!query.ObservationsOnly)
            foreach (var card in knowledge.Visible(query)) yield return card;
        if (Social != null) foreach (var evidence in Social.Visible(query, Identities)) yield return evidence;
        if (Affect != null)
            foreach (var evidence in Affect.Visible(query, AffectListenerCanSee ?? ((_, _, _) => false)))
                yield return evidence;
        if (Sensors != null && Identities != null)
            foreach (var evidence in Sensors.Visible(query, Identities))
                yield return evidence;
    }

    internal IEnumerable<(long Tick, string? SiteId)> WitnessedSubjectOrSiteRecords(
        string actorId,
        string? subjectId,
        string? siteId,
        string? regionId,
        long asOfTick,
        Func<string, string?>? siteToRegion)
    {
        if (!actors.TryGetValue(actorId, out var entries) || entries.Count == 0)
            yield break;
        if (subjectId == null && siteId == null && regionId == null)
            yield break;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var r = entries[i];
            if (r.Tick > asOfTick) continue;
            if (r.EventId.StartsWith("behavior/", StringComparison.Ordinal)) continue;
            if (subjectId != null && r.Subject != subjectId) continue;
            if (siteId != null && r.Site != siteId) continue;
            if (regionId != null && (r.Site == null || siteToRegion?.Invoke(r.Site) != regionId)) continue;
            yield return (r.Tick, r.Site);
        }
    }

    public Evidence? ReadAccount(ReadAccountRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Record);
        ModuleCatalog.CheckId(request.Record.Domain, "domain");
        ModuleCatalog.CheckId(request.Record.Id, "id");
        if (request.AsOfTick < 0 || !actors.ContainsKey(request.ActorId) ||
            (request.ListenerId != null && !actors.ContainsKey(request.ListenerId)))
            throw new ArgumentException("Supply a nonnegative tick and registered audience.");
        if (request.Record.Domain == "persona" && Affect != null && request.Record.Id == $"affect/{request.ActorId}/summary")
        {
            var card = Affect.Visible(new(request.ActorId, "affect", request.AsOfTick, ListenerId: request.ListenerId),
                AffectListenerCanSee ?? ((_, _, _) => false)).FirstOrDefault();
            if (card != null) return card;
        }
        if (request.Record.Domain == "intelligence" && Sensors != null && Identities != null &&
            request.Record.Id.StartsWith(SensorsBook.TrackEvidencePrefix, StringComparison.Ordinal))
        {
            return Sensors.ReadAccount(request, Identities);
        }
        if (request.Record.Domain != "memory") return knowledge.ReadAccount(request);
        if (!events.TryGetValue(request.Record.Id, out var e) || e.Tick > request.AsOfTick ||
            Array.BinarySearch(e.Witnesses, request.ActorId, StringComparer.Ordinal) < 0) return null;
        return new(e.EventId, "memory", "witnessed", e.EventId, e.Tick, e.Text, e.Site, e.Kind, e.Subject);
    }

    public MemoryImage Capture() =>
        new(actors.Keys.Order(StringComparer.Ordinal).ToArray(), ordered.ToArray(), knowledge.Capture())
        {
            Compacted = foldedCount > 0 ? new(foldedCount, foldedThroughTick, new(foldedHashes, StringComparer.Ordinal)) : null,
            OwnOutcomes = ownOutcomes.Count > 0 ? [.. ordered.Select(o => o.EventId).Where(ownOutcomes.Contains)] : null,
            Policy = memoryPolicy,
            RoutineSummaries = CaptureRoutineSummaries()
        };

    public MemoryImage CaptureCompacted(CompactionPolicy policy, HashSet<string>? protectedIds, long nowTick = 0)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (memoryPolicy != null) return CaptureCompactedWithPolicy(policy, protectedIds, nowTick);
        bool[] keep = new bool[ordered.Count];
        Dictionary<string, int> perActorKept = new(StringComparer.Ordinal);
        int witnesslessKept = 0;

        for (int i = ordered.Count - 1; i >= 0; i--)
        {
            var o = ordered[i];
            bool isProtected = protectedIds != null && protectedIds.Contains(o.EventId);
            bool recentForActor;
            if (o.Witnesses.Length == 0)
            {
                recentForActor = witnesslessKept < policy.RetainObservations;
            }
            else
            {
                recentForActor = o.Witnesses.Any(w => perActorKept.GetValueOrDefault(w) < policy.RetainObservations);
            }
            if (!isProtected && !recentForActor) continue;
            keep[i] = true;
            if (o.Witnesses.Length == 0) witnesslessKept++;
            else foreach (string w in o.Witnesses) perActorKept[w] = perActorKept.GetValueOrDefault(w) + 1;
        }

        List<Observation> retained = new(ordered.Count);
        Dictionary<string, string> nextHashes = new(foldedHashes, StringComparer.Ordinal);
        List<string> own = [];
        long nextThrough = foldedThroughTick;
        for (int i = 0; i < ordered.Count; i++)
        {
            var o = ordered[i];
            bool isOwn = ownOutcomes.Contains(o.EventId);
            if (keep[i])
            {
                retained.Add(o);
                if (isOwn) own.Add(o.EventId);
            }
            else
            {
                if (!isOwn) nextHashes[o.EventId] = Fingerprint(o);
                nextThrough = Math.Max(nextThrough, o.Tick);
            }
        }
        // Only statistics use the exact number, so a very old world stops counting instead of failing to save.
        int nextCount = (int)Math.Min(int.MaxValue, (long)foldedCount + ordered.Count - retained.Count);
        return new(actors.Keys.Order(StringComparer.Ordinal).ToArray(), retained.ToArray(), knowledge.Capture())
        {
            Compacted = nextCount > 0 ? new(nextCount, nextThrough, nextHashes) : null,
            OwnOutcomes = own.Count > 0 ? [.. own] : null
        };
    }

    public IncidentReport MakeReport(ReportIntent intent)
    {
        ModuleCatalog.CheckId(intent.ActorId, "actorId");
        ModuleCatalog.CheckId(intent.EventId, "eventId");
        ModuleCatalog.CheckId(intent.ReportId, "reportId");
        if (!events.TryGetValue(intent.EventId, out var observed) ||
            Array.BinarySearch(observed.Witnesses, intent.ActorId, StringComparer.Ordinal) < 0)
            throw new InvalidOperationException("No witnessed observation for this actor and event.");
        if (observed.Site == null || observed.Kind == null)
            throw new InvalidOperationException("The observation has no recorded site or incident kind.");
        return new(intent.ReportId, intent.ActorId, observed.Site, observed.Kind, observed.Tick, observed.Subject, observed.EventId);
    }

    public static PersonalMemory Restore(MemoryImage image)
    {
        if (image.Events.Contains(null!)) throw new InvalidDataException("Invalid memory in checkpoint.");
        try { return Read(image); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid memory in checkpoint.", e);
        }
    }

    private static PersonalMemory Read(MemoryImage image)
    {
        var book = new PersonalMemory();
        if (image.Compacted is { } compacted)
        {
            if (compacted.FoldedCount < 1 || compacted.FoldedThroughTick < 0 || compacted.FoldedHashes == null ||
                compacted.FoldedHashes.Count > compacted.FoldedCount)
                throw new InvalidDataException("Invalid memory epoch compaction metadata.");
            foreach (var (eventId, hash) in compacted.FoldedHashes)
            {
                if (!ModuleCatalog.ValidId(eventId) || hash == null || hash.Length != 32 || !hash.All(Uri.IsHexDigit))
                    throw new InvalidDataException("Invalid folded observation fingerprint in checkpoint.");
                book.foldedHashes.Add(eventId, hash.ToLowerInvariant());
            }
            book.foldedCount = compacted.FoldedCount;
            book.foldedThroughTick = compacted.FoldedThroughTick;
        }
        foreach (var actor in image.Actors) if (!book.Register(actor)) throw new InvalidDataException("Duplicate actor in checkpoint.");
        foreach (var entry in image.Events)
        {
            if (book.foldedHashes.ContainsKey(entry.EventId)) throw new InvalidDataException("Duplicate observation in checkpoint.");
            if (!book.Observe(entry)) throw new InvalidDataException("Duplicate observation in checkpoint.");
            book.NoteObservationTick(entry.Tick);
        }
        if (image.OwnOutcomes is { } own && (own.Length == 0 || own.Any(id => id == null ||
                !book.events.TryGetValue(id, out var e) || e.Kind != "behavior" || e.Witnesses.Length != 1 || !book.ownOutcomes.Add(id))))
            throw new InvalidDataException("Invalid list of action outcomes in checkpoint.");
        foreach (var card in image.Cards ?? []) if (!book.Learn(card)) throw new InvalidDataException("Duplicate knowledge in checkpoint.");
        book.knowledge.ValidateLessons(book.Registered);
        RestoreRetention(image, book);
        return book;
    }
}
