using System.Security.Cryptography;
using System.Text.Json;

namespace SocietySim.Hosting;

// Permission to share one genuinely transferable level. No group, office, vote or recipient is an input.
public sealed record CooperationPolicy(string ActorId, string NeedId, long Revision, int Initiative,
    int TrustFloor, int MaxContribution, long Reserve, int MaxShare, int Fee, bool Active = true)
{
    public MandateRule? Mandate { get; init; }
}
public sealed record Ballot(string Actor, string? Choice=null);
public sealed record Pledge(string Actor, int Amount);
public sealed record Meeting(long Tick, string Site, string Reason, string? Group = null,
    string? Leader = null, string? Worker = null, int Units = 0, Ballot[]? Votes = null,
    Pledge[]? Payments = null, string? Receipt = null);
public sealed record CooperationView(CooperationPolicy Policy, string? WaitingAt = null,
    long? Since = null, Meeting? Last = null, string? WithheldFrom = null);
internal sealed record CooperationImage(CooperationView[] People);

internal sealed class Cooperation
{
    internal readonly Dictionary<string,CooperationView> People = new(StringComparer.Ordinal);
    internal static string Group(string site,string need,string currency) => "mutual/" +
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[]{site,need,currency})));

    internal bool Set(CooperationPolicy policy, Behavior world, AccountLedger ledger, bool restore=false)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var old = People.GetValueOrDefault(policy.ActorId);
        if (old?.Policy == policy) return false;
        if (!restore && world.NetworkTransit?.Invoke(policy.ActorId) == true)
            throw new ArgumentException("In-transit participant cannot modify local cooperation policy.");
        if (policy.Revision < 1 || (!restore && policy.Revision-1 != (old?.Policy.Revision ?? 0)) ||
            policy.Initiative is < 0 or > 100 || policy.TrustFloor is < 0 or > 100 || policy.Mandate is { Valid:false } ||
            policy.MaxContribution is < 0 or > 1000000 || policy.Reserve < 0 ||
            policy.MaxShare is < 0 or > 10000 || policy.Fee is < 0 or > 1000000 ||
            (policy.MaxShare > 0) != (policy.Fee > 0) || !world.HasNeed(policy.ActorId,policy.NeedId) ||
            !ledger.Exists(policy.ActorId) || ledger.Protected(policy.ActorId))
            throw new ArgumentException("Check enrollment, account, need, revision and consent limits.");
        People[policy.ActorId] = new(policy);
        return true;
    }

    internal CooperationImage Capture() => new(People.Values.OrderBy(p=>p.Policy.ActorId,StringComparer.Ordinal).ToArray());
    internal static Cooperation Restore(CooperationImage? image, Behavior world, AccountLedger ledger,
        Social social, Institution institutions)
    {
        var result = new Cooperation();
        foreach (var row in image?.People ?? [])
        {
            if (result.People.ContainsKey(row.Policy.ActorId) || !result.Set(row.Policy,world,ledger,true) ||
                row.Since is < 0 || row.Since > world.Now || (row.WaitingAt==null)!=(row.Since==null) ||
                row.Last?.Tick > world.Now || row.Last?.Tick < 0 ||
                row.Last?.Group is string group && (!social.Managed(group) || !institutions.Owns(group,group) ||
                    group!=Group(row.Last.Site,row.Policy.NeedId,ledger.Balance(row.Policy.ActorId).Currency)) ||
                row.Last!=null && !institutions.Matches(row.Policy.ActorId,row.Last))
                throw new InvalidDataException("Invalid cooperation checkpoint.");
            result.People[row.Policy.ActorId]=row;
        }
        return result;
    }
}

internal sealed partial class Behavior
{
    internal EngineSession? Coordinator { get; set; }
    internal bool HasNeed(string actor,string need) => minds.TryGetValue(actor,out var m) && m.RetiredAt==null &&
        actors[actor].Levels.Any(l=>l.NeedId==need);
    internal bool FreeAt(string actor,string site) => minds.TryGetValue(actor,out var m) && m.Step==null &&
        !HostExecutes(m) && m.Place==site && !HasSustainedOccupancy(actor) && society?.Attending(actor,tick)!=true &&
        ProductionShift?.Invoke(actor,tick)!=true && SkillsShift?.Invoke(actor,tick)!=true && NetworkTransit?.Invoke(actor)!=true && (m.Goals==null || m.BusyAt!=tick);
    internal string[] Attendees(string site) => contacts[site].Where(a => NetworkTransit?.Invoke(a) != true && !HasSustainedOccupancy(a)).Take(33).ToArray();

