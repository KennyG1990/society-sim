namespace Brickward.CombinedLoad;

/// <summary>A census household owns one or two residents at the same home address.
/// As in resident-development/ties.py, each person keeps their own view of the relationship.</summary>
public sealed class SocialLifeState
{
    public int[] PartnerId { get; set; } = [];
    public int[] Pantry { get; set; } = [];
    public int[] Trust { get; set; } = [];
    public int[] Contacts { get; set; } = [];
    public CityEvent?[] LastEncounter { get; set; } = [];
    public CityEvent?[] LastDecisionEvidence { get; set; } = [];
    public CityEvent?[] LastInfluencedDecision { get; set; } = [];
    public int[] LastBreakfastDay { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HouseholdHistoryState? History { get; set; }
    public bool UseRelationshipHistory { get; set; } = true;
    public long SoldAtStart { get; set; }
    public long Packed { get; set; }
    public long AteOwn { get; set; }
    public long Shared { get; set; }
    public long Declined { get; set; }
    public long HistoryChangedChoices { get; set; }
    public SocialChoice? FirstChanged { get; set; }
}

public sealed record SocialChoice(int Tick, int Giver, int Requester, int Draw, int WithoutHistory,
    int WithHistory, int Trust, int GiverHunger, int RequesterHunger, bool Gave, CityEvent Prior,
    long GiverReceipt, long RequesterReceipt);
public sealed record SocialTotals(int People, int Households, int ResidentsLivingAlone, long Packed,
    long Held, long AteOwn, long Shared, long Declined, long ChangedChoices, SocialChoice? FirstChanged)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? SharedAtPlaza { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? PreparedForHousehold { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? InfantMeals { get; init; }
}
public sealed record SocialPerson(int ResidentId, int HouseholdId, int? HousemateId, string Relationship,
    int SharingPreference, int HungerToAskForHelp, int Pantry, int Trust, int Contacts, CityEvent? LastEncounter);

public sealed partial class CitySimulation
{
    private const int PortionRelief = 27; // Same hunger unit as the city's BuyGroceries.

    public void InitializeSocialLife()
    {
        var t = Town ?? throw new InvalidOperationException("Initialize the town before the social census.");
        if (hasPartialAdvance) throw new InvalidOperationException("Finish the current town update before taking a household census.");
        if (t.Social != null) throw new InvalidOperationException("The social census is already present.");
        int n = residents.Length;
        var social = new SocialLifeState {
            PartnerId = new int[n], Pantry = new int[n], Trust = new int[n], Contacts = new int[n],
            LastEncounter = new CityEvent?[n], LastDecisionEvidence = new CityEvent?[n],
            LastInfluencedDecision = new CityEvent?[n], LastBreakfastDay = Enumerable.Repeat(-1, n).ToArray(),
            SoldAtStart = stockUnitsSold
        };
        void Pair(int a, int b)
        {
            if (residents[a].Home != residents[b].Home)
                throw new InvalidOperationException("Household members must live at the same home.");
            social.PartnerId[a] = b + 1;
            social.PartnerId[b] = a + 1;
        }
        foreach (int carer in CaregiverIndices()) Pair(carer, carer + 1);
        // A building may have many households. Assign remaining residents to two-person
        // units in census order; at most one unpaired resident remains per occupied tile.
        var unpaired = new Dictionary<int, int>();
        for (int i = 0; i < n; i++)
        {
            if (social.PartnerId[i] != 0) continue;
            if (unpaired.Remove(residents[i].Home, out int other)) Pair(other, i);
            else unpaired.Add(residents[i].Home, i);
        }
        t.Social = social;
    }

    private static uint SocialDraw(int person, int other, int moment, uint salt)
    {
        unchecked
        {
            uint hash = (uint)person * 0x9e3779b9u ^ (uint)other * 0x85ebca6bu ^
                        (uint)moment * 0xc2b2ae35u ^ salt;
            hash ^= hash >> 16;
            hash *= 0x7feb352du;
            hash ^= hash >> 15;
            hash *= 0x846ca68bu;
            return hash ^ (hash >> 16);
        }
    }

    private int SharingPreference(int i) => 30 + (int)(SocialDraw(i + 1, PersonalSeedHome(i), residents[i].Work, 11) % 51);
    private int HungerToAsk(int i) => 30 + (int)(SocialDraw(i + 1, PersonalSeedHome(i), residents[i].Work, 19) % 29);

    // The store already sold and charged for these portions. Keep at most one portion
    // from this purchase and apply the usual hunger relief for only the other portions.
    private void ReserveSocialPortion(int i, int hungerBefore, long unitsSold, int shop, long receipt, long wallet, long after)
    {
        var s = Town.Social;
        if (ShareCheckoutWithChild(i, shop, receipt, unitsSold, wallet - after, hungerBefore)) return;
        if (TryPackForDependent(i,unitsSold,hungerBefore,receipt)) return;
        if (FamilyStores!=null && PackForHomeStore(i,shop,unitsSold,receipt,wallet,after,hungerBefore)) return;
        if (s == null || unitsSold < 2 || s.Pantry[i] != 0) return;
        s.Pantry[i] = 1;
        s.Packed++;
        TrackSupperPurchase(i, shop, receipt, unitsSold, wallet, after);
        residents[i] = residents[i] with { Hunger = Math.Max(0, hungerBefore - ((int)unitsSold - 1) * PortionRelief) };
    }

    private bool AtBreakfast(int i) => residents[i].Place == residents[i].Home &&
        Town.Activity[i] is "at home" or "providing care" or "receiving care";

    // Runs in the existing bounded household batches. Households that cross a batch
    // boundary are owned by the lower stable ID and are visited exactly once.
    private void SocialMorning(int start, int end)
    {
        var s = Town.Social;
        if (s == null) return;
        for (int i = start; i < end; i++)
        {
            int j = s.PartnerId[i] - 1;
            if (j >= 0 && j < i) continue;
            int today = tick / DayMinutes;
            if (s.LastBreakfastDay[i] == today) continue;
            s.LastBreakfastDay[i] = today;
            if (j >= 0) s.LastBreakfastDay[j] = today;
            bool honored = SettleHouseholdMorning(s, i, j, today);
            SupperMorning(i, j, today);
            FamilyMorning(i, j, today);
            bool iHome = AtBreakfast(i);
            bool jHome = j >= 0 && AtBreakfast(j);
            if (!honored && iHome && jHome && s.Pantry[i] != s.Pantry[j])
            {
                int giver = s.Pantry[i] == 1 ? i : j;
                int asker = giver == i ? j : i;
                if (residents[asker].Hunger >= HungerToAsk(asker))
                    RespondToMealRequest(s, giver, asker);
            }
            if (iHome) EatPackedMeal(s, i);
            if (jHome) EatPackedMeal(s, j);
            if (FamilyStores!=null)
            {
                if (iHome) ServeFamilyStore(i);
                if (jHome) ServeFamilyStore(j);
            }
        }
    }

    private void EatPackedMeal(SocialLifeState s, int i)
    {
        if (s.Pantry[i] == 0 || residents[i].Hunger < PortionRelief) return;
        s.Pantry[i] = 0;
        s.AteOwn++;
        Ate(i + 1, 1, "pantry");
        residents[i] = residents[i] with { Hunger = residents[i].Hunger - PortionRelief };
    }

    private void RespondToMealRequest(SocialLifeState s, int giver, int asker)
    {
        // Reluctance increases with the giver's own need. An explicit request reveals
        // that the housemate needs help; the giver cannot inspect their hunger score.
        int ownHunger = residents[giver].Hunger, otherHunger = residents[asker].Hunger;
        int baseline = Math.Clamp(SharingPreference(giver) + 18 - ownHunger / 2, 5, 95);
        int oldTrust = s.Trust[giver];
        int withHistory = s.UseRelationshipHistory ? Math.Clamp(baseline + 6 * oldTrust, 5, 95) : baseline;
        int draw = (int)(SocialDraw(giver + 1, asker + 1, tick / DayMinutes, 83) % 100);
        bool gave = draw < withHistory;
        var previous = s.LastEncounter[giver];
        if (gave)
        {
            s.Pantry[giver] = 0;
            residents[asker] = residents[asker] with { Hunger = Math.Max(0, otherHunger - PortionRelief) };
            s.Shared++;
            Ate(asker + 1, 1, "shared at home");
            s.Trust[giver] = Math.Min(6, oldTrust + 1);
            s.Trust[asker] = Math.Min(6, s.Trust[asker] + 3);
        }
        else
        {
            s.Declined++;
            s.Trust[asker] = Math.Max(-6, s.Trust[asker] - 1);
        }
        s.Contacts[giver]++;
        s.Contacts[asker]++;
        string reason = (draw < baseline) != gave && previous.HasValue
            ? $" My previous encounter with them, receipt {previous.Value.Id}, influenced my decision." : "";
        Emit(giver, gave ? "meal_shared" : "meal_declined",
            (gave ? $"I gave my packed portion to resident {asker+1} at home."
                : $"I kept my packed portion when resident {asker+1} asked for it.") + reason);
        s.LastEncounter[giver] = Town.Memories[giver][^1];
        Emit(asker, gave ? "meal_received" : "meal_request_declined",
            gave ? $"I asked resident {giver+1} for food at home and ate the portion they gave me."
                 : $"I asked resident {giver+1} for a portion at home. They declined.");
        s.LastEncounter[asker] = Town.Memories[asker][^1];
        if (gave) OfferAfterSharedMeal(s, giver, asker);
        if ((draw < baseline) != gave && previous is { } evidence)
        {
            s.LastDecisionEvidence[giver] = evidence;
            s.LastInfluencedDecision[giver] = s.LastEncounter[giver];
            s.HistoryChangedChoices++;
            s.FirstChanged ??= new(tick, giver+1, asker+1, draw, baseline, withHistory, oldTrust,
                ownHunger, otherHunger, gave, evidence, s.LastEncounter[giver]!.Value.Id, s.LastEncounter[asker]!.Value.Id);
        }
    }

    public SocialTotals? SocialSummary()
    {
        var s = Town.Social;
        if (s == null) return null;
        int singles = s.PartnerId.Count(id => id == 0);
        return new(TownPopulation, singles + (residents.Length - singles) / 2, singles, s.Packed,
            s.Pantry.Sum(), s.AteOwn, s.Shared, s.Declined, s.HistoryChangedChoices, s.FirstChanged) { SharedAtPlaza=Customs?.Given, PreparedForHousehold=Kitchens?.PortionsUsed, InfantMeals=Families?.Portions };
    }

    public SocialPerson? SocialResident(int residentId)
    {
        var s = Town.Social;
        if (s == null) return null;
        int i = ResidentIndex(residentId);
        int partner = s.PartnerId[i];
        string relation = partner == 0 ? "lives alone" : IsCarer(i) ? "caregiver" :
            HouseholdRole(i) == 1 ? "care recipient" : "housemate";
        if (s.History is {} history && partner != 0)
        {
            if (history.People[i].GuardianId == partner)
                relation = FamilyCareRequired(partner-1, tick / DayMinutes) ? "youth with guardian" : "adult former ward";
            else if (history.People[partner-1].GuardianId == residentId)
                relation = FamilyCareRequired(i, tick / DayMinutes) ? "guardian" : "former guardian";
        }
        return new(residentId, partner == 0 ? residentId : Math.Min(residentId, partner),
            partner == 0 ? null : partner, relation, SharingPreference(i), HungerToAsk(i),
            s.Pantry[i], s.Trust[i], s.Contacts[i], s.LastEncounter[i]);
    }

    private IEnumerable<CityEvent> SocialMemories(int residentIndex)
    {
        var s = Town.Social;
        if (s == null) yield break;
        foreach (var action in FoodCustomMemories(residentIndex)) yield return action;
        if (s.History != null)
            foreach (var note in HouseholdMemories(s.History.People[residentIndex])) yield return note;
        if (s.LastEncounter[residentIndex] is { } encounter) yield return encounter;
        if (s.LastDecisionEvidence[residentIndex] is { } evidence) yield return evidence;
        if (s.LastInfluencedDecision[residentIndex] is { } decision) yield return decision;
    }

    private void ValidateSocialLife()
    {
        var s = Town.Social;
        if (s == null) return;
        int n = residents.Length;
        if (s.PartnerId.Length != n || s.Pantry.Length != n || s.Trust.Length != n || s.Contacts.Length != n ||
            s.LastEncounter.Length != n || s.LastDecisionEvidence.Length != n || s.LastInfluencedDecision.Length != n ||
            s.LastBreakfastDay.Length != n || s.SoldAtStart < 0 || s.Packed > stockUnitsSold - s.SoldAtStart ||
            s.Packed < 0 || s.AteOwn < 0 || s.Shared < 0 || s.Declined < 0 || s.HistoryChangedChoices < 0 ||
            s.HistoryChangedChoices > s.Shared+s.Declined || (s.FirstChanged is null) != (s.HistoryChangedChoices == 0))
            throw new InvalidDataException("Invalid social census or portion totals.");
        long portions = 0, contacts = 0;
        for (int i=0; i<n; i++)
        {
            int other = s.PartnerId[i]-1;
            var anchor = s.LastEncounter[i];
            var evidence = s.LastDecisionEvidence[i];
            var decision = s.LastInfluencedDecision[i];
            if (other < -1 || other >= n || other == i ||
                other >= 0 && (s.PartnerId[other] != i+1 || residents[other].Home != residents[i].Home ||
                                s.Contacts[other] != s.Contacts[i] || s.LastBreakfastDay[other] != s.LastBreakfastDay[i]) ||
                IsCarer(i) && other != i+1 || s.Pantry[i] is <0 or >1 || s.Trust[i] is < -6 or >6 ||
                s.Contacts[i] < 0 || other == -1 && s.Contacts[i] != 0 ||
                s.LastBreakfastDay[i] < -1 || s.LastBreakfastDay[i] > tick/DayMinutes ||
                (anchor.HasValue != (s.Contacts[i]>0)) || s.Contacts[i]==0 && s.Trust[i]!=0 ||
                decision.HasValue != evidence.HasValue ||
                evidence is {} prior && (prior.ResidentId != i+1 || prior.Id<=0 ||
                    prior.Kind is not ("meal_shared" or "meal_received" or "meal_declined" or "meal_request_declined") ||
                    decision is not {} later || later.ResidentId != i+1 || later.Kind is not ("meal_shared" or "meal_declined") ||
                    prior.Tick<0 || later.Tick>tick || prior.Tick>=later.Tick || prior.Id>=later.Id ||
                    later.Id>residents[i].LastEventId) ||
                anchor is {} e && (e.ResidentId!=i+1 || e.Id<=0 || e.Id>residents[i].LastEventId ||
                                  e.Tick<0 || e.Tick>tick || e.Kind is not ("meal_shared" or "meal_received" or "meal_declined" or "meal_request_declined")))
                throw new InvalidDataException("Inconsistent household, personal relationship or firsthand memory.");
            portions += s.Pantry[i];
            contacts += s.Contacts[i];
        }
        VerifyHouseholdHistory(s);
        VerifyHouseholdDuties();
        VerifyFamilies();
        VerifyFoodCustoms(s);
        long storePortions = FamilyStores?.Homes.Values.Sum(b=>(long)b.Lots.Count+b.AdultMeals) ?? 0;
        if (s.Packed != portions + s.AteOwn + s.Shared + (Customs?.Given ?? 0) + (Kitchens?.PortionsUsed ?? 0) + (Families?.Portions ?? 0) + storePortions || contacts != 2*(s.Shared+s.Declined))
            throw new InvalidDataException("Household food or social contacts do not reconcile.");
        if (s.FirstChanged is {} x && (x.Tick>tick || x.Tick<0 || x.Giver<1 || x.Giver>n || x.Requester < 1 ||
            s.PartnerId[x.Giver-1]!=x.Requester || x.Prior.ResidentId!=x.Giver || x.Prior.Tick>=x.Tick ||
            x.Prior.Id<=0 || x.Prior.Id>=x.GiverReceipt || x.GiverReceipt>=x.RequesterReceipt ||
            x.RequesterReceipt>eventId || (x.Draw<x.WithHistory)!=x.Gave || (x.Draw<x.WithoutHistory)==x.Gave))
            throw new InvalidDataException("Social counterfactual lacks an earlier firsthand encounter.");
    }
}
