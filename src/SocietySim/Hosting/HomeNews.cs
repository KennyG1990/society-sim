namespace SocietySim.Hosting;

/// <summary>Where somebody believes that a person they know lives, as long as they haven't heard of the latest change (#525).</summary>
/// <param name="Version">Which change they heard of last. The higher one is newer. 0 if they only know the person from afar and never heard of any change.</param>
internal sealed record HomeBelief(string ActorId, string PeerId, int Version, string? SiteId = null)
{
    /// <summary>They believe that the person has died or left.</summary>
    public bool? Gone { get; init; }
    /// <summary>They have seen that the person doesn't live there any more, but not where they went.</summary>
    public bool? Left { get; init; }
}

/// <param name="At">Where they are, unless they're on the way.</param>
internal readonly record struct Whereabouts(string ActorId, string? SiteId, bool Gone, string? At);

internal sealed partial class Behavior
{
    // By the person it's about, then by who believes it. Whoever isn't listed knows how it is now.
    private readonly SortedDictionary<string, SortedDictionary<string, HomeBelief>> homeBeliefs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> behindOn = new(StringComparer.Ordinal);

    private HomeBelief? BeliefAbout(string who, string peer) => homeBeliefs.GetValueOrDefault(peer)?.GetValueOrDefault(who);

    // Where this person would look for them.
    private string? HomeFor(string who, string peer) => BeliefAbout(who, peer) is { } belief ? belief.SiteId : HomeOf(peer);

    private bool KnownGone(string who, string peer) => BeliefAbout(who, peer) is { } belief ? belief.Gone == true : Gone(peer);

    private void Believe(HomeBelief belief)
    {
        if (!homeBeliefs.TryGetValue(belief.PeerId, out var about)) homeBeliefs.Add(belief.PeerId, about = new(StringComparer.Ordinal));
        about[belief.ActorId] = belief;
        if (!behindOn.TryGetValue(belief.ActorId, out var peers)) behindOn.Add(belief.ActorId, peers = new(StringComparer.Ordinal));
        peers.Add(belief.PeerId);
    }

    private void KnowsNow(string who, string peer)
    {
        if (homeBeliefs.GetValueOrDefault(peer) is not { } about || !about.Remove(who)) return;
        if (about.Count == 0) homeBeliefs.Remove(peer);
        behindOn[who].Remove(peer);
        if (behindOn[who].Count == 0) behindOn.Remove(who);
    }

    /// <summary>To compare with, once something has happened that can change it.</summary>
    internal Whereabouts[] WhereaboutsOf(IEnumerable<string?> actors) => [.. actors.OfType<string>().Select(StateOf)];

    private Whereabouts StateOf(string actor) => new(actor, HomeOf(actor), Gone(actor),
        minds.TryGetValue(actor, out var mind) && mind.Step is not { ActionId: null } ? mind.Place : null);

    // Only while somebody asks who lives where.
    private bool FollowsHomes => society != null && rubrics.Values.Any(r => r.Peers != null || r.Relations?.Any(a => a.Peers == true) == true || r.Ways?.Any(w => w.Peers == true) == true);

    /// <summary>Somebody moved, died, left or came back. Only those who are there or are told notice.</summary>
    internal void NoteChanges(Whereabouts[] before, IEnumerable<string> everybody, IEnumerable<string>? told = null)
    {
        foreach (var old in before)
        {
            string peer = old.ActorId;
            if (EndedForGood(peer))
                foreach (string about in behindOn.GetValueOrDefault(peer)?.ToArray() ?? []) KnowsNow(peer, about);
            var now = StateOf(peer);
            if (now with { At = old.At } == old || !FollowsHomes) continue;
            int version = Math.Min(homeBeliefs.GetValueOrDefault(peer)?.Values.Max(b => b.Version) ?? 0, int.MaxValue - 1) + 1;
            foreach (string who in everybody)
                if (who != peer && society!.Acquainted(who, peer) && BeliefAbout(who, peer) == null && !EndedForGood(who))
                    Believe(new(who, peer, version, old.SiteId) { Gone = old.Gone ? true : null });
            // Whoever is with them or at their old home sees what happens. At the new one, people see that they live there now.
            string?[] seen = [old.At, old.SiteId];
            foreach (string site in seen.OfType<string>())
                foreach (string who in PeopleAt(site)) KnowsNow(who, peer);
            foreach (string site in seen.Append(now.SiteId).OfType<string>().Distinct(StringComparer.Ordinal)) ShareAbout(peer, PeopleAt(site), site);
            foreach (string who in told ?? []) Hears(who, peer);
        }
    }

    /// <summary>Whoever mourns knows. But a false letter makes people mourn, too, and doesn't say where somebody lives.</summary>
    internal void Mourns(string who, string peer)
    {
        if (Gone(peer)) Hears(who, peer);
    }

    // They know now, and tell those around them. They needn't have an opinion of the person, such as a child whose guardian has died.
    private void Hears(string who, string peer)
    {
        KnowsNow(who, peer);
        if (IsHere(who))
            foreach (string other in PeopleAt(minds[who].Place)) KnowsNow(other, peer);
    }

