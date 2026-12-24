namespace SocietySim.Hosting;

/// <summary>
/// Lets actors find out for themselves why something they want keeps failing, and what to do about it (#443).
/// MaxFindings is how many findings of each kind an actor keeps. WithinTicks is how long an effect may take to show at most.
/// The engine never tells them what helps. They count what they did and what they saw, and they can be wrong.
/// </summary>
public sealed record InquiryRule(long Revision, int MaxFindings, int WithinTicks)
{
    /// <summary>They also count what they see others do.</summary>
    public bool? Watch { get; init; }
    /// <summary>They ask others what helps. An answer can be passed on this many times, 3 at most.</summary>
    public int? TellHops { get; init; }
}

/// <summary>Something that keeps an actor from what they want. Seen is how much there was when they last looked.</summary>
public sealed record Question(string Condition, int Needed, int Seen, long SeenAt, long Since)
{
    public string? SiteId { get; init; }
    public string? TargetId { get; init; }
    public Trial? Trial { get; init; }
}
/// <summary>What they do about it, and how likely they think it is to help. They note that before they start.</summary>
public sealed record Trial(string ActionId, string TargetId, int ExpectedBps, long ChosenAt)
{
    public bool? Elsewhere { get; init; }
    public long? DoneAt { get; init; }
    /// <summary>When they had last looked before it was done. Whatever is different later happened after that.</summary>
    public long? SeenAt { get; init; }
    /// <summary>True for something they did for another reason. If things get better after it, they connect the two.</summary>
    public bool? Aside { get; init; }
    /// <summary>Who did it, if they only watched.</summary>
    public string? By { get; init; }
}
public sealed record TrialResult(string ActionId, string TargetId, string Condition, int ExpectedBps, bool Better, long Tick);

/// <summary>How often an action failed and worked, with a condition present and without it.</summary>
public sealed record FailureFinding(string ActionId, string Condition, int FailedWith, int WorkedWith, int FailedWithout, int WorkedWithout, long Tick);
/// <summary>
/// How often a condition got better after an action, and how often not. Ticks is how long all the times it got better took together,
/// from the last look before the action. Without an action: after they looked at a new place.
/// </summary>
public sealed record RemedyFinding(string Condition, int Better, int Same, long Ticks, long Tick)
{
    public string? ActionId { get; init; }
    public bool? Elsewhere { get; init; }
}
/// <summary>How often a condition got better while they weren't waiting for a try of their own, and for how long they watched it.</summary>
public sealed record WaitFinding(string Condition, int Better, long Ticks, long Tick);
public sealed record InquiryState(Question[] Questions, FailureFinding[] Failures, RemedyFinding[] Remedies, WaitFinding[] Waits)
{
    public TrialResult? Last { get; init; }
    public HeardFinding[]? Heard { get; init; }
    public AskedActor[]? Asked { get; init; }
}

public sealed partial class EngineSession
{
    public bool SetInquiry(InquiryRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        CheckForkMutation();
        return RecordApplied(Decisions.SetInquiry(rule), CurrentMaxTick(), "behavior", "inquiry", referenceId: $"r{rule.Revision}");
    }
}

internal sealed partial class Behavior
{
    private const int MaxQuestions = 8, MaxWishes = 8, MaxWishDepth = 3, MaxCount = 64, Certain = 10_000;
    private const string ShortOf = "short:", Tagged = "tag:", Lacking = "without:", Low = "low:";
    // Null until the host sets it, so other worlds keep their saves unchanged.
    private InquiryRule? inquiry;

    // What an actor would do if one condition didn't keep them from it.
    private sealed record Wish(string Condition, string? Site, string? Target, int Needed, int Seen, long SeenAt, long Worth, Option For, Option Root, int Depth);

    // A place they don't know yet, where there could be what they lack here.
    private sealed record Unseen(Route Route, long Worth, string NeedId);

    internal bool SetInquiry(InquiryRule rule)
    {
        if (rule.Watch == false) rule = rule with { Watch = null };
        if (rule == inquiry) return false;
        CheckInquiry(rule);
        Require(rule.Revision - 1 == (inquiry?.Revision ?? 0), "Expected next inquiry revision.");
        inquiry = rule;
        foreach (var mind in minds.Values.Where(m => m.Inquiry != null).ToArray())
            minds[mind.Profile.ActorId] = mind with { Inquiry = Trimmed(mind.Inquiry!) };
        return true;
    }

    private static void CheckInquiry(InquiryRule rule) =>
        Require(rule.Revision > 0 && rule.MaxFindings is > 0 and <= 64 && rule.WithinTicks is > 0 and <= MaxCost &&
            rule.TellHops is null or > 0 and <= MaxHops, "Invalid inquiry revision or limits.");

