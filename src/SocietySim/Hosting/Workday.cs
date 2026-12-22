using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SocietySim.Hosting;

public sealed record WorkResident(string Actor, string Home, string Account);
public sealed record WorkRoute(string Id, string Source, string Destination, string Good, string Employer,
    int TargetStock, int Batch, int ProductionTicks, int TravelTicks, long Wage, int InitialStock = 0)
{
    public RecipeInput? Input { get; init; }
    public string? Carrier { get; init; }
}
public sealed record WorkdaySetup(WorkResident[] Residents, WorkRoute[] Routes)
{
    public HouseholdMeal[]? Meals { get; init; }
}
public sealed record WorkdayAdvance(long TargetTick, int MaxSteps = 32);
public sealed record HaulControl(string Actor, long Trip, long Revision, bool Pause);
public sealed record StockUse(string EventId, string Place, string Good, int Quantity);
public sealed record WorkAssignment(string Actor, string Phase, string? Place = null, string? Route = null,
    long Trip = 0, int Units = 0, int Cargo = 0, long? Due = null, long Remaining = 0, long Revision = 0);
public sealed record WorkStock(string Place, string Good, int OnHand);
public sealed record WorkdayView(long Tick, WorkAssignment[] Workers, WorkStock[] Stock)
{
    public MealStatus[]? Meals { get; init; }
    public WorkRoad[]? Roads { get; init; }
}
public sealed record WorkdayProgress(long Tick, bool Reached);
public sealed record WorkdayStockBridge(string EventId, string Direction, string ActorId, long Tick,
    string Place, string Good, int Units, string? LotId = null);
internal sealed record WorkdayBridgeRecord(string EventId, string Direction, string ActorId, long Tick,
    string Place, string Good, int Units, string? LotId = null);
internal sealed record WorkdayCompaction(int FoldedUses, Dictionary<string, string> FoldedUseHashes);
internal sealed record WorkdayImage(WorkdaySetup Setup, WorkdayView View, StockUse[] Uses)
{
    public WorkdayCompaction? Compacted { get; init; }
    public WorkdayBridgeRecord[]? Bridges { get; init; }
}

