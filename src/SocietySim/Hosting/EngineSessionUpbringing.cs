namespace SocietySim.Hosting;

public sealed partial class EngineSession
{
    private UpbringingContext BuildUpbringingContext() => new()
    {
        IsKnownActor = identities!.Known,
        IsDeparted = Departed,
        IsInTransit = NetworkInTransit,
        LifecycleState = id => lifecycle?.StateOf(id),
        BirthTickOf = id => lifecycle?.BirthTickOf(id),
        FirstEntryTickOf = id => lifecycle?.FirstEntryTickOf(id),
        RecentDeaths = (sinceTick, asOf) => lifecycle?.RecentDeaths(sinceTick, asOf) ?? [],
        UncoveredDependents = () => lifecycle?.UncoveredDependents() ?? [],
        NonWorkingActiveActors = () => lifecycle?.NonWorkingActiveActors() ?? [],
        ActiveHouseholdIdOf = id => households?.ActiveHouseholdIdOf(id),
        HouseholdSiteOf = id => households?.HouseholdSiteOf(id),
        ActiveHouseholdMembersOf = id => households?.ActiveMembersOf(id) ?? [],
        HouseholdEventsSnapshot = () => households?.EventsSnapshot() ?? [],
        WorstNeedPressurePct = behavior == null ? null : (actorId, asOf) =>
        {
            var pressures = behavior.NeedPressureAt(actorId, asOf);
            int maxPct = 0;
            foreach (var p in pressures)
            {
                if (p.Capacity <= 0) continue;
                int pct1000 = (int)Math.Clamp((long)p.Deficit * 1000L / p.Capacity, 0L, 1000L);
                if (pct1000 > maxPct) maxPct = pct1000;
            }
            return maxPct;
        },
        AffectState = affect == null ? null : (actorId, asOf) => affect.QuickState(actorId, asOf),
        PairSocial = social == null ? null : (actorId, otherId, asOf) =>
        {
            var sig = social.RelationshipSignals(actorId, otherId, asOf);
            return (sig.Trust, sig.Affinity, sig.CaughtLies, sig.Rivalry, sig.Ostracized);
        },
        SkillLevel = skills == null ? null : (actorId, domain, asOf) =>
        {
            var st = skills.SkillStatus(new(ActorId: actorId, SkillDomain: domain, AsOfTick: asOf)).Skills.FirstOrDefault();
            return st == null || (st.StartingLevel == null && st.Completions == 0) ? -1 : st.Level;
        },
        FamilyPreferenceBps = behavior == null ? null : (actorId, domain, asOf) =>
            behavior.FamilyPreferenceBps(actorId, domain, asOf)
    };

    public bool ConfigureUpbringing(UpbringingPolicyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(upbringing, "identity");
        if (!book.HasEvent(request.EventId) && (request.Tick < NetworkTick || request.Tick < LifecycleTick))
            throw new ArgumentException("Action predates an existing lifecycle or settlement network action.");
        bool applied = book.Configure(request);
        return RecordApplied(applied, request.Tick, "upbringing", "configureUpbringing",
            eventId: request.EventId, subjectId: request.AdultStage);
    }

    public bool SetKinship(KinshipLinkRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(upbringing, "identity");
        if (!book.HasEvent(request.EventId) && (request.Tick < NetworkTick || request.Tick < LifecycleTick))
            throw new ArgumentException("Action predates an existing lifecycle or settlement network action.");
        bool applied = book.SetKinship(request, BuildUpbringingContext());
        return RecordApplied(applied, request.Tick, "upbringing", "setKinship",
            eventId: request.EventId, actorId: request.ActorA, otherActorId: request.ActorB, subjectId: request.Kind);
    }

    public bool ReportChildWishContext(ChildWishContextRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(upbringing, "identity");
        if (!book.HasEvent(request.EventId) && (request.Tick < NetworkTick || request.Tick < LifecycleTick))
            throw new ArgumentException("Action predates an existing lifecycle or settlement network action.");
        bool applied = book.ReportWishContext(request, BuildUpbringingContext());
        return RecordApplied(applied, request.Tick, "upbringing", "reportChildWishContext",
            eventId: request.EventId, actorId: request.ActorId, subjectId: request.HouseholdId);
    }