    private InquiryState Trimmed(InquiryState s) => Shared(s) with
    {
        Failures = Kept(s.Failures, inquiry!.MaxFindings, Evidence),
        Remedies = Kept(s.Remedies, inquiry.MaxFindings, r => r.Better + r.Same),
        Waits = Kept(s.Waits, inquiry.MaxFindings, w => w.Ticks)
    };

    // The one with the least evidence goes first, the oldest of those before the others.
    private static T[] Kept<T>(T[] findings, int max, Func<T, long> evidence) where T : class
    {
        if (findings.Length <= max) return findings;
        var kept = findings.ToList();
        while (kept.Count > max) kept.Remove(kept.MinBy(evidence)!);
        return [.. kept];
    }

    private static long Evidence(FailureFinding f) => f.FailedWith + f.WorkedWith + f.FailedWithout + f.WorkedWithout;
    // Never tried means even odds.
    private static int Odds(int yes, int no) => Certain * (yes + 1) / (yes + no + 2);

    // Puts a finding back at the end, so the oldest stay in front. The new one never has to go.
    private T[] Put<T>(T[] findings, T? prior, T next, Func<T, long> evidence) where T : class
    {
        var others = new T[findings.Length - (prior == null ? 0 : 1) + 1];
        int count = 0;
        foreach (var f in findings)
            if (!ReferenceEquals(f, prior)) others[count++] = f;
        if (count >= inquiry!.MaxFindings) return [.. Kept(others[..count], inquiry.MaxFindings - 1, evidence), next];
        others[count] = next;
        return others;
    }

    // This and the two like it run for every option of every decision, so they don't create anything.
    private static RemedyFinding? Record(InquiryState? book, string? action, string condition, bool? elsewhere)
    {
        if (book == null) return null;
        foreach (var r in book.Remedies)
            if (r.ActionId == action && r.Condition == condition && r.Elsewhere == elsewhere) return r;
        return null;
    }

    private InquiryState Counted(InquiryState book, string? action, string condition, bool? elsewhere, bool better, long ticks = 0)
    {
        var prior = Record(book, action, condition, elsewhere);
        var (yes, no, took) = (prior?.Better ?? 0, prior?.Same ?? 0, prior?.Ticks ?? 0);
        // The usual time stays the same.
        if (yes + no >= MaxCount) (yes, no, took) = (yes / 2, no / 2, yes == 0 ? 0 : took * (yes / 2) / yes);
        return book with { Remedies = Put(book.Remedies, prior, new(condition, yes + (better ? 1 : 0), no + (better ? 0 : 1), took + (better ? ticks : 0), tick)
            { ActionId = action, Elsewhere = elsewhere }, r => r.Better + r.Same) };
    }

    // How long it usually takes until something they did shows. Null if it never helped.
    private static long? UsualTime(RemedyFinding? record) => record is { Better: > 0 } ? UsualTime(record.Better, record.Ticks) : null;
    private static long UsualTime(int better, long ticks) => Math.Max(1, ticks / better);

    // They wait twice as long as usual, and for something that never helped as long as an effect may take at most.
    private long Patience(InquiryState book, Trial trial, string condition) =>
        UsualTime(Record(book, trial.ActionId, condition, trial.Elsewhere)) is { } usual ? Math.Min(2 * usual, inquiry!.WithinTicks) : inquiry!.WithinTicks;

    private WaitFinding[] Waited(WaitFinding[] waits, string condition, bool better, long ticks)
    {
        if (ticks == 0 && !better) return waits;
        var prior = waits.FirstOrDefault(w => w.Condition == condition);
        int yes = (prior?.Better ?? 0) + (better ? 1 : 0);
        long seen = (prior?.Ticks ?? 0) + ticks;
        while (yes > MaxCount || seen > 16L * inquiry!.WithinTicks) { yes /= 2; seen /= 2; }
        return Put(waits, prior, new(condition, yes, seen, tick), w => w.Ticks);
    }

    // How likely a condition gets better by itself within a time.
    private static int ByItself(InquiryState book, string condition, long span)
    {
        foreach (var w in book.Waits)
            if (w.Condition == condition) return (int)Math.Min(Certain, Certain * (long)w.Better * span / (w.Ticks + span));
        return 0;
    }

