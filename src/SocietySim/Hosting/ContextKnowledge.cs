namespace SocietySim.Hosting;

public sealed record KnowledgeCard(string RecordId, string Domain, string Basis, string Source, long Tick,
    string Text, string[] KnownTo, bool Public = false, long? UntilTick = null, string[]? DiscloseTo = null, string? OriginId = null);

public sealed record Evidence(string Id, string Domain, string Basis, string Source, long Tick, string Text,
    string? Site = null, string? Kind = null, string? Subject = null, string? OriginId = null);

internal sealed class ContextKnowledge
{
    private readonly Dictionary<string, KnowledgeCard> records = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<KnowledgeCard>> byActor = new(StringComparer.Ordinal);
    private readonly List<KnowledgeCard> publicCards = [];

    public bool Add(KnowledgeCard card, Func<string, bool> registered)
    {
        ArgumentNullException.ThrowIfNull(card);
        ModuleCatalog.CheckId(card.RecordId, "recordId");
        ModuleCatalog.CheckId(card.Domain, "domain");
        ModuleCatalog.CheckId(card.Source, "source");
        if (card.OriginId != null) ModuleCatalog.CheckId(card.OriginId, "originId");
        if (card.Domain == "memory" || card.Basis is not ("canon" or "reported" or "belief") ||
            card.Tick < 0 || card.UntilTick <= card.Tick || string.IsNullOrWhiteSpace(card.Text) || card.Text.Length > 4096)
            throw new ArgumentException("Supply a named knowledge domain, basis, source, valid time and text.");
        string[] Audience(string[] ids)
        {
            ArgumentNullException.ThrowIfNull(ids);
            if (ids.Any(id => !ModuleCatalog.ValidId(id) || !registered(id)) || ids.Distinct().Count() != ids.Length)
                throw new ArgumentException("Audience must contain distinct registered actors.");
            return ids.Order(StringComparer.Ordinal).ToArray();
        }
        var saved = card with { KnownTo = Audience(card.KnownTo), DiscloseTo = card.DiscloseTo == null ? null : Audience(card.DiscloseTo) };
        if (saved.Public && saved.KnownTo.Length != 0) throw new ArgumentException("Public cards have no knower list.");
        if (records.TryGetValue(saved.RecordId, out var old))
        {
            if (!old.KnownTo.SequenceEqual(saved.KnownTo) || (old.DiscloseTo == null) != (saved.DiscloseTo == null) ||
                !(old.DiscloseTo ?? []).SequenceEqual(saved.DiscloseTo ?? []) ||
                old != (saved with { KnownTo = old.KnownTo, DiscloseTo = old.DiscloseTo }))
                throw new InvalidOperationException("Record ID already identifies different knowledge.");
            return false;
        }
        records.Add(saved.RecordId, saved);
        if (saved.Public) publicCards.Add(saved);
        foreach (var actor in saved.KnownTo)
        {
            if (!byActor.TryGetValue(actor, out var list)) byActor.Add(actor, list = []);
            list.Add(saved);
        }
        return true;
    }

    public KnowledgeCard[]? Capture() => records.Count == 0 ? null : records.Values.OrderBy(c => c.RecordId, StringComparer.Ordinal).ToArray();

    public IEnumerable<Evidence> Visible(ContextQuery query)
    {
        IEnumerable<KnowledgeCard> cards = publicCards;
        if (byActor.TryGetValue(query.ActorId, out var personal)) cards = cards.Concat(personal);
        foreach (var c in cards)
        {
            if (c.Tick > query.AsOfTick || c.UntilTick <= query.AsOfTick) continue;
            if (c.DiscloseTo != null && query.ListenerId != query.ActorId &&
                (query.ListenerId == null || Array.BinarySearch(c.DiscloseTo, query.ListenerId, StringComparer.Ordinal) < 0)) continue;
            yield return new(c.RecordId, c.Domain, c.Basis, c.Source, c.Tick, c.Text, OriginId: c.OriginId);
        }
    }
}