    internal int Surplus(string actor, string need, LevelState[]? levelsOverride = null)
    {
        var cutoff = (minds[actor].Profile.Threshold * needs[need].Capacity + 99)/100;
        var levels = levelsOverride ?? actors[actor].Levels;
        return Level(actor, levels.First(l => l.NeedId == need), tick) - cutoff;
    }

    internal void ShareLevel(string donor,string recipient,string need,int units)
    {
        // Only the recipient is outside the wake queue. Preserve the donor's turn and update its urgency.
        void Adjust(string actor,int delta)
        {
            BeforeNeedMutation?.Invoke(actor, tick);
            var prior = actors[actor];
            var copy = (LevelState[])prior.Levels.Clone();
            int i = Array.FindIndex(copy,l=>l.NeedId==need);
            copy[i] = ApplyDeltaToLevel(actor,copy[i],tick,delta,clampUnderflow:true,out _)!;
            actors[actor]=prior with { Levels=copy };
        }
        Adjust(donor,-units);
        Adjust(recipient,units);
        var giver=minds[donor];
        queue.Remove(Key(giver));
        long due=Math.Min(giver.Due,tick+1);
        minds[donor]=giver with { Due=due, Priority=Urgency(giver.Profile,due), BusyAt=tick };
        queue.Add(Key(minds[donor]));
    }
}

public sealed partial class EngineSession
{
    internal bool ReceivedAid(string actor,long tick) =>
        cooperation?.People.GetValueOrDefault(actor)?.Last is { Reason:"served" } meeting && meeting.Tick==tick;

    public bool SetCooperation(CooperationPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        CheckForkMutation();
        return RecordApplied(Enabled(cooperation,"cooperation").Set(policy,Decisions,economy!),
            CurrentMaxTick(), "cooperation", "policy", actorId: policy.ActorId, subjectId: policy.NeedId);
    }

    public CooperationView ReadCooperation(MindQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var row=Enabled(cooperation,"cooperation").People[query.ActorId ?? ""];
        return row.Last is not { } m ? row : row with { Last=m with
            { Votes=m.Votes?.ToArray(), Payments=m.Payments?.ToArray() } };
    }

