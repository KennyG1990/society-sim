using System.Globalization;

namespace SocietySim.Hosting;

public sealed record RecipeInput(string Good, int Units, long UnitPrice, string Seller);
public sealed record HouseholdMeal(string Actor, string Account, string Shop, string Good, string Seller,
    long Price, long FirstTick, int EveryTicks);
public sealed record MealStatus(string Actor, long NextTick, long Eaten, long Missed, string? LastOutcome = null);
public sealed record WorkRoad(string Route, bool Open, long Revision);

internal sealed partial class Workday
{
    private readonly Dictionary<string, MealStatus> meals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, WorkRoad> roads = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, string), string> shelfOwners = [];
    private bool hasProductionNetwork;
    private WorkRoute[] offers = [];

    internal string? ShelfOwner(string place, string good) => shelfOwners.GetValueOrDefault((place, good));

    private void InitializeNeighborhood(AccountLedger ledger)
    {
        var owners = new Dictionary<(string, string), string>();
        foreach (var group in setup.Routes.GroupBy(r => (r.Destination, r.Good)))
        {
            var first = group.First();
            owners.Add(group.Key, first.Employer);
            shelfOwners[group.Key] = first.Employer;
            if (group.Count() > 1 && group.Any(r => r.Carrier == null || r.InitialStock != first.InitialStock ||
                r.TargetStock != first.TargetStock || r.Employer != first.Employer))
                throw new ArgumentException("Alternative routes require named carriers and the same shelf owner, opening stock and target.");
        }
        foreach (var route in setup.Routes)
        {
            if (route.Carrier != null && (!workers.TryGetValue(route.Carrier, out var carrier) || carrier.Place != route.Source))
                throw new ArgumentException("The route carrier must have a workplace at the source.");
            if (route.Input is not { } input) continue;
            if (input.Units < 1 || input.UnitPrice < 1 || !owners.TryGetValue((route.Source, input.Good), out var owner) || owner != input.Seller ||
                input.UnitPrice > long.MaxValue / input.Units / route.Batch)
                throw new ArgumentException("A recipe needs priced inputs stocked at its source and representable batch costs.");
            CheckTradeAccounts(ledger, route.Employer, input.Seller);
        }
        foreach (var buyer in setup.Meals ?? [])
        {
            ModuleCatalog.CheckId(buyer.Actor, "meal actor");
            if (buyer.FirstTick < 0 || buyer.FirstTick > 1_000_000_000_000 || buyer.EveryTicks < 1 || buyer.Price < 1 ||
                !owners.TryGetValue((buyer.Shop, buyer.Good), out var seller) || seller != buyer.Seller ||
                !meals.TryAdd(buyer.Actor, new(buyer.Actor, buyer.FirstTick, 0, 0)))
                throw new ArgumentException("Each buyer needs one valid meal schedule, positive price and a stocked place.");
            CheckTradeAccounts(ledger, buyer.Account, buyer.Seller);
            if (setup.Residents.Any(w => w.Actor == buyer.Actor && w.Account != buyer.Account))
                throw new ArgumentException("A worker who buys meals must use their resident account.");
        }
        hasProductionNetwork = setup.Meals != null || setup.Routes.Any(r => r.Input != null || r.Carrier != null);
        offers = setup.Routes.OrderBy(r => (long)r.ProductionTicks + r.TravelTicks).ThenBy(r => r.Id, StringComparer.Ordinal).ToArray();
    }

    private static void CheckTradeAccounts(AccountLedger ledger, string buyer, string seller)
    {
        if (buyer == seller || ledger.Balance(buyer).Currency != ledger.Balance(seller).Currency)
            throw new ArgumentException("Trading requires distinct accounts in the same currency.");
    }

    private void RestoreNeighborhood(WorkdayView view)
    {
        foreach (var road in view.Roads ?? [])
            if (!routes.ContainsKey(road.Route) || road.Revision <= 0 || road.Open != (road.Revision % 2 == 0) || !roads.TryAdd(road.Route, road))
                throw new InvalidDataException("Invalid saved outbound route.");
        foreach (var worker in workers.Values)
            if ((worker.Phase == "roadWait" && IsOpen(worker.Route!)) || (worker.Phase == "hauling" && !IsOpen(worker.Route!)))
                throw new InvalidDataException("Saved cargo movement disagrees with route access.");
        var saved = view.Meals ?? [];
        var buyers = setup.Meals ?? [];
        if (saved.Length != buyers.Length) throw new InvalidDataException("Missing or extra household meal schedules.");
        for (int i = 0; i < buyers.Length; i++)
        {
            var buyer = buyers[i];
            var state = saved[i];
            long count = state.Eaten + state.Missed;
            if (state.Actor != buyer.Actor || state.Eaten < 0 || state.Missed < 0 ||
                state.Eaten > tick + 1 || state.Missed > tick + 1 || count > tick + 1 ||
                state.NextTick < buyer.FirstTick || state.NextTick > 1_000_000_000_000L + int.MaxValue ||
                (state.NextTick - buyer.FirstTick) % buyer.EveryTicks != 0 ||
                (state.NextTick - buyer.FirstTick) / buyer.EveryTicks != count ||
                (state.NextTick <= tick && !(count == 0 && tick == 0 && buyer.FirstTick == 0)) ||
                (count == 0 ? state.LastOutcome != null : state.LastOutcome is not ("ate" or "empty" or "cannotPay" or "sellerUnavailable" or "away")))
                throw new InvalidDataException("Invalid saved household meal history.");
            meals[buyer.Actor] = state;
        }
    }

    private bool IsOpen(string route) => !roads.TryGetValue(route, out var state) || state.Open;

    public bool SetRoad(WorkRoad change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (!routes.ContainsKey(change.Route) || change.Revision < 0) throw new ArgumentException("Unknown route or invalid revision.");
        var prior = roads.GetValueOrDefault(change.Route) ?? new(change.Route, true, 0);
        if (change.Revision == prior.Revision - 1 && change.Open == prior.Open) return false;
        if (change.Revision != prior.Revision || change.Open == prior.Open)
            throw new InvalidOperationException("Stale road revision or no change in access.");
        roads[change.Route] = change with { Revision = checked(prior.Revision + 1) };
        foreach (var person in setup.Residents)
        {
            var w = workers[person.Actor];
            if (w.Route != change.Route) continue;
            if (!change.Open && w.Phase == "hauling")
                workers[w.Actor] = w with { Phase = "roadWait", Due = null, Remaining = w.Due!.Value - tick, Revision = w.Revision + 1 };
            if (change.Open && w.Phase == "roadWait")
                workers[w.Actor] = w with { Phase = "hauling", Due = tick + w.Remaining, Remaining = 0, Revision = w.Revision + 1 };
        }
        return true;
    }

    public void CheckRoster(ActorIdentities directory)
    {
        foreach (var person in setup.Residents) directory.Require(person.Actor, "paidWork");
        foreach (var buyer in setup.Meals ?? []) directory.Require(buyer.Actor, "shopMeals");
    }

    public void CheckBinding(ActorIdentity entry)
    {
        if ((workers.ContainsKey(entry.ActorId) && !entry.Capabilities.Contains("paidWork")) ||
            (meals.ContainsKey(entry.ActorId) && !entry.Capabilities.Contains("shopMeals")))
            throw new InvalidOperationException("The active workday roster still requires this capability.");
    }

    private void ServeMeals(AccountLedger ledger, PersonalMemory? memory, ActorIdentities? identities)
    {
        if (setup.Meals == null) return;
        for (int i = 0; i < setup.Meals.Length; i++)
        {
            var buyer = setup.Meals[i];
            var state = meals[buyer.Actor];
            if (state.NextTick != tick) continue;
            var shelf = (buyer.Shop, buyer.Good);
            string outcome = "ate";
            bool atShop = !workers.TryGetValue(buyer.Actor, out var worker) || worker.Place == buyer.Shop;
            if (!atShop) outcome = "away";
            else if (stock[shelf] == 0) outcome = "empty";
            else if (ledger.Balance(buyer.Account).Amount < buyer.Price) outcome = "cannotPay";
            else if (ledger.Balance(buyer.Seller).Amount > long.MaxValue - buyer.Price) outcome = "sellerUnavailable";
            string receipt = FormattableString.Invariant($"meal/{i}/{tick}/purchase");
            if (outcome == "ate")
            {
                ledger.PayForGoods(receipt, buyer.Account, buyer.Seller, buyer.Price);
                stock[shelf]--;
            }
            meals[buyer.Actor] = new(buyer.Actor, tick + buyer.EveryTicks, state.Eaten + (outcome == "ate" ? 1 : 0),
                state.Missed + (outcome != "ate" ? 1 : 0), outcome);
            if (memory != null && (identities == null || identities.Allows(buyer.Actor, "witness")))
            {
                string account = outcome switch
                {
                    "ate" => $"I bought and ate one {buyer.Good} at {buyer.Shop}.",
                    "empty" => $"I missed my meal. There was no {buyer.Good} at {buyer.Shop}.",
                    "cannotPay" => $"I missed my meal. I could not afford {buyer.Good} at {buyer.Shop}.",
                    "away" => $"I missed my meal. I was away from {buyer.Shop}.",
                    _ => $"I missed my meal. The shop could not accept my payment at {buyer.Shop}."
                };
                memory.ObservePersonalOutcome(receipt, tick, account, buyer.Actor, atShop ? buyer.Shop : worker?.Place, buyer.Good);
            }
        }
    }

    private bool AssignNetworkWork(AccountLedger ledger, Func<string, WorkRoute, long, bool>? canSchedule = null)
    {
        bool changed = false;
        var inbound = new Dictionary<(string, string), long>();
        var busy = new HashSet<string>(StringComparer.Ordinal);
        foreach (var w in workers.Values)
        {
            if (w.Route == null || w.Phase == "returning") continue;
            var route = routes[w.Route];
            var shelf = (route.Destination, route.Good);
            inbound[shelf] = inbound.GetValueOrDefault(shelf) + w.Units;
            busy.Add(route.Id);
        }
        foreach (var route in offers)
        {
            if (!IsOpen(route.Id) || busy.Contains(route.Id)) continue;
            var shelf = (route.Destination, route.Good);
            long shortage = route.TargetStock - stock[shelf] - inbound.GetValueOrDefault(shelf);
            if (shortage <= 0) continue;
            var person = setup.Residents.FirstOrDefault(p => p.Home == route.Source &&
                (route.Carrier == null || p.Actor == route.Carrier) && workers[p.Actor].Phase == "idle" &&
                canSchedule?.Invoke(p.Actor, route, tick) != false && CanPay(ledger, route, p));
            if (person == null) continue;
            var worker = workers[person.Actor];
            int units = (int)Math.Min(shortage, route.Batch);
            if (route.Input is { } input)
            {
                var source = (route.Source, input.Good);
                long unitCost = input.UnitPrice * input.Units;
                long funds = ledger.Balance(route.Employer).Amount - route.Wage;
                long creditRoom = long.MaxValue - ledger.Balance(input.Seller).Amount;
                units = (int)Math.Min(units, Math.Min(stock[source] / input.Units, Math.Min(funds, creditRoom) / unitCost));
                if (units == 0) continue;
                string receipt = "recipe/" + person.Actor + "/" + (worker.Trip + 1).ToString(CultureInfo.InvariantCulture) + "/inputs";
                ledger.PayForGoods(receipt, route.Employer, input.Seller, units * unitCost);
                stock[source] -= units * input.Units;
            }
            workers[person.Actor] = new(person.Actor, "producing", person.Home, route.Id, worker.Trip + 1, units, Due: tick + route.ProductionTicks);
            inbound[shelf] = inbound.GetValueOrDefault(shelf) + units;
            changed = true;
        }
        return changed;
    }
}
