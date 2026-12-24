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

/// <summary>
/// Something that keeps an actor from what they want. For a shortage, Seen is the most that any target there with too few units had when they
/// last looked.
/// </summary>
public sealed record Question(string Condition, int Needed, int Seen, long SeenAt, long Since)
{
    public string? SiteId { get; init; }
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
    /// <summary>Whether it helped at another place where they lack the same, once they know. It counts only once.</summary>
    public bool? Helped { get; init; }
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
    // What helps is forgotten sooner than what goes with failure. Otherwise something that only seemed to help for a while keeps them from trying anything else.
    private const int MaxQuestions = 8, MaxWishes = 8, MaxWishDepth = 3, MaxCount = 64, MaxTries = 16, Certain = 10_000;
    private const string ShortOf = "short:", Tagged = "tag:", Lacking = "without:", Low = "low:";
    // Null until the host sets it, so other worlds keep their saves unchanged.
    private InquiryRule? inquiry;

    // What an actor would do if one condition didn't keep them from it.
    // Goal is what the whole thing is worth in the end.
    private sealed record Wish(string Condition, string? Site, int Needed, long Worth, long Goal, Option For, Option Root, int Depth);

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
        Remedies = Kept(s.Remedies, inquiry.MaxFindings, Evidence),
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

    // They'd rather forget what never helped than what did. Otherwise many useless things would push out the one that isn't.
    private static long Evidence(RemedyFinding r) => (r.Better > 0 ? 2 * MaxTries : 0) + r.Better + r.Same;
    // What never went wrong tells them nothing yet.
    private static long Evidence(FailureFinding f) => f.FailedWith + f.FailedWithout == 0 ? 0 : Cases(f);
    private static int Cases(FailureFinding f) => f.FailedWith + f.WorkedWith + f.FailedWithout + f.WorkedWithout;
    private static FailureFinding Halved(FailureFinding f) => Cases(f) < MaxCount ? f
        : f with { FailedWith = f.FailedWith / 2, WorkedWith = f.WorkedWith / 2, FailedWithout = f.FailedWithout / 2, WorkedWithout = f.WorkedWithout / 2 };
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

    private InquiryState Counted(InquiryState book, string? action, string condition, bool? elsewhere, bool better, long ticks = 0, bool corrects = false)
    {
        var prior = Record(book, action, condition, elsewhere);
        var (yes, no, took) = (prior?.Better ?? 0, prior?.Same ?? 0, prior?.Ticks ?? 0);
        if (corrects) no = Math.Max(0, no - 1);
        // The usual time stays the same.
        if (yes + no >= MaxTries) (yes, no, took) = (yes / 2, no / 2, yes == 0 ? 0 : took * (yes / 2) / yes);
        return book with { Remedies = Put(book.Remedies, prior, new(condition, yes + (better ? 1 : 0), no + (better ? 0 : 1), took + (better ? ticks : 0), tick)
            { ActionId = action, Elsewhere = elsewhere }, Evidence) };
    }