    internal bool WouldTryOrganize(Mind mind, bool lacksPlan, LevelState[]? levelsOverride = null)
    {
        var people = cooperation!.People;
        string who = mind.Profile.ActorId, site = mind.Place;
        if (!people.TryGetValue(who, out var state) || !state.Policy.Active) return false;
        var policy = state.Policy;
        string need = policy.NeedId;
        var sim = Decisions;
        long now = sim.Now;
        int deficit = -sim.Surplus(who, need, levelsOverride);
        if (!lacksPlan || deficit <= 0 || !sim.FreeAt(who, site)) return false;
        if (state.WaitingAt != site || state.Since == null || state.Since >= now) return false;
        var ledger = economy!;
        var network = social!;
        var council = institution!;
        string currency = ledger.Balance(who).Currency;
        var nearby = sim.Attendees(site);
        if (nearby.Length > 32) return false;
        if (now < council.Tick || now < network.Tick || now < (commerce?.Tick ?? 0) ||
            now < CoalitionsTick || now < AffectTick || now < SkillsTick || now < NetworkTick) return false;
        var local = nearby.Where(a => people.TryGetValue(a, out var p) && p.Policy.Active &&
                p.Policy.NeedId == need && sim.FreeAt(a, site) && ledger.Accepts(a, currency))
            .Select(a => people[a].Policy).ToArray();
        string name = Cooperation.Group(site, need, currency);
        bool existing = network.Managed(name);
        if (!existing && (network.GroupExists(name) || ledger.Exists(name) ||
            identities!.Resolve(new(ActorId: name)) != null || commerce?.Committed(name) == true ||
            parkedOwners?.Contains(name) == true)) return false;
        if (local.Length < 3 && !existing) return false;
        var procedure = existing ? network.Procedure(name) : local[0].Mandate;
        if (local.Any(v => v.Mandate != procedure)) return false;
        var ballots = local.Select(v =>
        {
            string? endorsed = coalitions?.EndorsedCandidate(v.ActorId, name, now, ActiveDepSeq);
            var preferred = endorsed == null ? null : local.FirstOrDefault(c => c.ActorId == endorsed &&
                c.Initiative > 0 && c.ActorId != v.ActorId && people[v.ActorId].WithheldFrom != c.ActorId &&
                network.Preference(v.ActorId, c.ActorId, now) >= v.TrustFloor);
            var pick = preferred ?? local.Where(c => c.Initiative > 0 &&
                    c.ActorId != v.ActorId && people[v.ActorId].WithheldFrom != c.ActorId &&
                    network.Preference(v.ActorId, c.ActorId, now) >= v.TrustFloor)
                .OrderByDescending(c => c.Initiative + network.Preference(v.ActorId, c.ActorId, now))
                .ThenBy(c => c.ActorId, StringComparer.Ordinal).FirstOrDefault();
            return new Ballot(v.ActorId, pick?.ActorId);
        }).ToArray();
        string? leader = MandateRule.Winner(ballots.Select(v => v.Choice), local.Length, procedure);
        if (leader == null || local.Length < 3) return false;
        var volunteers = local.Where(v => v.ActorId != who && v.MaxShare > 0 && !council.Worked(v.ActorId, now)
            && sim.Surplus(v.ActorId, need) > 0 && network.Preference(who, v.ActorId, now) >= policy.TrustFloor &&
            network.Preference(v.ActorId, who, now) >= v.TrustFloor && ledger.Balance(v.ActorId).Amount <= long.MaxValue - v.Fee &&
            coalitions?.BlocksLabor(v.ActorId, who, site, null, v.Fee, now, ActiveDepSeq) != true &&
            coalitions?.BlocksUnrestricted(v.ActorId, who, site, now, ActiveDepSeq) != true &&
            coalitions?.BlocksUnrestricted(who, v.ActorId, site, now, ActiveDepSeq) != true)
            .OrderBy(v => v.Fee).ThenByDescending(v => network.Preference(who, v.ActorId, now))
            .ThenBy(v => v.ActorId, StringComparer.Ordinal).ToArray();
        if (volunteers.Length == 0) return false;
        foreach (var worker in volunteers)
        {
            int unpaid = worker.Fee;
            foreach (var p in local.OrderByDescending(p => network.Preference(p.ActorId, who, now)))
            {
                if (p.ActorId == worker.ActorId || network.Preference(p.ActorId, worker.ActorId, now) < p.TrustFloor ||
                    network.Preference(p.ActorId, leader, now) < p.TrustFloor ||
                    coalitions?.BlocksUnrestricted(p.ActorId, who, site, now, ActiveDepSeq) == true ||
                    coalitions?.BlocksUnrestricted(p.ActorId, worker.ActorId, site, now, ActiveDepSeq) == true) continue;
                long spare = ledger.Balance(p.ActorId).Amount - p.Reserve;
                int amount = (int)Math.Clamp(spare, 0, Math.Min(p.MaxContribution, unpaid));
                if (amount <= 0) continue;
                if ((unpaid -= amount) == 0) return true;
            }
            if (unpaid == 0) return true;
        }
        return false;
    }

