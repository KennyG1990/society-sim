namespace Brickward.CombinedLoad;

// One observation per census household. Cash is per person within that household;
// groceries are purchased with each resident's own wallet at their chosen store.
public sealed partial class CitySimulation
{
    private sealed class HouseholdBin(int id)
    {
        private readonly List<decimal> cashPerPerson = [];
        private int residents, hungry, maximum, unaffordable;
        private long pantry, wallet;

        public int Count => cashPerPerson.Count;

        public void Add(int size, long cents, int portions, int highestHunger, bool cannotBuy)
        {
            residents += size;
            wallet += cents;
            pantry += portions;
            if (highestHunger >= 55) hungry++;
            if (highestHunger == 100) maximum++;
            if (cannotBuy) unaffordable++;
            cashPerPerson.Add((decimal)cents / size);
        }

        public object Report()
        {
            cashPerPerson.Sort();
            decimal Percentile(int percent) => cashPerPerson[(Count * percent + 99) / 100 - 1];
            return new { id, residents, households = Count, hungryHouseholds = hungry, maximumHungerHouseholds = maximum,
                householdsWithUnaffordablePortion = unaffordable, pantryPortions = pantry, walletCents = wallet,
                cashPerPersonCents = Count == 0 ? null : new { p10 = Percentile(10), p50 = Percentile(50), p90 = Percentile(90) } };
        }
    }

    public object HouseholdEconomy()
    {
        var social = Town.Social ?? throw new InvalidOperationException("Household economics needs the social census.");
        var whole = new HouseholdBin(-1);
        var wards = Enumerable.Range(0, DistrictCount).Select(id => new HouseholdBin(id)).ToArray();
        for (int i = 0; i < residents.Length; i++)
        {
            var person = residents[i];
            int partner = social.PartnerId[i] - 1;
            if (partner >= 0 && partner < i) continue;
            int size = 1, portions = social.Pantry[i], highestHunger = person.Hunger;
            long cents = person.Cash;
            bool cannotBuy = cents < GroceryPrice(Town.GroceryShop[i]);
            if (partner >= 0)
            {
                var other = residents[partner];
                size++;
                cents += other.Cash;
                portions += social.Pantry[partner];
                highestHunger = Math.Max(highestHunger, other.Hunger);
                cannotBuy |= other.Cash < GroceryPrice(Town.GroceryShop[partner]);
            }
            if (ChildOf(person.Id) is {} child) { size++; highestHunger = Math.Max(highestHunger, child.Hunger); }
            whole.Add(size, cents, portions, highestHunger, cannotBuy);
            wards[DistrictOfTile(person.Home)].Add(size, cents, portions, highestHunger, cannotBuy);
        }
        return new { population = TownPopulation, households = whole.Count, town = whole.Report(),
            wards = wards.Select(w => w.Report()).ToArray() };
    }
}
