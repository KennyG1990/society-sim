namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    // Rows and their inner arrays are replaced, never mutated. Rebuild the queue and local teaching index.
    private AutonomyImage? CaptureAutonomy(int? retainSustainedEvents = null) => habitat == null ? null :
        CaptureAutonomy(WithTrips(foldedMap?.Saved()), changes.Count == 0 ? null : changes.ToArray(), retainSustainedEvents);

    private AutonomyImage CaptureAutonomy(FoldedHabitat? folded, HabitatChange[]? kept, int? retainSustainedEvents) =>
        new(habitat!, minds.Values.OrderBy(m => m.Profile.ActorId, StringComparer.Ordinal).ToArray(),
            passages.Values.OrderBy(p => p.From, StringComparer.Ordinal).ThenBy(p => p.To, StringComparer.Ordinal).ToArray(),
            lastRequest, lastBatch, kept,
            journeys.Count==0?null:journeys.Values.OrderBy(b=>b.Policy.ActorId,StringComparer.Ordinal).ToArray(),
            CaptureWork(),CaptureAgreements(),CaptureStops(),CaptureFences())
        {
            FoldedMap = folded,
            Hazards = CaptureHazards(),
            Assets = CaptureAssets(),
            Sustained = CaptureSustained(retainSustainedEvents),
            StepCancellations = CaptureStepCancellations(),
            StepCancellationEvidenceIds = CaptureStepCancellationEvidenceIds(),
            ExecutionPreemptions = CaptureExecutionPreemptions()
        };

    private AutonomyImage? CaptureAutonomyCompacted(int? retainHabitatChanges, int? retainSustainedEvents = null)
    {
        if (habitat == null || retainHabitatChanges == null) return CaptureAutonomy(retainSustainedEvents);
        int targetFold = FoldableThrough(retainHabitatChanges.Value);
        if (targetFold <= foldedThrough) return CaptureAutonomy(retainSustainedEvents);
        int count = targetFold - foldedThrough;
        var kept = changes.Skip(count).ToArray();
        var next = foldedMap?.Copy() ?? Unchanged();
        next.Fold(changes.Take(count));
        return CaptureAutonomy(WithTrips(next.Saved()), kept.Length == 0 ? null : kept, retainSustainedEvents);
    }

    // Nobody holds changes back, however long they're under way. The map keeps when each road last broke and when each target last
    // went, and that decides how a step ends. Only how long a trip's road was has to be remembered for it.
    private int FoldableThrough(int retain) =>
        (int)Math.Max(Math.Min((long)CurrentMapRevision - retain, int.MaxValue - 1), foldedThrough);

    private void FoldHabitatChangesInMemory(int retain)
    {
        if (changes.Count < Math.Min(MaxHabitatChanges, Math.Max(retain * 2, retain + 256))) return;
        int through = FoldableThrough(retain), count = through - foldedThrough;
        if (count <= 0) return;
        var trips = TripsBefore(through).ToArray();
        oldTrips.Clear();
        foreach (var (m, ticks) in trips) oldTrips.Add(m.Profile.ActorId, (m.Step!.Token, ticks));
        foldedMap ??= Unchanged();
        foldedMap.Fold(changes.Take(count));
        changes.RemoveRange(0, count);
    }

    // Someone's trip that began before the folded changes. A road can take longer or shorter by now, but that's not how long they've been away.
    private readonly Dictionary<string, (string Token, int Ticks)> oldTrips = new(StringComparer.Ordinal);

    // Only a trip on foot can end on the way. A trip that has its own estimate doesn't need the map for that.
    private static bool NeedsRoad(PendingStep? step) =>
        step is { ActionId: null, Work: null, Asset: null, TravelTicks: null, MapRevision: > 0 };

    private int TripTicks(Mind m) => oldTrips.TryGetValue(m.Profile.ActorId, out var old) && old.Token == m.Step!.Token
        ? old.Ticks : PastMap().Ticks(m.Place, m.Step!.Destination, m.Step.MapRevision ?? 0);

    private IEnumerable<(Mind Mind, int Ticks)> TripsBefore(int through) =>
        minds.Values.Where(m => NeedsRoad(m.Step) && m.Step!.MapRevision < through).Select(m => (m, TripTicks(m)));

    private FoldedHabitat? WithTrips(FoldedHabitat? map)
    {
        if (map == null) return null;
        var trips = TripsBefore(map.FoldedThroughRevision).Select(t => new FoldedTrip(t.Mind.Profile.ActorId, t.Ticks))
            .OrderBy(t => t.ActorId, StringComparer.Ordinal).ToArray();
        return trips.Length == 0 ? map : map with { Trips = trips };
    }

    private void RestoreTrips(FoldedTrip[]? saved)
    {
        const string invalid = "Invalid trip from before the folded changes.";
        Require(saved is not { Length: 0 }, invalid);
        foreach (var t in saved ?? [])
        {
            Require(t != null && minds.TryGetValue(t.ActorId, out var m) && NeedsRoad(m.Step) && m.Step!.MapRevision < foldedThrough &&
                t.Ticks is >= 1 and <= 10000 && m.Step.DueTick - t.Ticks is >= 0 and var start && start <= tick && oldTrips.TryAdd(t.ActorId, (m.Step.Token, t.Ticks)), invalid);
        }
        Require(minds.Values.Count(m => NeedsRoad(m.Step) && m.Step!.MapRevision < foldedThrough) == oldTrips.Count, invalid);
    }

    private FoldedPast Unchanged() => new(0, World.Sites.ToDictionary(s => s.SiteId, StringComparer.Ordinal), [], [], [], [], [], []);

    private void ApplyFoldedMap(FoldedHabitat fm, Habitat setup)
    {
        ArgumentNullException.ThrowIfNull(fm);
        Require(fm.FoldedThroughRevision is >= 1 and < int.MaxValue, "Invalid folded habitat revision.");
        // Older saves hold a fingerprint of every folded change. They are checked here and not kept.
        if (fm.FoldedHashes is { } hashes)
        {
            Require(hashes.Count == fm.FoldedThroughRevision, "Invalid folded habitat hashes.");
            for (int rev = 1; rev <= fm.FoldedThroughRevision; rev++)
                Require(hashes.TryGetValue(rev, out string? h) && h is { Length: 32 } && h.All(Uri.IsHexDigit),
                    "Invalid folded habitat fingerprint.");
        }

        Require(fm.Sites is { Length: > 0 }, "Invalid folded habitat sites.");
        sites.Clear();
        var setupTargets = new HashSet<string>(setup.Sites.SelectMany(s => s.Targets), StringComparer.Ordinal);
        var placedTargets = new HashSet<string>(StringComparer.Ordinal);
        var foldedSets = new Dictionary<string, (HashSet<string> Neighbors, HashSet<string> Targets)>(StringComparer.Ordinal);
        foreach (var raw in fm.Sites)
        {
            ArgumentNullException.ThrowIfNull(raw);
            ModuleCatalog.CheckId(raw.SiteId, "siteId");
            Require(raw.Sheltered != false, "Invalid folded shelter flag.");
            Require(!sites.ContainsKey(raw.SiteId) && raw.Neighbors is { Length: >= 0 } && raw.Targets is { Length: >= 0 },
                "Duplicate or incomplete folded site.");
            var nSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in raw.Neighbors)
            {
                ModuleCatalog.CheckId(n, "siteId");
                Require(n != raw.SiteId && nSet.Add(n), "Invalid folded site neighbor.");
            }
            var tSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tid in raw.Targets)
            {
                ModuleCatalog.CheckId(tid, "targetId");
                Require(tSet.Add(tid) && placedTargets.Add(tid) && (targets.ContainsKey(tid) || setupTargets.Contains(tid)),
                    "Invalid or missing folded target.");
            }
            var foldedTags = NormalizeSiteTags(raw.Tags, restoring: true);
            Require(Same(Levels(raw.Attributes, MaxSiteAttributes, MaxPoints, "attributes"), raw.Attributes), "Invalid folded site attributes.");
            sites.Add(raw.SiteId, new(raw.SiteId, raw.Neighbors.Order(StringComparer.Ordinal).ToArray(),
                raw.Targets.Order(StringComparer.Ordinal).ToArray())
            {
                Sheltered = raw.Sheltered == true ? true : null,
                Tags = foldedTags,
                Attributes = raw.Attributes,
                Relations = raw.Relations
            });
            foldedSets.Add(raw.SiteId, (nSet, tSet));
        }
        foreach (var site in sites.Values)
            Require(site.Neighbors.All(sites.ContainsKey), "Folded site references unknown neighbor.");
        foreach (var orig in setup.Sites)
        {
            Require(foldedSets.TryGetValue(orig.SiteId, out var fsSets) &&
                orig.Neighbors.All(fsSets.Neighbors.Contains) &&
                orig.Targets.All(fsSets.Targets.Contains), "Folded habitat dropped immutable base site or members.");
        }

        foreach (var r in fm.RetiredSites ?? throw new InvalidDataException("Missing folded retired sites."))
        {
            Require(sites.ContainsKey(r) && retiredSites.Add(r), "Invalid folded retired site.");
        }
        AddRelations(sites, saved: true, retiredSites);
        foreach (var d in fm.Disconnected ?? throw new InvalidDataException("Missing folded disconnected edges."))
        {
            ArgumentNullException.ThrowIfNull(d);
            Require(foldedSets.TryGetValue(d.From, out var fs) && fs.Neighbors.Contains(d.To) && disconnected.Add((d.From, d.To)),
                "Invalid folded disconnected edge.");
        }
        foreach (var tc in fm.TravelCosts ?? throw new InvalidDataException("Missing folded travel costs."))
        {
            ArgumentNullException.ThrowIfNull(tc);
            Require(foldedSets.TryGetValue(tc.From, out var fs) && fs.Neighbors.Contains(tc.To) &&
                tc.Ticks is >= 1 and <= 10000 && travel.TryAdd((tc.From, tc.To), tc.Ticks),
                "Invalid folded travel cost.");
        }
        foreach (var ba in fm.BrokenAt ?? throw new InvalidDataException("Missing folded break revisions."))
        {
            ArgumentNullException.ThrowIfNull(ba);
            Require(foldedSets.TryGetValue(ba.From, out var fs) && fs.Neighbors.Contains(ba.To) &&
                ba.Revision >= 1 && ba.Revision <= fm.FoldedThroughRevision &&
                brokenAt.TryAdd((ba.From, ba.To), ba.Revision),
                "Invalid folded break revision.");
        }
        foreach (var dt in fm.Detached ?? throw new InvalidDataException("Missing folded detached targets."))
        {
            Require(placedTargets.Contains(dt) && detached.Add(dt), "Invalid folded detached target.");
        }
        foreach (var da in fm.DetachedAt ?? throw new InvalidDataException("Missing folded detach revisions."))
        {
            ArgumentNullException.ThrowIfNull(da);
            Require(placedTargets.Contains(da.Key) && da.Revision >= 1 && da.Revision <= fm.FoldedThroughRevision &&
                detachedAt.TryAdd(da.Key, da.Revision),
                "Invalid folded detach revision.");
        }
        Require(sites.Count - retiredSites.Count <= MaxSites && sites.Values.All(s =>
            s.Neighbors.Count(n => !retiredSites.Contains(n) && !disconnected.Contains((s.SiteId, n))) <= MaxNeighborsPerSite && s.Targets.Count(t => !detached.Contains(t)) <= MaxTargetsPerSite),
            "The folded map has more in use than the limits allow.");
        Require(disconnected.All(brokenAt.ContainsKey), "Missing folded break revision for disconnected edge.");
        Require(detached.All(detachedAt.ContainsKey), "Missing folded detach revision for detached target.");
        // Each of these took a change of its own, so the map can't hold more than there were changes.
        long added = sites.Count - setup.Sites.Length, exits = sites.Values.Sum(s => (long)s.Neighbors.Length) - setup.Sites.Sum(s => s.Neighbors.Length);
        Require(added + retiredSites.Count + Math.Max(exits, travel.Count) + brokenAt.Count +
            (placedTargets.Count - setupTargets.Count) + detachedAt.Count <= fm.FoldedThroughRevision,
            "The folded map holds more than its changes could have made.");
        foldedMap = new(fm.FoldedThroughRevision, sites, retiredSites, disconnected, travel, brokenAt, detached, detachedAt);
        mapLists = null;
        cachedTargetHabitat = null;
        targetSiteCache = null;
    }

    private void RestoreAutonomy(AutonomyImage image, ActorIdentities directory)
    {
        Install(image.Setup, true);
        if (image.FoldedMap is { } fm) ApplyFoldedMap(fm, image.Setup);
        foreach (var change in image.Changes??[]) Require(Revise(change, restoring: true),"Duplicate habitat edit.");
        RestoreHazards(image.Hazards);
        Require(image.Minds.Length <= 100000, "Invalid saved population.");
        foreach (var p in image.Passages)
        {
            ArgumentNullException.ThrowIfNull(p);
            Require(p.Revision > 0 && Map.HasExit(p.From, p.To) && passages.TryAdd((p.From, p.To), p),
                "Invalid saved passage.");
        }
        int reservations = 0;
        var knownMindIds = new HashSet<string>(image.Minds.Length, StringComparer.Ordinal);
        foreach (var item in image.Minds)
            if (item?.Profile?.ActorId is string aid) knownMindIds.Add(aid);
        foreach (var mind in image.Minds)
        {
            ArgumentNullException.ThrowIfNull(mind);
            Validate(mind.Profile);
            NormalizeEnrollment(mind.Profile, restoring: true);
            Require(mind.RetiredAt!=null || !retiredSites.Contains(mind.Place),"Occupant of a retired site.");
            if (mind.Moved is { } moved)
            {
                ModuleCatalog.CheckId(moved.Home, "home");
                Require(moved.Revision > 0 && sites.ContainsKey(moved.Home), "Invalid saved home.");
            }
            ValidateGoals(mind);
            ValidateDirections(mind);
            ValidateProgress(mind);
            ValidateOwner(mind, image.LastRequest?.Batch ?? 0);
            ValidateShelter(mind);
            if (mind.WaitsAt is {} waits)
            {
                ModuleCatalog.CheckId(waits.OrderId, "orderId");
                Require(waits.SiteId != null && sites.ContainsKey(waits.SiteId), "Unknown place to wait for an order.");
                if (waits.Roads != null) CheckRoads(waits.Roads, _ => true, "Invalid roads on the way back to an order.");
            }
            ValidateDiscretionary(mind, knownMindIds);
            ValidateSuppressions(mind);
            RestoreTerminal(mind);
            string id = mind.Profile.ActorId;
            Require(!minds.ContainsKey(id) && sites.ContainsKey(mind.Place) && mind.Turns >= 0 &&
                mind.Turns <= long.MaxValue - MaxTick && mind.Priority is >= -Last and <= 101000 &&
                mind.Due >= 0 && mind.Due <= tick + MaxCost && (mind.RetiredAt!=null
                    ? mind.RetiredAt==mind.Due && mind.Due<=tick && mind.Step==null && !mind.Waiting && HostExecutes(mind)==(mind.Terminal!=null)
                    : mind.Waiting
                    ? HostExecutes(mind) && mind.Step != null && mind.Due <= tick : mind.Due >= tick),
                "Invalid saved schedule.");
            ValidateHistory(mind);
            var action = actors[id].Last;
            if (mind.Step is { } step)
            {
                Require((step.MapRevision??0)>=0 && (step.MapRevision??0)<=CurrentMapRevision, "Invalid map revision.");
                Require(step.Token is { Length: 64 } && step.Token.All(Uri.IsHexDigit) && step.DueTick == mind.Due &&
                    mind.Turns > 0, "Invalid saved step.");
                ValidateStepAttribution(step);
                if (step.Work!=null) Require(step.ActionId==null && step.Asset==null && step.RightProposalId==null && step.RightId==null && HostExecutes(mind),"Invalid work owner.");
                else if (step.Asset!=null) Require(step.ActionId==null && step.RightProposalId==null && step.RightId==null && step.Purpose=="returnAsset" && HostExecutes(mind) && step.Token==TripToken(mind,step),"Invalid asset return step.");
                else if (step.ActionId == null)
                {
                    Require(step.RightProposalId == null && step.RightId == null &&
                        step.Purpose is "seek" or "return" or "explore" or "shelter" or "discretionary" &&
                        Map.HasExit(mind.Place, step.Destination) && TripToken(mind, step) == step.Token,
                        "Invalid saved trip.");
                    if (step.Purpose == "discretionary")
                        Require(mind.Discretionary?.Active != null && mind.Discretionary.Active.DwellUntil == null,
                            "Orphan discretionary trip.");
                }
                else
                {
                    Require((step.RightProposalId == null) == (step.RightId == null) &&
                        (step.RightProposalId == null || actions[step.ActionId].AgreementOnly == true) &&
                        action?.State == "pending" && action.Intent is { } intent &&
                        step.Destination == mind.Place && step.TargetId != null && Map.HasTarget(mind.Place, step.TargetId) &&
                        intent.TargetId == step.TargetId && intent.ActionId == step.ActionId && step.MapRevision==intent.MapRevision &&
                        intent.IntentId == step.Token && intent.DueTick == mind.Due &&
                        step.Setting == TrialSetting(mind, actions[step.ActionId].ResourceId) &&
                        step.Purpose == (step.Setting == null ? "act" : "test"), "Orphan action.");
                    reservations++;
                }
            }
            Require((action?.State == "pending") == (mind.Step?.ActionId != null), "Missing autonomous intent.");
            if (mind.LastReceipt is { } r)
                ValidateReceipt(mind, r, action);
            ValidateDelayedOutcomes(mind);
            if (mind.LastResult?.Step is { } lrStep)
                ValidateStepAttribution(lrStep);
            if (mind.RetiredAt!=null) minds.Add(id,mind);
            else
            {
                TrackDiscretionaryActor(mind);
                Schedule(mind);
            }
        }
        LoadRoutes(image.Journeys);
        RestoreTrips(image.FoldedMap?.Trips);
        RestoreStops(image.Stops);
        RestoreWork(image.Work);
        RestoreAgreements(image.Agreements);
        RestoreFences(image.Fences);
        ValidateAssets(image.Assets, directory);
        RestoreSustainedActivities(image.Sustained, directory);
        foreach (var mind in minds.Values) ValidateStays(mind);
        foreach (var storm in minds.Values.Select(m => m.Storm).OfType<FeltStorm>())
        {
            // The place can be gone by now.
            if (storm.Risky != null) ModuleCatalog.CheckId(storm.Risky, "risky");
            Require(storm.Severity is > 0 and <= 100 && storm.Since >= 0 && storm.Since <= tick && storm.Wind is { Length: <= MaxGusts } && storm.Wind.All(g => g is { Severity: > 0 and <= 100, Ticks: > 0 }) &&
                storm.Wins >= 0 && storm.Losses >= 0 && (long)storm.Wins + storm.Losses <= 64 && !(storm.FailedAt < 0) && !(storm.FailedAt > tick) && storm.Arrives == null == (storm.Risky == null) && !(storm.Arrives is < 0 or > MaxTick), "Invalid memory of a storm.");
        }
        foreach (var m in minds.Values)
            if (m.Help!=null || m.HelpConcerns!=null) ValidateHelp(m);
        foreach (var m in minds.Values)
            if (m.Step is {} s)
                Require(s.ActionId==null && s.Work==null && s.Asset==null && Journey(m.Profile.ActorId) is {} book ?
                    s.TravelTicks is >0 and <=10000 && s.DueTick>=s.TravelTicks && s.JourneyProof==book.Proof :
                    s.TravelTicks==null && s.JourneyProof==null,"Invalid trip estimate.");
        Require(reservations == pending, "Missing autonomous reservation.");
        EndLeftVisits();
        foreach (var mind in minds.Values)
        foreach (var skill in mind.Techniques)
        {
            if (skill.Source != null)
                Require(minds[skill.Source].Techniques.Any(t => t.ResourceId == skill.ResourceId &&
                    t.Teacher == null && t.Setting == skill.Setting && t.VerifiedAt != null), "Missing discoverer.");
            if (skill.Teacher != null)
                Require(minds[skill.Teacher].Techniques.Any(t => t.ResourceId == skill.ResourceId &&
                    t.Setting == skill.Setting && t.Source == skill.Source && t.VerifiedAt <= skill.LearnedAt),
                    "Invalid teacher provenance.");
        }
        lastRequest = image.LastRequest;
        lastBatch = image.LastBatch;
        Require((lastRequest == null) == (lastBatch == null), "Missing batch.");
        if (lastRequest != null)
        {
            Require(lastRequest.SessionId == null && lastBatch!.Batch == lastRequest.Batch && lastRequest.Batch > 0 && lastRequest.Until >= tick &&
                lastBatch.Tick == tick && lastRequest.Budget is > 0 and <= 512 &&
                lastBatch.Events.Length <= lastRequest.Budget &&
                lastBatch.Events.All(e => e != null && minds.ContainsKey(e.ActorId) && e.Tick <= tick),
                "Invalid batch receipt.");
            foreach (var e in lastBatch!.Events)
                if (e.Step is { } bs)
                    ValidateStepAttribution(bs);
        }
        ValidateStepCancellations(image.StepCancellations, image.StepCancellationEvidenceIds);
        ValidateExecutionPreemptions(image.ExecutionPreemptions);
    }

    private void ValidateReceipt(Mind mind, HostResult receipt, Decision? action)
    {
        var last = mind.LastResult;
        Require(HostExecutes(mind) && receipt.ActorId == mind.Profile.ActorId &&
            receipt.Token is { Length: 64 } && receipt.Token.All(Uri.IsHexDigit) &&
            last?.Step?.Token == receipt.Token && mind.Step?.Token != receipt.Token &&
            last.ActorId == receipt.ActorId && last.SiteId == mind.Place &&
            last.Step.DueTick > 0 && last.Step.DueTick <= last.Tick && last.Tick <= tick,
            "Invalid saved host receipt.");
        var step = last!.Step!;
        CheckElapsed(step,receipt,last.Tick);
        ValidateRejectionMetadata(receipt.Success, receipt.Disposition, receipt.RetryAfterTicks, receipt.ReasonCode);
        ValidateClampNeedUnderflow(receipt.Success, receipt.ClampNeedUnderflow);
        Require(receipt.OutcomePending is null || receipt.OutcomePending == true && receipt.Success &&
            step is { ActionId: not null, Setting: null }, "Invalid deferred receipt.");
        bool matches = step.Work is {} work
            ? last.Kind==(receipt.Success ? work.Pickup!=null?"collected":work.Operation==null?"delivered":"processed" : "refused") &&
                receipt.Work!.SubjectId==work.SubjectId && receipt.Work.OrderId==work.OrderId
            : step.Asset is {} assetStep
            ? last.Kind == (receipt.Success ? "assetReturned" : "assetReturnRefused") &&
                receipt.Asset?.AssetId == assetStep.AssetId && receipt.Asset.LoanRevision == assetStep.LoanRevision
            : step.ActionId == null
            ? last.Kind == (receipt.Success ? "arrived" : "blocked")
            : receipt.Success
                ? last.Kind == "completed" || (step.Setting != null && last.Kind is "tooLow" or "tooHigh")
                : last.Kind == "declined";
        Require(matches, "Host receipt contradicts the recorded result.");
        // Starting another action replaces the earlier decision, but retains the last host receipt.
        if (step.ActionId != null && action?.Intent?.IntentId == receipt.Token)
            Require(action.Outcome?.Success == receipt.Success && action.Outcome.Tick == last.Tick &&
                action.Outcome.ClampNeedUnderflow == receipt.ClampNeedUnderflow,
                "Host receipt contradicts action settlement.");
    }

    private void ValidateHistory(Mind mind)
    {
        ValidateLookout(mind);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sight in mind.Sightings)
        {
            ArgumentNullException.ThrowIfNull(sight);
            Require(sight.Sheltered != false, "Invalid saved sighting shelter flag.");
            NormalizeSiteTags(sight.Tags, restoring: true);
            Require(Same(Levels(sight.Attributes, MaxSiteAttributes, MaxPoints, "attributes"), sight.Attributes), "Invalid saved sighting attributes.");
            CheckSeenRelations(sight);
            var site = sites[sight.SiteId];
            Require(sight.Exits.Length <= MaxNeighborsPerSite && sight.Targets.Length <= MaxTargetsPerSite,
                "A saved sighting holds more than a site can have in use.");
            var exits=sight.Exits.Concat(sight.Closed??[]).Concat(sight.Removed??[]).ToArray();
            Require(exits.All(x=>Map.HasExit(site.SiteId,x)) && exits.Distinct().Count()==exits.Length &&
                (sight.Removed??[]).All(retiredSites.Contains) &&
                (sight.Costs??[]).All(c=>c!=null && sight.Exits.Contains(c.To) && c.Ticks is >1 and <=10000) &&
                (sight.Costs??[]).Select(c=>c.To).Distinct().Count()==(sight.Costs?.Length??0) &&
                (sight.Hidden??[]).All(x=>x!=null && Map.HasExit(site.SiteId,x) && !sight.Exits.Contains(x)) &&
                (sight.Hidden??[]).Zip((sight.Hidden??[]).Skip(1)).All(p=>string.CompareOrdinal(p.First,p.Second)<0),"Invalid remembered map.");
            Require(visited.Add(site.SiteId) && sight.Tick >= 0 && sight.Tick <= tick,
                "Invalid saved sighting.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in sight.Targets)
            {
                ArgumentNullException.ThrowIfNull(t);
                Require(seen.Add(t.TargetId) && Map.HasTarget(site.SiteId, t.TargetId) &&
                    targets[t.TargetId].Last.ResourceId == t.ResourceId &&
                    t.Available >= 0 && t.Available <= resources[t.ResourceId].Capacity, "Invalid observation.");
            }
        }
        Require(mind.Experience.Length <= 32, "Too many saved experiences.");
        foreach (var e in mind.Experience)
        {
            ArgumentNullException.ThrowIfNull(e);
            Require(e.Wins is >= 0 and <= 64 && e.Losses is >= 0 and <= 64 && e.Wins + e.Losses is > 0 and <= 64 &&
                e.Version > 0 && e.Version <= actions[e.ActionId].Version && targets.ContainsKey(e.TargetId) &&
                (e.FailedAt == null || e.FailedAt >= 0 && e.FailedAt <= tick && e.Wins == 0),
                "Invalid saved experience.");
        }
        var studied = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in mind.Techniques)
        {
            ArgumentNullException.ThrowIfNull(s);
            Require(studied.Add(s.ResourceId) && laws.ContainsKey(s.ResourceId) && s.Low >= 1 &&
                s.Low <= s.High && s.High <= 100 && s.Tests is >= 0 and <= 7 &&
                (s.Tests < 7 || s.VerifiedAt != null) && Measure(s.ResourceId, s.Low) <= 0 && Measure(s.ResourceId, s.High) >= 0 &&
                (s.Setting == null) == (s.Source == null) && (s.Teacher == null) == (s.LearnedAt == null) &&
                (s.Teacher == null ? s.Setting == null || s.Source == mind.Profile.ActorId && s.VerifiedAt != null :
                    s.Setting != null && s.Teacher != mind.Profile.ActorId && s.LearnedAt >= 0 && s.LearnedAt <= tick) &&
                (s.VerifiedAt == null || s.Tests > 0 && s.Setting != null && s.VerifiedAt > (s.LearnedAt ?? -1) && s.VerifiedAt <= tick) &&
                (s.Setting == null || s.Setting >= s.Low && s.Setting <= s.High && Measure(s.ResourceId, s.Setting.Value) == 0),
                "Invalid trial record.");
            int low = 1, high = 100;
            int misses = s.Tests - (s.VerifiedAt != null ? 1 : 0);
            for (int i = 0; i < misses; i++)
            {
                int probe = (low + high) / 2;
                int measurement = Measure(s.ResourceId, probe);
                Require(measurement != 0, "Saved trial history continued past a successful measurement.");
                if (measurement < 0) low = probe + 1;
                else high = probe - 1;
            }
            Require(s.Low == low && s.High == high &&
                (s.Teacher != null || s.Setting == null || s.Setting == (low + high) / 2),
                "Saved trial count does not match measurements.");
        }
    }
}
