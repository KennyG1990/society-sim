namespace SocietySim.Hosting;

public sealed record Observation(string EventId, long Tick, string Text, string[] Witnesses,
    string? Site = null, string? Kind = null, string? Subject = null);
public sealed record Recollection(string EventId, long Tick, string Text, string? Site = null, string? Kind = null, string? Subject = null);
internal sealed record MemoryImage(string[] Actors, Observation[] Events, KnowledgeCard[]? Cards = null);

internal sealed class PersonalMemory
{
    private readonly Dictionary<string, List<Recollection>> actors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Observation> events = new(StringComparer.Ordinal);
    private readonly List<Observation> ordered = [];
    internal int ActorCount => actors.Count;
    internal bool Registered(string actor) => actors.ContainsKey(actor);
    internal int ObservationCount => events.Count;
    internal bool HasObservation(string id) => events.ContainsKey(id);
    internal bool HasLesson(string id) => knowledge.HasRecord(id);
    internal bool HasTurnCard(string id) => knowledge.HasTurnCard(id);

    public bool Register(string actor)
    {
        ModuleCatalog.CheckId(actor, nameof(actor));
        return actors.TryAdd(actor, []);
    }

    public bool Observe(Observation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ModuleCatalog.CheckId(observation.EventId, nameof(observation.EventId));
        if (observation.Site != null) ModuleCatalog.CheckId(observation.Site, "site");
        if (observation.Kind != null) ModuleCatalog.CheckId(observation.Kind, "kind");
        if (observation.Subject != null) ModuleCatalog.CheckId(observation.Subject, "subject");
        if (observation.Tick < 0 || string.IsNullOrWhiteSpace(observation.Text) || observation.Text.Length > 4096 ||
            observation.Witnesses == null)
            throw new ArgumentException("Supply a nonnegative host tick, a short account and an explicit witness list.");
        var witnesses = observation.Witnesses.ToArray();
        Array.Sort(witnesses, StringComparer.Ordinal);
        for (int i = 0; i < witnesses.Length; i++)
        {
            if (!ModuleCatalog.ValidId(witnesses[i]) || !actors.ContainsKey(witnesses[i]))
                throw new ArgumentException("Register every witness before reporting the event.");
            if (i > 0 && witnesses[i] == witnesses[i - 1]) throw new ArgumentException("Duplicate witness.");
        }
        if (events.TryGetValue(observation.EventId, out var prior))
        {
            if (prior.Tick != observation.Tick || prior.Text != observation.Text || prior.Site != observation.Site ||
                prior.Kind != observation.Kind || prior.Subject != observation.Subject || !prior.Witnesses.SequenceEqual(witnesses))
                throw new InvalidOperationException("Event ID already identifies a different observation.");
            return false;
        }
        var stored = observation with { Witnesses = witnesses };
        events.Add(stored.EventId, stored);
        ordered.Add(stored);
        var memory = new Recollection(stored.EventId, stored.Tick, stored.Text, stored.Site, stored.Kind, stored.Subject);
        foreach (var witness in witnesses) actors[witness].Add(memory);
        return true;
    }

    public void ObservePersonalOutcome(string receipt, long tick, string text, string actor, string? site, string good, string kind = "meal")
    {
        // The host can supply arbitrary event IDs, including one that resembles an engine receipt.
        string id = receipt;
        for (int suffix = 1; events.ContainsKey(id); suffix++)
            id = FormattableString.Invariant($"{receipt}/{suffix}");
        Register(actor);
        Observe(new(id, tick, text, [actor], site, kind, good));
    }

    public Recollection[] Recall(string actor, int limit)
    {
        ModuleCatalog.CheckId(actor, nameof(actor));
        if (limit is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(limit));
        if (!actors.TryGetValue(actor, out var entries)) throw new ArgumentException("Unknown actor.");
        return entries.GetRange(Math.Max(0, entries.Count - limit), Math.Min(limit, entries.Count)).ToArray();
    }

    private readonly ContextKnowledge knowledge = new();
    internal Social? Social { get; set; }
    public bool Learn(KnowledgeCard card) => knowledge.Add(card, actors.ContainsKey);
    public bool Teach(Teaching lesson) => knowledge.Teach(lesson, actors.ContainsKey);
    public ContextRef[] LinksFor(Evidence evidence) => evidence.SnapshotRevision==null ? knowledge.LinksFor(evidence) : [];

    public IEnumerable<Evidence> Visible(ContextQuery query)
    {
        if (!actors.TryGetValue(query.ActorId, out var witnessed) ||
            (query.ListenerId != null && !actors.ContainsKey(query.ListenerId))) throw new ArgumentException("Unknown actor or listener.");
        foreach (var e in witnessed)
            if (e.Tick <= query.AsOfTick)
                yield return new(e.EventId, "memory", "witnessed", e.EventId, e.Tick, e.Text, e.Site, e.Kind, e.Subject);
        foreach (var card in knowledge.Visible(query)) yield return card;
        if (Social != null) foreach (var evidence in Social.Visible(query)) yield return evidence;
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
        if (request.Record.Domain != "memory") return knowledge.ReadAccount(request);
        if (!events.TryGetValue(request.Record.Id, out var e) || e.Tick > request.AsOfTick ||
            Array.BinarySearch(e.Witnesses, request.ActorId, StringComparer.Ordinal) < 0) return null;
        return new(e.EventId, "memory", "witnessed", e.EventId, e.Tick, e.Text, e.Site, e.Kind, e.Subject);
    }

    public MemoryImage Capture() => new(actors.Keys.Order(StringComparer.Ordinal).ToArray(), ordered.ToArray(), knowledge.Capture());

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
        var book = new PersonalMemory();
        foreach (var actor in image.Actors) if (!book.Register(actor)) throw new InvalidDataException("Duplicate actor in checkpoint.");
        foreach (var entry in image.Events) if (!book.Observe(entry)) throw new InvalidDataException("Duplicate observation in checkpoint.");
        foreach (var card in image.Cards ?? []) if (!book.Learn(card)) throw new InvalidDataException("Duplicate knowledge in checkpoint.");
        return book;
    }
}
