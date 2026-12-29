namespace SocietySim.Hosting;

// Going along with somebody they like, from one place to the next (#668). Nobody leads by role: whoever sets off for a reason of their own is in front.
internal sealed partial class Behavior
{
    private const int MaxCompanyWait = 32;
    // The priority of somebody who thinks last in this tick, when everybody else who leaves in it has set off.
    private const int LooksUp = -1;
    // Who has left a place and isn't at the next one yet, by the place they've left. Who goes along with whom. Both follow from the minds, so they aren't saved.
    private readonly Dictionary<string, SortedSet<string>> setOut = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SortedSet<string>> company = new(StringComparer.Ordinal);
    private readonly HashSet<string> companions = new(StringComparer.Ordinal);

    private static bool SeeksCompany(Mind m) => m.RetiredAt == null && m.Discretionary is { Policy: { Enabled: true, CompanyWeight: > 0 } };

    private static bool IsWithSomebody(Mind m) => SeeksCompany(m) && m.Discretionary!.Active is { Kind: "goAlong" or "socialVisit" };

    // They need nothing, have nothing to do and are with nobody, so all that matters to them is who's leaving.
    private bool LooksUpLast(Mind m) => SeeksCompany(m) && m.Discretionary!.Active == null && !carrying.ContainsKey(m.Profile.ActorId) && !HasActiveCommitment(m, tick) && actors[m.Profile.ActorId].Levels.All(l => Level(l, tick) * 100 >= needs[l.NeedId].Capacity * m.Profile.Threshold);

    private static void Index(Dictionary<string, SortedSet<string>> index, string key, string actor, bool present)
    {
        if (!index.TryGetValue(key, out var all))
        {
            if (!present) return;
            index[key] = all = new(StringComparer.Ordinal);
        }
        if (present) all.Add(actor);
        else if (all.Remove(actor) && all.Count == 0) index.Remove(key);
    }

    private bool Likes(string who, string other) => society?.RelationshipSignals(who, other, tick).Affinity > 0;

    // Whoever is in front only sends away somebody they dislike.
    private bool LetsCome(string front, string who, string to) =>
        society?.RelationshipSignals(front, who, tick) is { Affinity: >= 0, Rivalry: false } && SocialBlocked?.Invoke(front, who, to, tick) != true;

    private PendingStep? Leaving(string front, string place) =>
        minds.TryGetValue(front, out var m) && m.RetiredAt == null && m.Place == place && NetworkTransit?.Invoke(front) != true &&
        m.Step is { ActionId: null } step && step.Destination != place ? step : null;

    // The next stretch of the other one's way, if they can walk it side by side and still get back in time for what they need and what they've promised.
    private Route? WayWith(Mind mind, Participant actor, string front, Dictionary<string, Sighting> known, DiscretionaryPolicy policy, bool hazardActive, long departCap, Func<Route, long, bool> inTime, ref Dictionary<string, List<(int Distance, long Danger)>>? back)
    {
        string id = mind.Profile.ActorId;
        if (policy.CompanyWeight is not > 0 || Leaving(front, mind.Place) is not { Destination: { } to } step || !Likes(id, front) || !LetsCome(front, id, to)) return null;
        if (!known.TryGetValue(mind.Place, out var here) || !here.Exits.Contains(to, StringComparer.Ordinal) || retiredSites.Contains(to)) return null;
        int way = Travel(here, to);
        var next = new Route(to, to, way);
        if (tick + way != step.DueTick || tick + way > departCap || !inTime(next, 0)) return null;
        if (IsExcludedPeer(id, front, to, policy) ||
            IsSiteExcludedForDiscretionary(id, to, known, policy, hazardActive, isOrigin: false)) return null;
        if (actor.Levels.All(l => needs[l.NeedId].Decay == 0)) return next;
        // The road back can be longer than the road there, as far as they know.
        if (!(back ??= WaysTo(mind.Place, known, id)).TryGetValue(to, out var ways)) return null;
        long home = Math.Min(MaxTick, tick + (long)way + policy.DwellTicks + ways.Min(w => w.Distance));
        return actor.Levels.Any(l => needs[l.NeedId].Decay > 0 && Level(l, home) * 100 < needs[l.NeedId].Capacity * mind.Profile.Threshold) ? null : next;
    }

