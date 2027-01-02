namespace SocietySim.Hosting;

public sealed partial class EngineSession
{
    private bool IsAdmissibleEvidence(IncidentReport report, string evId)
    {
        if (social?.IsDeception(evId) == true || social?.IsHearsay(evId) == true) return false;
        if (social == null && image.Social != null)
        {
            if (image.Social.Events.Any(e => e.EventId == evId && e.Kind is "tell" or "reading" or "lie" or "courier" or "announceDelivery") ||
                image.Social.Events.Any(e => e.Kind == "withdraw" && e.Reference == evId))
                return false;
        }
        if (report.WitnessEventId == evId) return true;
        if (memory?.HasObservation(evId) == true || memory?.IsCanonCard(evId) == true) return true;
        if (image.Memory?.Events.Any(o => o.EventId == evId) == true ||
            image.Memory?.Compacted?.FoldedHashes.ContainsKey(evId) == true ||
            image.Memory?.Cards?.Any(c => c.RecordId == evId && c.Basis == "canon") == true) return true;
        return social?.IsFirsthandObservation(evId) == true ||
               (social == null && image.Social?.Events.Any(e => e.EventId == evId && e.Kind == "see") == true);
    }

    private static void ValidateFundedDispatches(Image snapshot)
    {
        var funded = snapshot.Institution?.FundedDispatches;
        if (funded == null || funded.Length == 0) return;
        var civicLog = snapshot.Civic ?? throw new InvalidDataException("Missing civic dispatch journal for funded dispatches.");
        var requested = civicLog.Where(c => c.Request != null)
            .Select(c => (c.Request!.Service, c.Request.ReportId))
            .ToHashSet();
        var served = (snapshot.Institution?.Entries ?? [])
            .Select(e => e.Act)
            .Where(a => a.Kind == "serve" && CivicServices.IsService(a.Service) && a.Account != null)
            .Select(a => (a.Service!, a.Account!))
            .ToHashSet();
        foreach (var fd in funded)
        {
            if (!requested.Contains((fd.Service, fd.ReportId)))
                throw new InvalidDataException("Funded dispatch missing civic request.");
            if (fd.Settled && !served.Contains((fd.Service, fd.ReportId)))
                throw new InvalidDataException("Settled funded dispatch missing civic serve payment.");
        }
    }

