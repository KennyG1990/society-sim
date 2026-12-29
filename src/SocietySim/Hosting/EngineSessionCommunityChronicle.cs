namespace SocietySim.Hosting;

public sealed partial class EngineSession
{
    private (ActorIdentities? Ids, LifecycleBook? Lc) EffectiveIdentityContext()
    {
        var ids = identities ?? (image.Identities != null ? ActorIdentities.Restore(image.Identities) : null);
        var lc = lifecycle ?? (image.Lifecycle != null && ids != null ? LifecycleBook.Restore(image.Lifecycle, ids) : null);
        return (ids, lc);
    }

    public bool RecordCommunityFact(CommunityFact fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        CheckForkMutation(fact.Tick);
        var (effectiveIds, effectiveLc) = EffectiveIdentityContext();
        var effectiveMem = effectiveIds == null ? (memory ?? (image.Memory != null ? PersonalMemory.Restore(image.Memory) : null)) : null;
        bool applied = Enabled(chronicle, "chronicle").Community.Record(
            fact,
            effectiveIds != null ? effectiveIds.Known : null,
            effectiveIds == null && effectiveMem != null ? effectiveMem.Registered : null,
            effectiveLc);
        return RecordApplied(
            applied,
            fact.Tick,
            "chronicle",
            "community." + fact.Kind,
            eventId: fact.EventId,
            actorId: fact.ActorId,
            otherActorId: fact.RelatedActorId,
            siteId: fact.CommunityId,
            subjectId: fact.TargetId,
            referenceId: fact.RetractsEventId,
            isPrivate: fact.Visibility != "public");
    }

    private static bool IsSensitiveSocialImageEvent(SocialEvent e, SocialEvent[] allEvents) =>
        e.Private || e.Entry != null || e.FalseClaim == true || e.Kind is "lie" or "deception" or "personality" ||
        (e.Kind == "withdraw" && e.Reference != null &&
         allEvents.Any(r => r.EventId == e.Reference &&
             (r.Private || r.Entry != null || r.FalseClaim == true || r.Kind is "lie" or "deception" or "personality")));

    private bool IsProtectedCommunityEvidence(string id) =>
        memory?.HasObservation(id) == true ||
        (memory == null && (image.Memory?.Events.Any(o => o.EventId == id) == true ||
                            image.Memory?.Compacted?.FoldedHashes.ContainsKey(id) == true)) ||
        social?.IsSensitiveEvent(id) == true ||
        (social == null && image.Social?.Events is { } parkedSocial &&
         parkedSocial.Any(e =>
             (e.EventId == id && IsSensitiveSocialImageEvent(e, parkedSocial)) ||
             (e.FalseClaim == true && e.Reference == id) ||
             (e.Kind == "withdraw" && e.EventId == id && e.Reference != null &&
              parkedSocial.Any(r => r.FalseClaim == true && r.Reference == e.Reference)))) ||
        (chronicle?.TryGetEntry(id, out var ce) == true && ce.Visibility != "public") ||
        (chronicle?.Community.TryGetFact(id, out var cf) == true && cf.Visibility != "public");

    public CommunityHistoryView CommunityHistory(CommunityHistoryQuery query)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var book = Enabled(chronicle, "chronicle");
        var (_, effectiveLc) = EffectiveIdentityContext();
        return book.Community.QueryHistory(
            query,
            world,
            LastEventTick(),
            book,
            effectiveLc,
            households?.Capture()?.Events ?? image.Households?.Events,
            ChronicleEvidence(query?.ViewerId),
            IsProtectedCommunityEvidence);
    }

    public CommunityFamiliesView CommunityFamilies(CommunityFamiliesQuery query)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var book = Enabled(chronicle, "chronicle");
        var (effectiveIds, effectiveLc) = EffectiveIdentityContext();
        return book.Community.QueryFamilies(
            query,
            world,
            LastEventTick(),
            effectiveLc,
            effectiveIds,
            ChronicleEvidence(query?.ViewerId),
            IsProtectedCommunityEvidence);
    }

    public CommunityCensusView CommunityCensus(CommunityCensusQuery query)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var book = Enabled(chronicle, "chronicle");
        var (_, effectiveLc) = EffectiveIdentityContext();
        return book.Community.QueryCensus(query, world, LastEventTick(), effectiveLc, ChronicleEvidence(query?.ViewerId));
    }

    public CommunityMemorialsView CommunityMemorials(CommunityMemorialsQuery query)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var book = Enabled(chronicle, "chronicle");
        var (effectiveIds, effectiveLc) = EffectiveIdentityContext();
        return book.Community.QueryMemorials(
            query,
            world,
            LastEventTick(),
            book,
            effectiveLc,
            effectiveIds,
            ChronicleEvidence(query?.ViewerId),
            IsProtectedCommunityEvidence);
    }
}
