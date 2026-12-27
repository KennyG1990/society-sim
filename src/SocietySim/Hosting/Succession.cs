namespace SocietySim.Hosting;

internal sealed partial class Institution
{
    private sealed record Appointment(CivicAct Act,string OwnerEntry,(string HeirId,string Entry)[] HeirEntries);
    private readonly Dictionary<string,Appointment> nominations = new(StringComparer.Ordinal);
    private readonly HashSet<string> accepted = new(StringComparer.Ordinal);
    private readonly HashSet<(string ActId,string HeirId)> acceptedHeirs = [];
    internal bool Repeated(CivicAct input) => history.TryGetValue(input.EventId,out var row) && SameAct(row.Act, input);
    internal HeirAllocation[]? NominatedAllocations(string owner) => nominations.GetValueOrDefault(owner)?.Act.Allocations;

    private bool SameAct(CivicAct a, CivicAct b)
    {
        bool baseMatch = (a with { Allocations = b.Allocations, Candidates = b.Candidates, Choice = b.Choice }) == b &&
            (a.Allocations == null ? b.Allocations == null : b.Allocations != null && a.Allocations.SequenceEqual(b.Allocations)) &&
            (a.Candidates == null ? b.Candidates == null : b.Candidates != null && a.Candidates.SequenceEqual(b.Candidates));
        if (!baseMatch) return false;
        if (a.Kind == "castSecretBallot")
            return !sessionSecretChoices.TryGetValue(a.EventId, out string? recorded) || recorded == a.Choice || recorded == b.Choice;
        return a.Choice == b.Choice;
    }

    private void Succession(CivicAct e,Assembly body,Social social,AccountLedger ledger,bool replay)
    {
        bool acceptance=e.Kind=="acceptEstate";
        bool settling=e.Kind=="settleEstate";
        string owner=acceptance ? e.Other??"" : e.ActorId;
        string heir=acceptance ? e.ActorId : e.Other??"";
        bool Current(Appointment a) => !groups[a.Act.Group].Closed &&
            social.Admission(a.Act.Group,a.Act.ActorId)==a.OwnerEntry &&
            a.HeirEntries.All(h=>social.Admission(a.Act.Group,h.HeirId)==h.Entry);
        if (e.Kind=="revokeEstate")
        {
            Check(nominations.TryGetValue(owner,out var prior) && prior.Act.EventId==e.Reference &&
                prior.Act.Group==e.Group &&
                (prior.Act.Allocations==null ? prior.Act.Other==heir : e.Other==null));
            nominations.Remove(owner);
            accepted.Remove(e.Reference!);
            acceptedHeirs.RemoveWhere(x=>x.ActId==e.Reference!);
            return;
        }
        Check(social.Member(e.Group,owner) && !body.Dependents.Contains(owner) && !ledger.Protected(owner));
        if (e.Kind=="nominate")
        {
            string ownerCurrency=ledger.Balance(owner).Currency;
            if (e.Allocations is { } allocs)
            {
                Check(e.Other==null && allocs.Length is >= 2 and <= 16 &&
                    (!nominations.TryGetValue(owner,out var old) || !Current(old)));
                var seenHeirs=new HashSet<string>(StringComparer.Ordinal);
                var seenDeps=new HashSet<string>(StringComparer.Ordinal);
                var entries=new (string,string)[allocs.Length];
                long totalBps=0;
                for (int i=0;i<allocs.Length;i++)
                {
                    Check(allocs[i]!=null);
                    var h=allocs[i]!;
                    Check(ModuleCatalog.ValidId(h.HeirId) && h.HeirId!=owner && seenHeirs.Add(h.HeirId) &&
                        h.ShareBps>0 && social.Member(e.Group,h.HeirId) && body.Dependents.Contains(h.HeirId) &&
                        !ledger.Protected(h.HeirId) && ledger.Balance(h.HeirId).Currency==ownerCurrency &&
                        (h.CareForDependent==null || ModuleCatalog.ValidId(h.CareForDependent) &&
                            seenDeps.Add(h.CareForDependent!) && body.Dependents.Contains(h.CareForDependent!)));
                    totalBps+=h.ShareBps;
                    entries[i]=(h.HeirId,social.Admission(e.Group,h.HeirId)!);
                }
                Check(totalBps==10000);
                nominations[owner]=new(e,social.Admission(e.Group,owner)!,entries);
                return;
            }
            Check(heir.Length>0 && owner!=heir && social.Member(e.Group,heir) &&
                !ledger.Protected(heir) && ownerCurrency==ledger.Balance(heir).Currency &&
                body.Dependents.Contains(heir) && (!nominations.TryGetValue(owner,out var priorSingle) || !Current(priorSingle)));
            nominations[owner]=new(e,social.Admission(e.Group,owner)!,[(heir,social.Admission(e.Group,heir)!)]);
            return;
        }
        Check(nominations.TryGetValue(owner,out var appointment) && Current(appointment) &&
            appointment.Act.Group==e.Group && appointment.Act.EventId==e.Reference);
        if (appointment!.Act.Allocations is { } multiHeirs)
        {
            if (acceptance)
            {
                Check(multiHeirs.Any(x=>x.HeirId==heir) && !body.Dependents.Contains(heir) &&
                    !ledger.Protected(heir) && ledger.Balance(owner).Currency==ledger.Balance(heir).Currency &&
                    acceptedHeirs.Add((appointment.Act.EventId,heir)));
                return;
            }
            Check(settling && e.Other==null && e.Amount>=0 && (replay || ledger.Balance(owner).Amount==e.Amount));
            foreach (var h in multiHeirs)
                Check(acceptedHeirs.Contains((appointment.Act.EventId,h.HeirId)) && !body.Dependents.Contains(h.HeirId) &&
                    social.Member(e.Group,h.HeirId) && !ledger.Protected(h.HeirId));
            long[] payouts=new long[multiHeirs.Length];
            long distributed=0;
            for (int i=0;i<multiHeirs.Length;i++)
            {
                payouts[i]=(long)((Int128)e.Amount*multiHeirs[i].ShareBps/10000);
                distributed+=payouts[i];
            }
            payouts[0]+=e.Amount-distributed;
            string Share(int i) => FormattableString.Invariant($"{e.EventId}/{i}");
            // Nobody has been paid yet. Halfway through it would be too late to refuse (#593).
            for (int i=0;!replay && i<multiHeirs.Length;i++)
            {
                if (payouts[i]>0 && ledger.HasSettlementKey("estate",Share(i)))
                    throw new ArgumentException($"Another estate has already paid with the ID '{Share(i)}' that this one needs. Use another eventId.");
                _=checked(ledger.Balance(multiHeirs[i].HeirId).Amount+payouts[i]);
            }
            for (int i=0;i<multiHeirs.Length;i++)
                if (payouts[i]>0) ledger.Settle("estate",Share(i),owner,multiHeirs[i].HeirId,payouts[i],replay:replay);
            foreach (var h in multiHeirs)
                if (h.CareForDependent is {} dep && body.Dependents.Contains(dep)) body.Guardians[dep]=h.HeirId;
            ledger.Close(owner);
            return;
        }
        Check(appointment.Act.Other==heir && !body.Dependents.Contains(heir) &&
            social.Member(e.Group,heir) && !ledger.Protected(heir) &&
            ledger.Balance(owner).Currency==ledger.Balance(heir).Currency);
        if (acceptance)
        {
            Check(accepted.Add(appointment.Act.EventId));
            return;
        }
        Check(accepted.Contains(appointment.Act.EventId) && e.Amount>=0 && (replay || ledger.Balance(owner).Amount==e.Amount));
        if (e.Amount>0) ledger.Settle("estate",e.EventId,owner,heir,e.Amount,replay:replay);
        ledger.Close(owner);
    }
}

