namespace SocietySim.Hosting;

internal sealed partial class Behavior
{
    private Social? society;
    private readonly Dictionary<string, SortedSet<string>> contacts = new(StringComparer.Ordinal);
    internal Func<bool>? SocialExchangeActive { get; set; }
    internal Action<long, string, string, string, string, string?>? SocialExchangeDelta { get; set; }
    internal long Now => tick;
    internal void RequireExternal(string actor) =>
        Require(!minds.ContainsKey(actor) && actors.GetValueOrDefault(actor)?.Last?.State != "pending",
            "Retire externally managed actors only after settling pending actions.");
    internal void RequireAvailable(string actor,string site)
    {
        Require(actors.GetValueOrDefault(actor)?.Last?.State != "pending","An action is pending.");
        if (minds.TryGetValue(actor,out var worker))
            Require(worker.Place==site && worker.Step==null && !HasSustainedOccupancy(actor),"Worker is not available at the service site.");
    }

    internal void AttachSocial(Social? network)
    {
        if (society == network) return;
        society = network;
        contacts.Clear();
        if (network != null) foreach (var mind in minds.Values) PlaceContact(mind, true);
    }

    // Somebody who's at a place, not on the way.
    private static bool Stands(Mind mind) => mind.RetiredAt == null && mind.Step is not { ActionId: null };

    private void PlaceContact(Mind mind, bool present)
    {
        TrackOccupant(mind, present);
        if (society == null || !Stands(mind)) return;
        if (!contacts.TryGetValue(mind.Place, out var local))
        {
            if (!present) return;
            contacts[mind.Place] = local = new(StringComparer.Ordinal);
        }
        if (present) local.Add(mind.Profile.ActorId);
        else local.Remove(mind.Profile.ActorId);
    }

    internal void CheckContact(string who, string other, long at)
    {
        Require(at == tick, "Use the shared behavior tick.");
        if (other.Length == 0) return;
        Require(NetworkTransit?.Invoke(who) != true && NetworkTransit?.Invoke(other) != true,
            "Participants are not together.");
        bool a = minds.TryGetValue(who, out var one);
        bool b = minds.TryGetValue(other, out var two);
        if (!a && !b) return; // Adapter attests a contact for two externally positioned actors.
        Require(a && b && one!.Place == two!.Place && one.Step is not { ActionId: null } &&
            two.Step is not { ActionId: null } && !HasSustainedOccupancy(who) && !HasSustainedOccupancy(other),
            "Participants are not together.");
    }

    internal string? CoLocatedSite(string actorId, string otherActorId) =>
        minds.TryGetValue(actorId, out var one) && minds.TryGetValue(otherActorId, out var two) &&
        one.RetiredAt == null && two.RetiredAt == null &&
        one.Place == two.Place && one.Step is not { ActionId: null } && two.Step is not { ActionId: null } &&
        !HasSustainedOccupancy(actorId) && !HasSustainedOccupancy(otherActorId)
            ? one.Place
            : null;

    internal bool HasAutonomy => habitat != null;

    internal bool HasActiveSite(string siteId) =>
        habitat != null && sites.ContainsKey(siteId) && !retiredSites.Contains(siteId);

    internal bool IsEnrolled(string actorId) => minds.ContainsKey(actorId);

    internal bool IsPresentAtSite(string actorId, string siteId) =>
        minds.TryGetValue(actorId, out var mind) &&
        mind.RetiredAt == null &&
        mind.Place == siteId &&
        mind.Step is not { ActionId: null } &&
        !HasSustainedOccupancy(actorId);

    internal string[] PresentEnrolledActorsAt(string siteId)
    {
        _ = World;
        if (!contacts.TryGetValue(siteId, out var local) || local.Count == 0)
            return [];
        var list = new List<string>(local.Count);
        foreach (string id in local)
        {
            if (IsPresentAtSite(id, siteId) &&
                ActorDeparted?.Invoke(id) != true &&
                NetworkTransit?.Invoke(id) != true)
            {
                list.Add(id);
            }
        }
        return list.ToArray();
    }
}