    // What they see here answers what they wanted to know about this place.
    private Mind SeeChanges(Mind mind, Sighting here, bool newPlace)
    {
        var book = mind.Inquiry!;
        if (book.Questions.Length == 0) return mind;
        var open = new List<Question>(book.Questions.Length);
        if (newPlace)
            foreach (var group in book.Questions.Where(q => q.Condition.StartsWith(ShortOf, StringComparison.Ordinal) && q.SiteId != here.SiteId).GroupBy(q => q.Condition))
                book = Counted(book, null, group.Key, null, here.Targets.Any(t => ShortOf + t.ResourceId == group.Key && t.Available >= group.Min(q => q.Needed) || Helps(t, group.Key)));
        // If they find something that has helped with it before, or was said to, looking around was worth it as well.
        bool Helps(SeenTarget t, string condition) => actions.Values.Any(a => a.ResourceId == t.ResourceId && t.Available >= a.Units &&
            (Record(book, a.ActionId, condition, true)?.Better > 0 || Hearsay(book, a.ActionId, condition, true) != null));
        foreach (var q in book.Questions)
        {
            if (q.SiteId != here.SiteId)
            {
                // Once they have forgotten a place they can't compare any more.
                if (q.SiteId == null || mind.Sightings.Any(s => s.SiteId == q.SiteId)) open.Add(q);
                continue;
            }
            int? seen = q.TargetId == null ? here.Tags?.Contains(q.Condition[Tagged.Length..], StringComparer.Ordinal) == true ? 0 : 1
                : here.Targets.FirstOrDefault(t => t.TargetId == q.TargetId)?.Available;
            if (seen is { } amount) book = Answer(book, q, amount, open);
        }
        return mind with { Inquiry = book with { Questions = [.. open] } };
    }

    private InquiryState Answer(InquiryState book, Question q, int seen, List<Question> open)
    {
        bool better = seen > q.Seen;
        // What they do for another reason goes on anyway, so how things are meanwhile is how they are by themselves.
        if (q.Trial is not { DoneAt: not null, Aside: null }) book = book with { Waits = Waited(book.Waits, q.Condition, better, tick - q.SeenAt) };
        if (q.Trial is { DoneAt: { } done } trial && (better || tick - done >= Patience(book, trial, q.Condition)))
        {
            book = Counted(book, trial.ActionId, q.Condition, trial.Elsewhere, better, tick - trial.SeenAt!.Value) with
            {
                Last = trial.Aside == true ? book.Last : new(trial.ActionId, trial.TargetId, q.Condition, trial.ExpectedBps, better, tick)
            };
            q = q with { Trial = null };
        }
        if (!better) open.Add(q with { Seen = seen, SeenAt = tick });
        return book;
    }

    // Whether they have what they lacked doesn't depend on a place.
    private Mind CheckLacking(Mind mind, ActorIdentity identity)
    {
        if (mind.Inquiry is not { } book || !book.Questions.Any(q => q.SiteId == null)) return mind;
        var open = new List<Question>(book.Questions.Length);
        foreach (var q in book.Questions)
            if (q.SiteId != null) open.Add(q);
            else book = Answer(book, q, identity.Tags.Contains(q.Condition[Lacking.Length..], StringComparer.Ordinal) ? 1 : 0, open);
        return mind with { Inquiry = book with { Questions = [.. open] } };
    }

    // What they notice about themselves and the place while they do something.
    private string[]? Noticed(Mind mind)
    {
        if (inquiry == null) return null;
        var tags = mind.Sightings.FirstOrDefault(s => s.SiteId == mind.Place)?.Tags ?? [];
        return [.. tags.Select(t => Tagged + t), .. actors[mind.Profile.ActorId].Levels.Where(l => IsLow(mind, l)).Select(l => Low + l.NeedId)];
    }

    private bool IsLow(Mind mind, LevelState level) => Level(level, tick) * 100 < needs[level.NeedId].Capacity * mind.Profile.Threshold;

    // A condition is only worth counting once it was there when something went wrong.
    // If they only see it happen, they can't tell what the other one lacked.
    private Mind NoteOutcome(Mind mind, string action, bool worked, string[]? noticed, bool seen = false)
    {
        if (inquiry == null || noticed == null) return mind;
        var book = mind.Inquiry ?? new([], [], [], []);
        var failures = book.Failures;
        foreach (var f in book.Failures.Where(f => f.ActionId == action && (!seen || f.Condition.StartsWith(Tagged, StringComparison.Ordinal))))
        {
            var halved = Evidence(f) < MaxCount ? f : f with { FailedWith = f.FailedWith / 2, WorkedWith = f.WorkedWith / 2, FailedWithout = f.FailedWithout / 2, WorkedWithout = f.WorkedWithout / 2 };
            failures = Put(failures, f, (noticed.Contains(f.Condition, StringComparer.Ordinal), worked) switch
            {
                (true, true) => halved with { WorkedWith = halved.WorkedWith + 1, Tick = tick },
                (true, false) => halved with { FailedWith = halved.FailedWith + 1, Tick = tick },
                (false, true) => halved with { WorkedWithout = halved.WorkedWithout + 1, Tick = tick },
                _ => halved with { FailedWithout = halved.FailedWithout + 1, Tick = tick }
            }, Evidence);
        }
        if (!worked)
            foreach (string condition in noticed)
                if (!failures.Any(f => f.ActionId == action && f.Condition == condition))
                    failures = Put(failures, null, new(action, condition, 1, 0, 0, 0, tick), Evidence);
        return ReferenceEquals(failures, book.Failures) ? mind : mind with { Inquiry = book with { Failures = failures } };
    }

