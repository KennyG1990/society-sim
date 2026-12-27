namespace SocietySim.Hosting;

internal sealed partial class Social
{
    private readonly Dictionary<string,long> lastLesson = new(StringComparer.Ordinal);
    internal bool Attending(string actor,long at) => lastLesson.GetValueOrDefault(actor,-1)>=at;

    // Preflight without mutating the inbox. A failed payment must not teach anything.
    internal SocialReport PrepareInstruction(SocialEvent e)
    {
        string teacher=e.ActorId, pupil=e.Other!, origin=e.Reference!;
        if (e.Tick<Tick) Check(false, $"tick {e.Tick} is before the latest one, {Tick}.");
        Check(!HasEventOrAnnouncement(e.EventId, e.Tick), "there already is an event or an announcement with this ID.");
        Check(teacher!=pupil, "nobody can teach themselves.");
        Check(Member(e.Subject!,teacher) && Member(e.Subject!,pupil), "both have to be in the group.");
        Check(!Attending(teacher,e.Tick) && !Attending(pupil,e.Tick), "one of them is in another lesson at this tick.");
        Check(!inbox.TryGetValue(pupil,out var seen) || !seen.ContainsKey(origin), "the pupil already knows that.");
        var source=Active(teacher,e.Tick).FirstOrDefault(r=>r.Origin==origin);
        if (source==null || source.Private || source.Hops>=4)
            throw new ArgumentException("The instructor needs current, transferable evidence.");
        Check(source.EntryId==null || source.Observer!=pupil, "the pupil told that in the first place.");
        if (source.Retracts == null && source.Occurrence != null && HasActiveOccurrence(pupil, source.Occurrence, e.Tick))
            throw new ArgumentException("The pupil already has an active report for this occurrence.");
        return source with { Parent=source.Receipt, Receipt=e.EventId, Speaker=teacher, Channel="instruction",
            Hops=source.Hops+1, Received=e.Tick, Confidence=Math.Max(1,source.Confidence*9/10), AlreadyObserved=null };
    }

    internal void CommitInstruction(SocialEvent e,SocialReport report)
    {
        Receive(e.Other!,report);
        lastLesson[e.ActorId]=lastLesson[e.Other!]=e.Tick;
        eventIndex[e.EventId] = events.Count;
        events.Add(e.EventId,e);
        Tick=e.Tick;
        PruneAnnouncements(Tick);
    }
}

internal sealed partial class Institution
{
    internal static SocialEvent Instruction(CivicAct e) =>
        new(e.EventId,e.Tick,e.Other!,"instruction",e.Reference,e.Group,e.Service,e.ActorId,e.Origin);
}

internal sealed partial class Behavior
{
    internal bool ReplayedTurn(ChoiceRequest request) =>
        actors.TryGetValue(request.ActorId,out var actor) && actor.Last?.Turn==request.Turn;

    internal void CheckAttendance(string actor)
    {
        if (minds.TryGetValue(actor,out var mind))
            Require(mind.BusyAt!=tick && mind.RetiredAt==null && !HasSustainedOccupancy(actor),"Another shift already occupies this tick.");
    }
}

public sealed partial class EngineSession
{
    private void CheckAttendance(CivicAct act)
    {
        ModuleCatalog.CheckId(act.Other!,"teacher");
        ModuleCatalog.CheckId(act.Reference!,"learner");
        foreach (string actor in new[]{act.Other!,act.Reference!})
        {
            if (ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(actor) ||
                commerce?.LastWork(actor)>=act.Tick ||
                SkillsBusyAt(actor, act.Tick) || Commerce.LastWork(image.Commerce, actor)>=act.Tick ||
                image.Commerce?.Events.Any(row=>row.Input.Tick>=act.Tick && (Commerce.Worker(row.Input)==actor ||
                    row.Input.Kind=="handover" && row.Input.Other==actor))==true)
                throw new ArgumentException("Reconcile other scheduled work before attending.");
            behavior?.CheckAttendance(actor);
        }
    }

    // Bind the two histories even if a provider is missing. Institution.Restore checks
    // standing, funds and the teacher's knowledge at this exact historical boundary.
    private static void ValidateInstructions(Image saved)
    {
        var events=saved.Social?.Events??[];
        var entries=saved.Institution?.Entries??[];
        if ((saved.Economy?.Transfers.Count(p=>p.Port=="council")??0)!=
            entries.Count(row=>row.Act.Kind is "contribute" or "serve" or "instruct" or "maintainUtility" ||
                row.Act.Kind == "serveFacility" && row.Act.Amount > 0))
            throw new InvalidDataException("Orphan or missing treasury payment.");
        int matched=0;
        var attendees=new Dictionary<string,long>(StringComparer.Ordinal);
        foreach (var row in entries)
        {
            if (row.Act.Kind!="instruct") continue;
            if ((uint)row.SocialCount>=(uint)events.Length ||
                events[row.SocialCount]!=Institution.Instruction(row.Act))
                throw new InvalidDataException("Inconsistent instruction receipt.");
            attendees[row.Act.Other!]=attendees[row.Act.Reference!]=row.Act.Tick;
            matched++;
        }
        if (matched!=events.Count(e=>e.Kind=="instruction"))
            throw new InvalidDataException("Orphan instruction receipt.");
        if (matched==0) return;
        if (ScheduledActors(saved.Workday?.Setup).Any(attendees.ContainsKey))
            throw new InvalidDataException("Overlapping workday and attendance.");
        if (saved.Commerce is { Events.Length: >0 } market)
        {
            var occupied=new HashSet<(string Actor,long Tick)>();
            foreach (var row in entries.Where(r=>r.Act.Kind=="instruct"))
            {
                occupied.Add((row.Act.Other!,row.Act.Tick));
                occupied.Add((row.Act.Reference!,row.Act.Tick));
            }
            foreach (var exchange in market.Events)
            {
                var t=exchange.Input;
                if (Commerce.Worker(t) is string worker && occupied.Contains((worker,t.Tick)) ||
                    t.Kind=="handover" && occupied.Contains((t.Other!,t.Tick)))
                    throw new InvalidDataException("Overlapping productive work and instruction.");
            }
        }
        if (saved.Behavior is { Autonomy: {} schedule } world)
            foreach (var m in schedule.Minds)
                if (attendees.GetValueOrDefault(m.Profile.ActorId,-1)==world.Tick &&
                    (m.BusyAt!=world.Tick || m.Step!=null))
                    throw new InvalidDataException("Missing instruction time reservation.");
    }
}
