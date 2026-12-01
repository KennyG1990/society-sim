namespace Brickward.CombinedLoad;

public sealed record BudgetCandidate(int Resident, int Ward, int Platform)
{
    public int WardVotes { get; set; }
    public int CityVotes { get; set; }
}

public sealed record MunicipalMandate(int CountedAt, int Eligible, int Wards, int Cast, int Withheld,
    int[] Approvals, int[] ServiceVotes, int[] TerritorialVotes, string TerritorialPetition, string Form, string Proposed, string Effective,
    BudgetCandidate[] Candidates, int[] Delegates, int Executive, bool Decided, int ClosureVoters, int PoorRestVoters, int IncumbentPenalties,
    long TreasuryAtCount, long CompletedWages, long Repairs, long Loads);

public sealed class MunicipalBallot
{
    public bool Binding { get; set; }
    public string Caretaker { get; set; } = "balanced";
    public int Opened { get; set; }
    public int Due { get; set; }
    public int Cast { get; set; }
    public int Withheld { get; set; }
    public int ClosureVoters { get; set; }
    public int PoorRestVoters { get; set; }
    public int IncumbentPenalties { get; set; }
    public int[] Approvals { get; set; } = new int[3];
    public int[] ServiceVotes { get; set; } = new int[3];
    public int[] TerritorialVotes { get; set; } = new int[3];
    public int[] LastOpportunity { get; set; } = [];
    public int[] LastClosure { get; set; } = [];
    public int[] LastPoorRest { get; set; } = [];
    public List<BudgetCandidate> Candidates { get; set; } = [];
    public List<MunicipalMandate> Terms { get; set; } = [];
}

public sealed partial class CitySimulation
{
    private static readonly string[] FiscalForms = ["assembly", "ward-council", "executive"];
    private static readonly string[] BudgetPlatforms = [Balanced, Housing, Sanitation];
    private static readonly string[] TerritoryOptions = ["home-rule", "federation", "imperial-authority"];
    private MunicipalBallot? Government => Town?.District?.Government;
    private const int FiscalTerm = 7 * DayMinutes;

    public void OpenGovernment(string mode)
    {
        if (!MixedHousing || Town.Civic == null || mode is not ("resident" or "advisory"))
            throw new ArgumentException("Choose resident or advisory government in the unified town.");
        bool binding = mode == "resident";
        if (Government is {} current)
        {
            if (binding != current.Binding) throw new ArgumentException("Use the original save to change ballot authority.");
            return;
        }
        var ballot = new MunicipalBallot {
            Binding = binding, Caretaker = Town.Civic.Policy,
            LastOpportunity = new int[residents.Length], LastClosure = new int[residents.Length],
            LastPoorRest = new int[residents.Length]
        };
        Town.District!.Government = ballot;
        BeginFiscalTerm(ballot);
    }

    // A resident may report an obstruction they actually experienced. The authorities only see the count.
    private void ObserveCivicExperience(CityEvent e)
    {
        if (Government is not {} b) return;
        if (e.Kind == "waste_closure") b.LastClosure[e.ResidentId-1] = e.Tick + 1;
        if (e.Kind == "poor_housing_rest") b.LastPoorRest[e.ResidentId-1] = e.Tick + 1;
    }

    private bool RecentExperience(int stamp) => stamp > 0 && tick - (stamp - 1) < FiscalTerm;

    private int ServicePreference(int i, MunicipalBallot b)
    {
        int neutral = DailyDraw(i, 0, 3021);
        int repair = DailyDraw(i, 0, 3023) + (RecentExperience(b.LastPoorRest[i]) ? 50 : 0);
        int refuse = DailyDraw(i, 0, 3025) + (RecentExperience(b.LastClosure[i]) ? 50 : 0);
        return repair > neutral && repair > refuse ? 1 : refuse > neutral && refuse > repair ? 2 : 0;
    }