    // Whatever they do can matter for everything they wonder about, also if they did it for another reason.
    private Mind NoteTrial(Mind mind, string action, string target, bool worked)
    {
        if (mind.Inquiry is not { Questions.Length: > 0 } book) return mind;
        var open = new List<Question>(book.Questions.Length);
        foreach (var q in book.Questions)
        {
            bool? elsewhere = Elsewhere(q.SiteId, mind.Place);
            if (q.Trial is { DoneAt: null } mine && mine.ActionId == action && mine.TargetId == target)
                open.Add(q with { Trial = worked ? mine with { DoneAt = tick, SeenAt = q.SeenAt } : null });
            // Doing the same again doesn't start over. Otherwise it would count whenever things got better, and never when they didn't.
            else if (!worked || q.TargetId == target || q.Trial is { DoneAt: not null } was && (was.Aside == null || Same(was, action, elsewhere))) open.Add(q);
            else
            {
                book = LetGo(book, q, action, elsewhere);
                open.Add(q with { Trial = new(action, target, Odds(mind.Profile.ActorId, book, action, q.Condition, elsewhere), tick) { Elsewhere = elsewhere, DoneAt = tick, SeenAt = q.SeenAt, Aside = true } });
            }
        }
        return mind with { Inquiry = book with { Questions = [.. open] } };
    }

    // They set off to try something for the first of their questions.
    private Mind StartTrial(Mind mind, Trial trial)
    {
        var first = mind.Inquiry!.Questions[0];
        return mind with { Inquiry = LetGo(mind.Inquiry, first, trial.ActionId, trial.Elsewhere) with { Questions = [first with { Trial = trial }, .. mind.Inquiry.Questions.Skip(1)] } };
    }

    // They hear later that what they did then didn't work. So it can't have changed anything, and they may try it again.
    // Whatever isn't done at all yet has null there.
    private static Mind ForgetTrial(Mind mind, long? done)
    {
        bool Then(Question q) => q.Trial is { By: null } t && t.DoneAt == done;
        return mind.Inquiry is not { } book || !book.Questions.Any(Then) ? mind : mind with { Inquiry = book with { Questions = [.. book.Questions.Select(q => Then(q) ? q with { Trial = null } : q)] } };
    }

    private static bool Same(Trial was, string action, bool? elsewhere) => was.ActionId == action && was.Elsewhere == elsewhere;

    // Something else takes the place of what they did for another reason. If it usually shows by now and they saw nothing, it didn't
    // help this time. Before that nobody can tell. Doing the same again is no reason to give up on it.
    private InquiryState LetGo(InquiryState book, Question q, string action, bool? elsewhere) =>
        q.Trial is { SeenAt: { } before } was && !Same(was, action, elsewhere) && UsualTime(Record(book, was.ActionId, q.Condition, was.Elsewhere)) <= q.SeenAt - before
            ? Counted(book, was.ActionId, q.Condition, was.Elsewhere, false) : book;

    private static bool? Elsewhere(string? site, string place) => site == null || site == place ? null : true;

    // The conditions that make a clear difference for an action.
    private static IEnumerable<FailureFinding> Telling(Mind mind, string action) =>
        mind.Inquiry?.Failures.Where(f => f.ActionId == action && Gap(f) >= Certain / 4) ?? [];

    private static int Gap(FailureFinding f) => Math.Abs(Odds(f.WorkedWith, f.FailedWith) - Odds(f.WorkedWithout, f.FailedWithout));

    private bool Holds(Mind mind, string condition, string place) => condition.StartsWith(Tagged, StringComparison.Ordinal)
        ? mind.Sightings.FirstOrDefault(s => s.SiteId == place)?.Tags?.Contains(condition[Tagged.Length..], StringComparer.Ordinal) == true
        : actors[mind.Profile.ActorId].Levels.Any(l => l.NeedId == condition[Low.Length..] && IsLow(mind, l));