    // How long they wait for the one in front: as long as they'd stay on a visit, or longer if that one is still busy or waits for somebody too, but not longer than MaxCompanyWait after they've come.
    // Null if there's nobody to wait for. A sustained activity has no end that they know, so they don't wait for it.
    private long? WaitsFor(Mind mind, DiscretionaryIntent active, DiscretionaryPolicy policy)
    {
        if (!minds.TryGetValue(active.PeerActorId!, out var front) || front.RetiredAt != null || NetworkTransit?.Invoke(active.PeerActorId!) == true || HasSustainedOccupancy(active.PeerActorId!)) return null;
        long until = active.DwellUntil ?? tick + policy.DwellTicks;
        if (front.Place != mind.Place) return front.Step is { ActionId: null } coming && coming.Destination == mind.Place ? until : null;
        if (front.Step is { ActionId: null } going && going.Destination != mind.Place) return null;
        long? ready = front.Step is { } doing ? doing.DueTick + policy.DwellTicks : front.Choice is { Reason: "company", WindowEnd: { } slow } ? slow
            : front.Discretionary?.Active is { DwellUntil: { } theirs } there ? theirs + (there.Kind == "goAlong" ? 0 : policy.DwellTicks) : null;
        return ready > until && ready <= (mind.LastResult?.Tick ?? tick) + MaxCompanyWait ? ready : until;
    }

    // Whoever leaves is seen by those who like them and have nothing to do. Whoever has caught up is seen by the one who waits for them.
    // Everybody looks up in the same tick, so it doesn't matter how big a step the game takes.
    private void SeenByCompany(Mind mind)
    {
        string id = mind.Profile.ActorId;
        if (mind.Step == null && mind.Discretionary?.Active is { Kind: "goAlong", PeerActorId: { } front })
        {
            if (minds.TryGetValue(front, out var ahead) && ahead.Place == mind.Place && ahead.Choice?.Reason == "company") LookUp(ahead);
            return;
        }
        if (Leaving(id, mind.Place) == null || !occupants!.TryGetValue(mind.Place, out var here)) return;
        foreach (string other in here.Count <= companions.Count ? here.Where(companions.Contains).ToArray() : companions.Where(here.Contains).Order(StringComparer.Ordinal).ToArray())
        {
            if (minds[other] is not { } m || !SeeksCompany(m) || !Likes(other, id)) continue;
            var free = m.Discretionary!;
            if (free.Active == null || free.Active.PeerActorId == id) LookUp(m);
        }
    }

    private void LookUp(Mind m)
    {
        if (m.Step != null || m.Waiting || m.Due <= tick || HasSustainedOccupancy(m.Profile.ActorId) || !queue.Remove(Key(m))) return;
        var up = m with { Due = tick, Priority = Urgency(m.Profile, tick) };
        minds[m.Profile.ActorId] = up;
        queue.Add(Key(up));
    }

    // If the one they're with thinks in the same tick, that one comes first. So does the one that one is with. If they're all with each other, it goes by the usual order.
    private Wake InFront(Wake key)
    {
        var first = key;
        for (int i = 0; i < companions.Count; i++)
        {
            if (first.Stage != 2 || !minds.TryGetValue(minds[first.Actor].Discretionary!.Active!.PeerActorId!, out var front) || front.Due != key.Due || !queue.Contains(Key(front))) return first;
            first = Key(front);
        }
        return key;
    }

    // Until when they wait for somebody who's coming along and is still on the way to this place. Only if they have nothing else to do, and don't go along with anybody themselves.
    private (string Who, long Until)? SlowCompany(Mind mind)
    {
        if (!IsDiscretionaryEnabled(mind) || mind.Discretionary!.Active != null || mind.LastResult is not { } last || last.SiteId != mind.Place || !company.TryGetValue(mind.Profile.ActorId, out var with)) return null;
        long until = last.Tick + mind.Discretionary!.Policy.DwellTicks;
        if (until <= tick) return null;
        foreach (string who in with)
            if (minds.TryGetValue(who, out var m) && m.Discretionary?.Active is { Kind: "goAlong" } active && active.PeerActorId == mind.Profile.ActorId &&
                m.Step is { ActionId: null } step && step.Destination == mind.Place) return (who, until);
        return null;
    }
}
