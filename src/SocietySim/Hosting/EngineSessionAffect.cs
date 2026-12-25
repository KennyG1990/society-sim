namespace SocietySim.Hosting;

public sealed partial class EngineSession
{
    /// <summary>Sets or updates daily-life mood baseline, target speed, need rules, warning stages, and loss spread policy.</summary>
    public bool SetMoodPolicy(MoodPolicyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(affect, "affect");
        if (request.EventId == null || !book.HasDailyEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < AffectTick)
                throw new ArgumentException("Daily mood policy tick cannot precede existing affect history.");
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (request.Tick < SocialTick || request.Tick < LifecycleTick)
                throw new ArgumentException("Daily mood policy predates existing social or lifecycle history.");
        }
        bool applied = book.SetMoodPolicy(
            request,
            ActiveKnownActorsForDailyMood(),
            behavior,
            identities!,
            social,
            EmitDailyMoodDelta);
        return RecordApplied(applied, request.Tick, "affect", "setMoodPolicy",
            eventId: request.EventId, amount: request.BaselineMorale);
    }

    /// <summary>Defines a reusable host-authored daily mood cause code with strength, duration, and repeat stacking rules.</summary>
    public bool DefineMoodCause(MoodCauseDefinitionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation();
        var book = Enabled(affect, "affect");
        bool applied = book.DefineMoodCause(request);
        return RecordApplied(applied, AffectTick, "affect", "defineMoodCause",
            subjectId: request.Code, amount: request.Strength, isPrivate: request.Private);
    }

    /// <summary>Applies a defined daily mood cause to an actor or spreads weighted loss across connected peers.</summary>
    public bool RecordMoodCause(MoodCauseRecordRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(affect, "affect");
        if (!book.HasDailyEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < AffectTick)
                throw new ArgumentException("Daily mood cause tick cannot precede existing affect history.");
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (request.Tick < SocialTick || request.Tick < LifecycleTick)
                throw new ArgumentException("Daily mood cause predates existing social or lifecycle history.");
        }
        HashSet<string>? kinAndHousehold = null;
        if (request.SpreadByRelation)
        {
            kinAndHousehold = CollectKinAndHousehold(request.ActorId, null);
        }
        bool applied = book.RecordMoodCause(
            request,
            identities!.Known,
            ActiveDepSeq,
            ActiveKnownActorsForDailyMood(),
            kinAndHousehold,
            behavior,
            identities!,
            social,
            EmitDailyMoodDelta,
            out bool effectivePrivate);
        return RecordApplied(applied, request.Tick, "affect", "recordMoodCause",
            eventId: request.EventId,
            actorId: request.ActorId,
            otherActorId: request.OtherActorId,
            siteId: request.Site,
            subjectId: request.Code,
            referenceId: request.EvidenceId,
            amount: request.Strength,
            isPrivate: effectivePrivate);
    }

    /// <summary>Advances daily mood drift, need evaluations, and stage warnings/entries/exits up to the requested tick.</summary>
    public MoodAdvanceView AdvanceMood(AdvanceMoodRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(affect, "affect");
        if (request.EventId == null || !book.HasDailyEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < AffectTick)
                throw new ArgumentException("Daily mood advance tick cannot precede existing affect history.");
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
            if (request.Tick < SocialTick || request.Tick < LifecycleTick)
                throw new ArgumentException("Daily mood advance predates existing social or lifecycle history.");
        }
        var view = book.AdvanceDailyMood(
            request,
            ActiveKnownActorsForDailyMood(),
            identities!.Known,
            ActiveDepSeq,
            behavior,
            identities!,
            social,
            EmitDailyMoodDelta);
        if (view.Applied)
            CommitForkMutation();
        return view;
    }

    private IEnumerable<string> ActiveKnownActorsForDailyMood() =>
        identities!.ActorIds.Where(id => ActiveDepSeq(id) != null);

    private void ValidateDeathLossSpread(
        LifecycleEvent input,
        string[]? guardianAndWards,
        HashSet<string>? householdCoMembers,
        string? site)
    {
        if (affect?.HasLossSpread != true) return;
        var kin = CollectKinAndHousehold(input.ActorId, guardianAndWards, householdCoMembers);
        affect.ValidateDeathLossSpread(
            input.Tick,
            input.ActorId,
            input.EventId,
            site,
            ActiveKnownActorsForDailyMood(),
            kin,
            social);
    }

    private HashSet<string> CollectKinAndHousehold(
        string actorId,
        string[]? preCapturedGuardianAndWards,
        HashSet<string>? preCapturedHouseholdCoMembers = null)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (preCapturedGuardianAndWards != null)
            foreach (string id in preCapturedGuardianAndWards)
                set.Add(id);
        else if (lifecycle != null)
            foreach (string id in lifecycle.GuardianAndWardsOf(actorId))
                set.Add(id);
        if (preCapturedHouseholdCoMembers != null)
            foreach (string id in preCapturedHouseholdCoMembers)
                set.Add(id);
        else if (households != null)
            foreach (string id in households.CoMembersOf(actorId))
                set.Add(id);
        set.Remove(actorId);
        return set;
    }

    private void ApplyDeathLossSpread(
        LifecycleEvent input,
        string[]? guardianAndWards,
        HashSet<string>? householdCoMembers,
        string? site,
        List<string> mourners)
    {
        if (affect?.HasLossSpread != true) return;
        var kin = CollectKinAndHousehold(input.ActorId, guardianAndWards, householdCoMembers);
        affect.SpreadDeathLoss(
            input.Tick,
            input.ActorId,
            input.EventId,
            site,
            ActiveKnownActorsForDailyMood(),
            kin,
            behavior,
            identities!,
            social,
            delta =>
            {
                if (delta.Kind == "moodLossSpread") mourners.Add(delta.ActorId);
                EmitDailyMoodDelta(delta);
            });
    }

    private void EmitDailyMoodDelta(AffectDailyBook.DailyDelta delta) =>
        EmitDelta(
            delta.Tick,
            "affect",
            delta.Kind,
            actorId: delta.ActorId,
            otherActorId: delta.OtherActorId,
            siteId: delta.SiteId,
            subjectId: delta.SubjectId,
            referenceId: delta.ReferenceId,
            amount: delta.Amount,
            isPrivate: delta.Private);
}