internal sealed partial class Behavior
{
    internal void CheckRetirement(string actor)
    {
        Require(!HasActorCapacityClaim(actor) && !HasActiveExclusiveAgreement(actor) &&
            !HasSustainedOccupancy(actor) &&
            actors.GetValueOrDefault(actor)?.Last?.State!="pending" &&
            (!minds.TryGetValue(actor,out var m) || m.RetiredAt==null && m.Step==null &&
            m.Progress?.State is not ("paused" or "ready") && !HostExecutes(m) && queue.Contains(Key(m))),"Settle work and return execution before retiring.");
    }

    internal void Retire(string actor, long? atTick = null)
    {
        if (!minds.TryGetValue(actor,out var m)) return;
        queue.Remove(Key(m));
        IndexTeacher(m,false);
        PlaceContact(m,false);
        UntrackDiscretionaryActor(actor);
        // Keep past teaching and action receipts addressable without scheduling the predecessor.
        long retiredAt = atTick ?? tick;
        minds[actor]=m with { RetiredAt=retiredAt,Due=retiredAt,Shelter=null,Looked=null,WaitsAt=null,Discretionary=null,Suppressions=null,Delayed=null,Lookout=null,Stays=null,Storm=null };
    }
}

public sealed partial class EngineSession
{
    private static void ValidateEstates(Image snapshot)
    {
        var estates=new Dictionary<string,long>(StringComparer.Ordinal);
        var titles=new Dictionary<string,Trade>(StringComparer.Ordinal);
        var noms=new Dictionary<string,CivicAct>(StringComparer.Ordinal);
        var lifecycleDeaths=(snapshot.Lifecycle?.Events ?? []).Where(e => e.Kind == "death")
            .ToDictionary(e => e.ActorId, e => e.Tick, StringComparer.Ordinal);
        foreach (var row in snapshot.Institution?.Entries??[])
            if (row.Act.Kind=="nominate") noms[row.Act.EventId]=row.Act;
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
                titles.Remove(act.EventId,out var transfer)!=row.PropertyTransfer)
                throw new InvalidDataException("Inconsistent estate records.");
            if (transfer!=null)
            {
                var expectedAlloc=act.Reference!=null && noms.TryGetValue(act.Reference,out var nom) ? nom.Allocations : act.Allocations;
                bool matches = transfer.EventId == act.EventId && transfer.Kind == "inherit" &&
                    transfer.ActorId == act.ActorId && transfer.Tick == act.Tick && transfer.Other == act.Other &&
                    (expectedAlloc == null ? transfer.Allocations == null :
                        transfer.Allocations != null && transfer.Allocations.SequenceEqual(expectedAlloc));
                if (!matches) throw new InvalidDataException("Inconsistent estate records.");
            }
        }
        if (titles.Count!=0) throw new InvalidDataException("Orphan estate transfer.");
        foreach (var mind in snapshot.Behavior?.Autonomy?.Minds??[])
        {
            if (estates.TryGetValue(mind.Profile.ActorId,out var at))
            {
                if (mind.RetiredAt!=at || mind.Terminal!=null) throw new InvalidDataException("Inconsistent estate retirement.");
            }
            else if (lifecycleDeaths.TryGetValue(mind.Profile.ActorId, out var deadAt))
            {
                if (mind.RetiredAt!=deadAt || mind.Terminal!=null) throw new InvalidDataException("Inconsistent estate retirement.");
            }
            else if (mind.RetiredAt!=mind.Terminal?.Loss.Tick)
            {
                throw new InvalidDataException("Inconsistent estate retirement.");
            }
        }
    }

    private bool SettleEstate(CivicAct e,Institution council)
    {
        if (council.Repeated(e)) return false;
        if (Departed(e.ActorId)) throw new ArgumentException("Owner has already departed or died.");
        if (e.Other != null) ModuleCatalog.CheckId(e.Other,"successor");
        ModuleCatalog.CheckId(e.EventId,"event");
        string owner=e.ActorId;
        var roster=workday?.Capture().Setup??image.Workday?.Setup;
        if (social!.HasEventOrAnnouncement(e.EventId, e.Tick) || council.HasEvent(e.EventId) || social.Outstanding(owner) ||
            roster!=null && (ScheduledActors(roster).Contains(owner) || WorkAccounts(roster).Contains(owner)) ||
            image.Cooperation?.People.Any(p=>p.Policy.ActorId==owner)==true || parkedOwners?.Contains(owner)==true ||
            households?.HasActiveMembershipOrShift(owner, e.Tick) == true || parkedHouseholdActors?.Contains(owner) == true ||
            ActiveCrewCoordinator(owner) ||
            NetworkInTransit(owner) ||
            settlementNetwork?.UsesAccount(owner) == true ||
            parkedNetworkAccounts?.Contains(owner) == true ||
            parkedCommandActors?.Contains(owner) == true ||
            council.HasFacilityRole(owner))
            throw new ArgumentException("Conflicting receipt, schedule or parked commitments.");
        CheckPositionProvider(owner,null);
        behavior?.CheckRetirement(owner);

        // Estate settlement is rare. Stage title changes on a separate book before touching any account.
        var allocations = council.NominatedAllocations(owner);
        if (e.Other != null && Departed(e.Other))
            throw new ArgumentException("Successor has departed.");
        if (allocations != null && allocations.Any(h => Departed(h.HeirId) || (h.CareForDependent != null && Departed(h.CareForDependent))))
            throw new ArgumentException("Nominated heir or dependent has departed.");
        Commerce? staged=null;
        if (commerce?.Committed(owner)==true)
        {
            staged=Commerce.Restore(commerce.Capture(),economy,world);
            var trade=allocations == null
                ? new Trade(e.EventId,"inherit",owner,e.Tick,Other:e.Other)
                : new Trade(e.EventId,"inherit",owner,e.Tick) { Allocations = allocations };
            if (!staged.Execute(trade,economy,social))
                throw new ArgumentException("Duplicate estate receipt.");
        }
        if (commerce!=null && e.Tick<commerce.Tick) throw new ArgumentException("Stale estate.");
        if (e.Tick < CommandTick) throw new ArgumentException("Estate settlement predates existing command history.");
        if (e.Tick < SensorsObserverTick(owner)) throw new ArgumentException("Estate settlement predates existing sensor observation history.");
        var whereabouts = behavior?.WhereaboutsOf([owner]);
        council.Execute(e,social,economy!,civic,identities!,behavior,propertyTransfer:staged!=null);
        if (staged!=null) commerce=staged;
        behavior?.Retire(owner);
        cooperation?.People.Remove(owner);
        social.Apply(new(e.EventId,e.Tick,owner,"exit"),identities!,null);
        // Whoever inherits hears of it.
        if (whereabouts != null) behavior!.NoteChanges(whereabouts, identities!.ActorIds, allocations?.Select(h => h.HeirId) ?? (e.Other == null ? null : [e.Other]));
        NotifyCommandActorLost(owner, e.Tick, "exit");
        return true;
    }
}
