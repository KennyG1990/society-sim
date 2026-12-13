namespace SocietySim.Hosting;

internal sealed partial class Institution
{
    private sealed record Appointment(CivicAct Act,string OwnerEntry,string HeirEntry);
    private readonly Dictionary<string,Appointment> nominations = new(StringComparer.Ordinal);
    private readonly HashSet<string> accepted = new(StringComparer.Ordinal);
    internal bool Repeated(CivicAct input) => history.TryGetValue(input.EventId,out var row) && row.Act==input;

    private void Succession(CivicAct e,Assembly body,Social social,AccountLedger ledger,bool replay)
    {
        bool acceptance=e.Kind=="acceptEstate";
        string owner=acceptance ? e.Other??"" : e.ActorId;
        string heir=acceptance ? e.ActorId : e.Other??"";
        bool Current(Appointment a) => !groups[a.Act.Group].Closed &&
            social.Admission(a.Act.Group,a.Act.ActorId)==a.OwnerEntry &&
            social.Admission(a.Act.Group,a.Act.Other!)==a.HeirEntry;
        if (e.Kind=="revokeEstate")
        {
            Check(nominations.TryGetValue(owner,out var prior) && prior.Act.EventId==e.Reference &&
                prior.Act.Group==e.Group && prior.Act.Other==heir);
            nominations.Remove(owner);
            accepted.Remove(e.Reference!);
            return;
        }
        Check(owner!=heir && social.Member(e.Group,owner) && social.Member(e.Group,heir) &&
              !body.Dependents.Contains(owner) && !ledger.Protected(owner) && !ledger.Protected(heir) &&
              ledger.Balance(owner).Currency==ledger.Balance(heir).Currency);
        if (e.Kind=="nominate")
        {
            Check(body.Dependents.Contains(heir) &&
                (!nominations.TryGetValue(owner,out var old) || !Current(old)));
            nominations[owner]=new(e,social.Admission(e.Group,owner)!,social.Admission(e.Group,heir)!);
            return;
        }
        Check(nominations.TryGetValue(owner,out var appointment) && Current(appointment) &&
              appointment.Act.Group==e.Group && appointment.Act.Other==heir &&
              appointment.Act.EventId==e.Reference && !body.Dependents.Contains(heir));
        if (acceptance)
        {
            Check(accepted.Add(appointment!.Act.EventId));
            return;
        }
        Check(accepted.Contains(appointment!.Act.EventId) && e.Amount>=0 && (replay || ledger.Balance(owner).Amount==e.Amount));
        if (e.Amount>0) ledger.Settle("estate",e.EventId,owner,heir,e.Amount,replay:replay);
        ledger.Close(owner);
    }
}

internal sealed partial class Behavior
{
    internal void CheckRetirement(string actor)
    {
        Require(actors.GetValueOrDefault(actor)?.Last?.State!="pending" &&
            (!minds.TryGetValue(actor,out var m) || m.RetiredAt==null && m.Step==null &&
            m.Progress?.State is not ("paused" or "ready") && !HostExecutes(m) && queue.Contains(Key(m))),"Settle work and return execution before retiring.");
    }

    internal void Retire(string actor)
    {
        if (!minds.TryGetValue(actor,out var m)) return;
        queue.Remove(Key(m));
        IndexTeacher(m,false);
        PlaceContact(m,false);
        // Keep past teaching and action receipts addressable without scheduling the predecessor.
        minds[actor]=m with { RetiredAt=tick,Due=tick };
    }
}

public sealed partial class EngineSession
{
    private static void ValidateEstates(Image snapshot)
    {
        var estates=new Dictionary<string,long>(StringComparer.Ordinal);
        var titles=new Dictionary<string,Trade>(StringComparer.Ordinal);
        foreach (var row in snapshot.Commerce?.Events??[])
            if (row.Input.Kind=="inherit" && !titles.TryAdd(row.Input.EventId,row.Input))
                throw new InvalidDataException("Duplicate estate transfer.");
        foreach (var row in snapshot.Institution?.Entries??[])
        {
            var act=row.Act;
            if (act.Kind!="settleEstate") continue;
            if (!estates.TryAdd(act.ActorId,act.Tick) || snapshot.Social?.Events is not {} events ||
                (uint)row.SocialCount>=(uint)events.Length ||
                events[row.SocialCount]!=new SocialEvent(act.EventId,act.Tick,act.ActorId,"exit") ||
                titles.Remove(act.EventId,out var transfer)!=row.PropertyTransfer ||
                transfer!=null && transfer!=new Trade(act.EventId,"inherit",act.ActorId,act.Tick,Other:act.Other))
                throw new InvalidDataException("Inconsistent estate records.");
        }
        if (titles.Count!=0) throw new InvalidDataException("Orphan estate transfer.");
        foreach (var mind in snapshot.Behavior?.Autonomy?.Minds??[])
            if (estates.TryGetValue(mind.Profile.ActorId,out var at) ?
                mind.RetiredAt!=at || mind.Terminal!=null : mind.RetiredAt!=mind.Terminal?.Loss.Tick)
                throw new InvalidDataException("Inconsistent estate retirement.");
    }

    private bool SettleEstate(CivicAct e,Institution council)
    {
        if (council.Repeated(e)) return false;
        ModuleCatalog.CheckId(e.Other,"successor");
        ModuleCatalog.CheckId(e.EventId,"event");
        string owner=e.ActorId;
        var roster=workday?.Capture().Setup??image.Workday?.Setup;
        if (social!.HasEvent(e.EventId) || council.HasEvent(e.EventId) || social.Outstanding(owner) ||
            roster!=null && (ScheduledActors(roster).Contains(owner) || WorkAccounts(roster).Contains(owner)) ||
            image.Cooperation?.People.Any(p=>p.Policy.ActorId==owner)==true || parkedOwners?.Contains(owner)==true)
            throw new ArgumentException("Conflicting receipt, schedule or parked commitments.");
        CheckPositionProvider(owner,null);
        behavior?.CheckRetirement(owner);

        // Estate settlement is rare. Stage title changes on a separate book before touching any account.
        Commerce? staged=null;
        if (commerce?.Committed(owner)==true)
        {
            staged=Commerce.Restore(commerce.Capture(),economy,world);
            if (!staged.Execute(new(e.EventId,"inherit",owner,e.Tick,Other:e.Other),economy,social))
                throw new ArgumentException("Duplicate estate receipt.");
        }
        if (commerce!=null && e.Tick<commerce.Tick) throw new ArgumentException("Stale estate.");
        council.Execute(e,social,economy!,civic,identities!,behavior,propertyTransfer:staged!=null);
        if (staged!=null) commerce=staged;
        behavior?.Retire(owner);
        cooperation?.People.Remove(owner);
        social.Apply(new(e.EventId,e.Tick,owner,"exit"),identities!,null);
        return true;
    }
}
