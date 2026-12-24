namespace SocietySim.Hosting;

// Loss of a host actor has no implied beneficiary, refund, delivery or completed action.
public sealed record ActorLoss(string World,string EventId,string ActorId,long IdentityRevision,
    long Revision,long Tick,string Reason,string? SessionId=null);
public sealed record TerminalRecord(ActorLoss Loss,string Proof);

public sealed partial class EngineSession
{
    private readonly HashSet<string> terminalActors=new(StringComparer.Ordinal);

    public bool RetireActor(ActorLoss input)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckForkMutation(input.Tick);
        var book=Decisions;
        if (!book.CanRetire(input,executionSession,identities!)) return false;
        string id=input.ActorId;
        if (commerce?.Committed(id)==true || parkedOwners?.Contains(id)==true ||
            ScheduledActors(workday?.Capture().Setup??image.Workday?.Setup).Contains(id) ||
            households?.HasActiveMembershipOrShift(id, input.Tick)==true || parkedHouseholdActors?.Contains(id)==true ||
            ActiveCrewCoordinator(id) ||
            NetworkInTransit(id) ||
            settlementNetwork?.UsesAccount(id)==true ||
            parkedNetworkAccounts?.Contains(id)==true ||
            institution?.HasFacilityRole(id)==true)
            throw new InvalidOperationException("Resolve custody, trade and scheduled work before retirement.");
        if (image.Cooperation?.People.Any(p=>p.Policy.ActorId==id)==true)
            throw new InvalidOperationException("Restore the actor's cooperation policy before retirement.");
        if (parkedCommandActors?.Contains(id)==true)
            throw new InvalidOperationException("Restore command context before retirement.");
        if (image.Social?.Events.Length>0 || image.Social?.Announcements?.Length>0 ||
            image.Coalitions?.Events.Length>0 ||
            image.Affect?.Events.Length>0 || image.Affect?.Daily != null ||
            image.Skills?.Events.Length>0 || image.Network?.Events.Length>0 ||
            social?.Outstanding(id)==true ||
            (commerce?.Tick??0)>input.Tick || (institution?.Tick??0)>input.Tick ||
            (households?.LastTick??0)>input.Tick || CoalitionsTick>input.Tick || AffectTick>input.Tick ||
            SkillsTick>input.Tick || NetworkTick>input.Tick || CommandTick>input.Tick ||
            SensorsObserverTick(id)>input.Tick ||
            social?.HasEventOrAnnouncement(input.EventId)==true)
            throw new InvalidOperationException("Restore social context and resolve existing obligations first.");
        // This is the last fallible step. Preserve exit semantics if a social authority is present.
        social?.Apply(new(input.EventId,input.Tick,id,"exit"),identities!,null);
        if (social == null)
        {
            affect?.MarkRetiredWithoutExit(id);
            skills?.MarkRetiredWithoutExit(id);
            settlementNetwork?.MarkRetiredWithoutExit(id);
        }
        affect?.FreezeActorAt(id, input.Tick, behavior, identities, social, EmitDailyMoodDelta);
        book.CommitRetirement(input with { SessionId=null });
        terminalActors.Add(id);
        cooperation?.People.Remove(id);
        bool recorded = RecordApplied(true, input.Tick, "behavior", "retire", eventId: input.EventId,
            actorId: input.ActorId, referenceId: input.Reason);
        NotifyCommandActorLost(id, input.Tick, "retire");
        return recorded;
    }

    private void LoadTerminalActors(Image snapshot)
    {
        foreach (var ev in snapshot.Lifecycle?.Events ?? [])
            if (ev.Kind == "death") terminalActors.Add(ev.ActorId);
        var lost=snapshot.Behavior?.Autonomy?.Minds.Where(m=>m.Terminal!=null).ToArray()??[];
        if (lost.Length==0) return;
        var ids=snapshot.Identities!.ToDictionary(a=>a.ActorId,StringComparer.Ordinal);
        foreach (var m in lost)
        {
            var r=m.Terminal!.Loss;
            if ((!terminalActors.Add(r.ActorId) && snapshot.Lifecycle?.Events.Any(ev => ev.Kind == "death" && ev.ActorId == r.ActorId) != true) ||
                !ids.TryGetValue(r.ActorId,out var binding) ||
                binding.Revision!=r.IdentityRevision || m.Profile.ActorId!=r.ActorId ||
                m.RetiredAt!=r.Tick || r.World!=snapshot.World || r.SessionId!=null)
                throw new InvalidDataException("Terminal identity and clock must match the saved actor.");
        }
    }
}

