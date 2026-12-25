namespace SocietySim.Hosting;

// Host vocabulary, independent of employment or permissions. Null fields are exact, never wildcards.
public sealed record PracticeScope(string? ActionId = null, string? InstitutionId = null)
{
    internal void Check()
    {
        if (ActionId == null && InstitutionId == null) throw new ArgumentException("An empty practice is ambiguous.");
        if (ActionId != null) ModuleCatalog.CheckId(ActionId, "actionId");
        if (InstitutionId != null) ModuleCatalog.CheckId(InstitutionId, "institutionId");
    }
}

public sealed record KnowledgeCard(string RecordId, string Domain, string Basis, string Source, long Tick,
    string Text, string[] KnownTo, bool Public = false, long? UntilTick = null, string[]? DiscloseTo = null, string? OriginId = null)
{
    public int? LessonDepth { get; init; }
    public PracticeScope? Practice { get; init; }
    public ContextRef[]? Links { get; init; }
    public bool? SelfPreference { get; init; }
}

public sealed record Teaching(string LessonId, string TeacherId, string LearnerId, long Tick, ContextRef From);

public sealed record Evidence(string Id, string Domain, string Basis, string Source, long Tick, string Text,
    string? Site = null, string? Kind = null, string? Subject = null, string? OriginId = null)
{
    public int? LessonDepth { get; init; }
    public PracticeScope? Practice { get; init; }
    public string? ChronicleId { get; init; }
    public string? CauseOf { get; init; }
    public long? SnapshotRevision { get; init; }
    public string? SourceName { get; init; }
    /// <summary>Only if the question asked for reportFields.</summary>
    public ReportFields? Report { get; init; }
    internal int? RelayHops { get; init; }
    internal string? RelayObserver { get; init; }
    internal string? RelayObserverName { get; init; }
    internal string? RelayBody { get; init; }
}

/// <summary>What a report says, without the sentence around it. The subject, the tick and the place are fields of the evidence itself.</summary>
public sealed record ReportFields(string Predicate, string Value, int Confidence, int Hops, string? Speaker = null, string? Observer = null, string? Text = null);

internal sealed class ContextKnowledge
{
    private readonly Dictionary<string, KnowledgeCard> records = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<KnowledgeCard>> byActor = new(StringComparer.Ordinal);
    private readonly List<KnowledgeCard> publicCards = [];
    private readonly Dictionary<string, long> actorVersions = new(StringComparer.Ordinal);
    internal long LastTick { get; private set; }
    // A lesson takes place at its tick. Any other card only says from when it's known, and that may still lie ahead.
    internal long LastLessonTick { get; private set; }
    internal long PublicVersion { get; private set; }
    internal long ActorVersion(string actorId) => actorVersions.GetValueOrDefault(actorId);
    internal bool HasRecord(string id) => records.ContainsKey(id);
    internal bool HasTurnCard(string id) => records.GetValueOrDefault(id)?.Domain=="turn";
    internal bool IsCanon(string id) => records.TryGetValue(id, out var card) && card.Basis == "canon";

