namespace SocietySim.Hosting;

public sealed partial class EngineSession
{
    private (ActorIdentities? Ids, LifecycleBook? Lc) EffectiveIdentityContext()
    {
        var ids = identities ?? (image.Identities != null ? ActorIdentities.Restore(image.Identities) : null);
        var lc = lifecycle ?? (image.Lifecycle != null && ids != null ? LifecycleBook.Restore(image.Lifecycle, ids) : null);
        return (ids, lc);
    }

    private bool IsCommunityChronicleDeceased(string aid) =>
        chronicle?.Community.IsDeceased(aid) == true ||
        (chronicle == null && image.Chronicle?.Community?.Facts.Any(f => f.Kind == "death" && f.ActorId == aid) == true);

    private void ValidatePendingLifecycleWithCommunity(
        LifecycleBook? book,
        IEnumerable<LifecycleEvent> pendingEvents,
        Func<string, bool>? hasBlockingCommitments = null,
        Func<string, bool>? hasWorkBlockers = null)
    {
        if (book == null) return;
        var communityBook = chronicle?.Community;
        if (communityBook == null && image.Chronicle?.Community != null)
        {
            communityBook = new CommunityChronicleBook();
            communityBook.RestoreFrom(image.Chronicle.Community);
        }
        if (communityBook == null || !communityBook.HasFacts) return;

        LifecycleBook? candidateLc = null;
        foreach (var ev in pendingEvents)
        {
            if (book.HasEvent(ev.EventId)) continue;
            if (IsCommunityChronicleDeceased(ev.ActorId))
                throw new InvalidOperationException($"Death was already recorded for actor '{ev.ActorId}' in community chronicle.");
            if (ev.GuardianId != null && IsCommunityChronicleDeceased(ev.GuardianId))
                throw new InvalidOperationException($"Death was already recorded for actor '{ev.GuardianId}' in community chronicle.");
            candidateLc ??= book.Capture() is { } lcImg
                ? LifecycleBook.Restore(lcImg, identities!)
                : new LifecycleBook();
            candidateLc.Record(ev, identities!, hasBlockingCommitments ?? (_ => false),
                hasWorkBlockers: hasWorkBlockers);
        }
        if (candidateLc != null)
        {
            try { communityBook.ValidateWithLifecycle(candidateLc); }
            catch (InvalidDataException ex) { throw new InvalidOperationException(ex.Message, ex); }
        }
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
        (chronicle?.Community.TryGetFact(id, out var cf) == true && cf.Visibility != "public") ||
        (diplomacy?.IsWitnessedEncounter(id) == true) ||
        (diplomacy == null && (image.Diplomacy?.Encounters.Any(e => e.EncounterId == id && e.WitnessActorIds.Length > 0) == true ||
                               image.Diplomacy?.FoldedWitnessedEncounterIds?.Contains(id, StringComparer.Ordinal) == true)) ||
        chronicle?.Community.IsFoldedProtected(id) == true;

    private bool CanViewerSeeExtraProtectedEvidence(string id, string viewerId, long asOfTick) =>
        diplomacy?.CanViewerSeeEncounter(id, viewerId, asOfTick) == true ||
        (diplomacy == null && image.Diplomacy?.Encounters.Any(e =>
            e.EncounterId == id && e.Tick <= asOfTick && e.WitnessActorIds.Length > 0 &&
            e.WitnessActorIds.Contains(viewerId, StringComparer.Ordinal)) == true);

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
            IsProtectedCommunityEvidence,
            CanViewerSeeExtraProtectedEvidence);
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
            IsProtectedCommunityEvidence,
            CanViewerSeeExtraProtectedEvidence);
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
            IsProtectedCommunityEvidence,
            CanViewerSeeExtraProtectedEvidence);
    }

    public CommunityVisitSummaryView CommunityVisitSummary(CommunityVisitSummaryQuery query)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var book = Enabled(chronicle, "chronicle");
        var (effectiveIds, effectiveLc) = EffectiveIdentityContext();
        var (encounters, foldedEncounters, dipFoldedThrough) = diplomacy?.CommunityEncounterSnapshot()
            ?? (image.Diplomacy != null
                ? (image.Diplomacy.Encounters.OrderBy(e => e.Tick).ThenBy(e => e.EncounterId, StringComparer.Ordinal).ToArray(),
                   image.Diplomacy.FoldedEncounters,
                   image.Diplomacy.FoldedEncountersThroughTick ??
                       (image.Diplomacy.FoldedEncounters > 0 && image.Diplomacy.Encounters.Length > 0
                           ? image.Diplomacy.Encounters.Min(e => e.Tick)
                           : -1L))
                : ([], 0L, -1L));
        return book.Community.QueryVisitSummary(
            query,
            world,
            LastEventTick(),
            book,
            effectiveLc,
            effectiveIds,
            households?.Capture()?.Events ?? image.Households?.Events,
            encounters,
            foldedEncounters,
            dipFoldedThrough,
            ChronicleEvidence(query?.ViewerId),
            IsProtectedCommunityEvidence,
            CanViewerSeeExtraProtectedEvidence);
    }
}