    /// <summary>
    /// Somebody has an opinion of a person they didn't know before. If they're together, they also know where that person lives. From afar they
    /// only know what everybody does: where that person was enrolled.
    /// </summary>
    internal void GotToKnow(string who, string peer)
    {
        if (!FollowsHomes) return;
        string? enrolled = minds.GetValueOrDefault(peer)?.Profile.Home;
        // Then there's nothing newer to know. If somebody is behind, there is, even if the person has moved back.
        if (!Gone(peer) && HomeOf(peer) == enrolled && !homeBeliefs.ContainsKey(peer)) return;
        Believe(new(who, peer, 0, enrolled) { Left = enrolled == null ? true : null });
        if (minds.TryGetValue(who, out var mind)) ShareAbout(peer, PeopleAt(mind.Place), mind.Place);
    }

    private bool EndedForGood(string actor) => ActorEnded?.Invoke(actor) != null;

    private bool IsHere(string who) => minds.TryGetValue(who, out var mind) && IsPresentAtSite(who, mind.Place) && NetworkTransit?.Invoke(who) != true;

    private string[] PeopleAt(string site) => contacts.TryGetValue(site, out var local) ? [.. local.Where(IsHere)] : [];

    /// <summary>Somebody has come to a place, or can talk again. The others there have told each other already, so only what's new to one side counts.</summary>
    internal void ShareNewsWith(string newcomer)
    {
        if (homeBeliefs.Count == 0 || society == null || !IsHere(newcomer)) return;
        string site = minds[newcomer].Place;
        if (behindOn.TryGetValue(newcomer, out var behind))
        {
            string[] people = PeopleAt(site);
            foreach (string peer in behind.ToArray()) ShareAbout(peer, people, site);
        }
        // What the newcomer knows best. That includes everything about themselves.
        var fresh = society.KnownPeers(newcomer).Append(newcomer).Where(peer => homeBeliefs.ContainsKey(peer) && BeliefAbout(newcomer, peer) == null);
        foreach (string peer in fresh.ToArray())
            foreach (string who in homeBeliefs[peer].Keys.Where(who => minds.GetValueOrDefault(who)?.Place == site && IsHere(who)).ToArray()) KnowsNow(who, peer);
    }

    /// <summary>These people are together. About those they know, each of them hears the newest that one of them knows.</summary>
    internal void ShareNews(string[] people)
    {
        if (homeBeliefs.Count == 0) return;
        foreach (string peer in people.SelectMany(who => behindOn.GetValueOrDefault(who) ?? []).Distinct(StringComparer.Ordinal).ToArray()) ShareAbout(peer, people);
    }

    // At a place, they also see who lives there.
    private void ShareAbout(string peer, string[] people, string? site = null)
    {
        if (society == null || !homeBeliefs.TryGetValue(peer, out var about)) return;
        HomeBelief? newest = null;
        bool known = people.Contains(peer, StringComparer.Ordinal) || site != null && HomeOf(peer) == site;
        foreach (string who in people)
        {
            if (known) break;
            if (!about.TryGetValue(who, out var belief)) known = society.Acquainted(who, peer);
            else if (newest == null || belief.Version > newest.Version || belief.Version == newest.Version && belief.Left == true) newest = belief;
        }
        if (!known && newest == null) return;
        if (!known && site != null && newest!.SiteId == site) newest = newest with { SiteId = null, Left = true };
        foreach (string who in people)
            if (known) KnowsNow(who, peer);
            else if (about.TryGetValue(who, out var belief) && (belief.Version != newest!.Version || belief.Left != newest.Left)) Believe(newest with { ActorId = who });
    }

    private HomeBelief[]? CaptureHomeBeliefs() => homeBeliefs.Count == 0 ? null : [.. homeBeliefs.Values.SelectMany(about => about.Values)];

    private void RestoreHomeBeliefs(HomeBelief[]? saved, ActorIdentities ids)
    {
        if (saved == null) return;
        Require(saved.Length > 0, "Invalid saved beliefs about homes.");
        HomeBelief? last = null;
        foreach (var b in saved)
        {
            ArgumentNullException.ThrowIfNull(b);
            int order = last == null ? -1 : string.CompareOrdinal(last.PeerId, b.PeerId);
            Require(b.ActorId != null && b.PeerId != null && b.ActorId != b.PeerId && ids.Known(b.ActorId) && ids.Known(b.PeerId) && (b.Version > 0 || b.Version == 0 && (b.SiteId != null || b.Left == true)) &&
                (order < 0 || order == 0 && string.CompareOrdinal(last!.ActorId, b.ActorId) < 0) &&
                (b.SiteId == null || sites.ContainsKey(b.SiteId) && b.Gone == null && b.Left == null) &&
                b.Gone != false && b.Left != false && !(b.Gone == true && b.Left == true), "Invalid saved beliefs about homes.");
            Believe(b);
            last = b;
        }
    }
}