    public bool Add(KnowledgeCard card, Func<string, bool> registered)
    {
        ArgumentNullException.ThrowIfNull(card);
        ModuleCatalog.CheckId(card.RecordId, "recordId");
        ModuleCatalog.CheckId(card.Domain, "domain");
        ModuleCatalog.CheckId(card.Source, "source");
        if (card.OriginId != null) ModuleCatalog.CheckId(card.OriginId, "originId");
        card.Practice?.Check();
        if (card.Practice != null && (card.Domain == "turn" || card.SelfPreference == true))
            throw new ArgumentException("Practices require durable guidance.");
        if (card.Domain == "memory" || card.Basis is not ("canon" or "reported" or "belief") ||
            (card.Domain == "persona" && card.RecordId.StartsWith("affect/", StringComparison.Ordinal) &&
             card.RecordId.EndsWith("/summary", StringComparison.Ordinal)) ||
            card.Tick < 0 || card.UntilTick <= card.Tick || string.IsNullOrWhiteSpace(card.Text) || card.Text.Length > 4096)
            throw new ArgumentException("Supply a named knowledge domain, basis, source, valid time and text.");
        string[] Audience(string[] ids)
        {
            ArgumentNullException.ThrowIfNull(ids);
            if (ids.Any(id => !ModuleCatalog.ValidId(id) || !registered(id)) || ids.Distinct().Count() != ids.Length)
                throw new ArgumentException("Audience must contain distinct registered actors.");
            return ids.Order(StringComparer.Ordinal).ToArray();
        }
        var links = card.Links ?? [];
        if (card.SelfPreference==true && (card.Domain!="persona" || card.Basis!="belief" || card.Public ||
            card.KnownTo is not [var owner] || owner!=card.Source || card.OriginId!=null || links.Length!=0 ||
            !IsPreference(card.Text)))
            throw new ArgumentException("Use one direct, first-person preference of the sole knower.");
        if (links.Length > 8 || links.Any(r => r == null || !ModuleCatalog.ValidId(r.Domain) || !ModuleCatalog.ValidId(r.Id)) ||
            links.Distinct().Count() != links.Length || links.Contains(new(card.Domain, card.RecordId)))
            throw new ArgumentException("Supply up to eight distinct typed links to other records.");
        var saved = card with { KnownTo = Audience(card.KnownTo), DiscloseTo = card.DiscloseTo == null ? null : Audience(card.DiscloseTo),
            Links = links.Length == 0 ? null : links.ToArray() };
        if (saved.Public && saved.KnownTo.Length != 0) throw new ArgumentException("Public cards have no knower list.");
        if (records.TryGetValue(saved.RecordId, out var old))
        {
            if (!old.KnownTo.SequenceEqual(saved.KnownTo) || (old.DiscloseTo == null) != (saved.DiscloseTo == null) ||
                !(old.DiscloseTo ?? []).SequenceEqual(saved.DiscloseTo ?? []) ||
                !(old.Links ?? []).SequenceEqual(saved.Links ?? []) ||
                old != (saved with { KnownTo = old.KnownTo, DiscloseTo = old.DiscloseTo, Links = old.Links }))
                throw new InvalidOperationException("Record ID already identifies different knowledge.");
            return false;
        }
        records.Add(saved.RecordId, saved);
        if (saved.Tick > LastTick) LastTick = saved.Tick;
        if (saved.LessonDepth != null && saved.Tick > LastLessonTick) LastLessonTick = saved.Tick;
        if (saved.Public)
        {
            publicCards.Add(saved);
            PublicVersion++;
        }
        foreach (var actor in saved.KnownTo)
        {
            if (!byActor.TryGetValue(actor, out var list)) byActor.Add(actor, list = []);
            list.Add(saved);
            actorVersions[actor] = actorVersions.GetValueOrDefault(actor) + 1;
        }
        return true;
    }

    public KnowledgeCard[]? Capture() => records.Count == 0 ? null : records.Values.OrderBy(c => c.RecordId, StringComparer.Ordinal).ToArray();

    internal ContextRef[] LinksFor(Evidence evidence) =>
        evidence.Domain != "memory" && records.TryGetValue(evidence.Id, out var card) ? card.Links ?? [] : [];

    internal static string LessonDomain(string domain) => domain switch
    {
        "lore" or "skill" => "skill",
        "rules" or "faction" => domain,
        _ => throw new ArgumentException("Choose lore, skill, rules or faction for teaching.")
    };

    private KnowledgeCard Instruction(Teaching lesson, Func<string, bool> registered)
    {
        ArgumentNullException.ThrowIfNull(lesson);
        ArgumentNullException.ThrowIfNull(lesson.From);
        ModuleCatalog.CheckId(lesson.LessonId, "lessonId");
        ModuleCatalog.CheckId(lesson.From.Id, "from.id");
        if (!registered(lesson.TeacherId) || !registered(lesson.LearnerId) || lesson.TeacherId == lesson.LearnerId || lesson.Tick < 0)
            throw new ArgumentException("Teaching needs two different registered actors and a nonnegative tick.");
        string domain = LessonDomain(lesson.From.Domain);
        if (ReadAccount(new(lesson.TeacherId, lesson.Tick, lesson.From, lesson.LearnerId)) == null)
            throw new InvalidOperationException("No shareable instruction at this tick.");
        var source = records[lesson.From.Id];
        if (source.LessonDepth is >= 1024 or < 1) throw new InvalidOperationException("Invalid teaching depth.");
        return new KnowledgeCard(lesson.LessonId, domain, "reported", lesson.TeacherId, lesson.Tick,
            source.Text, [lesson.LearnerId], UntilTick: source.UntilTick, DiscloseTo: source.DiscloseTo,
            OriginId: source.OriginId ?? source.RecordId)
        {
            Links = [lesson.From], Practice = source.Practice, LessonDepth = (source.LessonDepth ?? 0) + 1
        };
    }