    private void BeginFiscalTerm(MunicipalBallot b)
    {
        b.Opened = tick;
        b.Due = checked((tick / DayMinutes + 7) * DayMinutes + CareStart);
        b.Cast = b.Withheld = b.ClosureVoters = b.PoorRestVoters = b.IncumbentPenalties = 0;
        b.Approvals = new int[3];
        b.ServiceVotes = new int[3];
        b.TerritorialVotes = new int[3];
        b.Candidates.Clear();
        // One willing public nominee per ward and service platform. Nomination doesn't confer office.
        var nominees = new BudgetCandidate?[DistrictCount * 3];
        var initiative = Enumerable.Repeat(-1, nominees.Length).ToArray();
        for (int i = 0; i < residents.Length; i++)
        {
            int willingness = DailyDraw(i, tick / DayMinutes, 3027);
            if (willingness < 65 || InCustody(i)) continue;
            int ward = DistrictOfTile(residents[i].Home), platform = ServicePreference(i,b);
            int slot = 3 * ward + platform;
            if (willingness <= initiative[slot]) continue;
            initiative[slot] = willingness;
            nominees[slot] = new(i+1, ward, platform);
        }
        foreach (var nominee in nominees) if (nominee != null) b.Candidates.Add(nominee);
    }

    private void HomeBallot(int i)
    {
        if (Government is not {} b || residents[i].Place != residents[i].Home || InCustody(i) ||
            b.LastOpportunity[i] == b.Opened+1) return;
        b.LastOpportunity[i] = b.Opened+1;
        var person = residents[i];
        int period = b.Opened / DayMinutes;
        // The home ballot has no trip. Participation still competes with the resident's available attention.
        if (DailyDraw(i, period, 3031) < 10 + person.Fatigue / 5) return;
        b.Cast++;
        bool closure = RecentExperience(b.LastClosure[i]), poorRest = RecentExperience(b.LastPoorRest[i]);
        if (closure) b.ClosureVoters++;
        if (poorRest) b.PoorRestVoters++;
        int issue = ServicePreference(i,b);
        b.ServiceVotes[issue]++;
        // Territorial ambition is independent of whom the resident trusts with the town budget.
        int local = DailyDraw(i, 0, 3083), compact = DailyDraw(i, 0, 3089), imperial = DailyDraw(i, 0, 3109);
        b.TerritorialVotes[compact > local && compact > imperial ? 1 : imperial > local && imperial > compact ? 2 : 0]++;
        int voice = DailyDraw(i, 0, 3037), delegateTrust = DailyDraw(i, 0, 3041), executiveTrust = DailyDraw(i, 0, 3043);
        int time = person.Fatigue / 4;
        Span<int> scores = stackalloc int[3] { voice - time, delegateTrust + time / 2, executiveTrust };
        if (b.Binding && b.Terms.LastOrDefault() is {} term)
        {
            int incumbent = Array.IndexOf(FiscalForms, term.Form);
            if (term.Decided && incumbent >= 0 && (term.Effective == Housing && poorRest && b.LastPoorRest[i] > term.CountedAt + 1 ||
                term.Effective == Sanitation && closure && b.LastClosure[i] > term.CountedAt + 1))
            {
                scores[incumbent] -= 25;
                b.IncumbentPenalties++;
            }
        }
        int threshold = 33 + DailyDraw(i, 0, 3049) / 3;
        bool approved = false;
        for (int form = 0; form < scores.Length; form++)
            if (scores[form] >= threshold) { b.Approvals[form]++; approved = true; }
        if (!approved) b.Withheld++;

        // The ward seat and executive use separate city and local counts on the same secret ballot.
        int home = DistrictOfTile(person.Home);
        BudgetCandidate? wardChoice = null, cityChoice = null;
        uint wardScore = 0, cityScore = 0;
        foreach (var c in b.Candidates)
        {
            uint score = SocialDraw(i+1, c.Resident, period, 3059) % 1000;
            if (c.Platform == issue) score += 1000;
            if (cityChoice == null || score > cityScore) { cityChoice = c; cityScore = score; }
            if (c.Ward == home && (wardChoice == null || score > wardScore)) { wardChoice = c; wardScore = score; }
        }
        if (wardChoice != null) wardChoice.WardVotes++;
        if (cityChoice != null) cityChoice.CityVotes++;
    }

    private static int UniqueLeader(int[] votes)
    {
        int high = votes.Max();
        int leader = Array.IndexOf(votes, high);
        return high > 0 && leader == Array.LastIndexOf(votes, high) ? leader : -1;
    }

    private static BudgetCandidate? Elected(IEnumerable<BudgetCandidate> candidates, bool city)
    {
        var list = candidates.ToArray();
        if (list.Length == 0) return null;
        int winner = UniqueLeader(list.Select(c => city ? c.CityVotes : c.WardVotes).ToArray());
        return winner < 0 ? null : list[winner];
    }

    private sealed record BudgetDecision(string Form, int Platform, int[] Delegates, int Executive);

