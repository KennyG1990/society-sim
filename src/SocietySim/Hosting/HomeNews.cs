namespace SocietySim.Hosting;

/// <summary>Where somebody believes that a person they know lives, as long as they haven't heard of the latest change (#525).</summary>
/// <param name="Version">Which change they heard of last. The higher one is newer.</param>
internal sealed record HomeBelief(string ActorId, string PeerId, int Version, string? SiteId = null)
{
    /// <summary>They believe that the person has died or left.</summary>
    public bool? Gone { get; init; }
    /// <summary>They have seen that the person doesn't live there any more, but not where they went.</summary>
    public bool? Left { get; init; }
}

internal readonly record struct Whereabouts(string ActorId, string? SiteId, bool Gone);

internal sealed partial class Behavior
{
    // By the person it's about, then by who believes it. Whoever isn't listed knows how it is now.
    private readonly SortedDictionary<string, SortedDictionary<string, HomeBelief>> homeBeliefs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> behindOn = new(StringComparer.Ordinal);

    private HomeBelief? BeliefAbout(string who, string peer) => homeBeliefs.GetValueOrDefault(peer)?.GetValueOrDefault(who);

    // Where this person would look for them.
    private string? HomeFor(string who, string peer) => BeliefAbout(who, peer) is { } belief ? belief.SiteId : HomeOf(peer);

    private bool KnownGone(string who, string peer) => Gone(peer) && BeliefAbout(who, peer) is null or { Gone: true };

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
    internal Whereabouts[] WhereaboutsOf(IEnumerable<string> actors) => [.. actors.Select(StateOf)];

    private Whereabouts StateOf(string actor) => new(actor, HomeOf(actor), Gone(actor));

    /// <summary>Somebody moved, died, left or came back. Only those who are there or are told notice.</summary>
    internal void NoteChanges(Whereabouts[] before, IEnumerable<string> everybody, IEnumerable<string>? told = null)
    {
        foreach (var old in before)
        {
            string peer = old.ActorId;
            if (EndedForGood(peer))
                foreach (string about in behindOn.GetValueOrDefault(peer)?.ToArray() ?? []) KnowsNow(peer, about);
            var now = StateOf(peer);
            if (now == old || society == null || !rubrics.Values.Any(r => r.Peers != null)) continue;
            int version = homeBeliefs.GetValueOrDefault(peer)?.Values.Max(b => b.Version) + 1 ?? 1;
            foreach (string who in everybody)
                if (who != peer && BeliefAbout(who, peer) == null && !EndedForGood(who) && society.Acquainted(who, peer))
                    Believe(new(who, peer, version, old.SiteId) { Gone = old.Gone ? true : null });
            foreach (string who in told ?? []) KnowsNow(who, peer);
            // Whoever is with them or at their old home sees what happens. At the new one, people see that they live there now.
            string?[] seen = [minds.GetValueOrDefault(peer)?.Place, old.SiteId];
            foreach (string site in seen.OfType<string>())
                foreach (string who in PeopleAt(site)) KnowsNow(who, peer);
            foreach (string site in seen.Append(now.SiteId).OfType<string>().Distinct(StringComparer.Ordinal)) ShareNews(site);
        }
    }

    internal void Learns(string who, string peer)
    {
        KnowsNow(who, peer);
        if (minds.TryGetValue(who, out var mind) && IsPresentAtSite(who, mind.Place)) ShareNews(mind.Place);
    }

    private bool EndedForGood(string actor) => ActorEnded?.Invoke(actor) != null || minds.GetValueOrDefault(actor)?.RetiredAt != null;

    private string[] PeopleAt(string site) => contacts.TryGetValue(site, out var local)
        ? [.. local.Where(who => IsPresentAtSite(who, site) && ActorDeparted?.Invoke(who) != true && NetworkTransit?.Invoke(who) != true)] : [];

    /// <summary>Somebody has come to this place, or can talk again.</summary>
    internal void ShareNews(string site)
    {
        if (homeBeliefs.Count > 0) ShareNews(PeopleAt(site), site);
    }

    internal void ShareNewsWhere(string[] people)
    {
        foreach (string site in people.Select(who => minds.GetValueOrDefault(who)?.Place).OfType<string>().Distinct(StringComparer.Ordinal)) ShareNews(site);
    }

    /// <summary>These people are together. About those they know, each of them hears the newest that one of them knows. At a place, they also see who lives there.</summary>
    internal void ShareNews(string[] people, string? site = null)
    {
        if (homeBeliefs.Count == 0 || society == null) return;
        foreach (string peer in people.SelectMany(who => behindOn.GetValueOrDefault(who) ?? []).Distinct(StringComparer.Ordinal).ToArray())
        {
            HomeBelief? newest = null;
            bool known = people.Contains(peer, StringComparer.Ordinal) || site != null && HomeOf(peer) == site;
            foreach (string who in people)
            {
                if (known) break;
                if (BeliefAbout(who, peer) is not { } belief) known = society.Acquainted(who, peer);
                else if (newest == null || belief.Version > newest.Version || belief.Version == newest.Version && belief.Left == true) newest = belief;
            }
            if (!known && site != null && newest!.SiteId == site) newest = newest with { SiteId = null, Left = true };
            foreach (string who in people)
                if (known) KnowsNow(who, peer);
                else if (BeliefAbout(who, peer) != null) Believe(newest! with { ActorId = who });
        }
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
            Require(b.ActorId != null && b.PeerId != null && b.ActorId != b.PeerId && ids.Known(b.ActorId) && ids.Known(b.PeerId) && b.Version > 0 &&
                (order < 0 || order == 0 && string.CompareOrdinal(last!.ActorId, b.ActorId) < 0) &&
                (b.SiteId == null || sites.ContainsKey(b.SiteId) && b.Gone == null && b.Left == null) &&
                b.Gone != false && b.Left != false && !(b.Gone == true && b.Left == true), "Invalid saved beliefs about homes.");
            Believe(b);
            last = b;
        }
    }
}
