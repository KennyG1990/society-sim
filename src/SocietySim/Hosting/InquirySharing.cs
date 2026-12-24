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
    private const int MaxHops = 3, MaxAsked = 8, MaxHearsay = 4;

    // Those who are at a place and have an eye for what goes on there.
    private IEnumerable<string> Present(string place, string except)
    {
        EnsureOccupantsIndex();
        return (occupants!.GetValueOrDefault(place) ?? []).Where(x => x != except && !HasSustainedOccupancy(x) && NetworkTransit?.Invoke(x) != true);
    }

    // Whoever is there sees what somebody does and whether it works, but not what they need or how they feel.
    private void LetOthersSee(string who, string place, string action, string target, bool worked, string[]? noticed)
    {
        if (inquiry?.Watch != true) return;
        foreach (string other in Present(place, who).Where(x => minds[x].Inquiry != null).ToArray())
        {
            var mind = noticed == null ? minds[other] : NoteOutcome(minds[other], action, worked, noticed, seen: true);
            minds[other] = worked ? Watch(mind, who, action, target) : mind;
        }
    }

    // They follow one case until something shows, or should have. Otherwise a busy place would only ever count the lucky ones.
    private Mind Watch(Mind mind, string who, string action, string target)
    {
        var book = mind.Inquiry!;
        if (!book.Questions.Any(q => Follows(book, q, who, action, target, mind.Place))) return mind;
        return mind with { Inquiry = book with { Questions = [.. book.Questions.Select(q => !Follows(book, q, who, action, target, mind.Place) ? q
            : q with { Trial = new(action, target, Odds(mind.Profile.ActorId, book, action, q.Condition, Elsewhere(q.SiteId, mind.Place)), tick)
                { Elsewhere = Elsewhere(q.SiteId, mind.Place), DoneAt = tick, SeenAt = q.SeenAt, Aside = true, By = who } })] } };
    }

    private bool Follows(InquiryState book, Question q, string who, string action, string target, string place)
    {
        // What others do doesn't change what they have themselves.
        if (q.SiteId == null || q.TargetId == target) return false;
        if (q.Trial is not { } now) return true;
        if (now is not { DoneAt: { } done, Aside: true }) return false;
        if (tick - done >= Patience(book, now, q.Condition)) return true;
        // Of all they see at once, they follow what they know least about.
        return now.By != null && done == tick && (Known(action, Elsewhere(q.SiteId, place)), action, who).CompareTo((Known(now.ActionId, now.Elsewhere), now.ActionId, now.By)) < 0;

        int Known(string what, bool? elsewhere) => Record(book, what, q.Condition, elsewhere) is { } r ? r.Better + r.Same : 0;
    }

    // They ask whom they trust most, one at a time, and nobody again before something new can have happened.
    private string? WhomToAsk(Mind mind)
    {
        if (inquiry!.TellHops == null) return null;
        var asked = Recently(mind.Inquiry?.Asked);
        return asked.Length >= MaxAsked ? null : Present(mind.Place, mind.Profile.ActorId).Where(x => !asked.Any(a => a.ActorId == x))
            .OrderByDescending(x => Trust(mind.Profile.ActorId, x)).ThenBy(x => x, StringComparer.Ordinal).FirstOrDefault();
    }

    private AskedActor[] Recently(AskedActor[]? asked) => [.. (asked ?? []).Where(a => tick - a.Tick < inquiry!.WithinTicks)];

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
        var own = book.Remedies.Where(r => r.ActionId != null && r.Condition == condition && r.Better > 0)
            .Select(r => new HeardFinding(condition, r.ActionId!, r.Better, r.Same, r.Ticks, id, id, 1, tick) { Elsewhere = r.Elsewhere });
        // Whoever has tried it themselves goes by that. And nobody needs to hear what they found out themselves.
        var heard = (book.Heard ?? []).Where(h => h.Condition == condition && h.Hops < inquiry!.TellHops && h.Source != listener && Record(book, h.ActionId, condition, h.Elsewhere) == null)
            .Select(h => h with { From = id, Hops = h.Hops + 1, Tick = tick });
        return own.Concat(heard).Select(h => (Told: h, Belief: Odds(id, book, h.ActionId, condition, h.Elsewhere) - ByItself(book, condition, UsualTime(h.Better, h.Ticks))))
            .Where(x => x.Belief > 0).OrderByDescending(x => x.Belief).ThenBy(x => x.Told.ActionId, StringComparer.Ordinal).ThenBy(x => x.Told.Elsewhere == true)
            .Select(x => x.Told).FirstOrDefault();
    }

    private static HeardFinding? Hearsay(InquiryState book, string? action, string condition, bool? elsewhere) =>
        book.Heard?.FirstOrDefault(h => h.ActionId == action && h.Condition == condition && h.Elsewhere == elsewhere);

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