    private static BudgetDecision ResolveBudget(int[] approvals, int[] priorities, IReadOnlyList<BudgetCandidate> candidates,
        int cast, int eligible, int wards)
    {
        int winner = UniqueLeader(approvals);
        if (cast * 2 < eligible || winner >= 0 && approvals[winner] * 2 <= cast) winner = -1;
        int platform = -1, executive = 0;
        List<int> delegates = [];
        if (winner == 0) platform = UniqueLeader(priorities);
        if (winner == 1)
        {
            int[] council = new int[3];
            foreach (var ward in candidates.GroupBy(c => c.Ward))
                if (Elected(ward,false) is {} seat)
                {
                    delegates.Add(seat.Resident);
                    council[seat.Platform]++;
                }
            if (2 * delegates.Count > wards) platform = UniqueLeader(council);
        }
        if (winner == 2 && Elected(candidates,true) is {} leader)
        {
            executive = leader.Resident;
            platform = leader.Platform;
        }
        return new(winner < 0 ? "caretaker" : FiscalForms[winner], platform, delegates.ToArray(), executive);
    }

    private static string TerritorialPetition(int[] votes, int cast, int eligible)
    {
        int leader = UniqueLeader(votes);
        return cast * 2 >= eligible && leader >= 0 && votes[leader] * 2 > cast ? TerritoryOptions[leader] : "no-majority";
    }

    private void CountGovernment()
    {
        if (Government is not {} b || tick < b.Due) return;
        var civic = Town.Civic!;
        int wards = civic.Districts.Count(w => w.Residents > 0);
        var decision = ResolveBudget(b.Approvals, b.ServiceVotes, b.Candidates, b.Cast, residents.Length, wards);
        string proposed = decision.Platform >= 0 ? BudgetPlatforms[decision.Platform] : b.Caretaker;
        if (b.Binding) civic.Policy = proposed;
        string petition = TerritorialPetition(b.TerritorialVotes,b.Cast,residents.Length);
        b.Terms.Add(new(tick, residents.Length, wards, b.Cast, b.Withheld, b.Approvals, b.ServiceVotes, b.TerritorialVotes, petition,
            decision.Form, proposed, civic.Policy, b.Candidates.ToArray(), decision.Delegates, decision.Executive, decision.Platform >= 0,
            b.ClosureVoters, b.PoorRestVoters, b.IncumbentPenalties, civic.Treasury,
            civic.Districts.Sum(w => w.CompletedWages), civic.Districts.Sum(w => w.Repairs),
            civic.Districts.Sum(w => w.RefuseCollected)));
        if (b.Terms.Count > 8) b.Terms.RemoveAt(0);
        BeginFiscalTerm(b);
    }

    public object? GovernmentReport() => Government is not {} b ? null : new {
        b.Binding, b.Caretaker, b.Opened, nextCount = b.Due, nominations = b.Candidates.Count,
        turnoutSoFar = b.Cast, terms = b.Terms, serviceOutcomes = ServiceOutcomes(b)
    };

    // Counts snapshot the treasury before the incoming term does any work. Differences
    // show activity during a term, including completion of orders it inherited.
    private IEnumerable<object> ServiceOutcomes(MunicipalBallot b)
    {
        var civic = Town.Civic!;
        for (int index = 0; index < b.Terms.Count; index++)
        {
            var start = b.Terms[index];
            var next = index + 1 < b.Terms.Count ? b.Terms[index + 1] : null;
            long closingCash = next?.TreasuryAtCount ?? civic.Treasury;
            yield return new {
                fromTick = start.CountedAt, throughTick = next?.CountedAt ?? tick,
                openInterval = next == null, start.Form, start.Proposed, start.Effective,
                treasuryChangeCents = closingCash - start.TreasuryAtCount,
                municipalGrossWagesCents = (next?.CompletedWages ?? civic.Districts.Sum(w => w.CompletedWages)) - start.CompletedWages,
                housingRepairUnits = (next?.Repairs ?? civic.Districts.Sum(w => w.Repairs)) - start.Repairs,
                refuseLoadsCollected = (next?.Loads ?? civic.Districts.Sum(w => w.RefuseCollected)) - start.Loads
            };
        }
    }

