namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    // Rows and their inner arrays are replaced, never mutated. Rebuild the queue and local teaching index.
    private AutonomyImage? CaptureAutonomy(int? retainSustainedEvents = null) => habitat == null ? null :
        CaptureAutonomy(foldedMap, changes.Count == 0 ? null : changes.ToArray(), retainSustainedEvents);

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
        var kept = changes.Skip(targetFold - foldedThrough).ToArray();
        return CaptureAutonomy(FoldMap(targetFold), kept.Length == 0 ? null : kept, retainSustainedEvents);
    }

    // Trips and actions in progress still need the map they started with. Stops and interrupted activities are over.
    private int FoldableThrough(int retain)
    {
        long through = Math.Min((long)CurrentMapRevision - retain, int.MaxValue - 1);
        foreach (var m in minds.Values)
            if (m.Step?.MapRevision is int mr && mr > 0) through = Math.Min(through, mr - 1);
        foreach (var a in actors.Values)
            if (a.Last is { State: "pending", Intent.MapRevision: int imr } && imr > 0) through = Math.Min(through, imr - 1);
        return (int)Math.Max(through, foldedThrough);
    }

    private void FoldHabitatChangesInMemory(int retain)
    {
        int trigger = Math.Min(MaxHabitatChanges, Math.Max(retain * 2, retain + 256));
        if (changes.Count < trigger || changes.Count < nextHabitatFold && changes.Count < MaxHabitatChanges) return;
        int targetFold = FoldableThrough(retain), count = targetFold - foldedThrough;
        if (count > 0)
        {
            foldedMap = FoldMap(targetFold);
            changes.RemoveRange(0, count);
            foldedThrough = targetFold;
        }
        // Someone still under way holds the rest. Look again after as many changes as a full round adds.
        nextHabitatFold = changes.Count + trigger - retain;
    }

    private FoldedHabitat FoldMap(int targetFold)
    {
        var sSites = new Dictionary<string, Site>(StringComparer.Ordinal);
        var sRetired = new HashSet<string>(StringComparer.Ordinal);
        var sDisconnected = new HashSet<(string, string)>();
        var sTravel = new Dictionary<(string, string), int>();
        var sBrokenAt = new Dictionary<(string, string), int>();
        var sDetached = new HashSet<string>(StringComparer.Ordinal);
        var sDetachedAt = new Dictionary<string, int>(StringComparer.Ordinal);

        if (foldedMap is { } priorFold)
        {
            foreach (var s in priorFold.Sites)
                sSites.Add(s.SiteId, s with { Neighbors = [.. s.Neighbors], Targets = [.. s.Targets], Tags = s.Tags?.ToArray() });
            foreach (var r in priorFold.RetiredSites) sRetired.Add(r);
            foreach (var d in priorFold.Disconnected) sDisconnected.Add((d.From, d.To));
            foreach (var tc in priorFold.TravelCosts) sTravel[(tc.From, tc.To)] = tc.Ticks;
            foreach (var ba in priorFold.BrokenAt) sBrokenAt[(ba.From, ba.To)] = ba.Revision;
            foreach (var dt in priorFold.Detached) sDetached.Add(dt);
            foreach (var da in priorFold.DetachedAt) sDetachedAt[da.Key] = da.Revision;
        }
        else
        {
            foreach (var s in habitat!.Sites)
                sSites.Add(s.SiteId, new(s.SiteId, [.. s.Neighbors.Order(StringComparer.Ordinal)], [.. s.Targets.Order(StringComparer.Ordinal)])
                {
                    Sheltered = s.Sheltered == true ? true : null,
                    Tags = s.Tags?.ToArray()
                });
        }

        var sTargetSites = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in sSites)
            foreach (var tid in kv.Value.Targets)
                sTargetSites[tid] = kv.Key;
        int foldCountFromLive = targetFold - foldedThrough;
        var work = new MapWork(sSites, sRetired, sDetached);
        for (int i = 0; i < foldCountFromLive; i++)
        {
            var c = changes[i];
            ApplyHabitatChange(c, sSites, sRetired, sDisconnected, sTravel, sBrokenAt, sDetached, sDetachedAt,
                checkRetireGuards: false, targetExists: null, targetSiteMap: c.Kind == "attach" ? sTargetSites : null, work: work);
        }
        work.Finish();
        return Folded(targetFold, sSites, sRetired, sDisconnected, sTravel, sBrokenAt, sDetached, sDetachedAt);
    }

    // Always in the same order, so the same map is always saved the same.
    private static FoldedHabitat Folded(int through, Dictionary<string, Site> sSites, HashSet<string> sRetired, HashSet<(string, string)> sDisconnected,
        Dictionary<(string, string), int> sTravel, Dictionary<(string, string), int> sBrokenAt, HashSet<string> sDetached, Dictionary<string, int> sDetachedAt) =>
        new(through,
            sSites.Values.OrderBy(s => s.SiteId, StringComparer.Ordinal).ToArray(),
            sRetired.Order(StringComparer.Ordinal).ToArray(),
            sDisconnected.OrderBy(x => x.Item1, StringComparer.Ordinal).ThenBy(x => x.Item2, StringComparer.Ordinal)
                .Select(x => new FoldedEdge(x.Item1, x.Item2)).ToArray(),
            sTravel.OrderBy(kv => kv.Key.Item1, StringComparer.Ordinal).ThenBy(kv => kv.Key.Item2, StringComparer.Ordinal)
                .Select(kv => new FoldedTravelCost(kv.Key.Item1, kv.Key.Item2, kv.Value)).ToArray(),
            sBrokenAt.OrderBy(kv => kv.Key.Item1, StringComparer.Ordinal).ThenBy(kv => kv.Key.Item2, StringComparer.Ordinal)
                .Select(kv => new FoldedEdgeRevision(kv.Key.Item1, kv.Key.Item2, kv.Value)).ToArray(),
            sDetached.Order(StringComparer.Ordinal).ToArray(),
            sDetachedAt.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new FoldedRevisionEntry(kv.Key, kv.Value)).ToArray());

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
            sites.Add(raw.SiteId, new(raw.SiteId, raw.Neighbors.Order(StringComparer.Ordinal).ToArray(),
                raw.Targets.Order(StringComparer.Ordinal).ToArray())
            {
                Sheltered = raw.Sheltered == true ? true : null,
                Tags = foldedTags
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
            ExitsInUse(s, retiredSites) <= MaxNeighborsPerSite && TargetsInUse(s, detached) <= MaxTargetsPerSite),
            "The folded map has more in use than the limits allow.");
        Require(disconnected.All(brokenAt.ContainsKey), "Missing folded break revision for disconnected edge.");
        Require(detached.All(detachedAt.ContainsKey), "Missing folded detach revision for detached target.");
        // Each of these took a change of its own, so the map can't hold more than there were changes.
        long added = sites.Count - setup.Sites.Length, exits = sites.Values.Sum(s => (long)s.Neighbors.Length) - setup.Sites.Sum(s => s.Neighbors.Length);
        Require(added + retiredSites.Count + Math.Max(exits, travel.Count) + brokenAt.Count +
            (placedTargets.Count - setupTargets.Count) + detachedAt.Count <= fm.FoldedThroughRevision,
            "The folded map holds more than its changes could have made.");
        foldedMap = Folded(fm.FoldedThroughRevision, sites, retiredSites, disconnected, travel, brokenAt, detached, detachedAt);
        foldedThrough = fm.FoldedThroughRevision;
        cachedTargetHabitat = null;
        targetSiteCache = null;
    }

    private void RestoreAutonomy(AutonomyImage image, ActorIdentities directory)
    {
        Install(image.Setup, true);
        if (image.FoldedMap is { } fm) ApplyFoldedMap(fm, image.Setup);
        replaying = new(sites, retiredSites, detached);
        foreach (var change in image.Changes??[]) Require(Revise(change, restoring: true),"Duplicate habitat edit.");
        replaying.Finish();
        replaying = null;
        RestoreHazards(image.Hazards);
        Require(image.Minds.Length <= 100000, "Invalid saved population.");
        foreach (var p in image.Passages)
        {
            ArgumentNullException.ThrowIfNull(p);
            Require(p.Revision > 0 && Lists(sites[p.From].Neighbors, p.To) && passages.TryAdd((p.From, p.To), p),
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
            ValidateGoals(mind);
            ValidateDirections(mind);
            ValidateProgress(mind);
            ValidateOwner(mind, image.LastRequest?.Batch ?? 0);
            ValidateShelter(mind);
            ValidateDiscretionary(mind, knownMindIds);
            ValidateSuppressions(mind);
            RestoreTerminal(mind);
            string id = mind.Profile.ActorId;
            Require(!minds.ContainsKey(id) && sites.ContainsKey(mind.Place) && mind.Turns >= 0 &&
                mind.Turns <= long.MaxValue - MaxTick && mind.Priority is >= 0 and <= 101000 &&
                mind.Due >= 0 && mind.Due <= tick + MaxCost && (mind.RetiredAt!=null
                    ? mind.RetiredAt==mind.Due && mind.Due<=tick && mind.Step==null && !mind.Waiting && HostExecutes(mind)==(mind.Terminal!=null)
                    : mind.Waiting
                    ? HostExecutes(mind) && mind.Step != null && mind.Due <= tick : mind.Due >= tick),
                "Invalid saved schedule.");
            ValidateHistory(mind);
            var action = actors[id].Last;
            if (mind.Step is { } step)
            {
                Require((step.MapRevision??0)>=0 && (step.MapRevision??0)<=CurrentMapRevision &&
                    (step.MapRevision is not > 0 || step.MapRevision.Value >= foldedThrough), "Invalid map revision.");
                Require(step.Token is { Length: 64 } && step.Token.All(Uri.IsHexDigit) && step.DueTick == mind.Due &&
                    mind.Turns > 0, "Invalid saved step.");
                ValidateStepAttribution(step);
                if (step.Work!=null) Require(step.ActionId==null && step.Asset==null && step.RightProposalId==null && step.RightId==null && HostExecutes(mind),"Invalid work owner.");
                else if (step.Asset!=null) Require(step.ActionId==null && step.RightProposalId==null && step.RightId==null && step.Purpose=="returnAsset" && HostExecutes(mind) && step.Token==TripToken(mind,step),"Invalid asset return step.");
                else if (step.ActionId == null)
                {
                    Require(step.RightProposalId == null && step.RightId == null &&
                        step.Purpose is "seek" or "return" or "explore" or "shelter" or "discretionary" &&
                        Lists(sites[mind.Place].Neighbors, step.Destination) && TripToken(mind, step) == step.Token,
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
                        step.Destination == mind.Place && step.TargetId != null && Lists(sites[mind.Place].Targets, step.TargetId) &&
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
        RestoreStops(image.Stops);
        RestoreWork(image.Work);
        RestoreAgreements(image.Agreements);
        RestoreFences(image.Fences);
        ValidateAssets(image.Assets, directory);
        RestoreSustainedActivities(image.Sustained, directory);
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
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sight in mind.Sightings)
        {
            ArgumentNullException.ThrowIfNull(sight);
            Require(sight.Sheltered != false, "Invalid saved sighting shelter flag.");
            NormalizeSiteTags(sight.Tags, restoring: true);
            var site = sites[sight.SiteId];
            Require(sight.Exits.Length + (sight.Closed?.Length ?? 0) <= MaxNeighborsPerSite && sight.Targets.Length <= MaxTargetsPerSite,
                "A saved sighting holds more than a site can have in use.");
            var exits=sight.Exits.Concat(sight.Closed??[]).Concat(sight.Removed??[]).ToArray();
            Require(exits.All(x=>Lists(site.Neighbors,x)) && exits.Distinct().Count()==exits.Length &&
                (sight.Removed??[]).All(retiredSites.Contains) &&
                (sight.Costs??[]).All(c=>sight.Exits.Contains(c.To) && c.Ticks is >1 and <=10000) &&
                (sight.Costs??[]).Select(c=>c.To).Distinct().Count()==(sight.Costs?.Length??0),"Invalid remembered map.");
            Require(visited.Add(site.SiteId) && sight.Tick >= 0 && sight.Tick <= tick,
                "Invalid saved sighting.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in sight.Targets)
            {
                ArgumentNullException.ThrowIfNull(t);
                Require(seen.Add(t.TargetId) && Lists(site.Targets, t.TargetId) &&
                    targets[t.TargetId].Last.ResourceId == t.ResourceId &&
                    t.Available >= 0 && t.Available <= resources[t.ResourceId].Capacity, "Invalid observation.");
            }
        }
        Require(mind.Experience.Length <= 32, "Too many saved experiences.");
        foreach (var e in mind.Experience)
        {
            ArgumentNullException.ThrowIfNull(e);
            Require(e.Wins is >= 0 and <= 64 && e.Losses is >= 0 and <= 64 && e.Wins + e.Losses is > 0 and <= 64 &&
                e.Version > 0 && e.Version <= actions[e.ActionId].Version && targets.ContainsKey(e.TargetId),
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
