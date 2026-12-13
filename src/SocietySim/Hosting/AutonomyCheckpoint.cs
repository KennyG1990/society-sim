namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    // Rows and their inner arrays are replaced, never mutated. Rebuild the queue and local teaching index.
    private AutonomyImage? CaptureAutonomy() => habitat == null ? null :
        new(habitat, minds.Values.OrderBy(m => m.Profile.ActorId, StringComparer.Ordinal).ToArray(),
            passages.Values.OrderBy(p => p.From, StringComparer.Ordinal).ThenBy(p => p.To, StringComparer.Ordinal).ToArray(),
            lastRequest, lastBatch,changes.Count==0?null:changes.ToArray(),
            journeys.Count==0?null:journeys.Values.OrderBy(b=>b.Policy.ActorId,StringComparer.Ordinal).ToArray(),
            CaptureWork(),CaptureAgreements(),stops.Count==0?null:stops.Values.ToArray(),CaptureFences());

    private void RestoreAutonomy(AutonomyImage image)
    {
        Install(image.Setup, true);
        foreach (var change in image.Changes??[]) Require(Revise(change),"Duplicate habitat edit.");
        Require(image.Minds.Length <= 100000, "Invalid saved population.");
        foreach (var p in image.Passages)
        {
            ArgumentNullException.ThrowIfNull(p);
            Require(p.Revision > 0 && sites[p.From].Neighbors.Contains(p.To) && passages.TryAdd((p.From, p.To), p),
                "Invalid saved passage.");
        }
        int reservations = 0;
        foreach (var mind in image.Minds)
        {
            ArgumentNullException.ThrowIfNull(mind);
            Validate(mind.Profile);
            Require(mind.RetiredAt!=null || !retiredSites.Contains(mind.Place),"Occupant of a retired site.");
            ValidateGoals(mind);
            ValidateDirections(mind);
            ValidateProgress(mind);
            ValidateOwner(mind, image.LastRequest?.Batch ?? 0);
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
                Require((step.MapRevision??0)>=0 && (step.MapRevision??0)<=changes.Count,"Invalid map revision.");
                Require(step.Token is { Length: 64 } && step.Token.All(Uri.IsHexDigit) && step.DueTick == mind.Due &&
                    mind.Turns > 0, "Invalid saved step.");
                if (step.Work!=null) Require(step.ActionId==null && HostExecutes(mind),"Invalid work owner.");
                else if (step.ActionId == null)
                    Require(step.Purpose is "seek" or "return" or "explore" &&
                        sites[mind.Place].Neighbors.Contains(step.Destination) && TripToken(mind, step) == step.Token,
                        "Invalid saved trip.");
                else
                {
                    Require(action?.State == "pending" && action.Intent is { } intent &&
                        step.Destination == mind.Place && sites[mind.Place].Targets.Contains(step.TargetId) &&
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
            if (mind.RetiredAt!=null) minds.Add(id,mind);
            else Schedule(mind);
        }
        LoadRoutes(image.Journeys);
        RestoreStops(image.Stops);
        RestoreFences(image.Fences);
        RestoreWork(image.Work);
        RestoreAgreements(image.Agreements);
        foreach (var m in minds.Values)
            if (m.Help!=null) ValidateHelp(m);
        foreach (var m in minds.Values)
            if (m.Step is {} s)
                Require(s.ActionId==null && s.Work==null && Journey(m.Profile.ActorId) is {} book ?
                    s.TravelTicks is >0 and <=10000 && s.DueTick>=s.TravelTicks && s.JourneyProof==book.Proof :
                    s.TravelTicks==null && s.JourneyProof==null,"Invalid trip estimate.");
        Require(reservations == pending, "Missing autonomous reservation.");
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
            Require(lastRequest.SessionId == null && lastBatch!.Batch == lastRequest.Batch && lastRequest.Batch > 0 && lastRequest.Until >= tick &&
                lastBatch.Tick == tick && lastRequest.Budget is > 0 and <= 512 &&
                lastBatch.Events.Length <= lastRequest.Budget &&
                lastBatch.Events.All(e => e != null && minds.ContainsKey(e.ActorId) && e.Tick <= tick),
                "Invalid batch receipt.");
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
        bool matches = step.Work is {} work
            ? last.Kind==(receipt.Success ? work.Pickup!=null?"collected":work.Operation==null?"delivered":"processed" : "refused") &&
                receipt.Work!.SubjectId==work.SubjectId && receipt.Work.OrderId==work.OrderId
            : step.ActionId == null
            ? last.Kind == (receipt.Success ? "arrived" : "blocked")
            : receipt.Success
                ? last.Kind == "completed" || (step.Setting != null && last.Kind is "tooLow" or "tooHigh")
                : last.Kind == "declined";
        Require(matches, "Host receipt contradicts the recorded result.");
        // Starting another action replaces the earlier decision, but retains the last host receipt.
        if (step.ActionId != null && action?.Intent?.IntentId == receipt.Token)
            Require(action.Outcome?.Success == receipt.Success && action.Outcome.Tick == last.Tick,
                "Host receipt contradicts action settlement.");
    }

    private void ValidateHistory(Mind mind)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var sight in mind.Sightings)
        {
            ArgumentNullException.ThrowIfNull(sight);
            var site = sites[sight.SiteId];
            var exits=sight.Exits.Concat(sight.Closed??[]).Concat(sight.Removed??[]).ToArray();
            Require(exits.All(site.Neighbors.Contains) && exits.Distinct().Count()==exits.Length &&
                (sight.Removed??[]).All(retiredSites.Contains) &&
                (sight.Costs??[]).All(c=>sight.Exits.Contains(c.To) && c.Ticks is >1 and <=10000) &&
                (sight.Costs??[]).Select(c=>c.To).Distinct().Count()==(sight.Costs?.Length??0),"Invalid remembered map.");
            Require(visited.Add(site.SiteId) && sight.Tick >= 0 && sight.Tick <= tick &&
                sight.Exits.All(site.Neighbors.Contains) && sight.Exits.Distinct().Count() == sight.Exits.Length,
                "Invalid saved sighting.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in sight.Targets)
            {
                ArgumentNullException.ThrowIfNull(t);
                Require(seen.Add(t.TargetId) && site.Targets.Contains(t.TargetId) &&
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
