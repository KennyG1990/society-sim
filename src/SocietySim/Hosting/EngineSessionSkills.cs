namespace SocietySim.Hosting;

public sealed partial class EngineSession
{
    public bool SetSkillRustPolicy(SkillRustPolicyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        bool applied = book.SetSkillRustPolicy(
            request,
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "setSkillRustPolicy", eventId: request.EventId,
            subjectId: request.SkillDomain);
    }

    public bool SetSkillTalent(SkillTalentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        bool applied = book.SetSkillTalent(
            request,
            identities!.Known,
            ActiveDepSeq,
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "setSkillTalent", eventId: request.EventId,
            actorId: request.ActorId, subjectId: request.SkillDomain, amount: request.TalentBps);
    }

    public bool SetStartingSkill(StartingSkillRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckForkMutation(request.Tick);
        var book = Enabled(skills, "skills");
        if (!book.HasEvent(request.EventId))
        {
            CheckSharedClock(request.Tick);
            if (request.Tick < NetworkTick)
                throw new ArgumentException("Action predates an existing settlement network action.");
        }
        bool applied = book.SetStartingSkill(
            request,
            identities!.Known,
            ActiveDepSeq,
            SocialTick,
            LifecycleTick,
            SocialEventCount,
            LifecycleEventCount);
        return RecordApplied(applied, request.Tick, "skills", "setStartingSkill", eventId: request.EventId,
            actorId: request.ActorId, subjectId: request.SkillDomain, amount: request.Level);
    }
}