    public ChildWishView ChildWishStatus(ChildWishQuery query)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Enabled(upbringing, "identity").EvaluateWish(query, BuildUpbringingContext());
    }

    public ParenthoodProposalResult ProposeParenthood(ParenthoodProposalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(upbringing, "identity");
        if (!book.HasEvent(request.EventId) && (request.Tick < NetworkTick || request.Tick < LifecycleTick))
            throw new ArgumentException("Action predates an existing lifecycle or settlement network action.");
        var result = book.ProposeParenthood(request, BuildUpbringingContext());
        if (result.Applied)
            EmitDelta(request.Tick, "upbringing", "proposeParenthood", eventId: request.EventId,
                actorId: request.ProposerId, otherActorId: request.PartnerId,
                subjectId: result.Outcome, referenceId: result.ExpectancyId);
        return result;
    }

    public ConfirmBirthResult ConfirmUpbringingBirth(ConfirmBirthRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(upbringing, "identity");
        if (book.TryGetBirthReplay(request, out var replayed))
            return replayed;

        if (request.Tick < LifecycleTick || request.Tick < CoalitionsTick ||
            request.Tick < AffectTick || request.Tick < SkillsTick || request.Tick < NetworkTick ||
            request.Tick < SocialTick)
            throw new ArgumentException("Upbringing birth predates an existing module clock.");
        if (affect?.HasDailyPolicy == true)
        {
            CheckParkedClock(request.Tick);
            if (behavior != null && request.Tick > behavior.Now)
                throw new ArgumentException("Upbringing birth clock conflicts with behavior clock.");
        }

        var ctx = BuildUpbringingContext();
        book.ValidateBirthPreconditions(request, ctx, out var expectancy, out var stage, out var lcEventId, out var homeSite);
        if (lifecycle!.HasEvent(lcEventId))
            throw new ArgumentException($"Lifecycle event ID '{lcEventId}' already exists.");

        // Commit lifecycle first so any lifecycle validation rejects cleanly before mutating upbringing state.
        var lcEvent = new LifecycleEvent(
            lcEventId,
            request.Tick,
            request.ChildActorId,
            "birth",
            Stage: stage.StageId,
            GuardianId: request.GuardianId,
            HomeSite: homeSite,
            Reason: UpbringingHelpers.BirthLifecycleReason(expectancy.ExpectancyId),
            NeedsCare: stage.NeedsCare,
            CanWork: false);
        bool lcApplied = lifecycle.Record(lcEvent, identities!, a => HasBlockingCommitments(a, request.Tick),
            hasWorkBlockers: a => HasWorkEligibilityBlockers(a, request.Tick));
        if (!lcApplied)
            throw new InvalidOperationException("Unexpected idempotent lifecycle replay during birth confirmation.");

        var result = book.CommitBirth(request, expectancy, stage, lcEventId, homeSite);
        EmitDelta(request.Tick, "lifecycle", "birth", eventId: lcEventId, actorId: request.ChildActorId,
            otherActorId: request.GuardianId, siteId: homeSite, subjectId: stage.StageId, referenceId: expectancy.ExpectancyId);
        EmitDelta(request.Tick, "upbringing", "confirmUpbringingBirth", eventId: request.EventId,
            actorId: request.ChildActorId, otherActorId: request.GuardianId, siteId: homeSite,
            subjectId: stage.StageId, referenceId: expectancy.ExpectancyId);
        return result;
    }

    public ChildhoodIntentView OfferChildhoodIntents(ChildhoodIntentQuery query)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Enabled(upbringing, "identity").OfferChildhoodIntents(query, BuildUpbringingContext());
    }

    public bool RecordChildhoodPractice(ChildhoodPracticeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(upbringing, "identity");
        if (!book.HasEvent(request.EventId) && (request.Tick < NetworkTick || request.Tick < LifecycleTick))
            throw new ArgumentException("Action predates an existing lifecycle or settlement network action.");
        bool applied = book.RecordChildhoodPractice(request, BuildUpbringingContext());
        return RecordApplied(applied, request.Tick, "upbringing", "recordChildhoodPractice",
            eventId: request.EventId, actorId: request.ActorId, otherActorId: request.MentorId,
            subjectId: request.SkillDomain, referenceId: request.ActivityId, amount: request.Points);
    }

    public ConfirmAdulthoodResult ConfirmUpbringingAdulthood(ConfirmAdulthoodRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(upbringing, "identity");
        if (book.TryGetAdulthoodReplay(request, out var replayed))
            return replayed;

        if (request.Tick < LifecycleTick || request.Tick < CoalitionsTick ||
            request.Tick < AffectTick || request.Tick < SkillsTick || request.Tick < NetworkTick ||
            request.Tick < SocialTick)
            throw new ArgumentException("Upbringing adulthood predates an existing module clock.");
        if (affect?.HasDailyPolicy == true)
        {
            CheckParkedClock(request.Tick);
            if (behavior != null && request.Tick > behavior.Now)
                throw new ArgumentException("Upbringing adulthood clock conflicts with behavior clock.");
        }

        var ctx = BuildUpbringingContext();
        book.ValidateAdulthoodPreconditions(request, ctx, out var policy, out var anchorTick, out var lcEventId, out var carriedPlan);
        if (lifecycle!.HasEvent(lcEventId))
            throw new ArgumentException($"Lifecycle event ID '{lcEventId}' already exists.");

        // Validate optional skills carryover preconditions BEFORE mutating LifecycleBook or UpbringingBook.
        var skillWrites = new List<(string Domain, int PracticePoints, int CarriedLevel, string? CarryEventId)>();
        bool anySkillWrite = false;
        foreach (var (dom, pts, carried) in carriedPlan)
        {
            if (request.ApplyToSkills && skills != null)
            {
                string carryEvId = UpbringingHelpers.MakeTaggedEventId("upbringing/carry", request.EventId, dom);
                var existingSkill = skills.SkillStatus(new(ActorId: request.ActorId, SkillDomain: dom)).Skills.FirstOrDefault();
                if (existingSkill == null || (existingSkill.StartingLevel == null && existingSkill.Completions == 0))
                {
                    if (skills.HasEvent(carryEvId))
                        throw new ArgumentException($"Skills carry event ID '{carryEvId}' already exists.");
                    skillWrites.Add((dom, pts, carried, carryEvId));
                    anySkillWrite = true;
                    continue;
                }
            }
            skillWrites.Add((dom, pts, carried, null));
        }

        if (anySkillWrite)
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < SkillsTick || request.Tick < SocialTick)
                throw new ArgumentException("Skills carryover predates existing skills or social clock.");
        }

        var lcEvent = new LifecycleEvent(
            lcEventId,
            request.Tick,
            request.ActorId,
            "stage",
            Stage: policy.AdultStage,
            HomeSite: request.HomeSite,
            Reason: "upbringing:adulthood",
            NeedsCare: false,
            CanWork: true);
        bool lcApplied = lifecycle.Record(lcEvent, identities!, a => HasBlockingCommitments(a, request.Tick),
            hasWorkBlockers: a => HasWorkEligibilityBlockers(a, request.Tick));
        if (!lcApplied)
            throw new InvalidOperationException("Unexpected idempotent lifecycle replay during adulthood confirmation.");

        var summaries = new List<CarriedSkillSummary>(skillWrites.Count);
        foreach (var (dom, pts, carried, carryEvId) in skillWrites)
        {
            bool appliedSkill = false;
            if (carryEvId != null && skills != null)
            {
                appliedSkill = skills.SetStartingSkill(
                    new StartingSkillRequest(carryEvId, request.Tick, request.ActorId, dom, carried, "upbringing:childhood_practice"),
                    identities!.Known,
                    ActiveDepSeq,
                    SocialTick,
                    LifecycleTick,
                    SocialEventCount,
                    LifecycleEventCount);
                if (appliedSkill)
                    EmitDelta(request.Tick, "skills", "setStartingSkill", eventId: carryEvId,
                        actorId: request.ActorId, subjectId: dom, amount: carried);
            }
            summaries.Add(new CarriedSkillSummary(dom, pts, carried, appliedSkill));
        }

        var summaryArray = summaries.ToArray();
        var result = book.CommitAdulthood(request, policy, anchorTick, lcEventId, summaryArray, ctx);
        EmitDelta(request.Tick, "lifecycle", "stage", eventId: lcEventId, actorId: request.ActorId,
            siteId: request.HomeSite, subjectId: policy.AdultStage, referenceId: "upbringing:adulthood");
        EmitDelta(request.Tick, "upbringing", "confirmUpbringingAdulthood", eventId: request.EventId,
            actorId: request.ActorId, siteId: request.HomeSite, subjectId: policy.AdultStage);
        return result;
    }

    public AdultWorkChoiceResult ChooseAdultWork(AdultWorkChoiceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RecordChoice)
        {
            CheckForkMutation(request.Tick);
            var book = Enabled(upbringing, "identity");
            if (request.EventId != null && !book.HasEvent(request.EventId) &&
                (request.Tick < NetworkTick || request.Tick < LifecycleTick || request.Tick < SkillsTick))
                throw new ArgumentException("Action predates an existing lifecycle, skills, or settlement network action.");
            var res = book.ChooseAdultWork(request, BuildUpbringingContext(), out bool recorded);
            if (recorded)
                EmitDelta(request.Tick, "upbringing", "chooseAdultWork", eventId: request.EventId,
                    actorId: request.ActorId, subjectId: res.ChosenTradeId ?? res.DeclineReason);
            return res;
        }
        ObjectDisposedException.ThrowIf(disposed, this);
        return Enabled(upbringing, "identity").ChooseAdultWork(request, BuildUpbringingContext(), out _);
    }

    public UpbringingAdvanceResult AdvanceUpbringing(UpbringingAdvanceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(upbringing, "identity");
        if (!book.HasEvent(request.EventId) && (request.Tick < NetworkTick || request.Tick < LifecycleTick))
            throw new ArgumentException("Action predates an existing lifecycle or settlement network action.");
        var result = book.Advance(request, BuildUpbringingContext());
        if (result.Applied)
            EmitDelta(request.Tick, "upbringing", "advanceUpbringing", eventId: request.EventId,
                amount: result.DueBirths.Length + result.StageTransitions.Length + result.CareGaps.Length);
        return result;
    }

    public UpbringingStatusView UpbringingStatus(UpbringingQuery? query = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Enabled(upbringing, "identity").View(query);
    }
}