    internal bool TryOrganize(Mind mind, bool lacksPlan, LevelState[]? levelsOverride = null)
    {
        var people=cooperation!.People;
        string who=mind.Profile.ActorId, site=mind.Place;
        if (!people.TryGetValue(who,out var state) || !state.Policy.Active) return false;
        var policy=state.Policy;
        string need=policy.NeedId;
        var sim=Decisions;
        long now=sim.Now;
        int deficit=-sim.Surplus(who, need, levelsOverride);
        if (!lacksPlan || deficit<=0 || !sim.FreeAt(who,site))
        {
            if (state.Since!=null) people[who]=state with { WaitingAt=null,Since=null,
                WithheldFrom=deficit<=0 ? null : state.WithheldFrom };
            return false;
        }
        if (state.WaitingAt!=site || state.Since==null || state.Since>=now)
        {
            people[who]=state with { WaitingAt=site,Since=now };
            return false;
        }
        var ledger=economy!;
        var network=social!;
        var council=institution!;
        string currency=ledger.Balance(who).Currency;
        var nearby=sim.Attendees(site);
        // Never turn a sampled minority of a crowded site into an apparent majority.
        bool Refuse(string why,Ballot[]? votes=null,string? group=null,string? leader=null)
        {
            people[who]=state with { Last=new(now,site,why,group,leader,Votes:votes) };
            return false;
        }
        if (nearby.Length>32) return Refuse("crowded");
        if (now<council.Tick || now<network.Tick || now<(commerce?.Tick??0) || now<CoalitionsTick || now<AffectTick || now<SkillsTick || now<NetworkTick) return Refuse("clock");
        var local=nearby.Where(a=>people.TryGetValue(a,out var p) && p.Policy.Active &&
                p.Policy.NeedId==need && sim.FreeAt(a,site) && ledger.Accepts(a,currency))
            .Select(a=>people[a].Policy).ToArray();
        string name=Cooperation.Group(site,need,currency);
        bool existing=network.Managed(name);
        if (!existing && (network.GroupExists(name) || ledger.Exists(name) ||
            identities!.Resolve(new(ActorId:name))!=null || commerce?.Committed(name)==true ||
            parkedOwners?.Contains(name)==true)) return Refuse("occupied");
        if (local.Length<3 && !existing) return Refuse("contact");
        var procedure=existing ? network.Procedure(name) : local[0].Mandate;
        bool conflict=local.Any(v=>v.Mandate!=procedure);
        if (conflict && !existing) return Refuse("procedureConflict");
        // Voters can abstain. A candidate cannot cast a vote for itself.
        var ballots=local.Select(v =>
        {
            string? endorsed = coalitions?.EndorsedCandidate(v.ActorId, name, now, ActiveDepSeq);
            var preferred = endorsed == null ? null : local.FirstOrDefault(c => c.ActorId == endorsed &&
                c.Initiative > 0 && c.ActorId != v.ActorId && people[v.ActorId].WithheldFrom != c.ActorId &&
                network.Preference(v.ActorId, c.ActorId,now) >= v.TrustFloor);
            var pick = preferred ?? local.Where(c => c.Initiative > 0 &&
                    c.ActorId != v.ActorId && people[v.ActorId].WithheldFrom != c.ActorId &&
                    network.Preference(v.ActorId, c.ActorId,now) >= v.TrustFloor)
                .OrderByDescending(c => c.Initiative + network.Preference(v.ActorId, c.ActorId,now))
                .ThenBy(c => c.ActorId, StringComparer.Ordinal).FirstOrDefault();
            return new Ballot(v.ActorId, pick?.ActorId);
        }).ToArray();
        string? leader=MandateRule.Winner(ballots.Select(v=>v.Choice),local.Length,procedure);
        if (leader==null && !existing) return Refuse("noMandate",ballots);

        // Event IDs are independent of batch boundaries, admission order and host sessions.
        int sequence=0;
        string Next()
        {
            string id;
            do id=FormattableString.Invariant($"mutual-event/{network.Count}/{council.Count}/{sequence++}");
            while (network.HasEventOrAnnouncement(id, now) || council.HasEvent(id));
            return id;
        }
        void SocialAct(string actor,string kind,string? other=null) =>
            network.Apply(new(Next(),now,actor,kind,other,name)
                { Mandate=kind=="assemble"?procedure:null },identities!,sim);
        string Act(string actor,string kind,long amount=0,string? other=null,string? reference=null,
            string? receipt=null,int? units=null)
        {
            string id=receipt??Next();
            council.Execute(new(id,now,name,actor,kind,site,other,reference,amount,
                kind=="serve"?"share":null,kind=="charter"?name:null,units),network,ledger,civic,identities!,sim);
            return id;
        }
        if (!existing) SocialAct(leader!,"assemble");
        else foreach (var member in network.Members(name))
            if (!local.Any(p=>p.ActorId==member && p.Mandate==procedure)) SocialAct(member,"leave");
        if (conflict) return Refuse("procedureConflict");
        foreach (var v in ballots)
            if (!network.Member(name,v.Actor)) SocialAct(v.Actor,"join");
        foreach (var v in ballots)
            if (network.Vote(name,v.Actor)!=v.Choice) SocialAct(v.Actor,"support",v.Choice);
        if (leader==null || local.Length<3) return Refuse("noMandate",ballots,name);
        if (!existing)
        {
            ledger.Open(new(name,currency,0));
            Act(leader,"charter");
        }
        var volunteers=local.Where(v=>v.ActorId!=who && v.MaxShare>0 && !council.Worked(v.ActorId,now)
            && sim.Surplus(v.ActorId,need)>0 && network.Preference(who,v.ActorId,now)>=policy.TrustFloor &&
            network.Preference(v.ActorId,who,now)>=v.TrustFloor && ledger.Balance(v.ActorId).Amount<=long.MaxValue-v.Fee &&
            coalitions?.BlocksLabor(v.ActorId,who,site,null,v.Fee,now,ActiveDepSeq)!=true &&
            coalitions?.BlocksUnrestricted(v.ActorId,who,site,now,ActiveDepSeq)!=true &&
            coalitions?.BlocksUnrestricted(who,v.ActorId,site,now,ActiveDepSeq)!=true)
            .OrderBy(v=>v.Fee).ThenByDescending(v=>network.Preference(who,v.ActorId,now))
            .ThenBy(v=>v.ActorId,StringComparer.Ordinal).ToArray();
        if (volunteers.Length==0) return Refuse("noWorker",ballots,name,leader);
        foreach (var worker in volunteers)
        {
            // Validate the entire budget before the first debit. Never spend a nonparticipant's funds.
            int unpaid=worker.Fee;
            var contributions=new List<Pledge>();
            foreach (var p in local.OrderByDescending(p=>network.Preference(p.ActorId,who,now)))
            {
                if (p.ActorId==worker.ActorId || network.Preference(p.ActorId,worker.ActorId,now)<p.TrustFloor ||
                    network.Preference(p.ActorId,leader,now)<p.TrustFloor ||
                    coalitions?.BlocksUnrestricted(p.ActorId,who,site,now,ActiveDepSeq)==true ||
                    coalitions?.BlocksUnrestricted(p.ActorId,worker.ActorId,site,now,ActiveDepSeq)==true) continue;
                long spare=ledger.Balance(p.ActorId).Amount-p.Reserve;
                int amount=(int)Math.Clamp(spare,0,Math.Min(p.MaxContribution,unpaid));
                if (amount<=0) continue;
                contributions.Add(new(p.ActorId,amount));
                if ((unpaid-=amount)==0) break;
            }
            if (unpaid!=0) continue;
            int units=Math.Min(deficit,Math.Min(worker.MaxShare,sim.Surplus(worker.ActorId,need)));
            if (!council.Staffed(name,worker.ActorId)) Act(worker.ActorId,"volunteer");
            string receipt=Next();
            foreach (var contribution in contributions) Act(contribution.Actor,"contribute",contribution.Amount,reference:receipt);
            Act(leader,"serve",worker.Fee,worker.ActorId,who,receipt,units);
            sim.ShareLevel(worker.ActorId,who,need,units);
            SocialAct(worker.ActorId,"help",who);
            bool complete=units==deficit;
            // Assistance earns trust for the actual worker. It cannot convert a dissenting vote.
            if (network.Vote(name,who)==leader)
                Act(who,"review",other:complete?leader:null,reference:receipt);
            people[who]=new(policy,complete?null:site,complete?null:state.Since,
                new(now,site,"served",name,leader,worker.ActorId,units,ballots,contributions.ToArray(),receipt),
                complete?null:leader);
            return true;
        }
        return Refuse("unfunded",ballots,name,leader);
    }
}