// All mutations run on the EngineSession owner thread. Each due-time batch is settled before the clock moves.
internal sealed partial class Workday
{
    private readonly WorkdaySetup setup;
    private readonly Dictionary<string, WorkRoute> routes;
    private readonly Dictionary<string, WorkAssignment> workers = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, string), int> stock = [];
    private readonly Dictionary<string, StockUse> uses = new(StringComparer.Ordinal);
    private readonly List<string> useOrder = [];
    private readonly Dictionary<string, WorkdayBridgeRecord> bridges = new(StringComparer.Ordinal);
    private int foldedUses;
    private readonly Dictionary<string, string> foldedUseHashes = new(StringComparer.Ordinal);
    private long tick;

    internal int WorkerCount => workers.Count;
    internal int MealCount => meals.Count;
    internal long Tick => tick;
    internal int FoldedUseCount => foldedUses;
    internal bool IsScheduledWorker(string actor) => workers.ContainsKey(actor);
    internal int AvailableStock(string place, string good) => stock.GetValueOrDefault((place, good), -1);
    internal WorkdayBridgeRecord? FindBridge(string eventId) => bridges.GetValueOrDefault(eventId);

    internal void RecordBridgeToCommerce(WorkdayBridgeRecord record)
    {
        var key = (record.Place, record.Good);
        int current = stock[key];
        if (current < record.Units) throw new InvalidOperationException("Insufficient workday stock.");
        stock[key] = current - record.Units;
        bridges.Add(record.EventId, record);
    }

    internal void RecordBridgeToWorkday(WorkdayBridgeRecord record)
    {
        var key = (record.Place, record.Good);
        stock[key] = checked(stock[key] + record.Units);
        bridges.Add(record.EventId, record);
    }

    private static string UseFingerprint(StockUse use)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void AppendField(string s)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(s);
            Span<byte> len = stackalloc byte[4];
            BitConverter.TryWriteBytes(len, utf8.Length);
            hasher.AppendData(len);
            hasher.AppendData(utf8);
        }
        AppendField(use.Place);
        AppendField(use.Good);
        AppendField(use.Quantity.ToString(CultureInfo.InvariantCulture));
        return Convert.ToHexStringLower(hasher.GetHashAndReset())[..32];
    }

    private Workday(WorkdaySetup definition, AccountLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Residents is not { Length: > 0 and <= 128 } || definition.Routes is not { Length: > 0 and <= 128 } ||
            definition.Residents.Any(w => w == null) || definition.Routes.Any(r => r == null))
            throw new ArgumentException("Supply 1–128 residents and 1–128 routes.");
        if (definition.Meals is { Length: > 128 } || definition.Meals?.Any(m => m == null) == true)
            throw new ArgumentException("Supply at most 128 household buyers.");
        setup = new(definition.Residents.OrderBy(w => w.Actor, StringComparer.Ordinal).ToArray(),
            definition.Routes.OrderBy(r => r.Id, StringComparer.Ordinal).ToArray())
        { Meals = definition.Meals is { Length: > 0 } ? definition.Meals.OrderBy(m => m.Actor, StringComparer.Ordinal).ToArray() : null };
        routes = setup.Routes.ToDictionary(r => r.Id, StringComparer.Ordinal);
        foreach (var r in setup.Routes)
        {
            foreach (var id in new[] { r.Id, r.Source, r.Destination, r.Good }) ModuleCatalog.CheckId(id, "route");
            if (r.Source == r.Destination || r.TargetStock < 1 || r.Batch < 1 || r.ProductionTicks < 1 ||
                r.TravelTicks < 1 || r.Wage < 1 || r.InitialStock < 0)
                throw new ArgumentException("Each route needs distinct places and positive terms.");
            stock.TryAdd((r.Destination, r.Good), r.InitialStock);
            ledger.Balance(r.Employer);
        }
        foreach (var w in setup.Residents)
        {
            ModuleCatalog.CheckId(w.Actor, "actor");
            ModuleCatalog.CheckId(w.Home, "home");
            var account = ledger.Balance(w.Account);
            var options = setup.Routes.Where(r => r.Source == w.Home).ToArray();
            if (options.Length == 0 || options.Any(r => r.Employer == w.Account || ledger.Balance(r.Employer).Currency != account.Currency))
                throw new ArgumentException("A resident needs a workplace at home and a distinct same-currency pay account.");
            workers.Add(w.Actor, new(w.Actor, "idle", w.Home));
        }
        InitializeNeighborhood(ledger);
    }

    public static Workday Create(WorkdaySetup setup, AccountLedger ledger) => new(setup, ledger);
    public bool SameSetup(Workday other) => setup.Residents.SequenceEqual(other.setup.Residents) &&
        setup.Routes.SequenceEqual(other.setup.Routes) && (setup.Meals ?? []).SequenceEqual(other.setup.Meals ?? []);
    public WorkdayView View() => new(tick, setup.Residents.Select(w => workers[w.Actor]).ToArray(),
        stock.Select(s => new WorkStock(s.Key.Item1, s.Key.Item2, s.Value)).ToArray())
    {
        Meals = setup.Meals?.Select(m => meals[m.Actor]).ToArray(),
        Roads = roads.Count == 0 ? null : roads.Values.OrderBy(r => r.Route, StringComparer.Ordinal).ToArray()
    };

    public WorkdayImage Capture() =>
        new(setup, View(), uses.Values.OrderBy(x => x.EventId, StringComparer.Ordinal).ToArray())
        {
            Compacted = foldedUses > 0 ? new(foldedUses, new(foldedUseHashes, StringComparer.Ordinal)) : null,
            Bridges = bridges.Count == 0 ? null : bridges.Values.OrderBy(b => b.EventId, StringComparer.Ordinal).ToArray()
        };

    public WorkdayImage CaptureCompacted(CompactionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        int foldCount = Math.Max(0, useOrder.Count - policy.RetainUses);
        if (foldCount == 0) return Capture();
        var nextHashes = new Dictionary<string, string>(foldedUseHashes, StringComparer.Ordinal);
        List<StockUse> retained = new(useOrder.Count - foldCount);
        for (int i = 0; i < useOrder.Count; i++)
        {
            var use = uses[useOrder[i]];
            if (i < foldCount) nextHashes[use.EventId] = UseFingerprint(use);
            else retained.Add(use);
        }
        return new(setup, View(), retained.OrderBy(x => x.EventId, StringComparer.Ordinal).ToArray())
        {
            Compacted = new(nextHashes.Count, nextHashes),
            Bridges = bridges.Count == 0 ? null : bridges.Values.OrderBy(b => b.EventId, StringComparer.Ordinal).ToArray()
        };
    }

    public static Workday Restore(WorkdayImage image, AccountLedger ledger)
    {
        var world = new Workday(image.Setup, ledger);
        world.tick = image.View.Tick;
        if (world.tick is < 0 or > 1_000_000_000_000 || image.View.Workers.Length != world.workers.Count ||
            image.View.Stock.Length != world.stock.Count) throw new InvalidDataException("Invalid workday checkpoint dimensions.");
        var actors = new HashSet<string>(StringComparer.Ordinal);
        var busy = new HashSet<string>(StringComparer.Ordinal);
        foreach (var w in image.View.Workers)
        {
            if (!actors.Add(w.Actor) || !world.workers.TryGetValue(w.Actor, out var initial) || w.Trip < 0 ||
                w.Revision < 0 || !(w.Phase switch
                {
                    "idle" => w.Route == null && w.Place == initial.Place && w.Due == null && w.Units == 0 && w.Cargo == 0 && w.Remaining == 0,
                    _ => w.Trip > 0 && w.Route != null && world.routes.TryGetValue(w.Route, out var route) &&
                         route.Source == initial.Place && (route.Carrier == null || route.Carrier == w.Actor) && ValidTrip(w, route, world.tick) &&
                         (w.Phase == "returning" || busy.Add(w.Route))
                })) throw new InvalidDataException("Invalid saved work assignment.");
            world.workers[w.Actor] = w;
        }
        var sites = new HashSet<(string, string)>();
        foreach (var s in image.View.Stock)
        {
            var key = (s.Place, s.Good);
            if (s.OnHand < 0 || !world.stock.ContainsKey(key) || !sites.Add(key))
                throw new InvalidDataException("Invalid saved receiving stock.");
            world.stock[key] = s.OnHand;
        }
        if (image.Compacted is { } compacted)
        {
            if (compacted.FoldedUses < 1 || compacted.FoldedUseHashes == null || compacted.FoldedUseHashes.Count != compacted.FoldedUses)
                throw new InvalidDataException("Invalid workday epoch compaction metadata.");
            foreach (var (eventId, hash) in compacted.FoldedUseHashes)
            {
                if (!ModuleCatalog.ValidId(eventId) || hash == null || hash.Length != 32 || !hash.All(Uri.IsHexDigit))
                    throw new InvalidDataException("Invalid folded stock use fingerprint.");
                world.foldedUseHashes.Add(eventId, hash.ToLowerInvariant());
            }
            world.foldedUses = compacted.FoldedUses;
        }
        foreach (var use in image.Uses)
        {
            if (!ModuleCatalog.ValidId(use.EventId) || use.Quantity <= 0 || !world.stock.ContainsKey((use.Place, use.Good)) ||
                world.foldedUseHashes.ContainsKey(use.EventId) || !world.uses.TryAdd(use.EventId, use))
                throw new InvalidDataException("Invalid saved consumption.");
            world.useOrder.Add(use.EventId);
        }
        foreach (var bridge in image.Bridges ?? [])
        {
            if (bridge == null || !ModuleCatalog.ValidId(bridge.EventId) || !ModuleCatalog.ValidId(bridge.ActorId) ||
                !ModuleCatalog.ValidId(bridge.Place) || !ModuleCatalog.ValidId(bridge.Good) ||
                bridge.Units <= 0 || bridge.Tick < 0 || bridge.Direction is not ("toCommerce" or "toWorkday") ||
                (bridge.Direction == "toWorkday") != (bridge.LotId != null) ||
                world.ShelfOwner(bridge.Place, bridge.Good) != bridge.ActorId ||
                !world.bridges.TryAdd(bridge.EventId, bridge))
                throw new InvalidDataException("Invalid saved workday bridge transfer.");
        }
        world.RestoreNeighborhood(image.View);
        return world;
    }

    private static bool ValidTrip(WorkAssignment w, WorkRoute r, long now)
    {
        if (w.Phase == "returning")
            return w.Due > now && w.Place == null && w.Cargo == 0 && w.Units == 0 && w.Remaining == 0;
        if (w.Units <= 0 || w.Units > r.Batch) return false;
        if (w.Phase == "producing")
            return w.Due > now && w.Place == r.Source && w.Cargo == 0 && w.Remaining == 0;
        if (w.Cargo != w.Units) return false;
        return w.Phase switch
        {
            "hauling" => w.Place == null && w.Due > now && w.Remaining == 0,
            "paused" or "roadWait" => w.Place == null && w.Due == null && w.Remaining > 0 && w.Remaining <= r.TravelTicks,
            "awaitingPay" => w.Place == r.Destination && w.Due == null && w.Remaining == 0,
            _ => false
        };
    }

    public bool Consume(StockUse use)
    {
        ArgumentNullException.ThrowIfNull(use);
        ModuleCatalog.CheckId(use.EventId, "eventId");
        if (foldedUseHashes.TryGetValue(use.EventId, out string? foldedHash))
        {
            if (foldedHash != UseFingerprint(use))
                throw new InvalidOperationException("Consumption ID already applied to a different request.");
            return false;
        }
        if (uses.TryGetValue(use.EventId, out var previous))
        {
            if (previous != use) throw new InvalidOperationException("Consumption ID already applied to a different request.");
            return false;
        }
        var key = (use.Place, use.Good);
        if (use.Quantity <= 0 || !stock.TryGetValue(key, out var available) || use.Quantity > available)
            throw new ArgumentException("Consumption needs available stock at the declared place.");
        stock[key] = available - use.Quantity;
        uses.Add(use.EventId, use);
        useOrder.Add(use.EventId);
        return true;
    }

    public bool Control(HaulControl change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (!workers.TryGetValue(change.Actor, out var w) || w.Trip != change.Trip || w.Phase is not ("hauling" or "paused"))
            throw new InvalidOperationException("No matching in-flight trip.");
        string wanted = change.Pause ? "paused" : "hauling";
        if (change.Revision < 0) throw new ArgumentException("Invalid revision.");
        if (change.Revision == w.Revision - 1 && w.Phase == wanted) return false;
        if (change.Revision != w.Revision || w.Phase == wanted) throw new InvalidOperationException("Stale haul revision or phase.");
        if (!change.Pause && !IsOpen(w.Route!)) throw new InvalidOperationException("Outbound route is closed.");
        workers[w.Actor] = w with { Phase = wanted, Revision = w.Revision + 1,
            Remaining = change.Pause ? w.Due!.Value - tick : 0, Due = change.Pause ? null : tick + w.Remaining };
        return true;
    }

    public WorkdayProgress Advance(WorkdayAdvance request, AccountLedger ledger, PersonalMemory? memory, ActorIdentities? identities,
        Func<string, WorkRoute, long, bool>? canSchedule = null, Func<long, long?>? nextRuleChange = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TargetTick < tick || request.TargetTick > 1_000_000_000_000 || request.MaxSteps is < 1 or > 256)
            throw new ArgumentException("Use a forward absolute tick up to 10^12 and 1–256 due-time batches.");
        Settle(ledger, memory, identities, canSchedule);
        for (int i = 0; i < request.MaxSteps && tick < request.TargetTick; i++)
        {
            long next = Math.Min(workers.Values.Min(w => w.Due) ?? request.TargetTick,
                meals.Count == 0 ? request.TargetTick : meals.Values.Min(m => m.NextTick));
            // A clock that is catching up stops where scheduling rules changed, as it would have in step.
            if (nextRuleChange?.Invoke(tick) is long change) next = Math.Min(next, change);
            tick = Math.Min(next, request.TargetTick);
            Settle(ledger, memory, identities, canSchedule);
        }
        return new(tick, tick == request.TargetTick);
    }

    private void Settle(AccountLedger ledger, PersonalMemory? memory, ActorIdentities? identities, Func<string, WorkRoute, long, bool>? canSchedule)
    {
        foreach (var person in setup.Residents)
        {
            var w = workers[person.Actor];
            if (w.Due != tick) continue;
            var route = routes[w.Route!];
            if (w.Phase == "producing")
                workers[w.Actor] = IsOpen(route.Id)
                    ? w with { Phase = "hauling", Place = null, Cargo = w.Units, Due = tick + route.TravelTicks }
                    : w with { Phase = "roadWait", Place = null, Cargo = w.Units, Due = null, Remaining = route.TravelTicks };
            else if (w.Phase == "returning")
                workers[w.Actor] = new(w.Actor, "idle", person.Home, Trip: w.Trip);
            else
                workers[w.Actor] = w with { Phase = "awaitingPay", Place = route.Destination, Due = null };
        }
        SettleDeliveries(ledger);
        ServeMeals(ledger, memory, identities);
        if (hasProductionNetwork)
        {
            // A meal or input purchase can fund an outstanding wage. Resolve this tick before returning it.
            SettleDeliveries(ledger);
            while (AssignNetworkWork(ledger, canSchedule)) SettleDeliveries(ledger);
            return;
        }
        AssignLegacyWork(ledger, canSchedule);
    }

    private void SettleDeliveries(AccountLedger ledger)
    {
        // One accepted payment can fund another employer. Finish the batch before exposing this tick.
        bool settled;
        do
        {
            settled = false;
            foreach (var person in setup.Residents)
            {
                var w = workers[person.Actor];
                if (w.Phase != "awaitingPay") continue;
                var route = routes[w.Route!];
                if (!CanPay(ledger, route, person)) continue;
                ledger.PayWorkday(w.Actor, w.Trip, route.Employer, person.Account, route.Wage);
                stock[(route.Destination, route.Good)] += w.Cargo;
                workers[w.Actor] = w with { Phase = "returning", Place = null, Units = 0, Cargo = 0, Due = tick + route.TravelTicks };
                settled = true;
            }
        } while (settled);
    }

    private void AssignLegacyWork(AccountLedger ledger, Func<string, WorkRoute, long, bool>? canSchedule)
    {
        var assigned = workers.Values.Where(w => w.Phase is "producing" or "hauling" or "paused" or "awaitingPay")
            .Select(w => w.Route!).ToHashSet(StringComparer.Ordinal);
        foreach (var person in setup.Residents)
        {
            var w = workers[person.Actor];
            if (w.Phase != "idle") continue;
            foreach (var r in setup.Routes)
            {
                int missing = r.TargetStock - stock[(r.Destination, r.Good)];
                if (missing <= 0 || person.Home != r.Source || assigned.Contains(r.Id) || !IsOpen(r.Id) ||
                    !CanPay(ledger, r, person) || canSchedule?.Invoke(person.Actor, r, tick) == false) continue;
                workers[w.Actor] = new(w.Actor, "producing", person.Home, r.Id, w.Trip + 1,
                    Math.Min(r.Batch, missing), Due: tick + r.ProductionTicks);
                assigned.Add(r.Id);
                break;
            }
        }
    }

    private static bool CanPay(AccountLedger ledger, WorkRoute r, WorkResident person) =>
        ledger.Balance(r.Employer).Amount >= r.Wage && ledger.Balance(person.Account).Amount <= long.MaxValue - r.Wage;
}