    public bool Teach(Teaching lesson, Func<string, bool> registered)
    {
        var learned = Instruction(lesson, registered);
        // A replay from an older save must compare against the original skill card without upgrading it.
        if (learned.Domain == "skill" && records.TryGetValue(learned.RecordId, out var previous) && previous.LessonDepth == null)
            learned = learned with { OriginId = null, LessonDepth = null };
        return Add(learned, registered);
    }

    internal void ValidateLessons(Func<string, bool> registered)
    {
        // Cards restore in ID order. Rebuild each step only after all sources exist.
        foreach (var card in records.Values)
        {
            if (card.LessonDepth == null) continue;
            if (card.KnownTo is not [var learner] || card.Links is not [var parent])
                throw new InvalidDataException("Missing lesson audience or source.");
            var expected = Instruction(new(card.RecordId, card.Source, learner, card.Tick, parent), registered);
            // Add performs the same complete comparison used by idempotent replay.
            if (Add(expected, registered)) throw new InvalidDataException("Missing learned account.");
        }
    }

    public IEnumerable<Evidence> Visible(ContextQuery query)
    {
        IEnumerable<KnowledgeCard> cards = publicCards;
        if (byActor.TryGetValue(query.ActorId, out var personal)) cards = cards.Concat(personal);
        foreach (var c in cards)
            if (c.Practice == query.Practice && CanDisclose(c, query.ActorId, query.ListenerId, query.AsOfTick)) yield return AsEvidence(c);
    }

    public Evidence? ReadAccount(ReadAccountRequest request)
    {
        if (!records.TryGetValue(request.Record.Id, out var card) || card.Domain != request.Record.Domain ||
            (!card.Public && Array.BinarySearch(card.KnownTo, request.ActorId, StringComparer.Ordinal) < 0) ||
            !CanDisclose(card, request.ActorId, request.ListenerId, request.AsOfTick)) return null;
        return AsEvidence(card);
    }

    private static bool CanDisclose(KnowledgeCard card, string actor, string? listener, long tick) =>
        card.Tick <= tick && !(card.UntilTick <= tick) &&
        (card.DiscloseTo == null || listener == actor ||
         (listener != null && Array.BinarySearch(card.DiscloseTo, listener, StringComparer.Ordinal) >= 0));

    private static bool IsPreference(string text)
    {
        if (text.Length>256 || text.Any(char.IsControl)) return false;
        var sentence=text.EndsWith('.') ? text[..^1] : text;
        string[] prefixes=["I like ","I prefer ","I enjoy ","I dislike ","I love "];
        string[] conjunctions=[" and "," but "," because "," since "," although "," while "," whereas "," so "];
        if (conjunctions.Any(c=>sentence.Contains(c,StringComparison.OrdinalIgnoreCase))) return false;
        return prefixes.Any(p=>sentence.StartsWith(p,StringComparison.Ordinal) && sentence.Length>p.Length &&
            sentence[p.Length..].Any(char.IsLetter)) &&
            sentence.All(c=>char.IsLetterOrDigit(c) || c is ' ' or '-' or '\'' or '’');
    }

    private static Evidence AsEvidence(KnowledgeCard c) =>
        new(c.RecordId, c.Domain, c.Basis, c.Source, c.Tick, c.Text,
            Kind:c.SelfPreference==true?"selfPreference":null,OriginId:c.OriginId) { Practice = c.Practice, LessonDepth = c.LessonDepth };
}