    private static void ValidateAdjudications(Image snapshot)
    {
        if (snapshot.Civic == null || snapshot.Social == null) return;
        var badSocialIds = snapshot.Social.Events
            .Where(e => e.Kind != "see")
            .Select(e => e.EventId)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var e in snapshot.Social.Events)
            if (e.Kind == "withdraw" && e.Reference != null)
                badSocialIds.Add(e.Reference);
        foreach (var row in snapshot.Civic)
        {
            if (row.Adjudication != null && row.Adjudication.AdmissibleEvidenceIds.Any(badSocialIds.Contains))
                throw new InvalidDataException("Adjudication checkpoint cites hearsay, deception, or withdrawn proof.");
            if (row.Appeal != null && row.Appeal.NewEvidenceIds.Any(badSocialIds.Contains))
                throw new InvalidDataException("Appeal checkpoint cites hearsay, deception, or withdrawn proof.");
        }
    }

    private static void ValidateContests(Image snapshot)
    {
        var lots = (snapshot.Commerce?.Events ?? [])
            .Select(e => e.Input)
            .Where(t => t.Kind == "contestLot")
            .ToDictionary(t => t.EventId, StringComparer.Ordinal);
        foreach (var outcome in snapshot.Contests?.Outcomes ?? [])
        {
            if (outcome.Stakes == null) continue;
            for (int i = 0; i < outcome.Stakes.Length; i++)
            {
                var s = outcome.Stakes[i];
                if (s.LotId == null) continue;
                string key = FormattableString.Invariant($"{outcome.ContestId}/lot/{i}");
                if (!lots.Remove(key, out var t) || t.ActorId != s.From || t.Other != s.To ||
                    t.Reference != s.LotId || t.Units != s.Units || t.Tick != outcome.Tick)
                    throw new InvalidDataException("Inconsistent contest lot transfer.");
            }
        }
        if (lots.Count != 0)
            throw new InvalidDataException("Orphan contest lot transfer in commerce journal.");
    }

    private bool HasWorkEligibilityBlockers(string actor, long? asOfTick = null) =>
        commerce?.Committed(actor) == true || parkedOwners?.Contains(actor) == true || social?.Outstanding(actor) == true ||
        cooperation?.People.ContainsKey(actor) == true || image.Cooperation?.People.Any(p => p.Policy.ActorId == actor) == true ||
        ScheduledActors(workday?.Capture().Setup ?? image.Workday?.Setup).Contains(actor) ||
        image.Behavior?.Actors.Any(a => a.ActorId == actor && a.Last?.State == "pending") == true ||
        image.Behavior?.Autonomy?.Minds.Any(m => m.Profile.ActorId == actor) == true ||
        behavior?.HasOpenWorkOrder(actor) == true ||
        behavior?.HasBorrowedAsset(actor) == true ||
        behavior?.HasSustainedOccupancy(actor) == true ||
        image.Behavior?.Autonomy?.Sustained?.Active.Any(o => o.ActorId == actor) == true ||
        households?.HasActiveCaregiverDuty(actor, asOfTick) == true ||
        NetworkInTransit(actor) ||
        institution?.HasActiveFacilityStaffRole(actor) == true;

    private bool HasBlockingCommitments(string actor, long? asOfTick = null) =>
        HasWorkEligibilityBlockers(actor, asOfTick) ||
        households?.HasActiveMembershipOrShift(actor, asOfTick) == true ||
        parkedHouseholdActors?.Contains(actor) == true ||
        ActiveCrewCoordinator(actor) ||
        NetworkInTransit(actor) ||
        settlementNetwork?.UsesAccount(actor) == true ||
        parkedNetworkAccounts?.Contains(actor) == true ||
        institution?.HasFacilityRole(actor) == true;

    public bool RecordLifecycle(LifecycleEvent input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        var book = Enabled(lifecycle, "identity");
        bool returningFromMigration = input.Kind == "arrive" && book.IsMigrated(input.ActorId);
        if (!book.HasEvent(input.EventId))
        {
            if (input.Reason != null && (input.Reason.StartsWith("caravan:", StringComparison.Ordinal) ||
                input.Reason.StartsWith("caravanAbort:", StringComparison.Ordinal)))
                throw new ArgumentException("Lifecycle reason prefixes 'caravan:' and 'caravanAbort:' are reserved for settlement networks.");
            if (input.Tick < CoalitionsTick)
                throw new ArgumentException("Lifecycle event predates existing coalition history.");
            if (input.Tick < AffectTick)
                throw new ArgumentException("Lifecycle event predates existing affect history.");
            if (input.Tick < SkillsTick)
                throw new ArgumentException("Lifecycle event predates existing skills history.");
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Lifecycle event predates existing settlement network history.");
            if (input.Tick < UpbringingTick)
                throw new ArgumentException("Lifecycle event predates existing upbringing history.");
            if (input.Kind is "death" or "migrate" && input.Tick < CommandTick)
                throw new ArgumentException("Lifecycle departure predates existing command history.");
            if (input.Kind is "death" or "migrate" && input.Tick < SensorsObserverTick(input.ActorId))
                throw new ArgumentException("Lifecycle departure predates existing sensor observation history.");
            if (input.Kind is "arrive" or "migrate" or "death" or "stage" or "assignGuardian" or "handoffCare" && NetworkInTransit(input.ActorId))
                throw new ArgumentException("In-transit actor cannot undergo local lifecycle arrival, migration, death, stage, or care transitions.");
            if (input.Kind is "death" or "migrate" && !book.HasEvent(input.EventId) && parkedCommandActors?.Contains(input.ActorId) == true)
                throw new InvalidOperationException("Restore command context before lifecycle departure.");
            if (affect != null && (input.Kind == "death" ||
                (affect.HasDailyPolicy && (input.Kind == "migrate" || returningFromMigration))))
            {
                CheckParkedClock(input.Tick);
                if (input.Tick < SocialTick || input.Tick < LifecycleTick || (behavior != null && input.Tick > behavior.Now))
                    throw new ArgumentException($"Lifecycle {input.Kind} clock conflicts with active affect, social, lifecycle, or behavior clock.");
            }
            if (terminalActors.Contains(input.ActorId) ||
                (social != null ? !social.Present(input.ActorId) : parkedExits?.ContainsKey(input.ActorId) == true))
                throw new ArgumentException("Actor has permanently retired, exited, or died.");
            if (IsCommunityChronicleDeceased(input.ActorId))
                throw new InvalidOperationException($"Death was already recorded for actor '{input.ActorId}' in community chronicle.");
            if (input.GuardianId != null && IsCommunityChronicleDeceased(input.GuardianId))
                throw new InvalidOperationException($"Death was already recorded for actor '{input.GuardianId}' in community chronicle.");
            if (input.GuardianId != null && Departed(input.GuardianId))
                throw new ArgumentException("Guardian has departed, exited, or died.");
            if (input.GuardianId != null && NetworkInTransit(input.GuardianId))
                throw new ArgumentException("In-transit participant cannot be assigned as local guardian.");
            if (input.Kind is "death" or "migrate")
                CheckPositionProvider(input.ActorId, null);
            if (behavior != null)
            {
                if (input.Kind == "death")
                    behavior.CheckLifecycleBlock(input.ActorId, allowEnrolled: true, input.Tick);
                else if (input.Kind == "migrate")
                    behavior.CheckLifecycleBlock(input.ActorId, allowEnrolled: false, input.Tick);
            }
            ValidatePendingLifecycleWithCommunity(book, [input],
                a => HasBlockingCommitments(a, input.Tick),
                a => HasWorkEligibilityBlockers(a, input.Tick));
        }
        string[]? grieving = input.Kind == "death" && affect != null && !book.HasEvent(input.EventId)
            ? book.GuardianAndWardsOf(input.ActorId)
            : null;
        HashSet<string>? deathHouseholdPeers = input.Kind == "death" && affect?.HasLossSpread == true && !book.HasEvent(input.EventId)
            ? households?.CoMembersOf(input.ActorId)
            : null;
        if (input.Kind == "death" && affect?.HasLossSpread == true && !book.HasEvent(input.EventId))
        {
            var (activeForDeath, existingHome) = book.ActiveActorInfo(input.ActorId);
            if (activeForDeath && input.Tick >= book.CurrentTick && !HasBlockingCommitments(input.ActorId, input.Tick))
                ValidateDeathLossSpread(input, grieving, deathHouseholdPeers, input.HomeSite ?? existingHome);
        }
        // Nobody has died yet. Afterwards it would be too late to refuse (#593).
        foreach (string related in grieving ?? [])
            if (!Departed(related) && AffectHookId("auto/death/" + input.EventId + "/" + related) is var hook && affect!.HasEvent(hook))
                throw new ArgumentException($"Another death already has the ID '{hook}' that the grief for this one needs. Use another eventId.");
        var whereabouts = behavior?.WhereaboutsOf([input.ActorId]);
        var mourners = new List<string>();
        bool applied = book.Record(input, identities!, a => HasBlockingCommitments(a, input.Tick),
            hasWorkBlockers: a => HasWorkEligibilityBlockers(a, input.Tick));
        if (applied && input.Kind == "death")
        {
            terminalActors.Add(input.ActorId);
            social?.ForgetStandoffs(input.ActorId);
            cooperation?.People.Remove(input.ActorId);
            affect?.FreezeActorAt(input.ActorId, input.Tick, behavior, identities, social, EmitDailyMoodDelta);
            behavior?.Retire(input.ActorId, input.Tick);
            if (affect != null)
            {
                string? site = input.HomeSite ?? book.DeathHomeSite(input.EventId);
                if (grieving is { Length: > 0 })
                {
                    foreach (string related in grieving)
                    {
                        if (Departed(related)) continue;
                        bool autoApplied = affect.Record(
                            new(AffectHookId("auto/death/" + input.EventId + "/" + related), input.Tick, related,
                                "bereavement", input.EventId, OtherActorId: input.ActorId, Site: site, Intensity: 2, Private: false),
                            identities!.Known,
                            ActiveDepSeq,
                            (obs, kind, ev, other, evSite, at) => AffectEvidenceBasis(obs, kind, ev, other, evSite, at, memory, social, lifecycle),
                            SocialTick,
                            LifecycleTick,
                            SocialEventCount,
                            LifecycleEventCount,
                            autoHook: true);
                        if (autoApplied) mourners.Add(related);
                        if (autoApplied)
                            EmitDelta(input.Tick, "affect", "bereavement",
                                eventId: AffectHookId("auto/death/" + input.EventId + "/" + related),
                                actorId: related, otherActorId: input.ActorId, siteId: site, referenceId: input.EventId);
                    }
                }
                ApplyDeathLossSpread(input, grieving, deathHouseholdPeers, site, mourners);
            }
        }
        else if (applied && input.Kind == "migrate")
        {
            affect?.FreezeActorAt(input.ActorId, input.Tick, behavior, identities, social, EmitDailyMoodDelta);
        }
        else if (applied && returningFromMigration)
        {
            affect?.ReanchorActorAt(input.ActorId, input.Tick, behavior, identities, social, EmitDailyMoodDelta);
        }
        if (applied && whereabouts != null) behavior!.NoteChanges(whereabouts, identities!.ActorIds, mourners);
        bool recorded = RecordApplied(applied, input.Tick, "lifecycle", input.Kind, eventId: input.EventId,
            actorId: input.ActorId, otherActorId: input.GuardianId, siteId: input.HomeSite,
            subjectId: input.Stage, referenceId: input.Reason);
        if (applied && input.Kind is "death" or "migrate")
            NotifyCommandActorLost(input.ActorId, input.Tick, input.Kind);
        return recorded;
    }

    public LifecycleView LifecycleStatus(LifecycleQuery? query = null) =>
        Enabled(lifecycle, "identity").View(query);

    public bool RecordHousehold(HouseholdEvent input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        var book = Enabled(households, "identity");
        if (!book.HasEvent(input.EventId))
        {
            if (input.Tick < NetworkTick)
                throw new ArgumentException("Household event predates existing settlement network history.");
            if (input.Tick < UpbringingTick)
                throw new ArgumentException("Household event predates existing upbringing history.");
            if ((input.ActorId != null && NetworkInTransit(input.ActorId)) ||
                (input.DependentId != null && NetworkInTransit(input.DependentId)) ||
                (input.CaregiverId != null && NetworkInTransit(input.CaregiverId)))
                throw new ArgumentException("In-transit participant cannot undergo local household or care changes.");
            if (input.ActorId != null && Departed(input.ActorId) ||
                input.DependentId != null && Departed(input.DependentId) ||
                input.CaregiverId != null && Departed(input.CaregiverId))
                throw new ArgumentException("Household participant has departed, migrated, or died.");
            if (input.Kind == "form" && input.Account != null && institution?.HasGroupAccount(input.Account) == true)
                throw new ArgumentException("Cannot bind a civic treasury account to a household.");
            if (input.Kind == "form" && input.Account != null &&
                (settlementNetwork?.UsesAccount(input.Account) == true || parkedNetworkAccounts?.Contains(input.Account) == true))
                throw new ArgumentException("Cannot bind an active settlement network account to a household.");
        }
        return RecordApplied(book.Record(input, identities!, lifecycle, economy), input.Tick,
            "household", input.Kind, eventId: input.EventId, actorId: input.ActorId ?? input.CaregiverId,
            otherActorId: input.DependentId, siteId: input.Site, subjectId: input.HouseholdId);
    }

    public HouseholdView HouseholdStatus(HouseholdQuery? query = null) =>
        Enabled(households, "identity").View(query);

    public bool RecordContest(ContestOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        CheckForkMutation(outcome.Tick);
        var book = Enabled(contests, "social");
        bool applied = book.Record(outcome, identities!, a => Departed(a) || NetworkInTransit(a), verified =>
        {
            if (social != null && verified.Tick < social.Tick)
                throw new ArgumentException("Contest tick precedes social clock.");
            if (verified.Tick < NetworkTick)
                throw new ArgumentException("Contest tick precedes settlement network clock.");
            string obsId = "contest/" + verified.ContestId;
            string? summary = null;
            if (verified.Witnesses is { Length: > 0 } && memory != null)
            {
                string Won(Func<string, string> name) => $"{verified.Kind} at {verified.Site} winners: {string.Join(", ", verified.Winners.Select(name))}";
                summary = Won(w => identities!.DisplayNameOf(w) ?? w);
                // Names can be longer than IDs. That mustn't be a reason to refuse the contest.
                if (summary.Length > 4096) summary = Won(w => w);
                if (obsId.Length > 256 || summary.Length > 4096)
                    throw new ArgumentException("Contest witness observation ID or summary exceeds length limit.");
                if (memory.HasObservation(obsId))
                    throw new InvalidOperationException("Contest witness observation ID already exists.");
                if (!verified.Witnesses.All(memory.Registered))
                    throw new ArgumentException("Register every contest witness before reporting.");
            }

            var pendingDebits = new Dictionary<string, long>(StringComparer.Ordinal);
            var pendingCredits = new Dictionary<string, long>(StringComparer.Ordinal);
            var seenLots = new HashSet<string>(StringComparer.Ordinal);
            var stakes = verified.Stakes ?? [];
            bool usesCommerce = false;
            for (int i = 0; i < stakes.Length; i++)
            {
                var s = stakes[i] ?? throw new ArgumentException("Null contest stake.");
                ModuleCatalog.CheckId(s.From, "from");
                ModuleCatalog.CheckId(s.To, "to");
                if (s.From == s.To || Departed(s.From) || Departed(s.To) ||
                    NetworkInTransit(s.From) || NetworkInTransit(s.To))
                    throw new ArgumentException("Contest stakes require distinct active participants or sponsors.");
                bool hasCash = s.Amount > 0;
                bool hasLot = s.LotId != null;
                if (hasCash == hasLot || s.Amount < 0 || s.Units < 0)
                    throw new ArgumentException("Each contest stake must transfer either cash (Amount>0) or lot units (LotId+Units>0).");
                if (hasCash)
                {
                    var bank = Enabled(economy, "economy");
                    if (bank.Protected(s.From) || bank.Protected(s.To) ||
                        bank.Balance(s.From).Currency != bank.Balance(s.To).Currency)
                        throw new ArgumentException("Contest cash stake requires compatible non-protected accounts.");
                    string legId = FormattableString.Invariant($"{verified.ContestId}/{i}");
                    if (legId.Length > 256 || bank.HasSettlementKey("contest", legId))
                        throw new InvalidOperationException("Contest cash leg ID collides or exceeds 256 characters.");
                    long nextDebit = checked(pendingDebits.GetValueOrDefault(s.From) + s.Amount);
                    if (bank.Balance(s.From).Amount < nextDebit)
                        throw new InvalidOperationException("Insufficient funds for contest cash stakes.");
                    long nextCredit = checked(pendingCredits.GetValueOrDefault(s.To) + s.Amount);
                    if (long.MaxValue - bank.Balance(s.To).Amount < nextCredit)
                        throw new OverflowException("Contest cash stake overflows recipient balance.");
                    pendingDebits[s.From] = nextDebit;
                    pendingCredits[s.To] = nextCredit;
                }
                else
                {
                    usesCommerce = true;
                    ModuleCatalog.CheckId(s.LotId, "lotId");
                    var market = Enabled(commerce, "commerce");
                    if (economy != null && (economy.Protected(s.From) || economy.Protected(s.To)))
                        throw new ArgumentException("Contest lot stake requires non-protected accounts.");
                    if (verified.Tick < market.Tick)
                        throw new ArgumentException("Contest tick precedes commerce clock.");
                    string lotLegId = FormattableString.Invariant($"{verified.ContestId}/lot/{i}");
                    if (lotLegId.Length > 256 || !seenLots.Add(s.LotId!) || market.HasEvent(lotLegId) ||
                        market.HasLot(lotLegId) || !market.CanTransferContestLot(s.LotId!, s.From, s.Units))
                        throw new ArgumentException("Contest lot stake is unavailable, duplicate, overlong, or encumbered.");
                }
            }
            if (usesCommerce && commerce == null)
                throw new InvalidOperationException("Enable commerce for lot stakes.");

            // All preflights passed: execute ledger/lot/witness writes cleanly.
            for (int i = 0; i < stakes.Length; i++)
            {
                var s = stakes[i];
                if (s.Amount > 0)
                    economy!.Settle("contest", FormattableString.Invariant($"{verified.ContestId}/{i}"),
                        s.From, s.To, s.Amount);
                else
                    commerce!.Execute(new(FormattableString.Invariant($"{verified.ContestId}/lot/{i}"), "contestLot",
                        s.From, verified.Tick, Reference: s.LotId, Other: s.To, Units: s.Units), economy, social);
            }

            if (verified.Witnesses is { Length: > 0 } wit && memory != null)
                memory.Observe(new(obsId, verified.Tick, summary!, wit, verified.Site, verified.Kind, verified.ContestId));
        });
        return RecordApplied(applied, outcome.Tick, "social", "contest_" + outcome.Kind, eventId: outcome.ContestId,
            actorId: outcome.Participants.FirstOrDefault(), siteId: outcome.Site,
            referenceId: outcome.Winners.FirstOrDefault());
    }

    public ContestView ContestStatus(ContestQuery? query = null) =>
        Enabled(contests, "social").View(query);

    public DecisionPacket PrepareDecision(DecisionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Departed(request.ActorId)) throw new ArgumentException("Actor has departed, migrated, or died.");
        if (NetworkInTransit(request.ActorId) || (request.ListenerId != null && NetworkInTransit(request.ListenerId)))
            throw new ArgumentException("In-transit participant cannot prepare local decisions.");
        if (request.Tick < NetworkTick)
            throw new ArgumentException("Decision tick precedes settlement network clock.");
        _ = Enabled(deliberation, "deliberation");
        ContextQuery Project(ContextQuery query)
        {
            if (query.AdditionalListeners is { Length: > 15 }) throw new ArgumentException("Audience too large.");
            foreach (var listener in query.AdditionalListeners ?? [])
                if (identities!.Resolve(new(ActorId: listener)) == null || Departed(listener) || NetworkInTransit(listener))
                    throw new ArgumentException("Unavailable additional listener.");
            if (NetworkInTransit(query.ActorId) || (query.ListenerId != null &&
                (NetworkInTransit(query.ListenerId) || Departed(query.ListenerId))) || query.AsOfTick < NetworkTick)
                throw new InvalidOperationException("Decision audience or timeline changed.");
            if (!active.Contains("retrieval"))
            {
                if (query.Practice != null || query.EpisodeId != null)
                    throw new InvalidOperationException("Enable retrieval to use practices or episodes.");
                return query with { ObservationsOnly = true };
            }
            return ContextAt(query);
        }
        return decisionPackets.Prepare(world, request, Decisions, identities!, deliberation, memory, social, affect,
            CanListenerSeeAffectEvidence, retrievalDomains, Project, sensors,
            () => lifecycle?.EventCount ?? 0L,
            () => TurnContextStamp(request.ActorId, request.ListenerId, request.AdditionalListeners));
    }

    public DecisionReceipt ResolveDecision(DecisionProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        CheckForkMutation();
        _ = Enabled(deliberation, "deliberation");
        var receipt = decisionPackets.Resolve(proposal, Decisions, a => Departed(a), out bool replayed);
        if (replayed) return receipt;
        return RecordMutation(receipt, CurrentMaxTick(), "deliberation", "resolveDecision",
            eventId: proposal.PacketId, actorId: decisionPackets.ActorFor(proposal.PacketId),
            siteId: receipt.Selected?.Site, subjectId: receipt.Selected?.ActionId, referenceId: receipt.Status);
    }
}
