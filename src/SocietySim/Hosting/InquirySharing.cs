namespace SocietySim.Hosting;

/// <summary>
/// What somebody else told them helps against a condition. From told them, Source found it out, and Hops is how many times it was told.
/// It's kept apart from what they found out themselves, and nothing is ever added up.
/// </summary>
public sealed record HeardFinding(string Condition, string ActionId, int Better, int Same, long Ticks, string From, string Source, int Hops, long Tick)
{
    public bool? Elsewhere { get; init; }
}
public sealed record AskedActor(string ActorId, long Tick);

internal sealed partial class Behavior
{
    private const int MaxHops = 3, MaxAsked = 8, MaxHearsay = 4, MaxWitnesses = 8;

    // Whether somebody who's at a place has an eye for what goes on there.
    private bool Attentive(string actor) => !HasSustainedOccupancy(actor) && NetworkTransit?.Invoke(actor) != true;

    // Whoever is there sees what somebody does and whether it works, but not what they need or how they feel.
    private void LetOthersSee(string who, string place, string action, string target, bool worked, string[]? noticed)
    {
        if (inquiry?.Watch != true) return;
        var witnesses = Witnesses(who, place);
        if (witnesses.Count == 0) return;
        var visible = noticed?.Where(c => c.StartsWith(Tagged, StringComparison.Ordinal)).ToArray();
        foreach (string other in witnesses)
        {
            var before = minds[other];
            var mind = visible == null ? before : NoteOutcome(before, action, worked, visible, seen: true);
            if (worked) mind = Watch(mind, who, action, target);
            if (!ReferenceEquals(mind, before)) minds[other] = mind;
        }
    }

    // In a crowd nobody is seen by everyone. Who looks changes with the tick, so nobody always misses out.
    private List<string> Witnesses(string who, string place)
    {
        string[] crowd = Crowd(place);
        var witnesses = new List<string>(Math.Min(crowd.Length, MaxWitnesses));
        if (crowd.Length == 0) return witnesses;
        int first = (int)(SearchOrder(who, place, tick) % (uint)crowd.Length);
        for (int i = 0; i < crowd.Length && witnesses.Count < MaxWitnesses; i++)
            if (crowd[(first + i) % crowd.Length] is var x && x != who && minds[x].Inquiry != null && Attentive(x)) witnesses.Add(x);
        return witnesses;
    }

    // They follow one case until something shows, or should have. Otherwise a busy place would only ever count the lucky ones.
    private Mind Watch(Mind mind, string who, string action, string target)
    {
        var book = mind.Inquiry!;
        Question[]? questions = null;
        for (int i = 0; i < book.Questions.Length; i++)
        {
            var q = book.Questions[i];
            if (!Follows(book, q, who, action, mind.Place)) continue;
            bool? elsewhere = Elsewhere(q.SiteId, mind.Place);
            questions ??= [.. book.Questions];
            questions[i] = q with { Trial = new(action, target, Odds(mind.Profile.ActorId, book, action, q.Condition, elsewhere), tick)
                { Elsewhere = elsewhere, DoneAt = tick, SeenAt = q.SeenAt, Aside = true, By = who } };
        }
        return questions == null ? mind : mind with { Inquiry = book with { Questions = questions } };
    }

    private bool Follows(InquiryState book, Question q, string who, string action, string place)
    {
        // What others do doesn't change what they have themselves.
        if (q.SiteId == null || Takes(actions[action], place, q.Condition, q.SiteId)) return false;
        if (q.Trial is not { } now) return true;
        if (now is not { DoneAt: { } done, Aside: true }) return false;
        if (tick - done >= Patience(book, now, q.Condition)) return true;
        // Of all they see at once, they follow what they know least about.
        if (now.By == null || done != tick) return false;
        int order = Known(action, Elsewhere(q.SiteId, place)) - Known(now.ActionId, now.Elsewhere);
        if (order == 0) order = string.CompareOrdinal(action, now.ActionId);
        return (order == 0 ? string.CompareOrdinal(who, now.By) : order) < 0;

        int Known(string what, bool? elsewhere) => Record(book, what, q.Condition, elsewhere) is { } r ? r.Better + r.Same : 0;
    }

