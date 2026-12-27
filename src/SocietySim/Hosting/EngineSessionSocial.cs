namespace SocietySim.Hosting;

public sealed partial class EngineSession
{
    // The latest tick of the other modules that go by what happens between people.
    private long LatestCommitment => new[] { institution?.Tick ?? 0, commerce?.Tick ?? 0, markets?.Tick ?? MarketImageTick(image.Markets),
        coalitions?.Tick ?? CoalitionImageTick(image.Coalitions), AffectTick, SkillsTick, NetworkTick }.Max();
    private bool CanAutoLearnSocialAt(long tick) => tick >= LatestCommitment;
    private void CheckLatestCommitment(long tick)
    {
        if (LatestCommitment is var latest && tick < latest)
            throw new ArgumentException($"Social input predates an existing commitment: tick {tick} is before {latest}, the latest one of another module.");
    }

    public SocialAnnouncementResult AnnounceSocial(SocialAnnouncementRequest request)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        ModuleCatalog.CheckId(request.AnnouncementId, "announcementId");
        ModuleCatalog.CheckId(request.SiteId, "siteId");
        var network = Enabled(social, "social");

        if (request.PresentActors != null)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string actorId in request.PresentActors)
            {
                ModuleCatalog.CheckId(actorId, "presentActors");
                if (!seen.Add(actorId))
                    throw new ArgumentException("Duplicate actor in presentActors.");
                if (identities!.Resolve(new(ActorId: actorId)) == null)
                    throw new ArgumentException("Unknown actor in presentActors.");
            }
        }

        if (network.IsExactAnnouncementReplay(request))
            return new(false, request.AnnouncementId, 0, []);
        if (network.CanBeLearned(request.AnnouncementId, request.Tick))
            throw new ArgumentException("Conflicting site announcement replay.");

        CheckParkedClock(request.Tick);
        CheckLatestCommitment(request.Tick);

        if (behavior != null)
        {
            if (request.Tick != behavior.Now)
                throw new ArgumentException("Use the shared behavior tick.");
            if (behavior.HasAutonomy && !behavior.HasActiveSite(request.SiteId))
                throw new ArgumentException("Unknown or retired announcement site.");
        }

        string[]? recipients = null;
        if (request.PresentActors != null)
        {
            foreach (string actorId in request.PresentActors)
            {
                if (Departed(actorId))
                    throw new ArgumentException("Departed or inactive actor cannot receive site announcement.");
                if (NetworkInTransit(actorId))
                    throw new ArgumentException("In-transit participant cannot receive site announcement.");
                if (behavior == null)
                    CheckPositionProvider(actorId, null);
                else if (behavior.IsEnrolled(actorId) && !behavior.IsPresentAtSite(actorId, request.SiteId))
                    throw new ArgumentException("Enrolled actor is not present at announcement site.");
            }
            recipients = request.PresentActors.Order(StringComparer.Ordinal).ToArray();
        }
        else if (behavior != null)
        {
            recipients = behavior.PresentEnrolledActorsAt(request.SiteId);
        }
        else
        {
            throw new ArgumentException("Explicit presentActors are required when behavior is disabled.");
        }

        var res = network.Announce(request, recipients, identities!, behavior);
        if (!res.Applied) return res;
        return RecordMutation(
            res,
            request.Tick,
            "social",
            request.Retracts != null ? "retractAnnouncement" : "announceSocial",
            eventId: request.AnnouncementId,
            siteId: request.SiteId,
            subjectId: request.Subject ?? request.Retracts,
            referenceId: request.Retracts,
            amount: res.Delivered);
    }

    public LearnAnnouncementsResult LearnAnnouncements(LearnAnnouncementsRequest request)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var network = Enabled(social, "social");
        ModuleCatalog.CheckId(request.ActorId, "actorId");
        ModuleCatalog.CheckId(request.SiteId, "siteId");
        if (identities!.Resolve(new(ActorId: request.ActorId)) == null)
            throw new ArgumentException("Unknown actor.");
        if (Departed(request.ActorId))
            throw new ArgumentException("Actor has retired, migrated, or died.");
        if (NetworkInTransit(request.ActorId))
            throw new ArgumentException("In-transit participant cannot learn local site announcements.");
        CheckParkedClock(request.Tick);
        CheckLatestCommitment(request.Tick);

        if (behavior != null)
        {
            if (request.Tick != behavior.Now)
                throw new ArgumentException("Use the shared behavior tick.");
            if (behavior.HasAutonomy && !behavior.HasActiveSite(request.SiteId))
                throw new ArgumentException("Unknown or retired announcement site.");
            if (behavior.IsEnrolled(request.ActorId) && !behavior.IsPresentAtSite(request.ActorId, request.SiteId))
                throw new ArgumentException("Enrolled actor is not present at announcement site.");
        }
        else
        {
            CheckPositionProvider(request.ActorId, null);
        }

        var res = network.LearnAnnouncements(request.ActorId, request.SiteId, request.Tick, identities!, behavior);
        if (res.Delivered > 0)
        {
            RecordApplied(true, request.Tick, "social", "learnAnnouncements",
                actorId: request.ActorId, siteId: request.SiteId, amount: res.Delivered);
        }
        return res;
    }

    private void LearnAnnouncementsOnArrival(string actorId, string siteId, long atTick, string reason)
    {
        if (reason is not ("arrived" or "journeyStopped" or "sustainedReleased") || social == null || identities == null)
            return;
        if (!social.HasLearnableAnnouncements(siteId, atTick))
            return;
        if (Departed(actorId) || !social.Present(actorId) || NetworkInTransit(actorId))
            return;
        if (atTick < social.Tick || !CanAutoLearnSocialAt(atTick))
            return;
        var res = social.LearnAnnouncements(actorId, siteId, atTick, identities, behavior, autoArrival: true);
        if (res.Delivered > 0)
        {
            EmitDelta(atTick, "social", "learnAnnouncements",
                actorId: actorId, siteId: siteId, amount: res.Delivered);
        }
    }
}
