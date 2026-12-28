namespace SocietySim.Hosting;

public sealed partial class EngineSession
{
    private (ActorIdentities Ids, TraitsBook Book) RequireTraits()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (identities == null || traits == null)
            throw new InvalidOperationException("Enable the 'identity' module before using traits.");
        return (identities, traits);
    }

    public TraitDefinitionResult DefineTrait(DefineTraitRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation();
        var (_, book) = RequireTraits();
        var result = book.DefineTrait(request);
        RecordApplied(result.Applied, CurrentMaxTick(), "identity", "defineTrait",
            subjectId: result.Definition.TraitId, isPrivate: !result.Definition.Public);
        return result;
    }

    private bool HasBehaviorTraitReference(string traitId) =>
        behavior != null
            ? behavior.HasTraitReference(traitId)
            : Behavior.ImageHasTraitReference(image.Behavior, traitId);

    public TraitRemovalResult RemoveTrait(RemoveTraitRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation();
        var (_, book) = RequireTraits();
        bool isPrivate = book.IsPrivateTrait(request.TraitId);
        var result = book.RemoveTrait(request, HasBehaviorTraitReference);
        RecordApplied(result.Applied, CurrentMaxTick(), "identity", "removeTrait",
            subjectId: result.TraitId, isPrivate: isPrivate);
        return result;
    }

    public TraitExclusionResult DefineTraitExclusion(TraitExclusionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation();
        var (_, book) = RequireTraits();
        var result = book.DefineExclusion(request);
        bool isPrivate = book.IsPrivateTrait(result.Exclusion.TraitA) || book.IsPrivateTrait(result.Exclusion.TraitB);
        RecordApplied(result.Applied, CurrentMaxTick(), "identity", "defineTraitExclusion",
            subjectId: result.Exclusion.TraitA, referenceId: result.Exclusion.TraitB, isPrivate: isPrivate);
        return result;
    }

    private bool IsParkedBehaviorRetired(string actorId) =>
        behavior == null &&
        image.Behavior?.Autonomy?.Minds.Any(m => m.Profile.ActorId == actorId && m.RetiredAt != null) == true;

    private bool HasParkedBehaviorActorHistory(string actorId) =>
        behavior == null &&
        image.Behavior is { } parked &&
        (parked.Actors.Any(a => a.ActorId == actorId) ||
         parked.Autonomy?.Minds.Any(m => m.Profile.ActorId == actorId) == true);

    private long ResolveTraitChangeTick(long? requestedTick, bool idempotentReplay)
    {
        if (requestedTick is < 0 or > 1_000_000_000_000)
            throw new ArgumentException("Supply a nonnegative tick within bounds.");
        long atTick = requestedTick ?? (behavior != null ? behavior.Now : CurrentMaxTick());
        if (!idempotentReplay)
        {
            CheckSharedClock(atTick);
            if (behavior == null && image.Behavior is { } paused && atTick < paused.Tick)
                throw new ArgumentException("Trait change tick cannot precede paused behavior history.");
            if (atTick < AffectTick)
                throw new ArgumentException("Trait change tick cannot precede existing affect history.");
            if (atTick < NetworkTick)
                throw new ArgumentException("Trait change tick cannot precede existing settlement network action.");
        }
        else if (requestedTick != null && behavior != null && requestedTick.Value > behavior.Now)
        {
            throw new ArgumentException("Use the shared behavior tick.");
        }
        return atTick;
    }

    private ActorTraitsResult ApplyValidatedTraits(string actorId, string op, long? requestedTick, bool changed, string[] sortedIds)
    {
        ModuleCatalog.CheckId(actorId, "actorId");
        var (ids, book) = RequireTraits();
        if (!ids.Known(actorId))
            throw new ArgumentException($"Unknown actor '{actorId}'.");
        if (Departed(actorId) || behavior?.IsActorRetired(actorId) == true || IsParkedBehaviorRetired(actorId))
            throw new ArgumentException("Departed or retired actor cannot change traits.");
        if (changed && HasParkedBehaviorActorHistory(actorId))
            throw new InvalidOperationException("Enable parked behavior module before modifying traits for an actor with behavior history.");

        long atTick = ResolveTraitChangeTick(requestedTick, idempotentReplay: !changed);
        bool hadPrivate = book.ActorHasPrivateTrait(actorId);
        if (changed)
        {
            CheckForkMutation(atTick);
            behavior?.MaterializeActorNeedsForTraitChange(actorId, atTick);
            book.ApplyActorTraits(actorId, sortedIds);
            behavior?.OnActorTraitsChanged(actorId, atTick);
        }
        bool hasPrivate = hadPrivate || book.AnyPrivate(sortedIds);
        RecordApplied(changed, atTick, "identity", op, actorId: actorId, isPrivate: hasPrivate);
        return new(changed, actorId, sortedIds, atTick);
    }

    public ActorTraitsResult SetTraits(SetTraitsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation();
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        var (ids, book) = RequireTraits();
        if (!ids.Known(request.ActorId))
            throw new ArgumentException($"Unknown actor '{request.ActorId}'.");
        if (Departed(request.ActorId) || behavior?.IsActorRetired(request.ActorId) == true || IsParkedBehaviorRetired(request.ActorId))
            throw new ArgumentException("Departed or retired actor cannot change traits.");
        var (changed, sortedIds) = book.ValidateSetTraits(request.ActorId, request.TraitIds);
        return ApplyValidatedTraits(request.ActorId, "setTraits", request.Tick, changed, sortedIds);
    }

    public ActorTraitsResult DrawTraits(DrawTraitsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation();
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        var (ids, book) = RequireTraits();
        if (!ids.Known(request.ActorId))
            throw new ArgumentException($"Unknown actor '{request.ActorId}'.");
        if (Departed(request.ActorId) || behavior?.IsActorRetired(request.ActorId) == true || IsParkedBehaviorRetired(request.ActorId))
            throw new ArgumentException("Departed or retired actor cannot change traits.");
        var (changed, sortedIds) = book.ValidateDrawTraits(request);
        return ApplyValidatedTraits(request.ActorId, "drawTraits", request.Tick, changed, sortedIds);
    }

    public TraitStatusView TraitStatus(TraitStatusQuery? query = null)
    {
        var (_, book) = RequireTraits();
        return book.Status(query ?? new TraitStatusQuery());
    }
}