    // They ask whom they trust most, one at a time, and nobody again before something new can have happened.
    private string? WhomToAsk(Mind mind)
    {
        if (inquiry!.TellHops == null) return null;
        var asked = Recently(mind.Inquiry?.Asked);
        if (asked.Length >= MaxAsked) return null;
        string id = mind.Profile.ActorId;
        string? best = null;
        int most = 0;
        // In order of their names, so the first of those they trust the same stays.
        foreach (string x in Crowd(mind.Place))
            if (x != id && Trust(id, x) is var trust && (best == null || trust > most) && !Asked(x) && Attentive(x)) (best, most) = (x, trust);
        return best;

        bool Asked(string actor)
        {
            foreach (var a in asked)
                if (a.ActorId == actor) return true;
            return false;
        }
    }

    private AskedActor[] Recently(AskedActor[]? asked) =>
        asked == null ? [] : asked.All(a => tick - a.Tick < inquiry!.WithinTicks) ? asked : [.. asked.Where(a => tick - a.Tick < inquiry!.WithinTicks)];

    private InquiryState Hear(InquiryState book, string who, string other, string condition)
    {
        if (!minds[other].Profile.Share || Tells(minds[other], who, condition) is not { } told) return book;
        var prior = Hearsay(book, told.ActionId, condition, told.Elsewhere);
        // Closer to the source is better, and whoever told them may have learned more since.
        if (prior != null && prior.From != other && prior.Hops <= told.Hops) return book;
        return book with { Heard = Put(book.Heard ?? [], prior, told, h => h.Better + h.Same) };
    }

    // What they believe in most. If nothing has helped, they say nothing.
    private HeardFinding? Tells(Mind mind, string listener, string condition)
    {
        if (mind.Inquiry is not { } book) return null;
        string id = mind.Profile.ActorId;
        HeardFinding? told = null;
        int most = 0;
        foreach (var r in book.Remedies)
            if (r.ActionId != null && r.Condition == condition && r.Better > 0 && Believed(r.ActionId, r.Elsewhere, r.Better, r.Ticks))
                told = new(condition, r.ActionId, r.Better, r.Same, r.Ticks, id, id, 1, tick) { Elsewhere = r.Elsewhere };
        // Whoever has tried it themselves goes by that. And nobody needs to hear what they found out themselves.
        foreach (var h in book.Heard ?? [])
            if (h.Condition == condition && h.Hops < inquiry!.TellHops && h.Source != listener && Record(book, h.ActionId, condition, h.Elsewhere) == null && Believed(h.ActionId, h.Elsewhere, h.Better, h.Ticks))
                told = h with { From = id, Hops = h.Hops + 1, Tick = tick };
        return told;

        // More than anything before. If it's the same, the order of the names decides, and what helped right there comes first.
        bool Believed(string action, bool? elsewhere, int better, long ticks)
        {
            int belief = Odds(id, book, action, condition, elsewhere) - ByItself(book, condition, UsualTime(better, ticks));
            int order = belief - most;
            if (order == 0 && told != null) order = string.CompareOrdinal(told.ActionId, action);
            if (order == 0 && told != null) order = told.Elsewhere == true ? 1 : 0;
            if (order <= 0) return false;
            most = belief;
            return true;
        }
    }

    private static HeardFinding? Hearsay(InquiryState book, string? action, string condition, bool? elsewhere)
    {
        if (book.Heard == null) return null;
        foreach (var h in book.Heard)
            if (h.ActionId == action && h.Condition == condition && h.Elsewhere == elsewhere) return h;
        return null;
    }

    // How likely they think it is to help. What they heard counts like a few cases of their own at most, less with less trust and each time
    // it was told. Never tried and never heard of means even odds.
    private int Odds(string who, InquiryState book, string? action, string condition, bool? elsewhere)
    {
        var own = Record(book, action, condition, elsewhere);
        long yes = 100L * (own?.Better ?? 0), no = 100L * (own?.Same ?? 0);
        if (Hearsay(book, action, condition, elsewhere) is { } heard)
        {
            long cases = heard.Better + heard.Same, counts = Math.Min(100 * cases, MaxHearsay * Math.Clamp(Trust(who, heard.From), 0, 100) / heard.Hops);
            yes += counts * heard.Better / cases;
            no += counts * heard.Same / cases;
        }
        return (int)(Certain * (yes + 100) / (yes + no + 200));
    }

    // Without the setting nobody follows others, or knows anything from them.
    private InquiryState Shared(InquiryState book) => book with
    {
        Questions = inquiry!.Watch == true ? book.Questions : [.. book.Questions.Select(q => q.Trial?.By == null ? q : q with { Trial = null })],
        Heard = book.Heard?.Where(h => h.Hops <= inquiry.TellHops).ToArray() is { Length: > 0 } heard ? Kept(heard, inquiry.MaxFindings, h => h.Better + h.Same) : null,
        Asked = inquiry.TellHops == null ? null : book.Asked
    };
}