    // How likely an action works in the situation they'd find. Null if they don't see what it depends on.
    // As long as it could be one thing or another, they give it a try when one of them isn't there. That tells them more.
    // What happened at this very target counts twice. Otherwise they'd go on with a bad one next to a good one. It counts only
    // as far as it can have happened in this situation, so failures in the cold don't keep them away once it's warm.
    private int? WorksHere(Mind mind, Option option)
    {
        int? best = null;
        Experience? own = null;
        foreach (var f in Telling(mind, option.Rule.ActionId))
        {
            own ??= mind.Experience.FirstOrDefault(e => e.TargetId == option.Target.TargetId && e.ActionId == option.Rule.ActionId && e.Version == option.Rule.Version)
                ?? new(option.Rule.ActionId, option.Rule.Version, option.Target.TargetId, 0, 0);
            var (worked, failed) = Holds(mind, f.Condition, option.Route.Place) ? (f.WorkedWith, f.FailedWith) : (f.WorkedWithout, f.FailedWithout);
            int odds = Odds(worked + Math.Min(worked, own.Wins), failed + Math.Min(failed, own.Losses));
            if (best == null || odds > best) best = odds;
        }
        return best;
    }

    // If something keeps them from what they want, doing something about it is worth part of that. How much depends on how often
    // it helped before, less how often things got better by themselves in the same time. Whatever they never tried has even odds, and so has looking
    // for another place. If the remedy is out of reach too, the same question comes up again.
    // If looking for another place is worth more than all of that, they can also do that. FindUncoveredNeedExploration decides where.
    private Plan? FindRemedy(ref Mind mind, Participant actor, ActorIdentity identity, Dictionary<string, Sighting> known, List<Route> routes,
        List<Option> blocked, Plan? plan, long floor, Func<List<Appointment>> later, bool hazardActive, long hereHazardScore, out Dictionary<string, long>? elsewhere)
    {
        elsewhere = null;
        string id = mind.Profile.ActorId;
        var self = mind;
        var book = mind.Inquiry ?? new([], [], [], []);
        var able = Options(mind, identity, known, routes).ToArray();
        var wishes = new List<Wish>();
        var knownWishes = new Dictionary<(string, string?, string?), int>();

        void Want(Wish wish)
        {
            if (wish.Worth <= floor) return;
            // As long as they wouldn't go there anyway, there's no point in doing something about it.
            if (hazardActive && !HazardAllows(wish.For.Route.Place, wish.Worth, known, hereHazardScore, routes, id)) return;
            if (knownWishes.TryAdd((wish.Condition, wish.Site, wish.Target), wishes.Count)) wishes.Add(wish);
            else if (knownWishes[(wish.Condition, wish.Site, wish.Target)] is var at && wishes[at].Worth < wish.Worth) wishes[at] = wish;
        }
        Wish About(Option o, long worth, Option root, int depth) => o.Rule.RequiredTag is { } tag && !identity.Tags.Contains(tag)
            ? new(Lacking + tag, null, null, 1, 0, tick, worth, o, root, depth)
            : new(ShortOf + o.Target.ResourceId, o.Route.Place, o.Target.TargetId, o.Rule.Units, o.Target.Available, known[o.Route.Place].Tick, worth, o, root, depth);
        long Direct(Option o) => Expected(self, o, Score(actor, o.Rule, tick + o.Route.Distance, o.Route.Distance, o.FamilyOverride));

        var helpful = new HashSet<string>(StringComparer.Ordinal);
        foreach (var o in blocked)
        {
            var wish = About(o, Direct(o), o, 0);
            Want(wish);
            if (wish.Worth <= 0 || !wish.Condition.StartsWith(ShortOf, StringComparison.Ordinal)) continue;
            // Looking somewhere new has even odds as well, until it has let them down. It's for the need that counts most.
            // They know that also when something else is worth more.
            elsewhere ??= new(StringComparer.Ordinal);
            string most = DominantNeedCause(actor, o.Rule, null).ReferenceId!;
            elsewhere[most] = Math.Max(elsewhere.GetValueOrDefault(most), wish.Worth * Odds(id, book, null, wish.Condition, null) / Certain);
            // If it would help another need as well, they still look for something else that does. If there's no such thing, one of them is enough.
            if (helpful.Add(o.Rule.ActionId))
                foreach (var e in o.Rule.Effects)
                    if (!HasDefinedReliefForNeed(e.NeedId, actor, identity, o.Target.ResourceId)) elsewhere.TryAdd(e.NeedId, 0);
        }
        if (book.Failures.Length > 0)
            foreach (var o in able)
                foreach (var f in Telling(mind, o.Rule.ActionId))
                    if (f.Condition.StartsWith(Tagged, StringComparison.Ordinal) && Holds(mind, f.Condition, o.Route.Place) && Odds(f.WorkedWithout, f.FailedWithout) > Odds(f.WorkedWith, f.FailedWith))
                        Want(new(f.Condition, o.Route.Place, null, 1, 0, known[o.Route.Place].Tick, Score(actor, o.Rule, tick + o.Route.Distance, o.Route.Distance, o.FamilyOverride) * 2 * Gap(f) / Certain, o, o, 0));
        if (wishes.Count == 0) return plan;

        long best = floor;
        Plan? choice = null;
        Wish? chosen = null;
        uint order = 0;
        void Consider(Option liked, Wish wish, string? why, Func<Option, (long Value, bool Proven)> judge)
        {
            foreach (var way in Ways(liked.Route, self.Place, known, id, hazardActive))
            {
                var option = ReferenceEquals(way, liked.Route) ? liked : liked with { Route = way };
                var (value, proven) = judge(option);
                uint turn = SearchOrder(id, option.Rule.ActionId + "/" + option.Target.TargetId, 0);
                bool better = value > best || value == best && choice != null && turn < order;
                // Which way they would take only matters if there's more than one.
                if (!better && !hazardActive) return;
                if (value <= 0 || tick + way.Distance + option.Rule.Duration > MaxTick || hazardActive && !HazardAllows(way, value, hereHazardScore)) continue;
                // Only what has helped before is as urgent as the need itself. A guess has to leave time for a commitment worth more.
                if (self.Goals != null && !MayStart(later(), value, way.Place, tick + way.Distance, why == "check" ? 0 : option.Rule.Duration,
                        proven ? wish.Root.Rule.Effects : [], known, actor)) continue;
                if (better)
                    (best, choice, chosen, order) = (value, new Plan(option, value) { For = wish.Root, Why = why ?? (proven ? "remedy" : "trial") }, wish, turn);
                return;
            }
        }
        string? other = WhomToAsk(mind);
        if (other != null) book = book with { Asked = [.. Recently(book.Asked), new(other, tick)] };
        var looked = new List<Wish>();
        Wish? Next()
        {
            Wish? next = null;
            foreach (var w in wishes)
                if ((next == null || w.Worth > next.Worth) && !looked.Contains(w)) next = w;
            return next;
        }
        while (looked.Count < MaxWishes && Next() is { } wish)
        {
            looked.Add(wish);
            if (other != null) book = Hear(book, id, other, wish.Condition);
            var open = book.Questions.FirstOrDefault(q => q.Condition == wish.Condition && q.SiteId == wish.Site && q.TargetId == wish.Target);
            if (open?.Trial is { DoneAt: { } done, Aside: null } trial)
            {
                // One change at a time. They go and see whether it helped, and once more when it should have.
                if (wish.Site != null && wish.Site != mind.Place && (open.SeenAt < done || tick - done >= Patience(book, trial, wish.Condition)))
                    Consider(wish.For, wish, "check", o => (wish.Worth * trial.ExpectedBps / Certain - o.Route.Distance, trial.ExpectedBps > Certain / 2));
                continue;
            }
            long Worth(Option o, out bool proven)
            {
                proven = false;
                // Taking from a target doesn't fill it.
                if (o.Target.TargetId == wish.Target) return 0;
                bool? elsewhere = Elsewhere(wish.Site, o.Route.Place);
                var record = Record(book, o.Rule.ActionId, wish.Condition, elsewhere);
                // As long as nobody knows how long it takes to show, it's at least the way there and back.
                int odds = Odds(id, book, o.Rule.ActionId, wish.Condition, elsewhere) - ByItself(book, wish.Condition,
                    UsualTime(record) ?? (Hearsay(book, o.Rule.ActionId, wish.Condition, elsewhere) is { } told ? UsualTime(told.Better, told.Ticks) : 2L * o.Route.Distance + o.Rule.Duration));
                proven = record?.Better > 0 && odds > 0;
                // They do need the strength for it.
                if (odds <= 0 || !HasStrengthFor(actor, o.Rule, tick + o.Route.Distance + o.Rule.Duration)) return 0;
                // What it costs them counts, but not what it's good for by itself. Otherwise two shortages would make each other worth more.
                return wish.Worth * odds / Certain + Math.Min(0, Score(actor, o.Rule, tick + o.Route.Distance, o.Route.Distance, o.FamilyOverride));
            }
            foreach (var o in able)
                Consider(o, wish, null, o =>
                {
                    long value = Worth(o, out bool proven);
                    // It has to work before it can help. So it's never worth more than what it's for.
                    return (value > 0 && WorksHere(self, o) is { } works ? value * works / Certain : value, proven);
                });
            if (wish.Depth + 1 < MaxWishDepth)
                foreach (var o in blocked)
                    if (Worth(o, out _) is > 0 and var value) Want(About(o, value, wish.Root, wish.Depth + 1));
        }

        // They remember what they wondered about, and what they expect from what they do now.
        var questions = new List<Question>();
        void Ask(Wish wish)
        {
            if (questions.Count >= MaxQuestions || questions.Any(q => q.Condition == wish.Condition && q.SiteId == wish.Site && q.TargetId == wish.Target)) return;
            var q = book.Questions.FirstOrDefault(q => q.Condition == wish.Condition && q.SiteId == wish.Site && q.TargetId == wish.Target)
                ?? new(wish.Condition, wish.Needed, wish.Seen, wish.SeenAt, tick) { SiteId = wish.Site, TargetId = wish.Target };
            questions.Add(q with { Needed = wish.Needed });
        }
        if (chosen != null)
        {
            Ask(chosen);
            bool? there = Elsewhere(chosen.Site, choice!.First.Route.Place);
            var (action, target) = (choice.First.Rule.ActionId, choice.First.Target.TargetId);
            // On the way there they still expect what they did when they set off.
            if (choice.Why != "check")
                choice = choice with { Try = questions[0].Trial is { DoneAt: null } t && t.ActionId == action && t.TargetId == target ? t
                    : new(action, target, Odds(id, book, action, chosen.Condition, there), tick) { Elsewhere = there } };
        }
        bool Has(Question q)
        {
            foreach (var x in questions)
                if (x.Condition == q.Condition && x.SiteId == q.SiteId && x.TargetId == q.TargetId) return true;
            return false;
        }
        void Keep(IEnumerable<Question> others)
        {
            foreach (var q in others)
                if (questions.Count < MaxQuestions && !Has(q)) questions.Add(q);
        }
        // Whatever they already did something about stays, so they learn whether it helped.
        Keep(book.Questions.Where(q => q.Trial?.DoneAt != null));
        foreach (var w in looked) Ask(w);
        if (!book.Questions.All(Has)) Keep(book.Questions.OrderByDescending(q => q.SeenAt));
        mind = mind with { Inquiry = book with { Questions = [.. questions] } };
        return choice ?? plan;
    }

