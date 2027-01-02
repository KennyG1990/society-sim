namespace SocietySim.Hosting;

public sealed record SocialEvent(string EventId, long Tick, string ActorId, string Kind, string? Other = null,
    string? Subject = null, string? Predicate = null, string? Value = null, string? Reference = null,
    long? Until = null, bool Private = false, int Confidence = 80)
{
    public MandateRule? Mandate { get; init; }
    public Disposition? Personality { get; init; }
    public long? OriginTick { get; init; }
    public string? Channel { get; init; }
    public string? Retracts { get; init; }
    public string? Observer { get; init; }
    public bool? FalseClaim { get; init; }
    public string? Text { get; init; }
    public bool? AlreadyObserved { get; init; }
    public string? Occurrence { get; init; }
    public string? AnnouncementSite { get; init; }
    /// <summary>How somebody told a chronicle entry. Only the engine sets it.</summary>
    public ToldEntry? Entry { get; init; }
    /// <summary>How a bond starts out: trust from 0 to 100, affinity from -100 to 100.</summary>
    public int? Trust { get; init; }
    public int? Affinity { get; init; }
    /// <summary>What they told had been taken back by then, and nobody had heard that yet. Only the engine sets it.</summary>
    public bool? TakenBack { get; init; }
}
/// <param name="Via">The report they passed on, if they had one about it. Otherwise they told it themselves: <paramref name="Kind"/> and <paramref name="Text"/> are from the entry.</param>
public sealed record ToldEntry(string? Via = null, string? Kind = null, string? Text = null);

public sealed record MandateRule(int Numerator,int Denominator,int MinSupport=1)
{
    internal bool Valid => Denominator is >=3 and <=10000 && Numerator>Denominator/2 &&
        Numerator<Denominator && MinSupport is >=1 and <=100000;

    internal static int Required(int members,MandateRule? rule) => rule==null ? members/2+1 :
        Math.Max(rule.MinSupport,(int)(((long)members*rule.Numerator+rule.Denominator-1)/rule.Denominator));

    internal static string? Winner(IEnumerable<string?> ballots,int count,MandateRule? rule)
    {
        int needed=Required(count,rule);
        return ballots.Where(v=>v!=null).GroupBy(v=>v).FirstOrDefault(g=>g.Count()>=needed)?.Key;
    }
}
public sealed record SocialQuery(string ActorId, string? Subject = null, string? Predicate = null)
{
    /// <summary>Also say which events count most for what they think of each other.</summary>
    public bool? Reasons { get; init; }
}
public sealed record SocialTellableQuery(string SpeakerId, string ListenerId, long? AsOfTick = null,
    string? Subject = null, string? Predicate = null, int Limit = 32);
public sealed record SocialTellableView(long Tick, string SpeakerId, string ListenerId,
    SocialReport[] Reports, int TotalEligible);
public sealed record SocialReport(string Origin, string Observer, string Subject, string Predicate, string Value,
    long Observed, long Received, string Channel, string Receipt, string? Parent, string? Speaker, int Hops,
    int Confidence, bool Private, long Until, string? Retracts)
{
    public string? Text { get; init; }
    public bool? AlreadyObserved { get; init; }
    public string? Occurrence { get; init; }
    public string? AnnouncementSite { get; init; }
    /// <summary>The chronicle entry that somebody told.</summary>
    public string? EntryId { get; init; }
}
public sealed record Rivalry(string EventId,string Group,string Observation);
public sealed record Relationship(string Other, int Trust, int Affinity, int Promises, int Broken)
{
    public Rivalry? Rivalry { get; init; }
    public int? CaughtLies { get; init; }
    public SharedTime? Together { get; init; }
    public RelationReason[]? Reasons { get; init; }
    // Up to which tick what fades has been taken off, and the ticks that weren't enough for a point.
    internal long At { get; init; }
    internal long AffinityRest { get; init; }
    internal long TrustRest { get; init; }
    internal RelationReason[]? Top { get; init; }
}
public sealed record Belief(string Subject, string Predicate, string Value, int Confidence, int Sources);
public sealed record Circle(string Name, string? Parent, string? Leader, string[] Members)
{
    public MandateRule? Mandate { get; init; }
    public int RequiredSupport => MandateRule.Required(Members.Length,Mandate);
}
public sealed record SocialView(long Tick, SocialReport[] Reports, Belief[] Beliefs, Relationship[] Relationships, Circle[] Groups)
{
    public Disposition? Personality { get; init; }
    public DeceptionRecord[]? Deceptions { get; init; }
}
internal sealed record SocialImage(SocialEvent[] Events)
{
    public SocialAnnouncementRecord[]? Announcements { get; init; }
    public RelationsImage? Relations { get; init; }
    public StandoffImage? Standoffs { get; init; }
}
internal readonly record struct SocialExchangeInfo(string Speaker, string Listener, string ExchangeKind, string? SubjectId, bool Private);