internal sealed partial class Behavior
{
    private readonly HashSet<string> lossEvents=new(StringComparer.Ordinal);
    internal void CheckLifecycleBlock(string actor, bool allowEnrolled, long atTick)
    {
        Require(actors.GetValueOrDefault(actor)?.Last?.State != "pending", "Resolve pending behavior action first.");
        Require(!carrying.ContainsKey(actor) && !HasActorCapacityClaim(actor) && !HasActiveExclusiveAgreement(actor) && !HasBorrowedAsset(actor) && !HasSustainedOccupancy(actor),
            "Resolve active behavior custody before lifecycle transition.");
        if (minds.TryGetValue(actor, out var m))
            Require(allowEnrolled && m.RetiredAt == null && !HostExecutes(m) && atTick == tick &&
                m.Step == null && !m.Waiting && queue.Contains(Key(m)) &&
                m.Progress?.State is not ("paused" or "ready"),
                "Active behavior timeline prevents this lifecycle transition.");
    }
    private string LossProof(Mind m,ActorLoss loss) =>
        Hash(new { world,loss,m.Place,m.Turns,m.LastResult,m.LastReceipt });

    internal bool CanRetire(ActorLoss input,string session,ActorIdentities ids)
    {
        if (World.Execution=="mixed") CheckSession(session,input.SessionId);
        else Require(World.Execution=="host" && input.SessionId==null,"Host authority required.");
        ModuleCatalog.CheckId(input.EventId,"eventId");
        ModuleCatalog.CheckId(input.Reason,"reason");
        var m=minds[input.ActorId];
        Require(input.World==world && HostExecutes(m) && input.Revision==(m.Owner?.Revision??0) &&
            input.IdentityRevision==ids.Resolve(new(ActorId:input.ActorId))?.Revision,"Incorrect actor or executor revision.");
        if (m.Terminal!=null)
        {
            Require(m.Terminal.Loss==(input with { SessionId=null }),"Conflicting terminal event.");
            return false;
        }
        Require(input.Tick==tick && !lossEvents.Contains(input.EventId) && m.RetiredAt==null,
            "Stale or repeated loss.");
        Require(m.Step==null && !m.Waiting && queue.Contains(Key(m)) &&
            actors[input.ActorId].Last?.State!="pending" && m.Progress?.State is not ("paused" or "ready"),
            "Reconcile the pending operation with confirmed evidence before retiring.");
        Require(!HasActorCapacityClaim(input.ActorId) && !HasActiveExclusiveAgreement(input.ActorId) && !HasBorrowedAsset(input.ActorId) && !HasSustainedOccupancy(input.ActorId) && CanAutoRequeueShortageOnRetire(input.ActorId),
            "Resolve partial order custody before retiring.");
        return true;
    }

    internal void CommitRetirement(ActorLoss loss)
    {
        RequeueShortageOnRetire(loss.ActorId);
        var m=minds[loss.ActorId];
        lossEvents.Add(loss.EventId);
        Retire(loss.ActorId);
        minds[loss.ActorId]=minds[loss.ActorId] with { Terminal=new(loss,LossProof(m,loss)) };
    }

    private void RestoreTerminal(Mind m)
    {
        if (m.Terminal is not {} saved) return;
        var r=saved.Loss;
        Require(HostExecutes(m) && r.World==world && r.SessionId==null && r.ActorId==m.Profile.ActorId &&
            r.Tick==m.RetiredAt && r.IdentityRevision>0 && r.Revision==(m.Owner?.Revision??0) &&
            ModuleCatalog.ValidId(r.EventId) && ModuleCatalog.ValidId(r.Reason) &&
            saved.Proof==LossProof(m,r) && lossEvents.Add(r.EventId),"Invalid terminal record.");
    }
}