    private bool ValidNotice(string[] noticed) => inquiry != null && noticed.Length <= MaxSiteTags + needs.Count && noticed.All(c => c != null &&
        (c.StartsWith(Tagged, StringComparison.Ordinal) && ModuleCatalog.ValidId(c[Tagged.Length..]) || c.StartsWith(Low, StringComparison.Ordinal) && needs.ContainsKey(c[Low.Length..]))) &&
        noticed.Distinct(StringComparer.Ordinal).Count() == noticed.Length;

    private void RestoreInquiry(InquiryRule? saved)
    {
        if (saved != null) CheckInquiry(saved);
        inquiry = saved;
    }

    private void ValidateInquiry(Mind mind)
    {
        if (mind.Inquiry is not { } book) return;
        ArgumentNullException.ThrowIfNull(book.Questions);
        ArgumentNullException.ThrowIfNull(book.Failures);
        ArgumentNullException.ThrowIfNull(book.Remedies);
        ArgumentNullException.ThrowIfNull(book.Waits);
        Require(inquiry != null && mind.RetiredAt == null && book.Questions.Length <= MaxQuestions && book.Failures.Length <= inquiry.MaxFindings && book.Remedies.Length <= inquiry.MaxFindings &&
            book.Waits.Length <= inquiry.MaxFindings, "Invalid saved inquiry limits.");
        bool Past(long at) => at >= 0 && at <= tick;
        bool Count(params int[] counts) => counts.All(n => n >= 0) && counts.Sum(n => (long)n) is > 0 and <= MaxCount;
        bool Named(string? condition, string kind) => condition != null && condition.StartsWith(kind, StringComparison.Ordinal) && ModuleCatalog.ValidId(condition[kind.Length..]);
        bool Resource(string? condition) => Named(condition, ShortOf) && resources.ContainsKey(condition![ShortOf.Length..]);
        bool Any(string? condition) => Resource(condition) || Named(condition, Tagged) || Named(condition, Lacking);
        var seen = new HashSet<(string, string?, string?)>();
        foreach (var q in book.Questions)
        {
            ArgumentNullException.ThrowIfNull(q);
            Require(seen.Add((q.Condition, q.SiteId, q.TargetId)) && Past(q.SeenAt) && Past(q.Since) && q.Needed is > 0 and <= 1_000_000 && q.Seen < q.Needed, "Invalid saved question.");
            // They only wonder about places they remember, and about what they saw there.
            var sight = mind.Sightings.FirstOrDefault(s => s.SiteId == q.SiteId);
            Require(q.TargetId != null ? Resource(q.Condition) && sight?.Tick == q.SeenAt &&
                    sight.Targets.Any(t => t.TargetId == q.TargetId && ShortOf + t.ResourceId == q.Condition && t.Available == q.Seen)
                : q.Seen == 0 && (q.SiteId == null ? Named(q.Condition, Lacking)
                    : Named(q.Condition, Tagged) && sight?.Tick == q.SeenAt && sight.Tags?.Contains(q.Condition[Tagged.Length..], StringComparer.Ordinal) == true),
                "Invalid saved question.");
            if (q.Trial is { } t)
                Require((t.By == null || inquiry!.Watch == true && t.Aside == true && q.SiteId != null && t.By != mind.Profile.ActorId && ModuleCatalog.ValidId(t.By)) &&
                    t.ActionId != null && t.TargetId != null && actions.ContainsKey(t.ActionId) && targets.ContainsKey(t.TargetId) && t.ExpectedBps is > 0 and < Certain && Past(t.ChosenAt) && t.ChosenAt >= q.Since &&
                    t.TargetId != q.TargetId && t.Elsewhere != false && (t.Elsewhere == null || q.SiteId != null) && (t.DoneAt == null ? t.Aside == null && t.SeenAt == null : t.Aside != false && Past(t.DoneAt.Value) && t.DoneAt >= t.ChosenAt &&
                        t.SeenAt >= 0 && t.SeenAt <= t.DoneAt && t.SeenAt <= q.SeenAt), "Invalid saved trial.");
        }
        Require(book.Failures.All(f => f != null && f.ActionId != null && actions.ContainsKey(f.ActionId) && (Named(f.Condition, Tagged) || Named(f.Condition, Low) && needs.ContainsKey(f.Condition[Low.Length..])) &&
                Count(f.FailedWith, f.WorkedWith, f.FailedWithout, f.WorkedWithout) && Past(f.Tick)) &&
            book.Failures.Select(f => (f.ActionId, f.Condition)).Distinct().Count() == book.Failures.Length, "Invalid saved failure finding.");
        Require(book.Remedies.All(r => r != null && (r.ActionId == null ? r.Elsewhere == null && Resource(r.Condition) : actions.ContainsKey(r.ActionId) && Any(r.Condition) && (r.Elsewhere == null || !Named(r.Condition, Lacking))) &&
                r.Elsewhere != false && Count(r.Better, r.Same) && Past(r.Tick) && r.Ticks >= 0 && r.Ticks <= (r.ActionId == null ? 0 : r.Better * r.Tick)) &&
            book.Remedies.Select(r => (r.ActionId, r.Condition, r.Elsewhere)).Distinct().Count() == book.Remedies.Length, "Invalid saved remedy finding.");
        Require(book.Waits.All(w => w != null && Any(w.Condition) && w.Better is >= 0 and <= MaxCount && w.Ticks >= 0 && w.Ticks <= 16L * MaxCost && w.Better + w.Ticks > 0 && Past(w.Tick)) &&
            book.Waits.Select(w => w.Condition).Distinct(StringComparer.Ordinal).Count() == book.Waits.Length, "Invalid saved wait finding.");
        Require(book.Heard == null || book.Heard.Length > 0 && book.Heard.Length <= inquiry!.MaxFindings && book.Heard.All(h => h != null && h.ActionId != null && actions.ContainsKey(h.ActionId) &&
                Any(h.Condition) && h.Elsewhere != false && Count(h.Better, h.Same) && h.Better > 0 && Past(h.Tick) && h.Ticks >= 0 && h.Ticks <= h.Better * h.Tick && h.Hops > 0 && h.Hops <= inquiry.TellHops &&
                ModuleCatalog.ValidId(h.From) && ModuleCatalog.ValidId(h.Source) && h.From != mind.Profile.ActorId && h.Source != mind.Profile.ActorId && h.Hops == 1 == (h.From == h.Source)) &&
            book.Heard.Select(h => (h.ActionId, h.Condition, h.Elsewhere)).Distinct().Count() == book.Heard.Length, "Invalid saved hearsay.");
        Require(book.Asked == null || inquiry!.TellHops != null && book.Asked.Length is > 0 and <= MaxAsked && book.Asked.All(a => a != null && ModuleCatalog.ValidId(a.ActorId) && a.ActorId != mind.Profile.ActorId && Past(a.Tick)) &&
            book.Asked.Select(a => a.ActorId).Distinct(StringComparer.Ordinal).Count() == book.Asked.Length, "Invalid saved list of who they asked.");
        if (book.Last is { } last)
            Require(last.ActionId != null && last.TargetId != null && actions.ContainsKey(last.ActionId) && targets.ContainsKey(last.TargetId) && Any(last.Condition) &&
                last.ExpectedBps is > 0 and < Certain && Past(last.Tick), "Invalid saved trial result.");
    }
}