// Rebuild derived indexes from accepted immutable events. No truth table is mutated by telling.
internal sealed partial class Social
{
    private readonly Dictionary<string, SocialEvent> events = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, SocialReport>> inbox = new(StringComparer.Ordinal);
    private readonly Dictionary<(string ActorId, string Occurrence), List<SocialReport>> occurrenceReports = new();
    private readonly Dictionary<(string ActorId, string Origin), List<SocialReport>> withdrawalsByTarget = new();
    private readonly Dictionary<string, LiveNews> live = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TellableNews> tellable = new(StringComparer.Ordinal);
    private readonly HashSet<(string Recipient,string Origin)> retracted = [];
    private readonly Dictionary<string, Dictionary<string, Relationship>> edges = new(StringComparer.Ordinal);
    private readonly HashSet<string> resolved = new(StringComparer.Ordinal);
    private readonly HashSet<string> departed = new(StringComparer.Ordinal);
    private readonly HashSet<string> talking = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> parents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> eventIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Tick, int EventIndex)> withdrawnAt = new(StringComparer.Ordinal);
    private readonly HashSet<string> managed = new(StringComparer.Ordinal);
    internal Func<string, string, (int TrustPenalty, int AffinityPenalty, bool Ostracized)>? NormImpact { get; set; }
    internal Func<string, IEnumerable<string>>? NormTargets { get; set; }
    /// <summary>Somebody has an opinion of a person they had none of before.</summary>
    internal Action<string, string>? GotToKnow { get; set; }
    private readonly Dictionary<string,MandateRule> constitutions=new(StringComparer.Ordinal);
    private readonly Dictionary<(string Group,string Voter),long> terms=[];
    internal MandateRule? Procedure(string group)=>constitutions.GetValueOrDefault(group);
    private readonly Dictionary<(string Group,string Actor),string> admissions = [];
    internal string? Admission(string group,string actor) => admissions.GetValueOrDefault((group,actor));
    internal bool Managed(string group) => managed.Contains(group);
    internal bool GroupExists(string group) => members.ContainsKey(group);
    internal bool HasEvent(string id) => events.ContainsKey(id);
    internal int EvidenceVersion => events.Count;
    internal bool IsDeception(string id) =>
        deceptionsByEvent.ContainsKey(id) ||
        (!events.ContainsKey(id) && !announcementMeta.ContainsKey(id) && deceptionsByOrigin.ContainsKey(id));
    internal bool IsHearsay(string id) => events.TryGetValue(id, out var e) && e.Kind is "tell" or "reading" or "lie" or "courier" or "announceDelivery";
    internal bool IsFirsthandObservation(string id) => events.TryGetValue(id, out var e) && e.Kind == "see" && !deceptionsByEvent.ContainsKey(id) && !resolved.Contains(id);

    private bool IsWithdrawnAt(string actorId, string originId, long at, Func<string, bool>? available = null)
    {
        if (!withdrawalsByTarget.TryGetValue((actorId, originId), out var list))
            return false;
        for (int i = 0; i < list.Count; i++)
        {
            var w = list[i];
            if (w.Received <= at && (available == null || available(w.Receipt)))
                return true;
        }
        return false;
    }

    // Whether somebody knows a report, for many questions about the same person. What takes long to gather is gathered once, and only when it's needed.
    internal Func<string, long, string?> EvidenceFor(string actor)
    {
        var box = inbox.GetValueOrDefault(actor);
        Dictionary<string, SocialReport>? receipts = null;
        Dictionary<string, long>? exposed = null;
        SocialReport? ReportByOrigin(string id) => box?.GetValueOrDefault(id);
        SocialReport? ReportByReceipt(string id)
        {
            if (box == null || !events.ContainsKey(id)) return null;
            if (receipts == null)
            {
                receipts = new(StringComparer.Ordinal);
                foreach (var r in box.Values) receipts.TryAdd(r.Receipt, r);
            }
            return receipts.GetValueOrDefault(id);
        }
        bool Exposed(string lie, long at)
        {
            if (exposed == null)
            {
                exposed = new(StringComparer.Ordinal);
                foreach (var e in events.Values)
                    if (e.Kind == "expose" && e.ActorId == actor && exposedByEvent.TryGetValue(e.EventId, out var lieEventId))
                        exposed.TryAdd(lieEventId, e.Tick);
            }
            return exposed.TryGetValue(lie, out long seen) && seen <= at;
        }
        return (id, at) => EvidenceBasis(actor, id, at, ReportByOrigin, ReportByReceipt, Exposed);
    }

    internal bool Holds(string actor, string origin) => inbox.TryGetValue(actor, out var box) && box.ContainsKey(origin);

    // Which chronicle entries somebody has been told, since when, and by which report. What they know of it lasts as long as that report does.
    private readonly Dictionary<(string Who, string Entry), List<(long At, string Origin)>> heard = [];
    private void Hear(string who, string entry, long at, string origin)
    {
        if (!heard.TryGetValue((who, entry), out var told)) heard.Add((who, entry), told = []);
        told.Add((at, origin));
    }

    internal Func<string, long, bool> HeardOf(string actor)
    {
        var evidence = EvidenceFor(actor);
        return (entry, at) => heard.TryGetValue((actor, entry), out var told) && told.Any(h => h.At <= at && evidence(h.Origin, at) != null);
    }

    // The report that a `tell` brings, also if it names a chronicle entry.
    private static string? ReportToldBy(SocialEvent e) => e.Entry == null ? e.Reference : e.Entry.Via ?? e.EventId;

    // The entry that a report tells about in somebody's own words.
    private string? EntryToldBy(string origin) => events.TryGetValue(origin, out var e) && e.Entry is { Via: null } ? e.Reference : null;

    /// <summary>Whether a report is what this person said themselves about a chronicle entry. Nobody gets that back.</summary>
    private static bool IsTheirOwnStory(SocialReport r, string who) => r.EntryId != null && r.Observer == who;
    internal bool TellsAnEntry(string? origin) => origin != null && EntryToldBy(origin) != null;

    // The report that somebody passes on when they tell an entry, or null if they tell it in their own words because they were there.
    // First what the entry rests on, then what they've been told about it. They take one that they can pass on and that helps the listener, or else one that they
    // could pass on, and nothing happens. Whoever was there but has something about it that can't be passed on at all, such as a secret, doesn't tell it in their own
    // words either. The refusal says why. Nobody hears of an entry through a lie.
    internal string? ReportToTell(string actor, string listener, string[] evidence, string entry, long at, bool wasThere)
    {
        var box = inbox.GetValueOrDefault(actor);
        if (box == null) return null;
        var theirs = EvidenceFor(listener);
        bool Passes(SocialReport r) => !r.Private && r.Hops < 4 && r.Until > at && !Withdrawn(actor, r.Origin);
        bool Helps(SocialReport r) => Passes(r) && !IsTheirOwnStory(r, listener) && (Holds(listener, r.Origin)
            ? inbox[listener][r.Origin] is { } existing && DeceptionOf(existing) == null && theirs(r.Origin, at) != null
            : !retracted.Contains((listener, r.Origin)) && (r.Occurrence == null || !HasActiveOccurrence(listener, r.Occurrence, at)));
        var about = box.Values.Where(r => r.Retracts == null && DeceptionOf(r) == null &&
            (evidence.Contains(r.Origin) || evidence.Contains(r.Receipt) || r.Origin == entry || r.Receipt == entry)).ToArray();
        if (about.FirstOrDefault(Helps) is { } known) return known.Origin;
        if (wasThere && about.All(Passes)) return null;
        var told = heard.GetValueOrDefault((actor, entry))?.Where(h => h.At <= at)
            .Select(h => box.GetValueOrDefault(h.Origin)).OfType<SocialReport>()
            .Where(r => r.Retracts == null && DeceptionOf(r) == null).ToArray() ?? [];
        return (told.FirstOrDefault(Helps) ?? (wasThere ? about.First(r => !Passes(r)) : about.Concat(told).FirstOrDefault(Passes) ?? about.Concat(told).FirstOrDefault()))?.Origin;
    }

    private bool MatchesDeceptionIdentity(SocialReport r, DeceptionRecord originLie, string evidenceId, long asOfTick) =>
        r.Receipt == evidenceId || originLie.EventId == evidenceId ||
        (!(events.TryGetValue(evidenceId, out var ev) && ev.Tick <= asOfTick) &&
         !(announcementMeta.TryGetValue(evidenceId, out var am) && am.Tick <= asOfTick));

    private string? EvidenceBasis(
        string actor,
        string evidenceId,
        long asOfTick,
        Func<string, SocialReport?> byOrigin,
        Func<string, SocialReport?> byReceipt,
        Func<string, long, bool> exposed)
    {
        if (deceptionsByEvent.TryGetValue(evidenceId, out var directLie) && directLie.Tick <= asOfTick)
            return directLie.Speaker == actor || exposed(evidenceId, asOfTick) ? "witnessed" : null;
        if (events.TryGetValue(evidenceId, out var ev) && ev.Tick <= asOfTick)
        {
            if (ev.Kind is "see" or "contest" && ev.ActorId == actor &&
                !IsWithdrawnAt(actor, evidenceId, asOfTick) &&
                (ev.Until == null || ev.Until == long.MaxValue || asOfTick < ev.Until))
                return "witnessed";
            if (ev.Kind == "expose" && ev.ActorId == actor) return "witnessed";
        }
        string? BasisOf(SocialReport r)
        {
            if (r.Retracts != null) return null;
            if (DeceptionOf(r) is { } originLie)
                return MatchesDeceptionIdentity(r, originLie, evidenceId, asOfTick) &&
                    (originLie.Speaker == actor && originLie.Tick <= asOfTick || exposed(originLie.EventId, asOfTick))
                    ? "witnessed" : null;
            if (r.Until < long.MaxValue && asOfTick >= r.Until || IsWithdrawnAt(actor, r.Origin, asOfTick)) return null;
            return r.Hops == 0 ? "witnessed" : "hearsay";
        }
        var receiptRep = byReceipt(evidenceId);
        if (receiptRep != null && receiptRep.Received <= asOfTick)
            return BasisOf(receiptRep);
        var originRep = byOrigin(evidenceId);
        if (originRep != null && originRep.Received <= asOfTick)
            return BasisOf(originRep);
        return !(events.TryGetValue(evidenceId, out var cev) && cev.Tick <= asOfTick) &&
            !(announcementMeta.TryGetValue(evidenceId, out var cam) && cam.Tick <= asOfTick) &&
            MadeUp(evidenceId, d => d.Speaker == actor && d.Tick <= asOfTick) != null ? "witnessed" : null;
    }

    internal (string? Basis, string? CanonicalId) NormEvidenceBasis(
        string observer,
        string offender,
        string evidenceId,
        long asOfTick,
        int? socialEventCount = null)
    {
        bool Available(string id) =>
            socialEventCount == null || (eventIndex.TryGetValue(id, out int idx) && idx < socialEventCount.Value);
        bool IsOriginWithdrawn(string origin) =>
            withdrawnAt.TryGetValue(origin, out var wd) &&
            (socialEventCount == null ? asOfTick >= wd.Tick : wd.EventIndex < socialEventCount.Value);

        if (events.TryGetValue(evidenceId, out var ev) && ev.Tick <= asOfTick && Available(ev.EventId) &&
            ev.Kind == "expose" && ev.ActorId == observer && ev.Other == offender && ev.Reference != null)
            return ("witnessed", ev.Reference);
        if (inbox.TryGetValue(observer, out var box))
        {
            foreach (var r in box.Values)
            {
                if ((r.Origin != evidenceId && r.Receipt != evidenceId) || r.Retracts != null ||
                    r.Received > asOfTick || !Available(r.Receipt))
                    continue;
                if (DeceptionOf(r) is { } originLie)
                {
                    if (originLie.Speaker == offender &&
                        events.Values.Any(ex => ex.Kind == "expose" && ex.ActorId == observer &&
                            exposedByEvent.GetValueOrDefault(ex.EventId) == originLie.EventId && ex.Tick <= asOfTick &&
                            Available(ex.EventId) && ex.Other == offender))
                        return ("witnessed", r.Origin);
                    continue;
                }
                if ((r.Until < long.MaxValue && asOfTick >= r.Until) ||
                    IsOriginWithdrawn(r.Origin) ||
                    IsWithdrawnAt(observer, r.Origin, asOfTick, Available))
                    continue;
                bool targetMatches = contests.ContainsKey(r.Origin) ? r.Value == offender : r.Subject == offender;
                if (!targetMatches) continue;
                return (r.Hops == 0 ? "witnessed" : "hearsay", r.Origin);
            }
        }
        return (null, null);
    }

    internal int BaseTrust(string who, string other, long at) => Faded(Edge(who, other), at).Trust;
    internal bool HasRivalry(string who, string other) => Edge(who, other).Rivalry != null;

    internal bool HasVisibleReport(string listener, string evidenceId, long asOfTick)
    {
        if (events.TryGetValue(evidenceId, out var ev) && ev.Tick <= asOfTick &&
            ev.Kind is "help" or "kept" or "broken" or "deception" or "expose" &&
            (ev.ActorId == listener || ev.Other == listener))
            return true;
        SocialEvent? rel = events.TryGetValue(evidenceId, out var maybeRel) && maybeRel.Tick <= asOfTick &&
            maybeRel.Kind is "tell" or "reading" or "announceDelivery"
            ? maybeRel
            : null;
        string? originRef = rel != null ? ReportToldBy(rel) : null;
        DeceptionRecord? relLie = originRef != null && rel is { Kind: "tell", Entry: not { Via: null } } &&
            inbox.TryGetValue(rel.ActorId, out var relBox) && relBox.TryGetValue(originRef, out var relRep)
            ? DeceptionOf(relRep)
            : null;
        if (inbox.TryGetValue(listener, out var box))
        {
            foreach (var r in box.Values)
            {
                bool directMatch = r.Origin == evidenceId || r.Receipt == evidenceId;
                bool originMatch = !directMatch && originRef != null && r.Origin == originRef;
                if ((!directMatch && !originMatch) || r.Retracts != null || r.Received > asOfTick)
                    continue;
                if (DeceptionOf(r) is { } originLie)
                {
                    if ((directMatch ? MatchesDeceptionIdentity(r, originLie, evidenceId, asOfTick) : relLie?.EventId == originLie.EventId) &&
                        events.Values.Any(ex => ex.Kind == "expose" && ex.ActorId == listener &&
                            exposedByEvent.GetValueOrDefault(ex.EventId) == originLie.EventId && ex.Tick <= asOfTick))
                        return true;
                    continue;
                }
                if (originMatch && relLie != null)
                    continue;
                if ((r.Until < long.MaxValue && asOfTick >= r.Until) ||
                    IsWithdrawnAt(listener, r.Origin, asOfTick) ||
                    (withdrawnAt.TryGetValue(r.Origin, out var wd) && asOfTick >= wd.Tick))
                    continue;
                return true;
            }
        }
        return false;
    }

    internal (string? Basis, string? CanonicalId) AffectEvidenceBasis(
        string actorId,
        string kind,
        string evidenceId,
        string? otherActorId,
        long asOfTick)
    {
        if (events.TryGetValue(evidenceId, out var ev) && ev.Tick <= asOfTick)
        {
            if (kind == "betrayal")
            {
                if (ev.Kind == "expose" && ev.ActorId == actorId &&
                    (otherActorId == null || ev.Other == otherActorId) && ev.Reference != null)
                    return ("witnessed", ev.Reference);
                if (ev.Kind is "broken" or "deception" && ev.Other == actorId &&
                    (otherActorId == null || ev.ActorId == otherActorId))
                    return ("witnessed", ev.EventId);
            }
            else if (kind is "rescue" or "recognition" && ev.Kind is "help" or "kept" &&
                     (ev.Other == actorId || ev.ActorId == actorId) &&
                     (otherActorId == null || ev.ActorId == otherActorId || ev.Other == otherActorId))
            {
                return ("witnessed", ev.EventId);
            }
        }
        if (inbox.TryGetValue(actorId, out var box))
        {
            foreach (var r in box.Values)
            {
                if ((r.Origin != evidenceId && r.Receipt != evidenceId) || r.Retracts != null || r.Received > asOfTick)
                    continue;
                if (DeceptionOf(r) is { } originLie)
                {
                    if (kind == "betrayal" && (otherActorId == null || originLie.Speaker == otherActorId) &&
                        events.Values.Any(ex => ex.Kind == "expose" && ex.ActorId == actorId &&
                            exposedByEvent.GetValueOrDefault(ex.EventId) == originLie.EventId && ex.Tick <= asOfTick))
                        return ("witnessed", r.Origin);
                    continue;
                }
                if ((r.Until < long.MaxValue && asOfTick >= r.Until) ||
                    IsWithdrawnAt(actorId, r.Origin, asOfTick) ||
                    (withdrawnAt.TryGetValue(r.Origin, out var wd) && asOfTick >= wd.Tick))
                    continue;
                if (otherActorId != null)
                {
                    bool match = contests.ContainsKey(r.Origin)
                        ? r.Value == otherActorId
                        : r.Subject == otherActorId || (r.AnnouncementSite == null && r.Observer == otherActorId);
                    if (!match) continue;
                }
                return (r.Hops == 0 ? "witnessed" : "hearsay", r.Origin);
            }
        }
        return (null, null);
    }
    internal bool Outstanding(string actor) => events.Values.Any(e=>e.Kind=="promise" &&
        (e.ActorId==actor || e.Other==actor) && !resolved.Contains(e.EventId));
    internal string[] Members(string group) => members[group].Keys.Order(StringComparer.Ordinal).ToArray();
    internal string? Vote(string group,string voter) => members[group][voter];
    private readonly Dictionary<string, Dictionary<string, string?>> members = new(StringComparer.Ordinal);
    private readonly HashSet<(string, string)> corrected = [];
    private readonly Dictionary<(string Actor,string Subject,string Predicate,bool Contest),SocialReport> firsthand = [];
    private readonly Dictionary<string,(string? Actor,string? Other)> contests=new(StringComparer.Ordinal);
    private readonly HashSet<string> usedContests=new(StringComparer.Ordinal);
    // Somebody's latest contest with each of the others.
    private readonly Dictionary<(string Actor,string Group,string Other),SocialReport> matches = [];
    // Who has taken a rival from a contest that was recorded with its winners. Those contests are kept in a book of their own.
    private readonly Dictionary<(string Contest,string Actor),(SocialEvent Choice,long Together)> recordedRivals = [];
    internal ContestBook? Recorded { get; set; }
    public long Tick { get; private set; }
    internal int Count => events.Count;
    internal IEnumerable<SocialEvent> CourierEvents => events.Values.Where(e => e.Kind == "courier");
    internal bool TryGetShareableReport(string actorId, string originId, long atTick, out SocialReport report)
    {
        if (inbox.TryGetValue(actorId, out var box) && box.TryGetValue(originId, out var found) &&
            !found.Private && found.Retracts == null && found.Received <= atTick && atTick < found.Until &&
            !IsWithdrawnAt(actorId, found.Origin, atTick) && DeceptionOf(found) == null &&
            !(withdrawnAt.TryGetValue(found.Origin, out var wd) && wd.Tick <= atTick))
        {
            report = found;
            return true;
        }
        report = null!;
        return false;
    }
    internal bool Withdrawn(string who,string origin) => retracted.Contains((who,origin));
    // What a host can get wrong is said in one sentence (#583). What only an edited save can get wrong isn't.
    private static void Check(bool value, string? why = null)
    {
        if (!value) throw new ArgumentException(why == null ? "Invalid social event, provenance, time or audience." : "Invalid social event: " + why);
    }

    private IEnumerable<SocialReport> Mail(string who) =>
        inbox.TryGetValue(who, out var rows) ? rows.Values : [];
    private IEnumerable<SocialReport> Active(string who, long at, string? subject = null)
    {
        if (subject != null)
        {
            if (!live.TryGetValue(who, out var news)) return [];
            if (news.TryRead(subject, at, out var rows))
                return rows.Where(r => r.Hops == 0 || !firsthand.TryGetValue((who,r.Subject,r.Predicate,contests.ContainsKey(r.Origin)),out var own) ||
                    r.Observed > own.Observed);
        }
        // A withdrawal may name another subject than what it takes back.
        var withdrawn = Mail(who).Where(r => r.Received <= at && r.Retracts != null).Select(r => r.Retracts).ToHashSet();
        var current = Mail(who).Where(r => r.Received <= at && (subject == null || r.Subject == subject));
        var direct = current.Where(r => r.Hops == 0 && r.Retracts == null)
            .GroupBy(r => (r.Subject,r.Predicate,contests.ContainsKey(r.Origin))).ToDictionary(g=>g.Key,g=>g.Max(r=>r.Observed));
        return current.Where(r => r.Retracts == null && !withdrawn.Contains(r.Origin) && at < r.Until &&
            (r.Hops == 0 || r.Observed > direct.GetValueOrDefault((r.Subject,r.Predicate,contests.ContainsKey(r.Origin)),-1)));
    }
    // As it was after the latest event between them.
    private Relationship Edge(string who, string other) =>
        edges.TryGetValue(who, out var map) && map.TryGetValue(other, out var edge) ? edge : new(other, 50, 0, 0, 0);
    private void Change(string who, string other, int trust, int affinity, SocialEvent e, int obligations = 0, int broken = 0)
    {
        var old = Faded(Edge(who, other), e.Tick);
        bool stranger = GotToKnow != null && !Acquainted(who, other);
        if (!edges.TryGetValue(who, out var map)) edges[who] = map = new(StringComparer.Ordinal);
        map[other] = old with
        {
            Trust = Math.Clamp(old.Trust + trust, 0, 100), Affinity = Math.Clamp(old.Affinity + affinity, -100, 100),
            Promises = old.Promises + obligations, Broken = old.Broken + broken, At = e.Tick, Top = WithReason(old, e, trust, affinity)
        };
        liked.Remove(who);
        Felt(who, other, affinity, e.Tick);
        if (stranger) GotToKnow!(who, other);
    }

    private Relationship EffectiveEdge(string who, string other, long at)
    {
        var r = Faded(Edge(who, other), at);
        if (FeelingFor(who, other) is { } feeling) r = r with { Affinity = Faded(feeling, at).Affinity };
        if (NormImpact == null) return r;
        var (tp, ap, _) = NormImpact(who, other);
        if (tp == 0 && ap == 0) return r;
        return r with { Trust = Math.Clamp(r.Trust - tp, 0, 100), Affinity = Math.Clamp(r.Affinity - ap, -100, 100) };
    }

    // What fades does so with time, and the latest event can be long ago. So whoever asks says when.
    public int Preference(string who, string other, long at)
    {
        var r = EffectiveEdge(who, other, at);
        int ostracized = NormImpact?.Invoke(who, other).Ostracized == true ? 25 : 0;
        return r.Trust + r.Affinity / 4 - Math.Min(r.Promises, 5) - (r.Rivalry==null ? 0 : 12) - ostracized;
    }
    private Belief[] Beliefs(string who, long at, bool effective = true, string? subject = null) => Active(who, at, subject)
        .Where(r=>!contests.ContainsKey(r.Origin))
        .GroupBy(r => (r.Subject, r.Predicate))
        .Select(g =>
        {
            // One vote per original observer. Newer firsthand evidence supersedes earlier reports.
            var latest = g.GroupBy(r => (r.AnnouncementSite != null, r.Observer))
                .Select(x => x.OrderBy(r => r.Observed).ThenBy(r => eventIndex.GetValueOrDefault(r.Receipt)).Last()).ToArray();
            var own = latest.FirstOrDefault(r => r.Hops == 0 && r.AnnouncementSite == null && r.Observer == who);
            if (own != null && own.Observed >= latest.Max(r => r.Observed))
                return new Belief(g.Key.Subject, g.Key.Predicate, own.Value, own.Confidence, 1);
            return latest.GroupBy(r => r.Value).Select(v => new Belief(g.Key.Subject, g.Key.Predicate, v.Key,
                Math.Min(100, v.Sum(r => r.Confidence * (r.Speaker == null ? 100 : (effective ? EffectiveEdge(who, r.Speaker, at) : Faded(Edge(who, r.Speaker), at)).Trust) / 100)), v.Count()))
                .OrderByDescending(b => b.Confidence).ThenBy(b => b.Value, StringComparer.Ordinal).First();
        }).ToArray();

    internal int Recruit(string owner,string worker,long tick)
    {
        var report=Beliefs(owner,tick,subject:worker).FirstOrDefault(b=>b.Predicate=="work");
        int weight=(report?.Confidence??0)/5;
        return Preference(owner,worker,tick)+(report?.Value switch { "recommend"=>weight,"avoid"=>-weight,_=>0 });
    }

    internal SocialReport? TaughtMethod(string worker,string study,Finding result,long tick) =>
        Active(worker,tick,study).FirstOrDefault(r=>r.Predicate=="method" && r.Value=="waste" &&
            r.Channel=="instruction" && r.Received<tick &&
            (r.Observer==result.Author || r.Observer==result.Replicator));

    public bool Avoid(string who, string site, long at) =>
        Beliefs(who, at, subject: site).Any(b => b.Predicate == "availability" && b.Value == "empty" && b.Confidence >= 30);

    internal (int Trust, int Affinity, bool Rivalry, bool Ostracized, int CaughtLies) RelationshipSignals(string who, string other, long at)
    {
        var rel = EffectiveEdge(who, other, at);
        bool ostracized = NormImpact?.Invoke(who, other).Ostracized == true;
        return (rel.Trust, rel.Affinity, rel.Rivalry != null, ostracized, rel.CaughtLies ?? 0);
    }

    // Whom somebody likes at this moment, kept until something changes that. In a crowd it's asked again and again. What a coalition's norms do to it can change anywhere, so then it isn't kept.
    private readonly Dictionary<string, (long At, HashSet<string> Whom)> liked = new(StringComparer.Ordinal);
    internal IReadOnlySet<string> LikedBy(string who, long at)
    {
        if (NormImpact == null && liked.TryGetValue(who, out var kept) && kept.At == at) return kept.Whom;
        var whom = KnownPeers(who).Where(other => EffectiveEdge(who, other, at).Affinity > 0).ToHashSet(StringComparer.Ordinal);
        liked[who] = (at, whom);
        return whom;
    }

    internal bool Acquainted(string who, string other) =>
        edges.TryGetValue(who, out var map) && map.ContainsKey(other) || SharedBy(who, other) != null || NormTargets?.Invoke(who).Contains(other) == true;

    internal IEnumerable<string> KnownPeers(string who)
    {
        IEnumerable<string> peers = edges.TryGetValue(who, out var map) ? map.Keys : [];
        if (shared.TryGetValue(who, out var met)) peers = peers.Concat(met.Keys);
        if (NormTargets != null) peers = peers.Concat(NormTargets(who));
        return peers.Distinct(StringComparer.Ordinal);
    }

    internal bool HasEmbargoBelief(string who, string site, long at) =>
        Beliefs(who, at, subject: site).Any(b => b.Predicate == "access" &&
            b.Value is "embargo" or "closed" or "avoid" && b.Confidence >= 30);

    private void Receive(string who, SocialReport row)
    {
        if (!inbox.TryGetValue(who, out var store)) inbox.Add(who, store = new(StringComparer.Ordinal));
        store.Add(row.Origin, row);
        if (row.EntryId != null) Hear(who, row.EntryId, row.Received, row.Origin);
        if (row.Retracts == null && row.Occurrence != null)
        {
            if (!occurrenceReports.TryGetValue((who, row.Occurrence), out var occList))
                occurrenceReports[(who, row.Occurrence)] = occList = [];
            occList.Add(row);
        }
        else if (row.Retracts != null)
        {
            if (!withdrawalsByTarget.TryGetValue((who, row.Retracts), out var wList))
                withdrawalsByTarget[(who, row.Retracts)] = wList = [];
            wList.Add(row);
        }
        if (!live.TryGetValue(who,out var current)) live.Add(who,current=new());
        current.Receive(row,withdrawn:retracted.Contains((who,row.Origin)),
            takesBack:row.Retracts==null ? null : store.GetValueOrDefault(row.Retracts));
        if (!tellable.TryGetValue(who,out var news)) tellable.Add(who,news=new());
        if (row.Retracts != null) news.Withdraw(row.Retracts);
        // A courier can bring the withdrawal before anybody tells the news itself.
        if (!row.Private && row.Hops < 4 && !retracted.Contains((who,row.Origin))) news.Add(row);
        if (row.Hops==0 && row.Retracts==null) firsthand[(who,row.Subject,row.Predicate,contests.ContainsKey(row.Origin))]=row;
        if (row.Retracts != null) retracted.Add((who,row.Retracts));
    }

    internal bool Repeated(SocialEvent e) => events.TryGetValue(e.EventId,out var prior) && prior with { Entry=e.Entry==null ? null : prior.Entry, TakenBack=e.TakenBack==null ? null : prior.TakenBack }==e;
    public bool Apply(SocialEvent e, ActorIdentities ids, Behavior? world, bool restoring = false, bool archive = false, bool courier = false, bool announcementDelivery = false, bool entryKnown = false)
    {
        ArgumentNullException.ThrowIfNull(e);
        ModuleCatalog.CheckId(e.ActorId,"actor");
        ModuleCatalog.CheckId(e.EventId,"event");
        if (events.ContainsKey(e.EventId)) { Check(Repeated(e), "an event with this ID is already there, with other content."); return false; }
        Check(!HasEventOrAnnouncement(e.EventId, e.Tick), "the ID belongs to an announcement.");
        string a = e.ActorId, b = e.Other ?? "", key = e.Subject ?? "";
        Check(e.Mandate==null || (e.Kind is "found" or "assemble") && e.Mandate.Valid, "a mandate only goes with found, and its rules have to be valid.");
        Check(e.Personality == null || e.Kind == "personality", "personality only goes with the kind personality.");
        Check(e.Trust == null && e.Affinity == null || e.Kind == "bond", "trust and affinity only go with the kind bond.");
        Check((e.OriginTick == null && e.Channel == null && e.Retracts == null && e.Observer == null && e.FalseClaim == null) ||
              e.Kind is "courier" or "announceDelivery", "originTick, channel, retracts, observer and falseClaim are only set by the engine.");
        Check(e.FalseClaim == null || e.Kind == "courier");
        Check(e.Entry == null || e.Kind == "tell");
        Check(e.TakenBack == null || restoring && e.TakenBack == true && (e.Kind == "tell" && e.Entry is not { Via: null } || e.Kind == "courier" && e.AnnouncementSite != null));
        Check(e.Text == null || e.Kind is "see" or "lie" or "courier" or "announceDelivery", "text only goes with see and lie.");
        if (e.Text != null) ModuleCatalog.CheckSingleLineText(e.Text, "text", 512);
        Check(e.AlreadyObserved == null || (e.Kind == "see" && e.AlreadyObserved == true), "alreadyObserved only goes with see, and only as true.");
        Check(e.Occurrence == null || e.Kind == "see" || (e.Kind == "announceDelivery" && e.Retracts == null) ||
              (e.Kind == "courier" && e.Retracts == null && e.FalseClaim == null), "occurrence only goes with see.");
        if (e.Occurrence != null) ModuleCatalog.CheckId(e.Occurrence, "occurrence");
        Check(e.AnnouncementSite == null ||
              (e.Kind == "courier" && e.Retracts == null && e.FalseClaim == null && e.Observer == e.AnnouncementSite), "announcementSite is only set by the engine.");
        if (e.AnnouncementSite != null) ModuleCatalog.CheckId(e.AnnouncementSite, "announcementSite");
        foreach (var (field, name) in new[] { (e.Other, "other"), (e.Subject, "subject"), (e.Predicate, "predicate"), (e.Reference, "reference"),
            (e.Channel, "channel"), (e.Retracts, "retracts"), (e.Observer, "observer") })
            if (field != null) ModuleCatalog.CheckId(field, name);
        if (e.Value != null && !ModuleCatalog.ValidId(e.Value)) throw new ArgumentException("Supply a nonblank value of up to 256 characters.", "value");
        if (e.Tick < Tick) Check(false, $"tick {e.Tick} is before the latest one, {Tick}.");
        Check(e.Tick <= 1_000_000_000_000, "the tick is too large.");
        Check(e.Confidence is >= 1 and <= 100, "confidence goes from 1 to 100.");
        Check(e.Until == null || e.Until > e.Tick, "until has to be later than tick.");
        Check(ids.Resolve(new(ActorId:a)) != null, "actorId isn't bound to anybody.");
        if (b.Length > 0) Check(ids.Resolve(new(ActorId:b)) != null, "other isn't bound to anybody.");
        if (e.Kind == "tell")
        {
            if (b.Length == 0) throw new ArgumentException("Tell requires a recipient in other.");
            if (b == a) throw new ArgumentException("An actor cannot tell a social report to themselves.");
            if (departed.Contains(a)) throw new ArgumentException("Speaker has exited and cannot tell a social report.");
            if (departed.Contains(b)) throw new ArgumentException("Recipient has exited and cannot receive a social report.");
        }
        else
        {
            Check(e.Kind == "courier" || !departed.Contains(a), "the actor has exited.");
            if (b.Length > 0)
            {
                Check(b != a, "other has to be somebody else than the actor.");
                Check(e.Kind == "expose" || !departed.Contains(b), "other has exited.");
            }
        }
        if (world != null) world.CheckContact(a, e.Kind is "expose" or "courier" or "announceDelivery" or "bond" ? "" : b, e.Tick);
        string reference = e.Reference ?? "";
        // A letter can have brought them something under this ID. Later it would be too late to refuse (#593).
        Check(!(e.Kind is "see" or "contest" or "withdraw" && inbox.TryGetValue(a, out var had) && had.ContainsKey(e.EventId)), "the actor already has a report with this ID.");
        switch (e.Kind)
        {
            case "courier":
            {
                Check((restoring || courier) && b.Length > 0 && key.Length > 0 && e.Predicate != null && e.Value != null &&
                    e.OriginTick is long && e.OriginTick.Value >= 0 && e.OriginTick.Value <= e.Tick && !e.Private &&
                    (e.FalseClaim == null || (e.FalseClaim == true && e.Retracts == null && (e.Observer == null || e.Observer == a))));
                long origTick = e.OriginTick!.Value;
                string msgOrigin = e.Reference ?? e.EventId;
                string msgObserver = e.Observer ?? a;
                string msgChannel = e.Channel ?? "courier";
                if (e.Retracts != null)
                {
                    if ((inbox.TryGetValue(b, out var rBox) && rBox.ContainsKey(msgOrigin)) || retracted.Contains((b, e.Retracts)))
                        return false;
                    if (rBox != null && rBox.TryGetValue(e.Retracts, out var targetRep))
                    {
                        Receive(b, targetRep with { Origin = msgOrigin, Receipt = e.EventId, Retracts = e.Retracts,
                            Speaker = a, Channel = msgChannel, Observed = origTick, Received = e.Tick, Hops = 1,
                            Until = long.MaxValue, AlreadyObserved = null, Occurrence = null });
                    }
                    else
                    {
                        Receive(b, new(msgOrigin, msgObserver, key, e.Predicate!, e.Value!, origTick, e.Tick,
                            msgChannel, e.EventId, null, a, 1, e.Confidence, false, long.MaxValue, e.Retracts));
                    }
                }
                else
                {
                    string? entryTold = e.FalseClaim == true ? null : EntryToldBy(msgOrigin);
                    if ((inbox.TryGetValue(b, out var bBox) && bBox.ContainsKey(msgOrigin)) || retracted.Contains((b, msgOrigin)) || entryTold != null && msgObserver == b)
                        return false;
                    if (e.Occurrence != null && HasActiveOccurrence(b, e.Occurrence, e.Tick))
                        return false;
                    RecordOccurrenceClaim(e.Occurrence, key, e.Predicate!, e.Value!, e.Tick);
                    long courierUntil = e.Until ?? long.MaxValue;
                    Receive(b, new(msgOrigin, msgObserver, key, e.Predicate!, e.Value!, origTick, e.Tick,
                        msgChannel, e.EventId, e.Reference, a, 1, e.Confidence, false, courierUntil, null)
                    {
                        Text = e.Text,
                        Occurrence = e.Occurrence,
                        AnnouncementSite = e.AnnouncementSite,
                        EntryId = entryTold
                    });
                    if (e.FalseClaim == true)
                    {
                        MakeUp(msgOrigin, new(e.EventId, a, b, key, e.Predicate!, e.Value!,
                            "fabrication", "courier", null, null, e.Tick, false, courierUntil)
                        {
                            Text = e.Text
                        });
                        if (!liesBySpeaker.TryGetValue(a, out var cLies)) liesBySpeaker[a] = cLies = [];
                        cLies.Add(e.EventId);
                    }
                }
                recordedHonesty[e.EventId] = PersonalityOf(a).Honesty;
                break;
            }
            case "announceDelivery":
            {
                if (e.OriginTick is not long origTick)
                    throw new ArgumentException("Invalid social event, provenance, time or audience.");
                Check((restoring || announcementDelivery) && b.Length == 0 && reference.Length > 0 &&
                    key.Length > 0 && e.Predicate != null && e.Value != null &&
                    origTick >= 0 && origTick <= e.Tick &&
                    e.Channel == "announcement" && e.Observer != null && !e.Private && e.FalseClaim == null &&
                    e.EventId == Fingerprint(a, "announce/" + reference));
                if (e.Retracts != null)
                {
                    Check(!events.ContainsKey(reference));
                    if (!inbox.TryGetValue(a, out var aBox) || !aBox.TryGetValue(e.Retracts, out var targetRep))
                        throw new ArgumentException("Invalid social event, provenance, time or audience.");
                    Check(e.Until == null && e.Occurrence == null && e.Text == null && e.Retracts != reference &&
                        targetRep.Retracts == null && targetRep.Observed <= origTick &&
                        targetRep.AnnouncementSite == e.Observer &&
                        targetRep.Subject == key && targetRep.Predicate == e.Predicate && targetRep.Value == e.Value &&
                        (!announcementMeta.TryGetValue(e.Retracts, out var targetMeta) || targetMeta.MaxDeliveryTick <= origTick) &&
                        !retracted.Contains((a, e.Retracts)));
                    if (announcementMeta.TryGetValue(reference, out var meta))
                    {
                        Check(meta.Retracts == e.Retracts && meta.SiteId == e.Observer &&
                            meta.Subject == key && meta.Predicate == e.Predicate && meta.Value == e.Value &&
                            meta.Tick == origTick && meta.Until == null && meta.Confidence == e.Confidence &&
                            meta.Text == e.Text);
                    }
                    else
                    {
                        announcementMeta[reference] = new(e.Observer!, key, e.Predicate!, e.Value!,
                            origTick, null, e.Confidence, e.Text, null, e.Retracts);
                    }
                    announcementMeta[reference].HasDeliveries = true;
                    if (retractionByTarget.TryGetValue(e.Retracts, out var existingRet))
                        Check(existingRet == reference);
                    else
                        retractionByTarget[e.Retracts] = reference;
                    Receive(a, targetRep with { Origin = reference, Receipt = e.EventId, Retracts = e.Retracts,
                        Speaker = null, Channel = "announcement", Observer = e.Observer!, Parent = null,
                        Observed = origTick, Received = e.Tick, Hops = 1, Confidence = e.Confidence,
                        Private = false, Until = long.MaxValue, AlreadyObserved = null,
                        Occurrence = null, AnnouncementSite = e.Observer, Text = e.Text });
                }
                else
                {
                    Check(!events.ContainsKey(reference));
                    Check(!retractionByTarget.ContainsKey(reference));
                    Check(!inbox.TryGetValue(a, out var aBox) || !aBox.ContainsKey(reference));
                    Check(!retracted.Contains((a, reference)));
                    Check(e.Occurrence == null || !HasActiveOccurrence(a, e.Occurrence, e.Tick));
                    RecordOccurrenceClaim(e.Occurrence, key, e.Predicate!, e.Value!, e.Tick);
                    if (announcementMeta.TryGetValue(reference, out var meta))
                    {
                        Check(meta.Retracts == null && meta.SiteId == e.Observer &&
                            meta.Subject == key && meta.Predicate == e.Predicate && meta.Value == e.Value &&
                            meta.Tick == origTick && meta.Until == e.Until && meta.Confidence == e.Confidence &&
                            meta.Text == e.Text && meta.Occurrence == e.Occurrence);
                    }
                    else
                    {
                        announcementMeta[reference] = new(e.Observer!, key, e.Predicate!, e.Value!,
                            origTick, e.Until, e.Confidence, e.Text, e.Occurrence, null);
                    }
                    announcementMeta[reference].HasDeliveries = true;
                    if (announcementMeta[reference].MaxDeliveryTick < e.Tick)
                        announcementMeta[reference].MaxDeliveryTick = e.Tick;
                    long annUntil = e.Until ?? long.MaxValue;
                    Receive(a, new(reference, e.Observer!, key, e.Predicate!, e.Value!, origTick, e.Tick,
                        "announcement", e.EventId, null, null, 1, e.Confidence, false, annUntil, null)
                    {
                        Text = e.Text,
                        Occurrence = e.Occurrence,
                        AnnouncementSite = e.Observer
                    });
                }
                break;
            }
            case "instruction":
                Check(restoring);
                CommitInstruction(e, PrepareInstruction(e));
                return true;
            case "reading":
                Check((restoring || archive) && events.TryGetValue(reference,out var originalEvent) &&
                    (originalEvent.Kind is "see" or "contest") && !originalEvent.Private);
                Check(!resolved.Contains(reference), "what the page says has been withdrawn.");
                var author=events[reference].ActorId;
                var page=inbox[author][reference];
                Check(page.Until>e.Tick, "what the page says has run out.");
                Check(!inbox.TryGetValue(a,out var prior) || !prior.ContainsKey(reference), "the actor already knows what the page says.");
                Check(page.Occurrence == null || !HasActiveOccurrence(a, page.Occurrence, e.Tick), "the actor already has a report about the same occurrence.");
                Receive(a,page with { Channel="archive", Receipt=e.EventId, Speaker=author, Received=e.Tick,
                    Parent=page.Receipt, Hops=1, Confidence=page.Confidence*9/10, AlreadyObserved=null });
                break;
            case "contest":
                if (!restoring) ids.Require(a,"witness");
                Together(a,b,key);
                Check(e.Reference==null && e.Predicate==null && e.Value==null, "a contest takes no reference, predicate or value.");
                contests[e.EventId]=(Admission(key,a),Admission(key,b));
                Receive(a,new(e.EventId,a,key,"contest",b,e.Tick,e.Tick,"observation",e.EventId,
                    null,null,0,e.Confidence,e.Private,e.Until??long.MaxValue,null));
                matches[(a,key,b)]=inbox[a][e.EventId];
                break;
            case "see":
            case "withdraw":
                if (!restoring) ids.Require(a, "witness");
                if (e.Kind == "withdraw")
                {
                    Check(events.TryGetValue(reference, out var origin) && origin.ActorId == a && (origin.Kind is "see" or "contest"),
                        "reference has to be a see or a contest of this actor.");
                    Check(!resolved.Contains(reference), "it's already withdrawn.");
                    var original = inbox[a][reference];
                    if (original.Predicate=="contest" && Edge(a,original.Value).Rivalry?.Observation==reference)
                        EndRivalry(a,original.Value);
                    Receive(a, original with { Origin = e.EventId, Receipt = e.EventId, Retracts = reference,
                        Channel = "withdrawal", Received = e.Tick, Observed = e.Tick, Until = long.MaxValue,
                        AlreadyObserved = null, Occurrence = null, AnnouncementSite = null });
                    resolved.Add(reference);
                    withdrawnAt[reference] = (e.Tick, events.Count);
                    break;
                }
                Check(key.Length > 0 && e.Predicate != null && e.Value != null && e.Reference == null, "see needs subject, predicate and value, and takes no reference.");
                RecordOccurrenceClaim(e.Occurrence, key, e.Predicate!, e.Value!, e.Tick);
                foreach (var report in Active(a, e.Tick, key).Where(r => r.Speaker != null &&
                             r.Predicate == e.Predicate && !contests.ContainsKey(r.Origin)).GroupBy(r => r.Speaker).Select(x => x.Last()))
                    if (corrected.Add((a, report.Origin)))
                    {
                        Change(a, report.Speaker!, report.Value == e.Value ? 4 : -8, 0, e);
                        if (report.Value != e.Value) directCorrections.Add((a, report.Speaker!, report.Origin));
                    }
                Receive(a, new(e.EventId, a, key, e.Predicate!, e.Value!, e.Tick, e.Tick, "observation",
                    e.EventId, null, null, 0, e.Confidence, e.Private, e.Until ?? long.MaxValue, null)
                {
                    Text = e.Text,
                    AlreadyObserved = e.AlreadyObserved == true ? true : null,
                    Occurrence = e.Occurrence
                });
                break;
            case "tell":
            {
                if (b.Length == 0) throw new ArgumentException("Tell requires a recipient in other.");
                string? entry = e.Entry == null ? null : reference;
                if (e.Entry != null)
                {
                    Check(reference.Length > 0 && (e.Entry.Via == null || e.Entry.Kind == null && e.Entry.Text == null));
                    Check(e.Subject == null && e.Predicate == null && e.Value == null && e.Until == null && !e.Private, "whoever tells a chronicle entry can't set subject, predicate, value, until or private.");
                }
                if (e.Entry is { Via: null } own)
                {
                    // In their own words, which are those of the chronicle. It can be passed on like any other report.
                    ModuleCatalog.CheckId(own.Kind!, "kind");
                    if (own.Text != null) ModuleCatalog.CheckSingleLineText(own.Text, "text", 512);
                    if (entryKnown) return false;
                    Check(!inbox.TryGetValue(b, out var bBox) || !bBox.ContainsKey(e.EventId), "other already has a report with this ID.");
                    Receive(b, new(e.EventId, a, reference, "chronicle", own.Kind!, e.Tick, e.Tick, "reported", e.EventId, null, a, 1, e.Confidence, false, long.MaxValue, null)
                    {
                        Text = own.Text,
                        EntryId = reference
                    });
                    Change(b, a, 0, 1, e);
                    recordedHonesty[e.EventId] = PersonalityOf(a).Honesty;
                    break;
                }
                if (e.Entry != null) reference = e.Entry.Via!;
                if (reference.Length == 0 || !inbox.TryGetValue(a, out var aBox) || !aBox.TryGetValue(reference, out var r))
                    throw new ArgumentException("Speaker does not hold the referenced social report.");
                Check(e.TakenBack == null || r.AnnouncementSite != null && r.Retracts == null);
                if (r.Private) throw new ArgumentException("Private social report cannot be told.");
                if (r.Retracts == null && Withdrawn(a, reference))
                    throw new ArgumentException("Social report has been withdrawn.");
                if (e.Tick >= r.Until) throw new ArgumentException("Social report has expired.");
                if (r.Hops >= 4) throw new ArgumentException("Social report has reached the maximum relay depth of 4 hops.");
                if (r.Retracts != null && (!inbox.TryGetValue(b, out var targetBox) || !targetBox.ContainsKey(r.Retracts)))
                    throw new ArgumentException("Recipient has not heard the report being retracted.");
                if (entryKnown || IsTheirOwnStory(r, b)) return false;
                // Whoever has the report already can still learn that it belongs to this entry. But not by one that is over for them, or that they know was wrong.
                bool has = Holds(b, reference);
                if (has && entry == null) return false;
                if (entry != null && (has ? DeceptionOf(inbox[b][reference]) != null || EvidenceFor(b)(reference, e.Tick) == null : retracted.Contains((b, reference)))) return false;
                if (!has && r.Retracts == null && r.Occurrence != null && HasActiveOccurrence(b, r.Occurrence, e.Tick))
                    return false;
                if (!has) Receive(b, r with { Parent = r.Receipt, Receipt = e.EventId, Speaker = a, Channel = "reported",
                    Hops = r.Hops + 1, Received = e.Tick, Confidence = Math.Max(1, r.Confidence * 9 / 10),
                    AlreadyObserved = null });
                if (entry != null && r.EntryId != entry) Hear(b, entry, e.Tick, reference);
                Change(b, a, 0, 1, e);
                recordedHonesty[e.EventId] = PersonalityOf(a).Honesty;
                break;
            }
            case "rival":
                Together(a,b,key);
                Check(e.Until==null, "a rival takes no until.");
                Check(Edge(a,b).Rivalry==null, "they are this actor's rival already.");
                if (contests.TryGetValue(reference,out var joined))
                {
                    Check(matches.TryGetValue((a,key,b),out var match) && match.Origin==reference, "reference isn't the latest contest that this actor reported with them in this group.");
                    Check(joined==(Admission(key,a),Admission(key,b)), "one of them has left the group since that contest.");
                    Check(match!.Until>e.Tick, "the contest has run out.");
                    Check(!Withdrawn(a,reference), "the contest is withdrawn.");
                    Check(usedContests.Add(reference), "this actor has already taken a rival from that contest.");
                }
                else
                {
                    // Both have to have been in the group since before that contest, as with one they've reported themselves.
                    long together=Math.Max(events[Admission(key,a)!].Tick,events[Admission(key,b)!].Tick);
                    // While a save is opened, CheckRecordedRivals looks at the contest afterwards.
                    long? met=restoring ? together : Recorded?.LatestBetween(reference,a,b,e.Tick);
                    Check(met!=null, "reference has to be the latest contest of these two, reported by this actor or recorded, up to this tick.");
                    Check(met>=together, "one of them has only joined the group since that contest.");
                    Check(recordedRivals.TryAdd((reference,a),(e,together)), "this actor has already taken a rival from that contest.");
                }
                Change(a,b,0,0,e);
                edges[a][b]=Edge(a,b) with { Rivalry=new(e.EventId,key,reference) };
                break;
            case "standDown":
                Check(b.Length==0 && events.TryGetValue(reference,out var started) && started.Kind=="rival" &&
                    started.ActorId==a && Edge(a,started.Other!).Rivalry?.EventId==reference, "reference has to be a rivalry of this actor that still goes on, and other stays out.");
                EndRivalry(a,events[reference].Other!);
                break;
            case "personality": ApplyPersonality(e); break;
            case "lie": ApplyLie(e); break;
            case "expose": ApplyExpose(e); break;
            case "bond": ApplyBond(e); break;
            case "talk": Check(e.Value is "on" or "off", "talk takes the value on or off."); if (e.Value == "on") talking.Add(a); else talking.Remove(a); break;
            case "help": case "deception": case "promise":
                Check(b.Length > 0, "other is missing.");
                if (e.Kind == "promise") Change(b, a, 0, 0, e, 1);
                else if (e.Kind == "help") Change(b, a, 10, 12, e);
                else Change(b, a, -30, -25, e);
                break;
            case "kept": case "broken":
                Check(events.TryGetValue(reference, out var p) && p.Kind == "promise" && p.ActorId == a &&
                    p.Other == b && !resolved.Contains(reference), "reference has to be a promise of this actor to other that is still open.");
                resolved.Add(reference);
                if (e.Kind == "kept") Change(b, a, 14, 6, e, -1);
                else Change(b, a, -25, -20, e, -1, 1);
                break;
            case "assemble":
                Check(key.Length > 0 && !parents.ContainsKey(key) && e.Reference == null);
                managed.Add(key);
                goto case "found";
            case "found":
                Check(key.Length > 0, "subject has to name the group.");
                Check(!parents.ContainsKey(key), "there already is a group with that name.");
                Check(e.Reference == null || members.TryGetValue(reference, out var parent) && parent.ContainsKey(a), "reference has to be a group that this actor is in.");
                if (e.Mandate!=null) constitutions.Add(key,e.Mandate);
                parents.Add(key, e.Reference); members.Add(key, new(StringComparer.Ordinal) { [a] = null }); break;
            case "join":
                Check(members.TryGetValue(key, out var group), "there's no such group.");
                Check(!group!.ContainsKey(a), "the actor is already in the group.");
                members[key].Add(a, null); break;
            case "support":
                Check(members.TryGetValue(key, out var circle), "there's no such group.");
                Check(circle!.ContainsKey(a), "the actor isn't in the group.");
                Check(b == "" || circle!.ContainsKey(b), "other isn't in the group.");
                // Old saves predating configurable rules ignored Until on ordinary votes.
                if (e.Until is long until && Procedure(key)!=null)
                {
                    Check(b.Length>0, "until needs other.");
                    terms[(key,a)]=until;
                }
                else
                {
                    Check(e.Until==null || restoring, "until only counts in a group with a mandate.");
                    terms.Remove((key,a));
                }
                members[key][a] = e.Other; break;
            case "leave":
                Check(members.ContainsKey(key), "there's no such group.");
                Check(members[key].ContainsKey(a), "the actor isn't in the group.");
                Leave(key, a); break;
            case "exit":
                world?.RequireExternal(a);
                departed.Add(a); talking.Remove(a); ForgetStandoffs(a);
                foreach (var name in members.Keys) Leave(name, a);
                break;
            default: throw new ArgumentException("Unknown social event kind.");
        }
        if (e.Kind is "found" or "assemble" or "join") admissions[(key,a)]=e.EventId;
        if (e.Kind == "see")
        {
            if (!sightings.TryGetValue((key, e.Predicate!), out var all)) sightings.Add((key, e.Predicate!), all = new(StringComparer.Ordinal));
            if (!all.TryGetValue(a, out var own)) all.Add(a, own = []);
            own.Add(e);
        }
        else if (e.Kind == "announceDelivery" && e.Retracts != null) heardTakenBack.TryAdd(e.Retracts, (events.Count, e.OriginTick!.Value));
        eventIndex[e.EventId] = events.Count;
        events.Add(e.EventId, !restoring && ToldAnnouncement(e) is { } told && TakenBackUnheard(told, e.Tick) ? e with { TakenBack = true } : e);
        Tick = e.Tick;
        if (!restoring) PruneAnnouncements(Tick);
        return true;
    }

    // Contests recorded with their winners are in another part of the save.
    internal void CheckRecordedRivals(ContestImage? image,ActorIdentities ids)
    {
        if (recordedRivals.Count==0) return;
        var book=image==null ? new ContestBook() : ContestBook.Restore(image,ids);
        foreach (var ((contest,_),(choice,together)) in recordedRivals)
            if (!(book.LatestBetween(contest,choice.ActorId,choice.Other!,choice.Tick,reopened:true)>=together))
                throw new InvalidDataException("Inconsistent social history.");
    }

    private void Together(string who,string other,string group)
    {
        Check(other.Length>0, "other is missing.");
        Check(Member(group,who) && Member(group,other), "both have to be in the group that subject names.");
    }

    private void EndRivalry(string who,string other) => edges[who][other]=Edge(who,other) with { Rivalry=null };

    private void Leave(string group, string actor)
    {
        var list = members[group];
        if (!list.Remove(actor)) return;
        admissions.Remove((group,actor));
        terms.Remove((group,actor));
        foreach (var peer in list.Keys)
        {
            if (Edge(peer,actor).Rivalry?.Group==group) EndRivalry(peer,actor);
            if (Edge(actor,peer).Rivalry?.Group==group) EndRivalry(actor,peer);
        }
        foreach (var voter in list.Where(x => x.Value == actor).Select(x => x.Key).ToArray()) list[voter] = null;
    }
    public bool Member(string name, string who) => members.TryGetValue(name, out var m) && m.ContainsKey(who);
    public string? Leader(string name,long at)
    {
        var m = members[name];
        var ballots=m.Select(v=>at<terms.GetValueOrDefault((name,v.Key),long.MaxValue)?v.Value:null);
        return MandateRule.Winner(ballots,m.Count,Procedure(name));
    }
    public bool Present(string actor) => !departed.Contains(actor);
    internal long? ExitedAt(string actor) => Present(actor) ? null : events.Values.First(e => e.Kind == "exit" && e.ActorId == actor).Tick;
    public bool Talks(string actor) => talking.Contains(actor);

    // A decision permits one local message, with bounded fan-out and a short candidate window.
    public void Converse(string recipient, IEnumerable<string> nearby, long turn, long tick, ActorIdentities ids) =>
        Converse(recipient, nearby, turn, tick, ids, false, out _);

    internal bool Converse(string recipient, IEnumerable<string> nearby, long turn, long tick, ActorIdentities ids,
        bool captureExchange, out SocialExchangeInfo exchange)
    {
        exchange = default;
        if (!Talks(recipient)) return false;
        foreach (var speaker in nearby.Take(8))
        {
            if (speaker == recipient || !Talks(speaker)) continue;
            if (TryAutonomousLie(speaker, recipient, tick, ids, out string? lieSubject))
            {
                if (captureExchange) exchange = new(speaker, recipient, "share", lieSubject, false);
                return true;
            }
            if (!tellable.TryGetValue(speaker, out var news)) continue;
            foreach (var r in news.Candidates(turn, tick))
            {
                // A newer direct check retires older suggestions for spontaneous speech, even if private.
                if (r.Retracts==null && firsthand.TryGetValue((speaker,r.Subject,r.Predicate,contests.ContainsKey(r.Origin)),out var local) &&
                    local.Value!=r.Value && local.Observed>=r.Observed) continue;
                if ((r.Hops > 0 && r.Received == tick) ||
                    (r.Retracts == null && HasActiveLie(speaker, recipient, r.Subject, r.Predicate, tick)) ||
                    (inbox.TryGetValue(recipient, out var current) && current.ContainsKey(r.Origin)) || IsTheirOwnStory(r, recipient) ||
                    (r.Retracts == null && r.Occurrence != null && HasActiveOccurrence(recipient, r.Occurrence, tick)) ||
                    (r.Retracts != null && (current == null || !current.ContainsKey(r.Retracts)))) continue;
                string id = Fingerprint(recipient, r.Origin);
                if (events.ContainsKey(id)) continue;
                if (Apply(new(id, tick, speaker, "tell", recipient, Reference:r.Origin), ids, null))
                {
                    if (captureExchange)
                        exchange = new(speaker, recipient, r.Retracts != null ? "retract" : "share", r.Subject, r.EntryId != null);
                    return true;
                }
                return false;
            }
        }
        return false;
    }

    internal bool TryDescribePlaceExchange(SocialEvent e, out SocialExchangeInfo info)
    {
        info = default;
        if (e.Other is not { Length: > 0 } other) return false;
        switch (e.Kind)
        {
            case "tell" when e.Entry is { Via: null }:
                info = new(e.ActorId, other, "share", e.Reference, true);
                return true;
            case "tell":
                if ((e.Entry?.Via ?? e.Reference) is { } told && inbox.TryGetValue(e.ActorId, out var aBox) &&
                    aBox.TryGetValue(told, out var rep))
                {
                    info = new(e.ActorId, other, rep.Retracts != null ? "retract" : "share", rep.Subject, e.Private || e.Entry != null || rep.EntryId != null);
                    return true;
                }
                return false;
            case "lie":
                info = new(e.ActorId, other, "share", e.Subject, e.Private);
                return true;
            case "contest":
            case "broken":
                info = new(e.ActorId, other, "contest", e.Subject, e.Private);
                return true;
            case "help":
            case "promise":
            case "kept":
            case "support":
                info = new(e.ActorId, other, "greet", e.Subject, e.Private);
                return true;
            default:
                return false;
        }
    }

    public void CheckAvailability(string actor, string site, bool available, long tick, ActorIdentities ids)
    {
        if (!inbox.ContainsKey(actor) || !Present(actor)) return;
        var last = Active(actor, tick, site).LastOrDefault(r => r.Predicate == "availability");
        if (last == null || last.Hops == 0) return;
        string id = Fingerprint(actor, "verified/" + last.Receipt);
        if (!events.ContainsKey(id))
            Apply(new(id, tick, actor, "see", Subject:site, Predicate:"availability", Value:available ? "available" : "empty",
                Until:tick+16, Confidence:100), ids, null);
    }

    private static string Fingerprint(string actor, string origin) => "exchange/" +
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new[] { actor, origin })));

    public SocialView View(SocialQuery q, long now)
    {
        var a = q.ActorId;
        var relPeers = edges.TryGetValue(a, out var map) ? map.Keys : Enumerable.Empty<string>();
        if (shared.TryGetValue(a, out var met)) relPeers = relPeers.Union(met.Keys, StringComparer.Ordinal);
        if (NormTargets != null) relPeers = relPeers.Concat(NormTargets(a)).Distinct(StringComparer.Ordinal);
        return new(now, Mail(a).Where(r => (q.Subject == null || r.Subject == q.Subject) &&
            (q.Predicate == null || r.Predicate == q.Predicate)).ToArray(),
            Beliefs(a, now, subject: q.Subject).Where(b => q.Predicate == null || b.Predicate == q.Predicate).ToArray(),
            relPeers.Order(StringComparer.Ordinal).Select(other => EffectiveEdge(a, other, now) with
            {
                Together = SharedBy(a, other) is { } s ? new(s.Times, s.Last) : null,
                Reasons = q.Reasons == true ? Faded(Edge(a, other), now) is { Trust: 50, Affinity: 0 } ? [] : Edge(a, other).Top ?? [] : null
            }).ToArray(),
            members.Where(m => m.Value.ContainsKey(a)).Select(m => new Circle(m.Key, parents[m.Key], Leader(m.Key,now),
                m.Value.Keys.Order(StringComparer.Ordinal).ToArray()) { Mandate=Procedure(m.Key) }).ToArray())
        {
            Personality = personalities.GetValueOrDefault(a),
            Deceptions = liesBySpeaker.TryGetValue(a, out var ids) && ids.Count > 0 ? ids.Select(id => deceptionsByEvent[id]).ToArray() : null
        };
    }

    public SocialTellableView Tellable(SocialTellableQuery q, long atTick, bool speakerInactive, bool listenerInactive)
    {
        if (speakerInactive || listenerInactive || !Present(q.SpeakerId) || !Present(q.ListenerId) ||
            !inbox.TryGetValue(q.SpeakerId, out var sBox))
            return new(atTick, q.SpeakerId, q.ListenerId, [], 0);
        inbox.TryGetValue(q.ListenerId, out var lBox);
        HashSet<string>? speakerWithdrawn = null;
        foreach (var w in sBox.Values)
            if (w.Retracts != null && w.Received <= atTick)
                (speakerWithdrawn ??= new(StringComparer.Ordinal)).Add(w.Retracts);
        var eligible = sBox.Values
            .Where(r => r.Received <= atTick && !r.Private && r.Hops < 4 && atTick < r.Until && !IsTheirOwnStory(r, q.ListenerId) &&
                (q.Subject == null || r.Subject == q.Subject) &&
                (q.Predicate == null || r.Predicate == q.Predicate) &&
                !(lBox != null && lBox.TryGetValue(r.Origin, out var already) && already.Received <= atTick) &&
                !(r.Retracts == null && r.Occurrence != null && HasActiveOccurrence(q.ListenerId, r.Occurrence, atTick)) &&
                (r.Retracts == null
                    ? !(speakerWithdrawn != null && speakerWithdrawn.Contains(r.Origin))
                    : lBox != null && lBox.TryGetValue(r.Retracts, out var orig) && orig.Received <= atTick))
            .OrderByDescending(r => r.Received)
            .ThenByDescending(r => r.Observed)
            .ThenBy(r => r.Origin, StringComparer.Ordinal)
            .ToArray();
        return new(atTick, q.SpeakerId, q.ListenerId, eligible.Take(q.Limit).ToArray(), eligible.Length);
    }

    public IEnumerable<Evidence> Visible(ContextQuery q, ActorIdentities? identities = null)
    {
        foreach (var r in Active(q.ActorId, q.AsOfTick))
        {
            if (r.Hops == 0 && r.AlreadyObserved == true) continue;
            if (r.Private && q.ListenerId != q.ActorId) continue;
            if (exposedLies.Contains((q.ActorId, r.Origin))) continue;
            string body = r.Text ?? $"{r.Subject} {r.Predicate} {r.Value} (confidence {r.Confidence}%)";
            // Whoever tells it further is named as in the sentence. Who saw it only shows if it isn't who told them.
            var fields = q.ReportFields ? new ReportFields(r.Predicate!, r.Value!, r.Confidence, r.Hops, r.Speaker, r.Hops >= 2 ? r.Observer : null, r.Text) : null;
            if (r.Hops == 1 && r.Channel == "announcement" && r.Speaker == null)
            {
                string siteLabel = r.AnnouncementSite ?? r.Observer;
                yield return new(Fingerprint(q.ActorId, r.Origin), "intelligence",
                    "reported", siteLabel, r.Received,
                    $"I heard at {siteLabel}: {body}", Site: r.AnnouncementSite, Subject: r.Subject, OriginId: r.Origin) { Report = fields };
                continue;
            }
            string speaker = r.Speaker ?? r.Observer;
            string? speakerName = identities?.DisplayNameOf(speaker);
            string speakerLabel = speakerName ?? speaker;
            string? observerName = r.Hops >= 2 && r.AnnouncementSite == null
                ? identities?.SafeUniqueDisplayNameOf(r.Observer)
                : null;
            string observerLabel = observerName ?? r.Observer;
            string text = r.Hops switch
            {
                0 => body,
                1 => $"{speakerLabel} told me {body}",
                _ => $"{speakerLabel} told me (via {r.Hops} hops from {observerLabel}) {body}"
            };
            yield return new(Fingerprint(q.ActorId, r.Origin), "intelligence",
                r.Hops == 0 ? "witnessed" : "reported", speaker, r.Received,
                text, Site: r.AnnouncementSite, Subject: r.Subject, OriginId: r.Origin)
            {
                SourceName = r.Hops == 0 ? null : speakerName,
                RelayHops = observerName != null ? r.Hops : null,
                RelayObserver = observerName != null ? r.Observer : null,
                RelayObserverName = observerName,
                RelayBody = observerName != null ? body : null,
                Report = fields
            };
        }
        foreach (var lie in VisibleDeceptions(q, identities)) yield return lie;
    }

    internal SocialEvent[] EventsSnapshot() => events.Values.ToArray();
    internal SocialImage Capture() => new(events.Values.ToArray()) { Announcements = CaptureAnnouncements(), Relations = CaptureRelations(), Standoffs = CaptureStandoffs() };
    internal static Social Restore(SocialImage image, ActorIdentities ids)
    {
        var value = new Social();
        try
        {
            value.RestoreRules(image.Relations);
            foreach (var e in image.Events)
                if (!value.Apply(e, ids, null, true)) throw new ArgumentException();
            long latest = value.Tick;
            value.RestoreShared(image.Relations, ids);
            value.RestoreStandoffs(image.Standoffs, ids);
            value.RestoreAnnouncements(image.Announcements, ids, latest);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
        { throw new InvalidDataException("Inconsistent social history.", e); }
        return value;
    }
}