    // To pick one of several things at random, each as often as it's worth compared to the others: the one with the least luck divided by its worth.
    // For that, luck has to be 32 - log2 of a random number, times 65,536. This is close enough, and the same on every computer.
    private static long Luck(uint turn)
    {
        int bits = System.Numerics.BitOperations.Log2(turn | 1);
        return (33L << 16) - ((long)bits << 16) - ((long)(turn | 1) << 16 >> bits);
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
    private Mind SeeChanges(Mind mind, Sighting? before, Sighting here, bool newPlace)
    {
        var book = mind.Inquiry!;
        if (book.Questions.Length == 0) return mind;
        if (newPlace)
            foreach (var group in book.Questions.Where(q => q.Condition.StartsWith(ShortOf, StringComparison.Ordinal) && q.SiteId != here.SiteId).GroupBy(q => q.Condition))
                book = Counted(book, null, group.Key, null, here.Targets.Any(t => ShortOf + t.ResourceId == group.Key && t.Available >= group.Min(q => q.Needed) || Helps(t, group.Key)));
        // If they find something that has helped with it before, or was said to, looking around was worth it as well.
        bool Helps(SeenTarget t, string condition) => actions.Values.Any(a => a.ResourceId == t.ResourceId && t.Available >= a.Units &&
            (Record(book, a.ActionId, condition, true)?.Better > 0 || Hearsay(book, a.ActionId, condition, true) != null));
        // Once they have forgotten a place they can't compare any more.
        if (book.Questions.Any(q => q.SiteId != null && q.SiteId != here.SiteId && !mind.Sightings.Any(s => s.SiteId == q.SiteId)))
            book = book with { Questions = [.. book.Questions.Where(q => q.SiteId == null || mind.Sightings.Any(s => s.SiteId == q.SiteId))] };
        foreach (string condition in book.Questions.Where(q => q.SiteId == here.SiteId).Select(q => q.Condition).ToArray())
        {
            int i = Array.FindIndex(book.Questions, q => q.SiteId == here.SiteId && q.Condition == condition);
            var q = book.Questions[i];
            if (q.Condition.StartsWith(Tagged, StringComparison.Ordinal))
                book = Answer(book, i, here.Tags?.Contains(q.Condition[Tagged.Length..], StringComparer.Ordinal) != true, 0);
            else
                book = Answer(book, i, here.Targets.Any(t => ShortOf + t.ResourceId == q.Condition && t.Available > Short(t)), MostShort(here, q.Condition, q.Needed));
            // One target that has more than before is enough, also if another one has less. If it had enough before, more of it changes nothing.
            int Short(SeenTarget t) => before?.Targets.FirstOrDefault(x => x.TargetId == t.TargetId) is not { } was ? 0
                : was.Available < q.Needed ? was.Available : int.MaxValue;
        }
        return mind with { Inquiry = book };
    }

    // The most that a target with too few units has. Null if there's none.
    private static int? MostShort(Sighting place, string shortage, int needed) =>
        place.Targets.Where(t => ShortOf + t.ResourceId == shortage && t.Available < needed).Select(t => (int?)t.Available).Max();

    private static InquiryState With(InquiryState book, int at, Question? q)
    {
        var all = book.Questions.ToList();
        if (q == null) all.RemoveAt(at);
        else all[at] = q;
        return book with { Questions = [.. all] };
    }

    // They look at one of their questions again. Without anything left to see it's gone.
    private InquiryState Answer(InquiryState book, int at, bool better, int? seen)
    {
        var q = book.Questions[at];
        if (!better && seen == null) return With(book, at, null);
        // What they do for another reason goes on anyway, so how things are meanwhile is how they are by themselves.
        if (q.Trial is not { DoneAt: not null, Aside: null }) book = book with { Waits = Waited(book.Waits, q.Condition, better, tick - q.SeenAt) };
        if (q.Trial is { DoneAt: { } done } trial && (better || tick - done >= Patience(book, trial, q.Condition)))
        {
            book = Settled(book, q, better, tick - trial.SeenAt!.Value) with
            {
                Last = trial.Aside == true ? book.Last : new(trial.ActionId, trial.TargetId, q.Condition, trial.ExpectedBps, better, tick)
            };
            q = q with { Trial = null };
        }
        return With(book, at, better ? null : q with { Seen = seen!.Value, SeenAt = tick });
    }

    // What somebody did counts once, however many places they lack the same at. If it helps at one of them later, they correct it.
    private InquiryState Settled(InquiryState book, Question q, bool better, long ticks = 0)
    {
        var trial = q.Trial!;
        if (trial.Helped == true || trial.Helped == false && !better) return book;
        book = Counted(book, trial.ActionId, q.Condition, trial.Elsewhere, better, ticks, trial.Helped == false);
        for (int i = 0; i < book.Questions.Length; i++)
            if (book.Questions[i] is { Trial: { } also } x && x.Condition == q.Condition && x.SiteId != q.SiteId && also.DoneAt == trial.DoneAt && also.By == trial.By && Same(also, trial.ActionId, trial.Elsewhere))
                book = With(book, i, x with { Trial = also with { Helped = better } });
        return book;
    }

    // Whether they have what they lacked doesn't depend on a place.
    private Mind CheckLacking(Mind mind, ActorIdentity identity)
    {
        if (mind.Inquiry is not { } book || !book.Questions.Any(q => q.SiteId == null)) return mind;
        foreach (string condition in book.Questions.Where(q => q.SiteId == null).Select(q => q.Condition).ToArray())
            book = Answer(book, Array.FindIndex(book.Questions, q => q.SiteId == null && q.Condition == condition), identity.Tags.Contains(condition[Lacking.Length..], StringComparer.Ordinal), 0);
        return mind with { Inquiry = book };
    }

    // What they notice about themselves and the place while they do something.
    private string[]? Noticed(Mind mind)
    {
        if (inquiry == null) return null;
        var tags = mind.Sightings.FirstOrDefault(s => s.SiteId == mind.Place)?.Tags ?? [];
        return [.. tags.Select(t => Tagged + t), .. actors[mind.Profile.ActorId].Levels.Where(l => IsLow(mind, l)).Select(l => Low + l.NeedId)];
    }

    private bool IsLow(Mind mind, LevelState level) => Level(level, tick) * 100 < needs[level.NeedId].Capacity * mind.Profile.Threshold;

    // They keep count from the first time they notice something, so they know what's different once it goes wrong. As long as nothing did,
    // that only takes up free space.
    // If they only see it happen, they can't tell what the other one lacked.
    private Mind NoteOutcome(Mind mind, string action, bool worked, string[]? noticed, bool seen = false)
    {
        if (inquiry == null || noticed == null) return mind;
        var book = mind.Inquiry ?? new([], [], [], []);
        var failures = book.Failures;
        foreach (var f in book.Failures.Where(f => f.ActionId == action && (!seen || f.Condition.StartsWith(Tagged, StringComparison.Ordinal))))
        {
            var halved = Halved(f);
            failures = Put(failures, f, (noticed.Contains(f.Condition, StringComparer.Ordinal), worked) switch
            {
                (true, true) => halved with { WorkedWith = halved.WorkedWith + 1, Tick = tick },
                (true, false) => halved with { FailedWith = halved.FailedWith + 1, Tick = tick },
                (false, true) => halved with { WorkedWithout = halved.WorkedWithout + 1, Tick = tick },
                _ => halved with { FailedWithout = halved.FailedWithout + 1, Tick = tick }
            }, Evidence);
        }
        // Everything they did before was without what they notice for the first time. Once they had to let findings go, they can't be sure of that.
        (int Failed, int Worked) Before(string kind)
        {
            if (book.Failures.Length >= inquiry.MaxFindings || book.Failures.FirstOrDefault(f => f.ActionId == action && f.Condition.StartsWith(kind, StringComparison.Ordinal)) is not { } f) return (0, 0);
            f = Halved(f);
            return (f.FailedWith + f.FailedWithout, f.WorkedWith + f.WorkedWithout);
        }
        // Findings about a tag also count what they saw others do. How they felt themselves says nothing about others.
        var (own, all) = inquiry.Watch == true ? (Before(Low), Before(Tagged)) : (Before(""), Before(""));
        if (all == default) all = own;
        foreach (string condition in noticed)
            if (!failures.Any(f => f.ActionId == action && f.Condition == condition) && (!worked || failures.Length < inquiry.MaxFindings))
            {
                var (failed, went) = condition.StartsWith(Low, StringComparison.Ordinal) ? own : all;
                failures = Put(failures, null, new(action, condition, worked ? 0 : 1, worked ? 1 : 0, failed, went, tick), Evidence);
            }
        return ReferenceEquals(failures, book.Failures) ? mind : mind with { Inquiry = book with { Failures = failures } };
    }

    // Whatever they do can matter for everything they wonder about, also if they did it for another reason.
    private Mind NoteTrial(Mind mind, string action, string target, bool worked)
    {
        if (mind.Inquiry is not { Questions.Length: > 0 } book) return mind;
        for (int i = 0; i < book.Questions.Length; i++)
        {
            var q = book.Questions[i];
            bool? elsewhere = Elsewhere(q.SiteId, mind.Place);
            if (q.Trial is { DoneAt: null } mine && mine.ActionId == action && mine.TargetId == target)
                book = With(book, i, q with { Trial = worked ? mine with { DoneAt = tick, SeenAt = q.SeenAt } : null });
            // Doing the same again doesn't start over. Otherwise it would count whenever things got better, and never when they didn't.
            else if (worked && !Takes(actions[action], mind.Place, q.Condition, q.SiteId) && !(q.Trial is { DoneAt: not null } was && (was.Aside == null || Same(was, action, elsewhere))))
            {
                book = LetGo(book, q, action, elsewhere);
                book = With(book, i, q with { Trial = new(action, target, Odds(mind.Profile.ActorId, book, action, q.Condition, elsewhere), tick) { Elsewhere = elsewhere, DoneAt = tick, SeenAt = q.SeenAt, Aside = true } });
            }
        }
        return mind with { Inquiry = book };
    }

    // Whoever takes something at a place doesn't fill what's short there.
    private static bool Takes(ActionRule rule, string place, string condition, string? site) => place == site && ShortOf + rule.ResourceId == condition;

    // They set off to try something for the first of their questions.
    private Mind StartTrial(Mind mind, Trial trial)
    {
        var first = mind.Inquiry!.Questions[0];
        return mind with { Inquiry = With(LetGo(mind.Inquiry, first, trial.ActionId, trial.Elsewhere), 0, first with { Trial = trial }) };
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
            ? Settled(book, q, false) : book;

    private static bool? Elsewhere(string? site, string place) => site == null || site == place ? null : true;

    // Whether something about a place could be to blame for a failure.
    private static bool Suspects(InquiryState? book) => book?.Failures.Any(f => f.Condition.StartsWith(Tagged, StringComparison.Ordinal) && Gap(f) >= Certain / 4) == true;

    // The conditions that make a clear difference for an action.
    private static IEnumerable<FailureFinding> Telling(Mind mind, string action) =>
        mind.Inquiry?.Failures.Where(f => f.ActionId == action && Gap(f) >= Certain / 4) ?? [];

    private static int Gap(FailureFinding f) => Math.Abs(Odds(f.WorkedWith, f.FailedWith) - Odds(f.WorkedWithout, f.FailedWithout));

    private bool Holds(Mind mind, string condition, string place) => condition.StartsWith(Tagged, StringComparison.Ordinal)
        ? mind.Sightings.FirstOrDefault(s => s.SiteId == place)?.Tags?.Contains(condition[Tagged.Length..], StringComparer.Ordinal) == true
        : actors[mind.Profile.ActorId].Levels.Any(l => l.NeedId == condition[Low.Length..] && IsLow(mind, l));

    // How likely an action works in the situation they'd find. Null if they don't see what it depends on.
    // As long as it could be one thing or another, they give it a try when one of them isn't there. That tells them more.
    // They start with how often it works at this very target, and then ask how much better or worse this situation is than usual.
    // So a bad target doesn't spoil a good one next to it, and failures in the cold don't keep them away once it's warm.
    private int? WorksHere(Mind mind, Option option)
    {
        int? best = null;
        Experience? own = null;
        foreach (var f in Telling(mind, option.Rule.ActionId))
        {
            own ??= mind.Experience.FirstOrDefault(e => e.TargetId == option.Target.TargetId && e.ActionId == option.Rule.ActionId && e.Version == option.Rule.Version)
                ?? new(option.Rule.ActionId, option.Rule.Version, option.Target.TargetId, 0, 0);
            var (worked, failed) = Holds(mind, f.Condition, option.Route.Place) ? (f.WorkedWith, f.FailedWith) : (f.WorkedWithout, f.FailedWithout);
            int odds = Math.Min(Certain, Odds(own.Wins, own.Losses) * Odds(worked, failed) / Odds(f.WorkedWith + f.WorkedWithout, f.FailedWith + f.FailedWithout));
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
        var knownWishes = new Dictionary<(string, string?), int>();

        void Want(Wish wish)
        {
            if (wish.Worth <= floor) return;
            // As long as they wouldn't go there anyway, there's no point in doing something about it.
            if (hazardActive && !HazardAllows(wish.For.Route.Place, wish.Worth, known, hereHazardScore, routes, id)) return;
            if (knownWishes.TryAdd((wish.Condition, wish.Site), wishes.Count)) wishes.Add(wish);
            else if (knownWishes[(wish.Condition, wish.Site)] is var at && wishes[at].Worth < wish.Worth) wishes[at] = wish;
        }
        Wish About(Option o, long worth, Wish? parent) => o.Rule.RequiredTag is { } tag && !identity.Tags.Contains(tag)
            ? new(Lacking + tag, null, 1, worth, parent?.Goal ?? worth, o, parent?.Root ?? o, (parent?.Depth ?? -1) + 1)
            : new(ShortOf + o.Target.ResourceId, o.Route.Place, o.Rule.Units, worth, parent?.Goal ?? worth, o, parent?.Root ?? o, (parent?.Depth ?? -1) + 1);
        var lately = new Dictionary<string, long>(StringComparer.Ordinal);
        string Need(Option root) => DominantNeedCause(actor, root.Rule, null).ReferenceId!;
        long Direct(Option o) => Expected(self, o, Score(actor, o.Rule, tick + o.Route.Distance, o.Route.Distance, o.FamilyOverride));

        var helpful = new HashSet<string>(StringComparer.Ordinal);
        // What it's worth to look somewhere new for a need, and how likely they think it is to help.
        var looking = new Dictionary<string, (long Worth, int Odds)>(StringComparer.Ordinal);
        foreach (var o in blocked)
        {
            var wish = About(o, Direct(o), null);
            Want(wish);
            if (wish.Worth <= 0 || !wish.Condition.StartsWith(ShortOf, StringComparison.Ordinal)) continue;
            // Looking somewhere new has even odds as well, until it has let them down. It's for the need that counts most.
            // They know that also when something else is worth more.
            elsewhere ??= new(StringComparer.Ordinal);
            string most = Need(o);
            int odds = Odds(id, book, null, wish.Condition, null);
            if (!looking.TryGetValue(most, out var before) || before.Worth * before.Odds < wish.Worth * odds) looking[most] = (wish.Worth, odds);
            elsewhere[most] = 0;
            // If it would help another need as well, they still look for something else that does. If there's no such thing, one of them is enough.
            if (helpful.Add(o.Rule.ActionId))
                foreach (var e in o.Rule.Effects)
                    if (!HasDefinedReliefForNeed(e.NeedId, actor, identity, o.Target.ResourceId)) elsewhere.TryAdd(e.NeedId, 0);
        }
        if (Suspects(book))
            foreach (var o in able)
                foreach (var f in Telling(mind, o.Rule.ActionId))
                    if (f.Condition.StartsWith(Tagged, StringComparison.Ordinal) && Holds(mind, f.Condition, o.Route.Place) && Odds(f.WorkedWithout, f.FailedWithout) > Odds(f.WorkedWith, f.FailedWith))
                    {
                        long worth = Score(actor, o.Rule, tick + o.Route.Distance, o.Route.Distance, o.FamilyOverride) * 2 * Gap(f) / Certain;
                        Want(new(f.Condition, o.Route.Place, 1, worth, worth, o, o, 0));
                    }
        if (wishes.Count == 0 && elsewhere == null) return plan;

        long best = floor;
        Plan? choice = null;
        Wish? chosen = null;
        uint order = 0;
        // Once their list is full, they can't tell what they never tried from what they have forgotten. If they always took the best of it, they'd only ever
        // try the cheapest and nearest things again. So they pick one at random. The more it's worth, the more likely it is.
        bool full = book.Remedies.Length >= inquiry!.MaxFindings, guessed = false;
        (long Luck, long Value, uint Turn, Plan Plan, Wish Wish)? guess = null;
        var ideas = new List<(Option Liked, Wish Wish, string? Why, Func<Option, (long Value, bool Proven, long Chance)> Judge)>();
        void Consider(Option liked, Wish wish, string? why, Func<Option, (long Value, bool Proven, long Chance)> judge, long boost)
        {
            foreach (var way in Ways(liked.Route, self.Place, known, id, hazardActive))
            {
                var option = ReferenceEquals(way, liked.Route) ? liked : liked with { Route = way };
                var (value, proven, _) = judge(option);
                value = value * boost / Certain;
                uint turn = SearchOrder(id, option.Rule.ActionId + "/" + option.Target.TargetId, lately[wish.Condition]);
                bool better = value > best || value == best && choice != null && turn < order;
                bool unknown = full && why == null && value > floor && Record(book, option.Rule.ActionId, wish.Condition, Elsewhere(wish.Site, way.Place)) == null;
                // Which way they would take only matters if there's more than one.
                if (!better && !unknown && !hazardActive) return;
                if (value <= 0 || tick + way.Distance + option.Rule.Duration > MaxTick || hazardActive && !HazardAllows(way, value, hereHazardScore)) continue;
                // Only what has helped before is as urgent as the need itself. A guess has to leave time for a commitment worth more.
                if (self.Goals != null && !MayStart(later(), value, way.Place, tick + way.Distance, why == "check" ? 0 : option.Rule.Duration,
                        proven ? wish.Root.Rule.Effects : [], known, actor)) continue;
                if (!better && !unknown) return;
                var idea = new Plan(option, value) { For = wish.Root, Why = why ?? (proven ? "remedy" : "trial") };
                if (better) (best, choice, chosen, order, guessed) = (value, idea, wish, turn, unknown);
                // It's about what they do, not where. Many places to do the same thing don't make it more likely.
                if (unknown && Luck(SearchOrder(id, option.Rule.ActionId + "/" + wish.Condition, lately[wish.Condition])) is var luck &&
                    (guess is not { } g || ((Int128)luck * g.Value).CompareTo((Int128)g.Luck * value) is var sooner && (sooner < 0 || sooner == 0 && turn < g.Turn)))
                    guess = (luck, value, turn, idea, wish);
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
            // They pick anew after each result. If there are more things to try than they can remember, they don't go round in circles that way.
            lately.TryAdd(wish.Condition, book.Remedies.Where(r => r.Condition == wish.Condition).Select(r => r.Tick).DefaultIfEmpty().Max());
            var open = book.Questions.FirstOrDefault(q => q.Condition == wish.Condition && q.SiteId == wish.Site);
            if (open?.Trial is { DoneAt: { } done, Aside: null } trial)
            {
                // One change at a time. They go and see whether it helped, and once more when it should have.
                if (wish.Site != null && wish.Site != mind.Place && (open.SeenAt < done || tick - done >= Patience(book, trial, wish.Condition)))
                    ideas.Add((wish.For, wish, "check", o => (wish.Worth * trial.ExpectedBps / Certain - o.Route.Distance, trial.ExpectedBps > Certain / 2, trial.ExpectedBps)));
                continue;
            }
            long Worth(Option o, out bool proven, out int chance)
            {
                (proven, chance) = (false, 0);
                if (Takes(o.Rule, o.Route.Place, wish.Condition, wish.Site)) return 0;
                bool? elsewhere = Elsewhere(wish.Site, o.Route.Place);
                var record = Record(book, o.Rule.ActionId, wish.Condition, elsewhere);
                chance = Odds(id, book, o.Rule.ActionId, wish.Condition, elsewhere);
                // As long as nobody knows how long it takes to show, it's at least the way there and back.
                int odds = chance - ByItself(book, wish.Condition,
                    UsualTime(record) ?? (Hearsay(book, o.Rule.ActionId, wish.Condition, elsewhere) is { } told ? UsualTime(told.Better, told.Ticks) : 2L * o.Route.Distance + o.Rule.Duration));
                proven = record?.Better > 0 && odds > 0;
                // They do need the strength for it.
                if (odds <= 0 || !HasStrengthFor(actor, o.Rule, tick + o.Route.Distance + o.Rule.Duration)) return 0;
                // What it costs them counts, but not what it's good for by itself. Otherwise two shortages would make each other worth more.
                return wish.Worth * odds / Certain + Math.Min(0, Score(actor, o.Rule, tick + o.Route.Distance, o.Route.Distance, o.FamilyOverride));
            }
            foreach (var o in able)
                ideas.Add((o, wish, null, o =>
                {
                    long value = Worth(o, out bool proven, out int chance);
                    // It has to work before it can help. As long as that's as likely as not, they don't doubt it. And it's never worth more than what it's for.
                    return value > 0 && WorksHere(self, o) is < Certain / 2 and { } works ? (value * 2 * works / Certain, proven, 2L * chance * works / Certain) : (value, proven, chance);
                }));
            if (wish.Depth + 1 < MaxWishDepth)
                foreach (var o in blocked)
                    if (Worth(o, out _, out _) is > 0 and var value) Want(About(o, value, wish));
        }

        // While a need is at 0, the best idea they have about it counts at least like one with even odds, however often they have been let
        // down, and the others in proportion. Otherwise some small wish would always come first in the end, and they'd never find out.
        var chances = new Dictionary<string, long>(StringComparer.Ordinal);
        bool desperate = actor.Levels.Any(l => Level(l, tick) == 0);
        if (desperate && looking.Count > 0 && NextExplorableRoute(id, routes, known, hazardActive) != null)
            foreach (var (need, (_, odds)) in looking) chances[need] = odds;
        foreach (var (liked, wish, _, judge) in ideas)
            if (desperate && judge(liked) is (> 0, _, var chance)) chances[Need(wish.Root)] = Math.Max(chances.GetValueOrDefault(Need(wish.Root)), Math.Max(1, chance * wish.Worth / wish.Goal));
        long Boost(string need) => chances.TryGetValue(need, out long chance) && chance < Certain / 2 && HelpsAtZero(actor, [new(need, 1)]) &&
            !able.Any(o => o.Rule.Effects.Any(e => e.NeedId == need && e.Delta > 0) && Direct(o) > 0) ? Certain * (Certain / 2) / chance : Certain;
        foreach (var (liked, wish, why, judge) in ideas) Consider(liked, wish, why, judge, Boost(Need(wish.Root)));
        if (guessed) (_, _, _, choice, chosen) = guess!.Value;
        if (elsewhere != null)
            foreach (var (need, (worth, odds)) in looking) elsewhere[need] = worth * odds / Certain * Boost(need) / Certain;
        if (wishes.Count == 0) return plan;

        // They remember what they wondered about, and what they expect from what they do now.
        var questions = new List<Question>();
        void Ask(Wish wish)
        {
            if (questions.Count >= MaxQuestions || questions.Any(q => q.Condition == wish.Condition && q.SiteId == wish.Site)) return;
            var q = book.Questions.FirstOrDefault(q => q.Condition == wish.Condition && q.SiteId == wish.Site)
                ?? new(wish.Condition, wish.Needed, 0, wish.Site == null ? tick : known[wish.Site].Tick, tick) { SiteId = wish.Site };
            questions.Add(q with { Needed = wish.Needed, Seen = wish.Condition.StartsWith(ShortOf, StringComparison.Ordinal) ? MostShort(known[wish.Site!], wish.Condition, wish.Needed)!.Value : 0 });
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
                if (x.Condition == q.Condition && x.SiteId == q.SiteId) return true;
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
        bool Count(int max, params int[] counts) => counts.All(n => n >= 0) && counts.Sum(n => (long)n) is > 0 and var sum && sum <= max;
        bool Named(string? condition, string kind) => condition != null && condition.StartsWith(kind, StringComparison.Ordinal) && ModuleCatalog.ValidId(condition[kind.Length..]);
        bool Resource(string? condition) => Named(condition, ShortOf) && resources.ContainsKey(condition![ShortOf.Length..]);
        bool Any(string? condition) => Resource(condition) || Named(condition, Tagged) || Named(condition, Lacking);
        var seen = new HashSet<(string, string?)>();
        foreach (var q in book.Questions)
        {
            ArgumentNullException.ThrowIfNull(q);
            Require(seen.Add((q.Condition, q.SiteId)) && Past(q.SeenAt) && Past(q.Since) && q.Needed is > 0 and <= 1_000_000, "Invalid saved question.");
            // They only wonder about places they remember, and about what they saw there.
            var sight = mind.Sightings.FirstOrDefault(s => s.SiteId == q.SiteId);
            Require(Resource(q.Condition) ? sight?.Tick == q.SeenAt && MostShort(sight, q.Condition, q.Needed) == q.Seen
                : q.Seen == 0 && (q.SiteId == null ? Named(q.Condition, Lacking)
                    : Named(q.Condition, Tagged) && sight?.Tick == q.SeenAt && sight.Tags?.Contains(q.Condition[Tagged.Length..], StringComparer.Ordinal) == true),
                "Invalid saved question.");
            if (q.Trial is { } t)
                Require((t.By == null || inquiry!.Watch == true && t.Aside == true && q.SiteId != null && t.By != mind.Profile.ActorId && ModuleCatalog.ValidId(t.By)) &&
                    t.ActionId != null && t.TargetId != null && actions.ContainsKey(t.ActionId) && targets.ContainsKey(t.TargetId) && t.ExpectedBps is > 0 and < Certain && Past(t.ChosenAt) && t.ChosenAt >= q.Since &&
                    t.Elsewhere != false && (t.Elsewhere == null || q.SiteId != null) && (t.DoneAt == null ? t.Aside == null && t.SeenAt == null && t.Helped == null : t.Aside != false && Past(t.DoneAt.Value) && t.DoneAt >= t.ChosenAt &&
                        t.SeenAt >= 0 && t.SeenAt <= t.DoneAt && t.SeenAt <= q.SeenAt), "Invalid saved trial.");
        }
        Require(book.Failures.All(f => f != null && f.ActionId != null && actions.ContainsKey(f.ActionId) && (Named(f.Condition, Tagged) || Named(f.Condition, Low) && needs.ContainsKey(f.Condition[Low.Length..])) &&
                Count(MaxCount, f.FailedWith, f.WorkedWith, f.FailedWithout, f.WorkedWithout) && Past(f.Tick)) &&
            book.Failures.Select(f => (f.ActionId, f.Condition)).Distinct().Count() == book.Failures.Length, "Invalid saved failure finding.");
        Require(book.Remedies.All(r => r != null && (r.ActionId == null ? r.Elsewhere == null && Resource(r.Condition) : actions.ContainsKey(r.ActionId) && Any(r.Condition) && (r.Elsewhere == null || !Named(r.Condition, Lacking))) &&
                r.Elsewhere != false && Count(MaxTries, r.Better, r.Same) && Past(r.Tick) && r.Ticks >= 0 && r.Ticks <= (r.ActionId == null ? 0 : r.Better * r.Tick)) &&
            book.Remedies.Select(r => (r.ActionId, r.Condition, r.Elsewhere)).Distinct().Count() == book.Remedies.Length, "Invalid saved remedy finding.");
        Require(book.Waits.All(w => w != null && Any(w.Condition) && w.Better is >= 0 and <= MaxCount && w.Ticks >= 0 && w.Ticks <= 16L * MaxCost && w.Better + w.Ticks > 0 && Past(w.Tick)) &&
            book.Waits.Select(w => w.Condition).Distinct(StringComparer.Ordinal).Count() == book.Waits.Length, "Invalid saved wait finding.");
        Require(book.Heard == null || book.Heard.Length > 0 && book.Heard.Length <= inquiry!.MaxFindings && book.Heard.All(h => h != null && h.ActionId != null && actions.ContainsKey(h.ActionId) &&
                Any(h.Condition) && h.Elsewhere != false && Count(MaxTries, h.Better, h.Same) && h.Better > 0 && Past(h.Tick) && h.Ticks >= 0 && h.Ticks <= h.Better * h.Tick && h.Hops > 0 && h.Hops <= inquiry.TellHops &&
                ModuleCatalog.ValidId(h.From) && ModuleCatalog.ValidId(h.Source) && h.From != mind.Profile.ActorId && h.Source != mind.Profile.ActorId && h.Hops == 1 == (h.From == h.Source)) &&
            book.Heard.Select(h => (h.ActionId, h.Condition, h.Elsewhere)).Distinct().Count() == book.Heard.Length, "Invalid saved hearsay.");
        Require(book.Asked == null || inquiry!.TellHops != null && book.Asked.Length is > 0 and <= MaxAsked && book.Asked.All(a => a != null && ModuleCatalog.ValidId(a.ActorId) && a.ActorId != mind.Profile.ActorId && Past(a.Tick)) &&
            book.Asked.Select(a => a.ActorId).Distinct(StringComparer.Ordinal).Count() == book.Asked.Length, "Invalid saved list of who they asked.");
        if (book.Last is { } last)
            Require(last.ActionId != null && last.TargetId != null && actions.ContainsKey(last.ActionId) && targets.ContainsKey(last.TargetId) && Any(last.Condition) &&
                last.ExpectedBps is > 0 and < Certain && Past(last.Tick), "Invalid saved trial result.");
    }
}