    private void CheckBallotTotals(int cast, int withheld, int[] approvals, int[] priorities, int[] territory,
        IReadOnlyList<BudgetCandidate> candidates, int closures, int poorRest, int penalties)
    {
        if (cast < 0 || cast > residents.Length || withheld < 0 || withheld > cast ||
            approvals.Length != 3 || priorities.Length != 3 || territory.Length != 3 ||
            approvals.Any(v => v < 0 || v > cast - withheld) || approvals.Sum() < cast - withheld ||
            priorities.Any(v => v < 0 || v > cast) || priorities.Sum() != cast ||
            territory.Any(v => v < 0 || v > cast) || territory.Sum() != cast ||
            closures < 0 || closures > cast || poorRest < 0 || poorRest > cast ||
            penalties < 0 || penalties > Math.Min(cast, closures + poorRest))
            throw new InvalidDataException("Ballots, experiences and public totals disagree.");
        if (candidates.Count > DistrictCount * 3 || candidates.Any(c => c == null ||
            (uint)(c.Resident - 1) >= residents.Length || (uint)c.Ward >= DistrictCount ||
            (uint)c.Platform >= 3 || c.CityVotes < 0 || c.CityVotes > cast || c.WardVotes < 0 || c.WardVotes > cast) ||
            candidates.Select(c => c.Resident).Distinct().Count() != candidates.Count ||
            candidates.Select(c => (c.Ward,c.Platform)).Distinct().Count() != candidates.Count ||
            candidates.Sum(c => c.CityVotes) != (candidates.Count == 0 ? 0 : cast) || candidates.Sum(c => c.WardVotes) > cast)
            throw new InvalidDataException("Invalid election slate or candidate totals.");
    }

    private void VerifyGovernment()
    {
        if (Government is not {} b) return;
        if (!MixedHousing || !BudgetPlatforms.Contains(b.Caretaker) || b.Opened < 0 || b.Opened > tick ||
            b.Due != (b.Opened / DayMinutes + 7L) * DayMinutes + CareStart || tick >= b.Due ||
            b.LastOpportunity.Length != residents.Length || b.LastClosure.Length != residents.Length ||
            b.LastPoorRest.Length != residents.Length || b.Terms.Count > 8 ||
            b.LastOpportunity.Any(v => v < 0 || v > b.Opened+1) ||
            b.LastOpportunity.Count(v => v == b.Opened+1) < b.Cast ||
            b.LastClosure.Any(v => v < 0 || v > (long)tick+1) || b.LastPoorRest.Any(v => v < 0 || v > (long)tick+1))
            throw new InvalidDataException("Invalid municipal election calendar or participation register.");
        CheckBallotTotals(b.Cast,b.Withheld,b.Approvals,b.ServiceVotes,b.TerritorialVotes,b.Candidates,
            b.ClosureVoters,b.PoorRestVoters,b.IncumbentPenalties);
        int previous = -1;
        foreach (var t in b.Terms)
        {
            if (t.Eligible != residents.Length || t.Wards is < 1 or > DistrictCount || t.CountedAt > tick ||
                t.CountedAt < 0 || t.CountedAt % DayMinutes != CareStart || previous >= 0 && t.CountedAt-previous != FiscalTerm ||
                t.TreasuryAtCount < 0 || t.CompletedWages < 0 || t.Repairs < 0 || t.Loads < 0)
                throw new InvalidDataException("Invalid fiscal term or account observation.");
            previous = t.CountedAt;
            CheckBallotTotals(t.Cast,t.Withheld,t.Approvals,t.ServiceVotes,t.TerritorialVotes,t.Candidates,
                t.ClosureVoters,t.PoorRestVoters,t.IncumbentPenalties);
            var decision = ResolveBudget(t.Approvals,t.ServiceVotes,t.Candidates,t.Cast,t.Eligible,t.Wards);
            if (t.Form != decision.Form || t.Executive != decision.Executive || !t.Delegates.SequenceEqual(decision.Delegates) ||
                t.Decided != (decision.Platform >= 0) || t.Proposed != (t.Decided ? BudgetPlatforms[decision.Platform] : b.Caretaker) ||
                t.TerritorialPetition != TerritorialPetition(t.TerritorialVotes,t.Cast,t.Eligible) ||
                !BudgetPlatforms.Contains(t.Effective) || b.Binding && t.Effective != t.Proposed)
                throw new InvalidDataException("The public mandate disagrees with the count.");
        }
        if (previous >= 0 && previous != b.Opened || b.Binding && Town.Civic!.Policy != (b.Terms.LastOrDefault()?.Effective ?? b.Caretaker))
            throw new InvalidDataException("Service priority is outside the current mandate.");
    }
}
